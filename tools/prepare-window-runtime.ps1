#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName = 'Check')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Download')][switch]$Download,
    [Parameter(ParameterSetName = 'Download')][string]$SevenZipPath,
    [Parameter(ParameterSetName = 'Download')][ValidateSet('ModelScope', 'HuggingFace')]
    [string]$ModelSource = 'ModelScope',
    [Parameter(Mandatory, ParameterSetName = 'Import')][string]$ImportDirectory
)

# Only an explicit -Download may use the network. The application never calls this script.
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Run this script in PowerShell 7.2+ on Windows x64.' }
$repo = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
$cache = Join-Path $artifacts 'benchmarks'
$ocrPath = 'bilingual\ocr'
$inputs = [ordered]@{
    'hymt3\llama-b13332-bin-win-cpu-x64.zip' = @{
        Hash = '8ee85b1607d97b43d96441c817ad551af3e72bb6c36e899af6fdb24c5f144246'
        Url = 'https://github.com/ggml-org/llama.cpp/releases/download/b13332/llama-b13332-bin-win-cpu-x64.zip'
    }
    'hymt3\LICENSE-llama.cpp-b13332.txt' = @{
        Hash = '94f29bbed6a22c35b992c5c6ebf0e7c92f13b836b90f36f461c9cf2f0f1d010d'
        Url = 'https://api.github.com/repos/ggml-org/llama.cpp/git/blobs/e7dca554bcb802f98408383a864404e3aa4eacca'
    }
    'hymt2\LICENSE.txt' = @{
        Hash = 'a1d52d448f81c584a47c583e19dfab2d3851c7c84431b07baee093c1113ed114'
        Url = 'https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT2-1.8B-GGUF/resolve/00451019639c4214392db1f02a9ee824e223f1e4/LICENSE.txt'
    }
    'hymt2\Hy-MT2-1.8B-Q4_K_M.gguf' = @{
        Hash = 'dc5f44fcf1fa496ee7ad725982c0c8c553a4de00259b53af84c4b89fb0c06699'
        Url = 'https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT2-1.8B-GGUF/resolve/ef1d40b8b315575d30d1eb6579996130b8fc0bb2/Hy-MT2-1.8B-Q4_K_M.gguf'
    }
}

function Assert-WindowInput([string]$Path, [string]$Hash) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf) -or
        (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Hash) {
        throw "Missing or invalid input: $Path. Expected SHA-256 $Hash. Existing files are never overwritten."
    }
}

function Get-WindowTextHash([string]$Text) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Text)))
}

function Assert-WindowOcr([string]$Path) {
    # Compact fingerprint of the same 42 paths individually checked in publish-dialogue.ps1.
    # Each line is 'relative\path SHA256-UPPERCASE', ordinal order, LF, no final LF.
    $expected = 'E817E20254BD2C267C47CF30A02E9CB0B81CCE04B6196B5D90FD159FE72A311B'
    $root = Get-Item -LiteralPath $Path -Force
    if (!$root.PSIsContainer -or ($root.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected an OCR directory without links: $Path"
    }
    [string[]]$records = foreach ($item in Get-ChildItem -LiteralPath $Path -Force -Recurse) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link: $($item.FullName)" }
        if ($item.PSIsContainer) { continue }
        $name = [IO.Path]::GetRelativePath($Path, $item.FullName)
        if ($name -eq 'OCR-SOURCES.txt') {
            $notice = [IO.File]::ReadAllText($item.FullName) -replace '\r\n?', "`n"
            $notice = $notice -replace '(?m)[ \t]+$', '' -replace '\n+(?=File: )', "`n"
            $sha = Get-WindowTextHash ($notice.TrimEnd("`n") + "`n")
        } else {
            $sha = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
        }
        "$name $sha"
    }
    if ($records.Count -ne 42) { throw "Expected 42 OCR files in $Path, found $($records.Count)." }
    [Array]::Sort($records, [StringComparer]::Ordinal)
    if ((Get-WindowTextHash ($records -join "`n")) -ne $expected) {
        throw "OCR inputs differ from the pinned English/Japanese bundle: $Path"
    }
}

function Save-WindowInput([string]$Url, [string]$File) {
    $headers = @()
    if ($Url.StartsWith('https://api.github.com/')) { $headers = @('--header', 'Accept: application/vnd.github.raw+json') }
    & curl.exe -q --proto '=https' --proto-redir '=https' --fail --location --silent --show-error `
        --connect-timeout 15 --max-time 3600 --retry 2 @headers --output $File $Url
    if ($LASTEXITCODE -ne 0) { throw "Could not download $Url. See docs/BUILD.md for offline import." }
}

# Never silently repair or overwrite a damaged cache. Validate existing inputs first.
$missing = foreach ($name in @($ocrPath) + @($inputs.Keys)) {
    $target = Join-Path $cache $name
    if (!(Test-Path -LiteralPath $target)) { $name }
    elseif ($name -eq $ocrPath) { Assert-WindowOcr $target }
    else { Assert-WindowInput $target $inputs[$name].Hash }
}
if (!$missing) {
    Write-Output 'Verified 42 OCR files, llama.cpp CPU archive, Hy-MT2 Q4 model and both licenses.'
    return
}
if (!$Download -and !$ImportDirectory) {
    throw "Missing in $cache`n$($missing -join "`n")`nUse -Download or -ImportDirectory. See docs/BUILD.md."
}
if ($ImportDirectory) {
    $ImportDirectory = (Resolve-Path -LiteralPath $ImportDirectory).ProviderPath
}

# Each verified component is moved into its final location atomically. A retry can reuse it.
[void][IO.Directory]::CreateDirectory($artifacts)
$stageName = '.window-' + [Guid]::NewGuid().ToString('N')
$stage = Join-Path $artifacts $stageName
[void](New-Item -ItemType Directory -Path $stage)
try {
    foreach ($name in $missing) {
        Write-Output "Preparing $name"
        $file = Join-Path $stage ([IO.Path]::GetFileName($name))
        $target = Join-Path $cache $name
        if ($ImportDirectory) {
            $source = Join-Path $ImportDirectory $name
            if ($name -eq $ocrPath) { Assert-WindowOcr $source }
            elseif (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing file: $source" }
            Copy-Item -LiteralPath $source -Destination $file -Recurse
        } elseif ($name -eq $ocrPath) {
            & (Join-Path $repo 'scripts\Initialize-Ocr.ps1') -Destination $file -SevenZipPath $SevenZipPath
        } else {
            $url = $inputs[$name].Url
            if ($ModelSource -eq 'HuggingFace' -and $name.StartsWith('hymt2\')) {
                $url = 'https://huggingface.co/tencent/Hy-MT2-1.8B-GGUF/resolve/6c541cd9ceb0f6ae60efb2c29fb597a498203db1/' + [IO.Path]::GetFileName($name)
            }
            Save-WindowInput $url $file
        }
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        if ($name -eq $ocrPath) {
            Assert-WindowOcr $file
            [IO.Directory]::Move($file, $target)
        } else {
            Assert-WindowInput $file $inputs[$name].Hash
            [IO.File]::Move($file, $target)
        }
    }
    Write-Output 'All required window runtime inputs verified.'
} finally {
    $folder = Get-Item -LiteralPath $stage -Force
    if ($folder.Parent.FullName -eq $artifacts -and $folder.Name -eq $stageName -and
        $folder.Name -match '^\.window-[a-f0-9]{32}$' -and
        !($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $folder.FullName -Recurse -Force
    } else {
        Write-Warning "Refusing to delete unexpected directory: $stage"
    }
}
