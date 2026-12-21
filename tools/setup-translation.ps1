[CmdletBinding()]
param(
    [string]$PythonPath = 'python',
    [string]$OutputDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\translation-runtime')
)

$ErrorActionPreference = 'Stop'

$pythonVersion = '3.13.17'
$pythonHash = '9E35319BFFEDAB8B36AD44D8F377CB4F1733BCEC257A0B6D04D94F01486DDB38'
$modelHash = '433E7C4F034D87FBE2353161E05F18646D7999452F801A4E1F0378522B9850AB'
$workerPath = Join-Path $PSScriptRoot 'translate.py'
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)

function Save-VerifiedArchive([string]$Url, [string]$Destination, [string]$ExpectedHash) {
    & curl.exe --fail --silent --show-error --location --retry 2 --max-time 120 --output $Destination $Url
    if ($LASTEXITCODE -ne 0) {
        throw "Could not download $Url."
    }
    if ((Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash -ne $ExpectedHash) {
        throw "SHA-256 verification failed for $Url."
    }
}

function Test-TranslationRuntime([string]$RuntimeDirectory) {
    $runtimePython = Join-Path $RuntimeDirectory 'python.exe'
    Push-Location -LiteralPath $RuntimeDirectory
    try {
        $sample = ConvertTo-Json -InputObject @('Open the settings window.') -Compress
        $result = $sample | & $runtimePython -X utf8 $workerPath
        if ($LASTEXITCODE -ne 0 -or -not (($result | ConvertFrom-Json) -match '[\u4e00-\u9fff]')) {
            throw 'The offline translation smoke test failed. Check that the Microsoft Visual C++ x64 runtime is installed.'
        }
    }
    finally {
        Pop-Location
    }
}

if (Test-Path -LiteralPath $outputPath) {
    Test-TranslationRuntime $outputPath
    Write-Host "Offline translation runtime is ready at $outputPath"
    return
}

$buildPython = (Get-Command $PythonPath -CommandType Application -ErrorAction Stop).Source
$parentDirectory = Split-Path -Parent $outputPath
New-Item -ItemType Directory -Path $parentDirectory -Force | Out-Null
$parentDirectory = (Resolve-Path -LiteralPath $parentDirectory).ProviderPath
$stagePath = Join-Path $parentDirectory ('.translation-setup-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stagePath | Out-Null
$stagePath = (Resolve-Path -LiteralPath $stagePath).ProviderPath

try {
    $pythonArchive = Join-Path $stagePath 'python.zip'
    Save-VerifiedArchive "https://www.python.org/ftp/python/$pythonVersion/python-$pythonVersion-embed-amd64.zip" $pythonArchive $pythonHash
    Expand-Archive -LiteralPath $pythonArchive -DestinationPath $stagePath
    Remove-Item -LiteralPath $pythonArchive

    $packagesPath = Join-Path $stagePath 'Lib\site-packages'
    & $buildPython -m pip --disable-pip-version-check install --only-binary=:all: `
        --platform win_amd64 --python-version 3.13 --implementation cp --abi cp313 `
        --target $packagesPath 'ctranslate2==4.9.1' 'sentencepiece==0.2.3' 'numpy==2.5.5' 'pyyaml==6.0.4'
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not install the offline translation libraries with pip.'
    }
    Add-Content -LiteralPath (Join-Path $stagePath 'python313._pth') -Value 'Lib\site-packages' -Encoding ascii

    $modelArchive = Join-Path $stagePath 'model.argosmodel'
    Save-VerifiedArchive 'https://argos-net.com/v1/translate-en_zh-1_9.argosmodel' $modelArchive $modelHash
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $modelDirectory = Join-Path $stagePath 'model'
    New-Item -ItemType Directory -Path $modelDirectory | Out-Null
    $modelFiles = @('model/config.json', 'model/model.bin', 'model/shared_vocabulary.json', 'sentencepiece.model', 'README.md')
    $zip = [IO.Compression.ZipFile]::OpenRead($modelArchive)
    try {
        foreach ($file in $modelFiles) {
            $entry = $zip.GetEntry("translate-en_zh-1_9/$file")
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $modelDirectory $entry.Name))
        }
    }
    finally {
        $zip.Dispose()
    }
    Remove-Item -LiteralPath $modelArchive
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'translation-notices.md') -Destination (Join-Path $stagePath 'THIRD_PARTY_NOTICES.md')

    Test-TranslationRuntime $stagePath
    [IO.Directory]::Move($stagePath, $outputPath)
    Write-Host "Offline translation runtime is ready at $outputPath"
}
finally {
    if ((Test-Path -LiteralPath $stagePath) -and (Split-Path -Parent $stagePath) -eq $parentDirectory) {
        Remove-Item -LiteralPath $stagePath -Recurse -Force
    }
}
