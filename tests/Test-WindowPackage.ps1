#requires -Version 7.0
[CmdletBinding()]
param([string]$Unpacked = (Join-Path $PSScriptRoot '..\artifacts\Motion-Lab-07'))

# Interactive desktop. No typing or screen capture from the test. Only invoke our own controls.
$ErrorActionPreference = 'Stop'
$bin = (Resolve-Path -LiteralPath $Unpacked).ProviderPath
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class LabTools {
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h,StringBuilder title,int size);
 private delegate bool EnumWindow(IntPtr h,IntPtr parameter);
 [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint id, EnumWindow callback, IntPtr lParam);
 public static IntPtr Overlay(IntPtr control) {
   uint pid; uint thread=GetWindowThreadProcessId(control,out pid);
   IntPtr result=IntPtr.Zero;
   EnumThreadWindows(thread,(h,z)=>{
    var name=new StringBuilder(256);
    if(h!=control && IsWindowVisible(h) && GetWindowText(h,name,256)>0 && name.ToString()=="Screen Translate / Overlay") result=h;
    return true;
   },IntPtr.Zero); return result;
 }
}
"@ -ReferencedAssemblies "System.Collections"
function Get-LabElement([IntPtr]$handle,[string]$name) {
 $root=[System.Windows.Automation.AutomationElement]::FromHandle($handle)
 $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$name)
 $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
function Invoke-LabButton([IntPtr]$handle,[string]$name) {
 $button=Get-LabElement $handle $name
 if (!$button -or !$button.Current.IsEnabled) {throw "Unavailable $name"}
 $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Get-LabOverlay {
 $overlay=[LabTools]::Overlay($control)
 if ($overlay -ne [IntPtr]::Zero) {
   $root=[System.Windows.Automation.AutomationElement]::FromHandle($overlay)
   $texts=$root.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
   return ($texts | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | '
 }
 return ''
}
function Close-LabProcess([Diagnostics.Process]$proc) {
 if (!$proc -or $proc.HasExited) {return}
 $proc.Refresh()
 if (!$proc.HasExited -and !$proc.CloseMainWindow()) { throw "Cannot close test process $($proc.Id)" }
 if (!$proc.WaitForExit(3000)) { throw 'Lab did not exit promptly' }
}

$exe = Join-Path $bin 'ScreenTranslate.WindowLab.exe'
$p = Start-Process -FilePath $exe -WorkingDirectory $bin -PassThru -WindowStyle Hidden
$sample = $null
$clock = [Diagnostics.Stopwatch]::StartNew()
$peak = 0L
$watchFocus = $false
function Wait-LabStep([string]$description, [scriptblock]$condition) {
    $end = $clock.ElapsedMilliseconds + 15000
    do {
        if ($p.HasExited) { throw 'Controller exited' }
        $p.Refresh()
        $bytes = $p.WorkingSet64
        foreach ($worker in (Get-Process -Name 'tesseract','llama-server' -ErrorAction SilentlyContinue)) {
            if ($worker.Path -in @("$bin\engine\llama-server.exe","$bin\ocr\tesseract.exe")) {
                $bytes += $worker.WorkingSet64
            }
        }
        $script:peak = [Math]::Max($script:peak, $bytes)
        if (& $condition) {
            '{0,6} ms PASS {1}' -f $clock.ElapsedMilliseconds, $description
            return
        }
        if ($watchFocus -and [LabTools]::GetForegroundWindow() -ne $practice) {
            throw "Foreground changed during '$description'. Retry on an idle desktop."
        }
        Start-Sleep -Milliseconds 120
    } while ($clock.ElapsedMilliseconds -lt $end)
    throw "Timeout: $description. Status $($state.Current.Name)"
}

try {
    Wait-LabStep 'controller ready' { $p.MainWindowHandle -ne 0 -and (Get-LabElement $p.MainWindowHandle 'TrySample').Current.IsEnabled }
    $control = $p.MainWindowHandle
    $state = Get-LabElement $control 'State'
    Invoke-LabButton $control 'TrySample'
    Wait-LabStep 'practice process opened' {
        $child = Get-CimInstance -ClassName Win32_Process -Filter "ParentProcessId = $($p.Id) AND Name = 'ScreenTranslate.WindowLab.exe'" -Property ProcessId
        if (!$child) { return $false }
        $candidate = Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue
        if ($candidate.Path -ne $exe -or $candidate.MainWindowHandle -eq [IntPtr]::Zero) { return $false }
        $script:sample = $candidate
        return $true
    }
    $practice = $sample.MainWindowHandle
    Start-Sleep -Milliseconds 400
    if ([LabTools]::GetForegroundWindow() -ne $practice) {
        'Restoring the practice window to the foreground.'
        $owned = [System.Windows.Automation.AutomationElement]::FromHandle($practice)
        $window = $owned.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        $window.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Minimized)
        Start-Sleep -Milliseconds 400
        $window.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Normal)
        Start-Sleep -Milliseconds 350
        $owned.SetFocus()
    }
    Wait-LabStep 'practice window in foreground' { [LabTools]::GetForegroundWindow() -eq $practice }
    $watchFocus = $true
    Wait-LabStep 'first Chinese text' { (Get-LabOverlay) -match '[一-鿿]' }
    Wait-LabStep 'both languages and buttons' {
        $labels = Get-LabOverlay
        if ($labels -ne $script:lastLabels) {
            $script:lastLabels = $labels
            Write-Host "Sample labels $labels"
        }
        $labels -match '站' -and $labels -match '车.*(快|马上|即将|就要)' -and $labels -match '下一页' -and $labels -match '登录'
    }
    Invoke-LabButton $practice 'Flip'
    Wait-LabStep 'second page without stale text' {
        $labels = Get-LabOverlay
        $labels -match '港' -and $labels -match '市场' -and $labels -notmatch '站'
    }
    $watchFocus = $false
    Invoke-LabButton $practice 'Login'
    Wait-LabStep 'privacy pause' { $state.Current.Name -match '登录' -and [LabTools]::Overlay($control) -eq 0 }
    Invoke-LabButton $control 'StopAll'
    Wait-LabStep 'stop all' { $state.Current.Name -eq '已全部停止' -and !(Get-LabElement $control 'StopAll').Current.IsEnabled }
}
finally {
    'Max sampled sum of working sets (app + engine + OCR, excludes practice): {0:N1} MiB' -f ($peak / 1MB)
    try { Close-LabProcess $sample }
    finally { Close-LabProcess $p }
}
Start-Sleep -Milliseconds 600
foreach ($worker in (Get-Process -Name 'tesseract','llama-server' -ErrorAction SilentlyContinue)) {
    if ($worker.Path -in @("$bin\engine\llama-server.exe","$bin\ocr\tesseract.exe")) { throw "Worker remained: $($worker.Name)" }
}
'PASS controller, practice and workers exited'
