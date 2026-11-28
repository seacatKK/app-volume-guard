param(
    [string]$Id = "SettingsButton",
    [string]$ProcName = "VolumeGuard",
    [double]$Value = 0,
    [string]$Action = "auto"
)

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class ClickNative {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    public static List<IntPtr> WindowsOf(uint target) {
        var res = new List<IntPtr>();
        EnumWindows((h, l) => { uint pid; GetWindowThreadProcessId(h, out pid); if (pid == target) res.Add(h); return true; }, IntPtr.Zero);
        return res;
    }
}
'@

$proc = Get-Process $ProcName -ErrorAction Stop | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::RootElement

$idCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)

$target = $null
foreach ($h in [ClickNative]::WindowsOf([uint32]$proc.Id)) {
    try {
        $w = [System.Windows.Automation.AutomationElement]::FromHandle($h)
        $el = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $idCond)
        if ($el) { $target = $el; break }
    } catch { }
}

if (-not $target) {
    $ids = @()
    foreach ($h in [ClickNative]::WindowsOf([uint32]$proc.Id)) {
        try {
            $w = [System.Windows.Automation.AutomationElement]::FromHandle($h)
            $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)
            foreach ($e in $all) {
                if ($e.Current.AutomationId -ne "") { $ids += ($e.Current.AutomationId + "=" + $e.Current.ControlType.ProgrammaticName) }
            }
        } catch { }
    }
    throw ("element not found: $Id. ids=" + ($ids -join ", "))
}

Write-Host ("found " + $Id + " (" + $target.Current.ControlType.ProgrammaticName + ")")

if ($Action -eq "auto") {
    $pat = $null
    if ($target.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $Action = "invoke" }
    elseif ($target.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) { $Action = "toggle" }
    elseif ($target.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$pat)) { $Action = "range" }
}

switch ($Action) {
    "invoke" {
        $p = $target.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $p.Invoke()
        Write-Host "invoked"
    }
    "toggle" {
        $p = $target.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $p.Toggle()
        Write-Host ("toggled -> " + $p.Current.ToggleState)
    }
    "range" {
        $p = $target.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
        $p.SetValue($Value)
        Write-Host ("range set -> " + $Value)
    }
    default { throw "no usable pattern on $Id" }
}
