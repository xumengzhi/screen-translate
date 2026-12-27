#requires -Version 7.2
using namespace System.Windows.Automation

[CmdletBinding()]
param([string]$AppDirectory = (Join-Path $PSScriptRoot '..\artifacts\Motion-Lab-08'))

# Only inspect our own offscreen animation. No foreground switch, input, OCR or model.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$exe = (Resolve-Path -LiteralPath (Join-Path $AppDirectory 'ScreenTranslate.WindowLab.exe')).ProviderPath

function Test-ShowcaseRow([string]$id, [string]$expected) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $id)
    $row = $root.FindFirst([TreeScope]::Descendants, $condition)
    if (!$row) { return !$expected }
    if ($row.Current.ProcessId -ne $sample.Id) { throw 'Unexpected caption owner' }
    $rect = $row.Current.BoundingRectangle
    if (!$expected) { return !$row.Current.Name -and ($rect.IsEmpty -or $id -eq 'Continuation') }
    return $row.Current.Name -ceq $expected -and !$rect.IsEmpty
}

function Wait-ShowcaseCue([int]$start, [string]$upper, [string]$continuation, [string]$lower) {
    # Stay clear of transitions while allowing for window creation and UIA sampling.
    while ($clock.ElapsedMilliseconds -lt $start - 500) { Start-Sleep -Milliseconds 200 }
    do {
        $sample.Refresh()
        if ($sample.HasExited -or $sample.MainWindowHandle -ne $handle -or $root.Current.ProcessId -ne $sample.Id) {
            throw 'Showcase window changed or closed'
        }
        if ((Test-ShowcaseRow 'Subtitle' $upper) -and
            (Test-ShowcaseRow 'Continuation' $continuation) -and
            (Test-ShowcaseRow 'LowerSubtitle' $lower)) {
            '{0,6} ms PASS {1} / {2} / {3}' -f $clock.ElapsedMilliseconds, $upper, $continuation, $lower
            return
        }
        Start-Sleep -Milliseconds 120
    } while ($clock.ElapsedMilliseconds -lt $start + 3000)
    throw "Expected showcase cue at $start ms. Check the text and visibility of both caption panels."
}

$sample = Start-Process -FilePath $exe -ArgumentList '--motion','--motion-check','--showcase' -WindowStyle Hidden -PassThru
try {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 100
        $sample.Refresh()
        if ($sample.HasExited) { throw 'Showcase exited during startup' }
        $handle = $sample.MainWindowHandle
    } while ($handle -eq [IntPtr]::Zero -and $clock.ElapsedMilliseconds -lt 8000)
    if ($handle -eq [IntPtr]::Zero -or $sample.Path -ne $exe) { throw 'Showcase process unavailable' }
    $root = [AutomationElement]::FromHandle($handle)
    if ($root.Current.ProcessId -ne $sample.Id -or $root.Current.Name -cne 'Harbor lights') {
        throw 'Unexpected showcase window'
    }
    $clock.Restart()
    Wait-ShowcaseCue  1500 'Meet me at the' '' ''
    Wait-ShowcaseCue  4100 'Meet me at the' 'station before sunset.' ''
    Wait-ShowcaseCue  8000 '' '' ''
    Wait-ShowcaseCue 11200 '夜が明けたら、' '' ''
    Wait-ShowcaseCue 13000 '夜が明けたら、' '港で会おう。' ''
    Wait-ShowcaseCue 18000 '' '' ''
    Wait-ShowcaseCue 20000 'Wait here.' '' 'もうすぐ電車が来ます。'
    Wait-ShowcaseCue 26000 'Wait here.' '' 'ここで少し休もう。'
    Wait-ShowcaseCue 30000 'Wait here.' '' ''
    Wait-ShowcaseCue 35000 'もうすぐ船が出るよ。' '' ''
    Wait-ShowcaseCue 40000 'Meet me at the' 'station before sunset.' ''
    Wait-ShowcaseCue 46000 'Meet me at the' 'bridge before sunrise.' ''
    Wait-ShowcaseCue 53000 '夜が明けたら、' '港で会おう。' ''
    Wait-ShowcaseCue 60000 'Where did you leave the boat?' '' ''
    Wait-ShowcaseCue 64000 "It's by the bank." '' ''
    Wait-ShowcaseCue 68000 '' '' ''
    Wait-ShowcaseCue 70000 'Where did you park near the cash machine?' '' ''
    Wait-ShowcaseCue 74000 "It's by the bank." '' ''
    Wait-ShowcaseCue 78000 '' '' ''
    Wait-ShowcaseCue 81500 'Meet me at the' '' ''
}
finally {
    if (!$sample.HasExited) {
        [void]$sample.CloseMainWindow()
        if (!$sample.WaitForExit(3000)) { $sample.Kill() }
    }
    $sample.Dispose()
}
