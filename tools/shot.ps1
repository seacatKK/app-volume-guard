param(
    [string]$ProcessName = "VolumeGuard",
    [string]$Out = "D:\dswork\_diag\volguard-win.png",
    [string]$Title = ""
)

Add-Type -AssemblyName System.Drawing

Add-Type @'
using System;
using System.Runtime.InteropServices;
public class ShotNative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
}
'@

$p = Get-Process $ProcessName -ErrorAction Stop |
     Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } |
     Select-Object -First 1
if (-not $p) { throw "no window" }
$h = $p.MainWindowHandle
if ($Title -ne "" -and $p.MainWindowTitle -ne $Title) { Write-Host "title=$($p.MainWindowTitle)" }

$r = New-Object ShotNative+RECT
[ShotNative]::GetWindowRect($h, [ref]$r) | Out-Null
$dpi = [ShotNative]::GetDpiForWindow($h)
$scale = $dpi / 96.0
$w = [int](($r.Right - $r.Left) * $scale)
$hh = [int](($r.Bottom - $r.Top) * $scale)

$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [ShotNative]::PrintWindow($h, $hdc, 2)
$g.ReleaseHdc($hdc)
$g.Dispose()
$bmp.Save($Out)
Write-Host "saved $Out ${w}x${hh} dpi=$dpi ok=$ok"
