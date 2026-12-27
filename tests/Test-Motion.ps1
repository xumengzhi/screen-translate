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
    [switch]$Typewriter,
    [switch]$SlowTyping,
    [switch]$ContextCues,
    [switch]$Showcase
)
$ErrorActionPreference = 'Stop'
$fixedModes = @($Dual, $Wrap, $Typewriter, $SlowTyping, $ContextCues, $Showcase).Where({ $_ }).Count
$duration = if ($Showcase) { 79 } elseif ($SlowTyping) { 28 } else { 19 }
if (!$PSBoundParameters.ContainsKey('Seconds')) { $Seconds = $duration }
if ($fixedModes -gt 1 -or ($fixedModes -and ($Fast -or $Seconds -ne $duration))) {
    throw 'Use one of -Dual, -Wrap, -Typewriter, -SlowTyping, -ContextCues or -Showcase on its own with its default duration.'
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
    if ($SlowTyping) { $options += '--slow-typing-cues' }
    if ($ContextCues) { $options += '--context-cues' }
    if ($Showcase) { $options += '--showcase' }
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
