@echo off
rem Builds Graxify.exe from GraxifyApp.cs, GraxifyOnline.cs, GraxifyYouTube.cs, GraxifyLyrics.cs and GraxifyJam.cs with the .NET Framework compiler built into Windows.
rem icon.ico (if present) becomes the program icon and the logo in the sidebar.
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
cd /d "%~dp0"
set ICON=
if exist icon.ico set ICON=/win32icon:icon.ico /resource:icon.ico,AppIcon.ico
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /out:Graxify.exe %ICON% ^
  /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\WindowsBase.dll" ^
  /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Runtime.Serialization.dll /r:Microsoft.CSharp.dll /r:System.Core.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Security.dll ^
  /r:lib\NAudio.dll /resource:lib\NAudio.dll,NAudio.dll GraxifyApp.cs GraxifyOnline.cs GraxifyYouTube.cs GraxifyLyrics.cs GraxifyJam.cs GraxifyTray.cs GraxifyHistory.cs GraxifyAccount.cs GraxifyOffline.cs GraxifyProfile.cs GraxifyAudius.cs GraxifySleep.cs GraxifyHome.cs GraxifySocial.cs
