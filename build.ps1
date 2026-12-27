# Rebuilds DesktopBoxes.exe from DesktopBoxes.cs Tools.cs and Settings.cs with the C# compiler included in Windows.
# Close DesktopBoxes first. Run with: powershell -ExecutionPolicy Bypass -File build.ps1
param([string]$Out = "$PSScriptRoot\DesktopBoxes.exe", [string]$Extra = "", [string]$Main = "DesktopBoxes.Program", [string]$Target = "winexe")
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = "$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.Xaml.dll",
        "$fw\System.Windows.Forms.dll", "$fw\System.Drawing.dll", "$fw\System.Xml.dll", "$fw\Microsoft.VisualBasic.dll",
        "$fw\System.Runtime.dll", "$fw\System.Runtime.InteropServices.WindowsRuntime.dll", "$fw\System.Runtime.WindowsRuntime.dll",
        "$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd", "$env:WINDIR\System32\WinMetadata\Windows.Graphics.winmd"
$cscArgs = @("/nologo", "/optimize+", "/platform:x64", "/target:$Target", "/main:$Main", "/out:$Out") + ($refs | ForEach-Object { "/r:$_" }) + "$PSScriptRoot\DesktopBoxes.cs" + "$PSScriptRoot\Tools.cs" + "$PSScriptRoot\Settings.cs"
if (Test-Path "$PSScriptRoot\app.ico") { $cscArgs += "/win32icon:$PSScriptRoot\app.ico" }
if ($Extra) { $cscArgs += $Extra }
& "$fw\csc.exe" $cscArgs
exit $LASTEXITCODE
