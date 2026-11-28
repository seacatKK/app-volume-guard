param(
    [long]$Handle,
    [string]$Out = "D:\dswork\_diag\window.png"
)

Add-Type -AssemblyName System.Drawing

Add-Type @'
using System;
using System.Runtime.InteropServices;
public class ShotHandleNative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
}
'@

$h = [IntPtr]$Handle
$r = New-Object ShotHandleNative+RECT
[ShotHandleNative]::GetWindowRect($h, [ref]$r) | Out-Null
$dpi = [ShotHandleNative]::GetDpiForWindow($h)
$scale = $dpi / 96.0
$w = [int](($r.Right - $r.Left) * $scale)
$hh = [int](($r.Bottom - $r.Top) * $scale)

$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [ShotHandleNative]::PrintWindow($h, $hdc, 2)
$g.ReleaseHdc($hdc)
$g.Dispose()
$bmp.Save($Out)
Write-Host "saved $Out ${w}x${hh} dpi=$dpi ok=$ok"
