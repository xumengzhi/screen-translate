[CmdletBinding()]
param(
    [string]$DotNetPath = 'dotnet',
    [string]$Unpacked = (Join-Path $PSScriptRoot '..\artifacts\Dialogue-Lab-02')
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'DialogueChecks'
$engine = (Resolve-Path -LiteralPath (Join-Path $Unpacked 'engine')).ProviderPath
if (!(Test-Path -LiteralPath (Join-Path $engine 'llama-server.exe'))) { throw 'Missing local engine.' }
& $DotNetPath build $project -c Release -warnaserror
if ($LASTEXITCODE -ne 0) { throw 'Check build failed.' }
$bin = (Resolve-Path -LiteralPath (Join-Path $project 'bin\Release\net10.0-windows')).ProviderPath
$link = Join-Path $bin 'engine'
if (Test-Path -LiteralPath $link) { throw "Already exists: $link" }

# Share the unpacked engine without copying the weights or modifying the package.
[void](New-Item -ItemType Junction -Path $link -Target $engine)
try {
    & $DotNetPath (Join-Path $bin 'DialogueChecks.dll')
    if ($LASTEXITCODE -ne 0) { throw 'Dialogue checks failed.' }
} finally {
    $item = Get-Item -LiteralPath $link -Force
    if ($item.LinkType -ne 'Junction' -or $item.Target -ne $engine -or $item.Parent.FullName -ne $bin) {
        throw "Unexpected link: $link"
    }
    [IO.Directory]::Delete($item.FullName, $false)
}
