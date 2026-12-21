[CmdletBinding()]
param(
    [string]$Destination,
    [string]$SevenZipPath
)

$ErrorActionPreference = 'Stop'
if (-not $Destination) { $Destination = Join-Path $PSScriptRoot '..\artifacts\ocr' }
$destinationPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $destinationPath) {
    throw "OCR destination already exists: $destinationPath. Choose a new destination to prepare a fresh copy."
}

if (-not $SevenZipPath) {
    $sevenZip = Get-Command 7z.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $SevenZipPath = if ($sevenZip) { $sevenZip.Source } else { Join-Path $env:ProgramFiles '7-Zip\7z.exe' }
}
if (-not (Test-Path -LiteralPath $SevenZipPath -PathType Leaf)) {
    throw 'Install 7-Zip or pass -SevenZipPath with the path to 7z.exe.'
}
$SevenZipPath = (Resolve-Path -LiteralPath $SevenZipPath).ProviderPath
$curl = (Get-Command curl.exe -CommandType Application | Select-Object -First 1).Source

$release = 'https://github.com/tesseract-ocr/tesseract/releases/tag/5.5.3'
$installerUrl = 'https://github.com/tesseract-ocr/tesseract/releases/download/5.5.3/tesseract-ocr-w64-setup-5.5.3.20260724.exe'
$installerHash = 'BEE9E3434BD94FD65387D9BE28CD467A41F61B1275383B55B0F59A1331270AE4'
$modelSource = 'https://github.com/tesseract-ocr/tessdata_fast/tree/4.1.0'
$modelHash = '7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2'
$japaneseHash = '1F5DE9236D2E85F5FDF4B3C500F2D4926F8D9449F28F5394472D9E8D83B91B4D'
$verticalHash = 'BF1E2640954691797E2DC14F38533E601B59EE37958698AE0F0B81DC6F09C71B'
$licenseHash = 'CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30'

function Assert-Sha256([string]$File, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Expected) {
        throw "SHA-256 verification failed for $File."
    }
}

function Save-GitBlob([string]$Blob, [string]$File, [string]$Expected) {
    $uri = "https://api.github.com/repos/tesseract-ocr/tessdata_fast/git/blobs/$Blob"
    $response = & $curl --fail --location --silent --show-error --max-time 60 $uri
    if ($LASTEXITCODE -ne 0) { throw "Download failed for $uri." }
    $gitBlob = $response | ConvertFrom-Json
    [IO.File]::WriteAllBytes($File, [Convert]::FromBase64String($gitBlob.content))
    Assert-Sha256 $File $Expected
}

$parent = [IO.Path]::GetDirectoryName($destinationPath)
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$stagingName = '.ocr-' + [Guid]::NewGuid().ToString('N')
$stage = Join-Path $parent $stagingName
$runtime = Join-Path $stage 'runtime'
New-Item -ItemType Directory -Path $runtime -Force | Out-Null

try {
    $installer = Join-Path $stage 'tesseract-installer.exe'
    $asset = 'https://api.github.com/repos/tesseract-ocr/tesseract/releases/assets/488782593?dl=' + [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    & $curl --fail --location --silent --max-time 60 -H 'Accept: application/octet-stream' $asset --output $installer
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash -ne $installerHash) {
        & $curl --fail --location --silent --show-error --max-time 60 $installerUrl --output $installer
        if ($LASTEXITCODE -ne 0) { throw 'Download failed for the pinned Tesseract Windows installer.' }
    }
    Assert-Sha256 $installer $installerHash

    # Import-table dependencies of the pinned CLI. Training executables and their DLLs are omitted.
    $files = @(
        'tesseract.exe', 'libtesseract-5.dll', 'libleptonica-6.dll',
        'libarchive-13.dll', 'libb2-1.dll', 'libbrotlicommon.dll', 'libbrotlidec.dll',
        'libbz2-1.dll', 'libcurl-4.dll', 'libdeflate.dll', 'libexpat-1.dll',
        'libgcc_s_seh-1.dll', 'libgif-7.dll', 'libiconv-2.dll', 'libidn2-0.dll',
        'libintl-8.dll', 'libjbig-0.dll', 'libjpeg-8.dll', 'libLerc.dll', 'liblz4.dll',
        'liblzma-5.dll', 'libopenjp2-7.dll', 'libpng16-16.dll', 'libpsl-5.dll',
        'libsharpyuv-0.dll', 'libssh2-1.dll', 'libstdc++-6.dll', 'libtiff-6.dll',
        'libunistring-5.dll', 'libwebp-7.dll', 'libwebpmux-3.dll', 'libwinpthread-1.dll',
        'libzstd.dll', 'zlib1.dll', 'doc\AUTHORS', 'doc\LICENSE', 'doc\README.md'
    )
    & $SevenZipPath x $installer "-o$runtime" -y @files | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not extract Tesseract from the Windows installer.' }
    foreach ($file in $files) {
        if (-not (Test-Path -LiteralPath (Join-Path $runtime $file) -PathType Leaf)) {
            throw "Tesseract installer did not contain $file."
        }
    }

    $data = Join-Path $runtime 'tessdata'
    New-Item -ItemType Directory -Path $data | Out-Null
    Save-GitBlob 'bbef4675053b5b468cdb477053e28b1c698ba08e' (Join-Path $data 'eng.traineddata') $modelHash
    Save-GitBlob 'c4178f89991bde90b7fdc647e3e1901868423bd0' (Join-Path $data 'jpn.traineddata') $japaneseHash
    Save-GitBlob '43f38defe4b83588876d0d7a6dee928be1b73af0' (Join-Path $data 'jpn_vert.traineddata') $verticalHash
    Save-GitBlob 'd645695673349e3947e8e5ae42332d0ac3164cd7' (Join-Path $runtime 'doc\tessdata-fast-LICENSE.txt') $licenseHash

    $languages = & (Join-Path $runtime 'tesseract.exe') --list-langs --tessdata-dir $data
    if ($LASTEXITCODE -ne 0 -or $languages -notcontains 'eng' -or $languages -notcontains 'jpn' -or $languages -notcontains 'jpn_vert') {
        throw 'Tesseract could not find the English and Japanese models.'
    }

    @"
Tesseract Windows x64 5.5.3.20260724
Source: $release
Installer: $installerUrl
Installer SHA-256: $installerHash

Tesseract tessdata_fast 4.1.0 English and Japanese models
Source: $modelSource
File: eng.traineddata
SHA-256: $modelHash
File: jpn.traineddata
SHA-256: $japaneseHash
File: jpn_vert.traineddata
SHA-256: $verticalHash

The doc folder preserves the engine notices supplied with the installer and the model license.
The installer links to MSYS2 builds of its other dependencies: https://github.com/UB-Mannheim/tesseract/wiki
This is a local test bundle. Review the licenses and distribution terms of all native libraries before a public release.
"@ | Set-Content -LiteralPath (Join-Path $runtime 'OCR-SOURCES.txt') -Encoding utf8

    [IO.Directory]::Move($runtime, $destinationPath)
    Write-Output "OCR runtime ready: $destinationPath"
}
finally {
    $resolvedStage = Resolve-Path -LiteralPath $stage -ErrorAction SilentlyContinue
    if ($resolvedStage -and (Split-Path -Parent $resolvedStage.ProviderPath) -eq $parent -and
        (Split-Path -Leaf $resolvedStage.ProviderPath) -eq $stagingName) {
        Remove-Item -LiteralPath $resolvedStage.ProviderPath -Recurse -Force
    }
}
