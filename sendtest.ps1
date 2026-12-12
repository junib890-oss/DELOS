param([string]$Keys = "dir{ENTER}", [int]$Wait = 3, [string]$Out = "$env:TEMP\delos-typed.png")
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class DpiFix2 { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
public class Cap2 {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
}
"@
[DpiFix2]::SetProcessDPIAware() | Out-Null
$p = Get-Process DELOS -ErrorAction Stop | Select-Object -First 1
$wsh = New-Object -ComObject WScript.Shell
[Cap2]::ShowWindow($p.MainWindowHandle, 9) | Out-Null
[Cap2]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
[void]$wsh.AppActivate($p.Id)
Start-Sleep -Milliseconds 700
$wsh.SendKeys($Keys)
Start-Sleep -Seconds $Wait
$r = New-Object Cap2+RECT
[Cap2]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
$w = $r.R - $r.L; $hh = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
[Cap2]::PrintWindow($p.MainWindowHandle, $hdc, 2) | Out-Null
$g.ReleaseHdc($hdc); $g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output "saved $Out"
