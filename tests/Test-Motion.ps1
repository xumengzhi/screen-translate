[CmdletBinding()]
param(
    [string]$DotNetPath = 'dotnet',
    [Parameter(Mandatory)][string]$AppDirectory,
    [string]$RuntimeDirectory = $AppDirectory,
    [ValidateRange(4,600)][int]$Seconds = 19,
    [switch]$Preview,
    [switch]$Fast,
    [switch]$Dual,
    [switch]$Wrap,
    [switch]$Typewriter
)
$ErrorActionPreference = 'Stop'
$fixedModes = @($Dual, $Wrap, $Typewriter).Where({ $_ }).Count
if ($fixedModes -gt 1 -or ($fixedModes -and ($Fast -or $Seconds -ne 19))) {
    throw 'Use -Dual, -Wrap or -Typewriter on its own with the default 19-second run.'
}
$project = Join-Path $PSScriptRoot 'MotionChecks'
$exe = (Resolve-Path -LiteralPath (Join-Path $AppDirectory 'ScreenTranslate.WindowLab.exe')).ProviderPath
$cache = Join-Path $env:USERPROFILE '.nuget\packages'
& $DotNetPath build $project -c Release "-p:RestoreSources=$cache" '-p:NuGetAudit=false' -warnaserror
if ($LASTEXITCODE) { throw 'Motion test build failed.' }

# Never alter the application directory. The test host borrows only the two runtime folders.
$bin = (Resolve-Path -LiteralPath (Join-Path $project 'bin\Release\net10.0-windows')).ProviderPath
$links = @{}
try {
    foreach ($name in 'engine', 'ocr') {
        $origin = Get-Item -LiteralPath (Join-Path $RuntimeDirectory $name)
        $target = if ($origin.LinkType -eq 'Junction') { $origin.Target } else { $origin.FullName }
        $path = Join-Path $bin $name
        if (Test-Path -LiteralPath $path) { throw "Already exists: $path" }
        [void](New-Item -ItemType Junction -Path $path -Target $target)
        $links.Add($path, $target)
    }
    $options = @($exe, $Seconds)
    if ($Fast) { $options += '--fast-cues' }
    if ($Dual) { $options += '--dual-cues' }
    if ($Wrap) { $options += '--wrap-cues' }
    if ($Typewriter) { $options += '--typewriter-cues' }
    if ($Preview) { $options += '--preview' }
    & $DotNetPath (Join-Path $bin 'MotionChecks.dll') @options
    if ($LASTEXITCODE) { throw 'Motion checks failed.' }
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
