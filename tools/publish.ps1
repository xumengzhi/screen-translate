[CmdletBinding()]
param(
    [string]$DotNetPath = 'dotnet',
    [string]$OutputDirectory,
    [string]$OcrBundleDirectory,
    [string]$TranslationRuntimeDirectory,
    [switch]$Bilingual,
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')]
    [string]$PackageName = 'ScreenTranslate'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$projectName = 'ScreenTranslate.Prototype'
$project = Join-Path $repoRoot "src\$projectName\$projectName.csproj"
$artifacts = Join-Path $repoRoot 'artifacts'
$readme = Join-Path $repoRoot 'README.md'
$roadmap = Join-Path $repoRoot 'ROADMAP.md'
$translationTool = Join-Path $PSScriptRoot 'translate.py'
if ($Bilingual) {
    $translationTool = Join-Path $PSScriptRoot 'translate-m2m.py'
    $readme = Join-Path $repoRoot 'docs\testing\BILINGUAL-TRIAL.md'
    $lab = Join-Path $artifacts 'benchmarks\bilingual'
    if (!$OcrBundleDirectory) { $OcrBundleDirectory = Join-Path $lab 'ocr' }
    if (!$TranslationRuntimeDirectory) { $TranslationRuntimeDirectory = Join-Path $lab 'translation-runtime' }
    if ($PackageName -eq 'ScreenTranslate') { $PackageName = 'ScreenTranslate-Bilingual-Test' }
}

if (!$OutputDirectory) { $OutputDirectory = $artifacts }
if (!$OcrBundleDirectory) { $OcrBundleDirectory = Join-Path $artifacts 'ocr' }
if (!$TranslationRuntimeDirectory) { $TranslationRuntimeDirectory = Join-Path $artifacts 'translation-runtime' }

function Assert-File([string]$Path, [string]$Help) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw ('Missing file {0}. {1}' -f $Path, $Help)
    }
}

. (Join-Path $PSScriptRoot 'dotnet-notices.ps1')

Assert-File $project 'Run from the repository checkout.'
Assert-File $readme 'Restore README.md from the repository checkout.'
Assert-File $roadmap 'Restore ROADMAP.md from the repository checkout.'
Assert-File $translationTool 'Restore the translation tool from the repository checkout.'
Assert-File (Join-Path $OcrBundleDirectory 'tesseract.exe') 'Run scripts\Initialize-Ocr.ps1 first, or provide -OcrBundleDirectory.'
Assert-File (Join-Path $OcrBundleDirectory 'tessdata\eng.traineddata') 'The OCR bundle needs the English recognition model.'
Assert-File (Join-Path $TranslationRuntimeDirectory 'python.exe') 'Run tools\setup-translation.ps1 first, or provide -TranslationRuntimeDirectory.'
Assert-File (Join-Path $TranslationRuntimeDirectory 'model\model.bin') 'The translation runtime needs the offline model weights.'
if ($Bilingual) {
    foreach ($language in 'jpn', 'jpn_vert') {
        Assert-File (Join-Path $OcrBundleDirectory "tessdata\$language.traineddata") 'The bilingual test needs the Japanese OCR data.'
    }
    Assert-File (Join-Path $TranslationRuntimeDirectory 'model\sentencepiece.bpe.model') 'Use the converted M2M100 test runtime.'
    Assert-File (Join-Path $TranslationRuntimeDirectory 'model\LICENSE') 'The test runtime needs the model notice.'
    foreach ($sample in 'en', 'ja', 'mixed') {
        Assert-File (Join-Path $lab "samples\$sample.png") 'Generate the sample images with tests\New-OcrSamples.ps1.'
    }
} else {
    Assert-File (Join-Path $TranslationRuntimeDirectory 'model\sentencepiece.model') 'The translation runtime needs the SentencePiece tokenizer.'
}

[void](New-Item -Path $OutputDirectory -ItemType Directory -Force)
$outputPath = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath
$zipName = "$PackageName-win-x64.zip"
$zipPath = Join-Path $outputPath $zipName
$hashPath = "$zipPath.sha256"
if ((Test-Path -LiteralPath $zipPath) -or (Test-Path -LiteralPath $hashPath)) {
    throw 'A package or its checksum already exists. Use a different -PackageName or -OutputDirectory.'
}

$stageName = '.package-' + [Guid]::NewGuid().ToString('N')
$stagePath = Join-Path $outputPath $stageName
$publishDirectory = Join-Path $stagePath 'app'
$buildDirectory = Join-Path $stagePath 'build'
$stageZip = Join-Path $stagePath $zipName
$stageHash = "$stageZip.sha256"
[void](New-Item -Path $stagePath -ItemType Directory)

try {
    $publishArguments = @(
        'publish', $project, '--configuration', 'Release', '--runtime', 'win-x64', '--self-contained',
        '--artifacts-path', $buildDirectory, '--output', $publishDirectory,
        '-p:DebugSymbols=false', '-p:DebugType=None'
    )
    & $DotNetPath @publishArguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    Assert-File (Join-Path $publishDirectory "$projectName.exe") 'Check the publish output.'
    $assetsManifest = Join-Path $buildDirectory "obj\$projectName\project.assets.json"
    Copy-DotNetNotices $publishDirectory $assetsManifest

    $publishedTools = Join-Path $publishDirectory 'tools'
    [void][IO.Directory]::CreateDirectory($publishedTools)
    Copy-Item -LiteralPath $translationTool -Destination (Join-Path $publishedTools 'translate.py')
    Copy-Item -LiteralPath $OcrBundleDirectory -Destination (Join-Path $publishDirectory 'ocr') -Recurse
    Copy-Item -LiteralPath $TranslationRuntimeDirectory -Destination (Join-Path $publishDirectory 'translation-runtime') -Recurse
    if ($Bilingual) {
        $examples = Join-Path $publishDirectory 'samples'
        [void][IO.Directory]::CreateDirectory($examples)
        foreach ($sample in 'en', 'ja', 'mixed') {
            Copy-Item -LiteralPath (Join-Path $lab "samples\$sample.png") -Destination $examples
        }
        # Bytecode caches can embed absolute paths from the developer machine.
        Get-ChildItem -LiteralPath (Join-Path $publishDirectory 'translation-runtime') -Recurse -File -Filter '*.pyc' |
            Remove-Item -Force
    }
    Copy-Item -LiteralPath $readme -Destination (Join-Path $publishDirectory 'README.md')
    Copy-Item -LiteralPath $roadmap -Destination $publishDirectory

    $license = Join-Path $repoRoot 'LICENSE'
    if (Test-Path -LiteralPath $license -PathType Leaf) {
        Copy-Item -LiteralPath $license -Destination $publishDirectory
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory(
        $publishDirectory, $stageZip, [IO.Compression.CompressionLevel]::Optimal, $false)

    $hash = (Get-FileHash -LiteralPath $stageZip -Algorithm SHA256).Hash.ToLowerInvariant()
    ('{0} *{1}' -f $hash, $zipName) | Set-Content -LiteralPath $stageHash -Encoding Ascii

    [IO.File]::Move($stageZip, $zipPath)
    try {
        [IO.File]::Move($stageHash, $hashPath)
    } catch {
        Remove-Item -LiteralPath $zipPath
        throw
    }

    [pscustomobject]@{
        Package = $zipPath
        Checksum = $hashPath
        SHA256 = $hash
    }
} finally {
    $resolvedStage = (Resolve-Path -LiteralPath $stagePath).ProviderPath
    if ($resolvedStage -eq $stagePath -and (Split-Path -Parent $resolvedStage) -eq $outputPath) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
