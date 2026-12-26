[CmdletBinding()]
param(
    [string]$DotNetPath = 'dotnet',
    [string]$AppDirectory = (Join-Path $PSScriptRoot '..\artifacts\Motion-Lab-08'),
    [switch]$Offscreen,
    [switch]$Natural,
    [switch]$Context
)
$ErrorActionPreference = 'Stop'
if (@($Offscreen, $Natural, $Context).Where({ $_ }).Count -gt 1) {
    throw 'Choose only one of -Offscreen, -Natural or -Context.'
}
$project = Join-Path $PSScriptRoot 'WindowChecks'
$exe = (Resolve-Path (Join-Path $AppDirectory 'ScreenTranslate.WindowLab.exe')).ProviderPath
$cache = Join-Path $env:USERPROFILE '.nuget\packages'
& $DotNetPath build $project -c Release "-p:RestoreSources=$cache" '-p:NuGetAudit=false' -warnaserror
if ($LASTEXITCODE) { throw 'Window test build failed.' }
$bin = (Resolve-Path (Join-Path $project 'bin\Release\net10.0-windows')).ProviderPath
$links = @{}
try {
    foreach ($name in 'engine', 'ocr') {
        $origin = Get-Item -LiteralPath (Join-Path $AppDirectory $name)
        $target = if ($origin.LinkType -eq 'Junction') { $origin.Target } else { $origin.FullName }
        $path = Join-Path $bin $name
        if (Test-Path -LiteralPath $path) { throw "Already exists: $path" }
        [void](New-Item -ItemType Junction -Path $path -Target $target)
        $links.Add($path, $target)
    }
    $options = @($exe)
    if ($Offscreen) { $options += '--offscreen' }
    if ($Natural) { $options += '--natural' }
    if ($Context) { $options += '--context' }
    & $DotNetPath (Join-Path $bin 'WindowChecks.dll') @options
    if ($LASTEXITCODE) { throw 'Window checks failed.' }
}
finally {
    foreach ($path in $links.Keys) {
        $item = Get-Item -LiteralPath $path -Force
        if ($item.LinkType -ne 'Junction' -or $item.Target -ne $links[$path] -or $item.Parent.FullName -ne $bin) {
            throw "Unexpected test link: $path"
        }
        [IO.Directory]::Delete($item.FullName, $false)
    }
}
