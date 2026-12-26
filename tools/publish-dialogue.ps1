[CmdletBinding()]
param(
    [string]$DotNetPath = 'dotnet',
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')]
    [string]$PackageName = 'ScreenTranslate-Dialogue-Lab-02',
    [switch]$WindowLab,
    [switch]$Offline,
    [string]$OcrBundleDirectory
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if ($WindowLab) {
    $projectName = 'ScreenTranslate.WindowLab'
    $readme = Join-Path $repoRoot 'docs\testing\MOTION-LAB.md'
    if (!$PSBoundParameters.ContainsKey('PackageName')) { $PackageName = 'ScreenTranslate-Motion-Lab-07' }
} else {
    $projectName = 'ScreenTranslate.DialogueLab'
    $readme = Join-Path $repoRoot 'docs\testing\DIALOGUE-LAB.md'
}
$project = Join-Path $repoRoot "src\$projectName\$projectName.csproj"
. (Join-Path $PSScriptRoot 'dotnet-notices.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem

$artifacts = (Resolve-Path -LiteralPath (Join-Path $repoRoot 'artifacts')).ProviderPath
$zipName = "$PackageName-win-x64.zip"
$zipPath = Join-Path $artifacts $zipName
$hashPath = "$zipPath.sha256"
if ((Test-Path -LiteralPath $zipPath) -or (Test-Path -LiteralPath $hashPath)) {
    throw 'A package or its checksum already exists. Use a different -PackageName.'
}

$cpuCache = Join-Path $artifacts 'benchmarks\hymt3'
$cpuArchive = Join-Path $cpuCache 'llama-b13332-bin-win-cpu-x64.zip'
$cpuLicense = Join-Path $cpuCache 'LICENSE-llama.cpp-b13332.txt'
$modelCache = Join-Path $artifacts 'benchmarks\hymt2'
$modelName = 'Hy-MT2-1.8B-Q4_K_M.gguf'
$model = Join-Path $modelCache $modelName
$modelLicense = Join-Path $modelCache 'LICENSE.txt'

function Assert-FileHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "SHA256 mismatch for $Path."
    }
}

foreach ($file in $project, $readme, $cpuArchive, $cpuLicense, $model, $modelLicense) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing input file: $file" }
}
Assert-FileHash $cpuArchive '8ee85b1607d97b43d96441c817ad551af3e72bb6c36e899af6fdb24c5f144246'
Assert-FileHash $cpuLicense '94f29bbed6a22c35b992c5c6ebf0e7c92f13b836b90f36f461c9cf2f0f1d010d'
Assert-FileHash $model 'dc5f44fcf1fa496ee7ad725982c0c8c553a4de00259b53af84c4b89fb0c06699'
Assert-FileHash $modelLicense 'a1d52d448f81c584a47c583e19dfab2d3851c7c84431b07baee093c1113ed114'

function Copy-DialogueEngine([string]$Published) {
    $engine = Join-Path $Published 'engine'
    $licenses = Join-Path $Published 'licenses\engine'
    [void][IO.Directory]::CreateDirectory($engine)
    [void][IO.Directory]::CreateDirectory($licenses)

    # Read directly from the verified release ZIP to avoid loose files from benchmark runs.
    $archive = [IO.Compression.ZipFile]::OpenRead($cpuArchive)
    try {
        $server = @(
            'llama-server.exe', 'llama-server-impl.dll', 'llama-common.dll', 'llama.dll',
            'mtmd.dll', 'ggml.dll', 'ggml-base.dll', 'libomp.dll'
        )
        $backends = @($archive.Entries.FullName | Where-Object { $_ -match '^ggml-cpu-[a-z0-9]+\.dll$' })
        if ($backends -notcontains 'ggml-cpu-x64.dll') { throw 'Missing generic x64 CPU backend.' }
        foreach ($name in ($server + $backends)) {
            $entry = $archive.GetEntry($name)
            if (!$entry) { throw "Missing engine dependency: $name" }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $engine $name))
        }
        [IO.Compression.ZipFileExtensions]::ExtractToFile(
            $archive.GetEntry('LICENSE-LLVM-OpenMP'), (Join-Path $licenses 'LICENSE-LLVM-OpenMP'))
    } finally {
        $archive.Dispose()
    }

    Copy-Item -LiteralPath $model -Destination $engine
    Copy-Item -LiteralPath $cpuLicense -Destination $licenses
    Copy-Item -LiteralPath $modelLicense -Destination (Join-Path $licenses 'LICENSE-Hy-MT2.txt')
    @'
llama.cpp b13332, Windows x64 CPU binaries and LLVM OpenMP notice
https://github.com/ggml-org/llama.cpp/releases/download/b13332/llama-b13332-bin-win-cpu-x64.zip
https://github.com/ggml-org/llama.cpp/blob/b13332/LICENSE
License Git blob e7dca554bcb802f98408383a864404e3aa4eacca

Tencent Hy-MT2-1.8B-GGUF, unmodified Hy-MT2-1.8B-Q4_K_M.gguf
https://huggingface.co/tencent/Hy-MT2-1.8B-GGUF
https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT2-1.8B-GGUF
'@ | Set-Content -LiteralPath (Join-Path $licenses 'SOURCES.txt') -Encoding Ascii
}

function Copy-WindowLabOcr([string]$Published) {
    $source = if ($OcrBundleDirectory) {
        (Resolve-Path -LiteralPath $OcrBundleDirectory).ProviderPath
    } else {
        Join-Path $artifacts 'benchmarks\bilingual\ocr'
    }
    $destination = Join-Path $Published 'ocr'
    # Pin only the files in the local Tesseract 5.5.3 + tessdata_fast 4.1.0 bundle.
    # The surrounding benchmark directories can contain private captures and logs.
    $files = @{
        'libarchive-13.dll' = 'ddabddfdc98e1e1342ce4a7069fb4004de6c870d7bc9f4e95ef243dd18468e97'
        'libb2-1.dll' = '77bab532b5421d6cdddb96c3ae9a4bde144eb481ccaf243336c9f8c690a50987'
        'libbrotlicommon.dll' = 'ca7bc06ead80259971badf2cd0bfc688db9154dad65f139f49a38b4be9976f97'
        'libbrotlidec.dll' = 'a142dc6cfa77cb907028aa9426f486f3d8de37855e8db2ae2894147908121881'
        'libbz2-1.dll' = 'b79cd3a7102e359ef6324e98966a67939e58ec2b651ae2847cae84a4dfa453f7'
        'libcurl-4.dll' = '3d302f9690e810fdfd950254e2f0663d0ff768737f350c602a4ed3a06e9b6b2b'
        'libdeflate.dll' = '3f3fc3a73bc3623dc93b37bb321c484d3731d93006fd01c0495d15711826eb44'
        'libexpat-1.dll' = '92ae866c6c58dd2d8366aa0e6230ba8d434d5306e8d8c3a08b7e61750fc16153'
        'libgcc_s_seh-1.dll' = '172cfdc9d83703ec0a0ca2cee08f6cf2a166b801717ee51a56b3a63b36bc2f83'
        'libgif-7.dll' = '5b3d837ccaab84683dd93fbaddf2d98e1a9f90e0ddb8ea73dc70157adb4d26f1'
        'libiconv-2.dll' = '7a282a854e01be726c6cccfe46f548c716aa45b3014818468253aaa4efbcd067'
        'libidn2-0.dll' = '9880b52651a0247640a2531d777380f7c35fac7efa7e3979b265ddcb78db8642'
        'libintl-8.dll' = '0537c3dd2378218508ebe3cc416d72a99ee2d24ae1c5525e23458f32544ef861'
        'libjbig-0.dll' = '275a827ba6839d47cfdbe059db1b1b403a92ff26e2b76a29362915487868bef2'
        'libjpeg-8.dll' = 'b564d34adaca83e73af0e2231719dd0198ea6cd074c64b2ba85bfd7182f27db7'
        'libleptonica-6.dll' = '1869b44e3d46fd830620b042477e5d60a950779582f38f60291547efb27792f1'
        'libLerc.dll' = '6887fb5aeabf382a835a4cb693025e8d48d9c90e82ca4eae5d2d8ffb70c6ca9a'
        'liblz4.dll' = '35f917274bca8f19677ba66f1b3cc3c83568c3249fc43215fc16e76439c8e856'
        'liblzma-5.dll' = 'dc9edb9bd83b0371fe68d96cb3e70cd17b7a5aba958326a18f8210cb812432e9'
        'libopenjp2-7.dll' = '123587086cb1a25d2a338fb9b7c1d6bda10bf9062625b4f08c6a92b3d9cafe47'
        'libpng16-16.dll' = '3737838ee8d6b893df7bdabf7439775371a57dce7e17ee6b35586023c64bd9ab'
        'libpsl-5.dll' = 'b31fc70eda598a39b65fe2736d815518db0652d641346f75eac40c2a0499b058'
        'libsharpyuv-0.dll' = 'ab0c9f61dc69b6bcdff1011e215f8d5fd6e5096aba9be3386ab87f217fbbeffe'
        'libssh2-1.dll' = 'ee7fe3e749859334c99e9261689481dd879811122598d22585421f95d29fc7ae'
        'libstdc++-6.dll' = '5fe5d4d8f6636eb6f2dc55be99dc5dc8a6c40db1abdf592e84480d1e6985abd0'
        'libtesseract-5.dll' = '54d54528b453ce3a5ba79487687f8df43e7b194b9ea97beba74200453fe1fb46'
        'libtiff-6.dll' = '47fe69165bf8e211aaa84224f51f145dc894e330fe7ca167f7c99419e0c8c894'
        'libunistring-5.dll' = 'b91e2850d3668d4931056a8f4d35783b8ec3eea3735485108a936a072cd16071'
        'libwebp-7.dll' = 'c6c21a10f8cfe13270832e64640b82709e1d87b956b5f15af435a6c25acd6bbf'
        'libwebpmux-3.dll' = '2c8a2e9d7901ec65330f31f9989c2a07ef0506e903b485fcd8b241a6bab9b88f'
        'libwinpthread-1.dll' = '6a661d5846d80a91394dbb9b2dab87ba3cc705eac80ad45fe73677bff70cd6d2'
        'libzstd.dll' = 'b95c223a9548a9ecf51377c962e0bc8f0c51eb0c6f67a296dbc885996f0dd40d'
        'OCR-SOURCES.txt' = '3afb9aa45abd003f91cc1a025ee4091088a9854476c1f323c8c64aec81055b06'
        'tesseract.exe' = 'c66f0f12ed76f6aa455dac97684bbc86756d6a732380bee09122454cfda3f420'
        'zlib1.dll' = '93e9243a44c29200eeacaf9658efe2558581770e4b11ca4b500e18e424a6e3b5'
        'doc\AUTHORS' = '720862b7253993b348fe15f37ed6e0d4feb0fc8df8324284d75975d54dd29923'
        'doc\LICENSE' = 'cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30'
        'doc\README.md' = '35ca53a67a2895ebdc2cf6777fc5808c1b0c5df650b896b79c82b2c4a004bd76'
        'doc\tessdata-fast-LICENSE.txt' = 'cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30'
        'tessdata\eng.traineddata' = '7d4322bd2a7749724879683fc3912cb542f19906c83bcc1a52132556427170b2'
        'tessdata\jpn_vert.traineddata' = 'bf1e2640954691797e2dc14f38533e601b59ee37958698ae0f0b81dc6f09c71b'
        'tessdata\jpn.traineddata' = '1f5de9236d2e85f5fdf4b3c500f2d4926f8d9449f28f5394472d9e8d83b91b4d'
    }
    [void](New-Item -ItemType Directory -Path $destination)
    foreach ($folder in 'doc', 'tessdata') {
        [void][IO.Directory]::CreateDirectory((Join-Path $destination $folder))
    }
    foreach ($name in $files.Keys) {
        $target = Join-Path $destination $name
        $inputPath = Join-Path $source $name
        if ($name -eq 'OCR-SOURCES.txt') {
            # The cached bilingual notice has mixed newlines and a blank before jpn.
            # Match Initialize-Ocr.ps1 in UTF-8 without a BOM, with one final LF.
            $notice = [IO.File]::ReadAllText($inputPath) -replace '\r\n?', "`n"
            $notice = $notice -replace '(?m)[ \t]+$', '' -replace '\n+(?=File: )', "`n"
            [IO.File]::WriteAllText($target, $notice.TrimEnd("`n") + "`n")
        } else {
            Copy-Item -LiteralPath $inputPath -Destination $target
        }
        Assert-FileHash $target $files[$name]
    }
}

$stageName = '.dialogue-' + [Guid]::NewGuid().ToString('N')
$stage = Join-Path $artifacts $stageName
$published = Join-Path $stage 'app'
$build = Join-Path $stage 'build'
$stageZip = Join-Path $stage $zipName
$stageHash = "$stageZip.sha256"
[void](New-Item -ItemType Directory -Path $stage)
try {
    $publishArguments = @(
        'publish', $project, '--configuration', 'Release', '--runtime', 'win-x64', '--self-contained',
        '--artifacts-path', $build, '--output', $published, '-p:DebugSymbols=false', '-p:DebugType=None'
    )
    if ($WindowLab) { $publishArguments += "-p:PathMap=$repoRoot=/_/" }
    $savedEnvironment = @{}
    try {
        if ($Offline) {
            # Restore only from the global packages cache. Missing packs must fail locally.
            $nugetConfig = Join-Path $stage 'NuGet.Config'
            [IO.File]::WriteAllText($nugetConfig, '<configuration><packageSources><clear /></packageSources></configuration>')
            $publishArguments += "-p:RestoreConfigFile=$nugetConfig"
            $offlineEnvironment = @{
                DOTNET_CLI_TELEMETRY_OPTOUT = '1'
                DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
                NUGET_CERT_REVOCATION_MODE = 'offline'
            }
            foreach ($key in $offlineEnvironment.Keys) {
                $savedEnvironment[$key] = [Environment]::GetEnvironmentVariable($key)
                Set-Item -LiteralPath "Env:\$key" -Value $offlineEnvironment[$key]
            }
        }
        & $DotNetPath @publishArguments
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
    } finally {
        foreach ($key in $savedEnvironment.Keys) {
            Set-Item -LiteralPath "Env:\$key" -Value $savedEnvironment[$key]
        }
    }
    if (!(Test-Path -LiteralPath (Join-Path $published "$projectName.exe") -PathType Leaf)) {
        throw 'Published app executable is missing.'
    }
    Copy-DotNetNotices $published (Join-Path $build "obj\$projectName\project.assets.json")
    if ($WindowLab) {
        Copy-WindowLabOcr $published
        Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination (Join-Path $published 'LICENSE')
    }
    Copy-DialogueEngine $published
    Copy-Item -LiteralPath $readme -Destination (Join-Path $published 'README.md')

    [IO.Compression.ZipFile]::CreateFromDirectory(
        $published, $stageZip, [IO.Compression.CompressionLevel]::Fastest, $false)
    $hash = (Get-FileHash -LiteralPath $stageZip -Algorithm SHA256).Hash.ToLowerInvariant()
    ('{0} *{1}' -f $hash, $zipName) | Set-Content -LiteralPath $stageHash -Encoding Ascii
    [IO.File]::Move($stageZip, $zipPath)
    try {
        [IO.File]::Move($stageHash, $hashPath)
    } catch {
        Remove-Item -LiteralPath $zipPath
        throw
    }
    [pscustomobject]@{ Package = $zipPath; Checksum = $hashPath; SHA256 = $hash }
} finally {
    $directory = Get-Item -LiteralPath $stage -Force
    if ($directory.Parent.FullName -eq $artifacts -and $directory.Name -eq $stageName -and
        $directory.Name -match '^\.dialogue-[a-f0-9]{32}$' -and
        !($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $directory.FullName -Recurse -Force
    } else {
        Write-Warning "Refused to clean unexpected staging directory: $stage"
    }
}
