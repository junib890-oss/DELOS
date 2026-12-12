param([string]$Out = "$env:TEMP\delos-capture.png", [int]$Wait = 5)
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class DpiFix {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
"@
[DpiFix]::SetProcessDPIAware() | Out-Null
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Cap {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
}
"@
$exe = Join-Path $PSScriptRoot '..\DELOS.exe'
$exe = [System.IO.Path]::GetFullPath($exe)
$wmi = Get-WmiObject Win32_Process -Filter "Name='DELOS.exe'"
if (-not $wmi) {
  $res = ([wmiclass]'Win32_Process').Create($exe)
  Start-Sleep -Seconds $Wait
} else {
  $p = Get-Process DELOS | Select-Object -First 1
  if ($p.MainWindowHandle -eq 0) { Start-Sleep -Seconds $Wait }
}
$p = Get-Process DELOS -ErrorAction Stop | Select-Object -First 1
$h = $p.MainWindowHandle
[Cap]::ShowWindow($h, 9) | Out-Null
[Cap]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003) | Out-Null
[Cap]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 900
$r = New-Object Cap+RECT
[Cap]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.R - $r.L; $hh = $r.B - $r.T
Write-Output "window $w x $hh at $($r.L),$($r.T) pid=$($p.Id)"
$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
[Cap]::PrintWindow($h, $hdc, 2) | Out-Null
$g.ReleaseHdc($hdc)
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output "saved $Out size=$((Get-Item $Out).Length)"
