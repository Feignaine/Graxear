# Builds everything that goes on a release page, into the dist folder:
#   Graxify-<version>-Setup.exe        installer (per user, no administrator rights)
#   Graxify-<version>-portable.zip     unzip and run, settings stay next to the exe
#   SHA256SUMS.txt
#
#   powershell -ExecutionPolicy Bypass -File package.ps1 [-SkipBuild]
#
# Only needs Windows: it uses the .NET Framework compiler that ships with it.
param([switch]$SkipBuild)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'

if (-not $SkipBuild) {
    & cmd.exe /d /c "`"$(Join-Path $root 'build.bat')`""
    if ($LASTEXITCODE -ne 0) { throw 'build.bat failed.' }
}
$exe = Join-Path $root 'Graxify.exe'
if (-not (Test-Path $exe)) { throw 'Graxify.exe is missing. Run build.bat first.' }

# The version and project link come from GraxifyApp.cs (AppInfo), so they are set in one place.
$source = [IO.File]::ReadAllText((Join-Path $root 'GraxifyApp.cs'))
$version = [regex]::Match($source, 'const string Version = "([^"]+)"').Groups[1].Value
$projectUrl = [regex]::Match($source, 'const string ProjectUrl = "([^"]*)"').Groups[1].Value
if (-not $version) { throw 'Could not find AppInfo.Version in GraxifyApp.cs.' }
$built = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
if ($built -ne $version) { throw "Graxify.exe is version $built but GraxifyApp.cs says $version. Rebuild first." }

$obj = Join-Path $root 'obj'
$dist = Join-Path $root 'dist'
foreach ($folder in @($obj, $dist)) { New-Item -ItemType Directory -Force $folder | Out-Null }
Get-ChildItem $dist -File | Remove-Item -Force

# ── Installer ──
$info = @"
using System.Reflection;
[assembly: AssemblyTitle("Graxify Setup")]
[assembly: AssemblyProduct("Graxify")]
[assembly: AssemblyDescription("Installs the Graxify music player")]
[assembly: AssemblyCompany("Graxify")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Graxify contributors. MIT License.")]
[assembly: AssemblyVersion("$version.0")]
[assembly: AssemblyFileVersion("$version.0")]
[assembly: AssemblyInformationalVersion("$version")]
internal static class SetupInfo
{
    public const string Version = "$version";
    public const string ProjectUrl = "$projectUrl";
}
"@
[IO.File]::WriteAllText((Join-Path $obj 'SetupInfo.cs'), $info, (New-Object Text.UTF8Encoding $true))

$setup = Join-Path $dist "Graxify-$version-Setup.exe"
Push-Location $root
try {
    & $csc /nologo /target:winexe /optimize+ /codepage:65001 "/out:$setup" `
        /win32icon:icon.ico /win32manifest:installer\setup.manifest `
        /resource:Graxify.exe,Graxify.exe /resource:icon.ico,AppIcon.ico `
        /resource:LICENSE,LICENSE.txt /resource:THIRD-PARTY-NOTICES.txt,THIRD-PARTY-NOTICES.txt `
        "/r:$fw\WPF\PresentationFramework.dll" "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\WindowsBase.dll" `
        /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll /r:System.Core.dll `
        installer\Setup.cs obj\SetupInfo.cs
    if ($LASTEXITCODE -ne 0) { throw 'Compiling the installer failed.' }
}
finally {
    Pop-Location
}

# ── Portable zip ──
$staging = Join-Path $obj 'portable'
if (Test-Path $staging) { Remove-Item -Recurse -Force $staging }
$folder = Join-Path $staging 'Graxify'
New-Item -ItemType Directory -Force $folder | Out-Null
Copy-Item $exe $folder
Copy-Item (Join-Path $root 'README.md') $folder
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $folder 'LICENSE.txt')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.txt') $folder
$portableNote = "This file makes Graxify portable: settings, playlists and the list of music folders are kept in the`r`n" +
    "Graxify-data folder next to Graxify.exe (handy on a USB stick).`r`n`r`n" +
    "Delete this file to keep them in %LOCALAPPDATA%\Graxify instead, like the installed version.`r`n"
[IO.File]::WriteAllText((Join-Path $folder 'portable.txt'), $portableNote)
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $dist "Graxify-$version-portable.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($folder, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)

# ── Checksums ──
$sums = Get-ChildItem $dist -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name | ForEach-Object {
    (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
}
[IO.File]::WriteAllLines((Join-Path $dist 'SHA256SUMS.txt'), $sums)

Get-ChildItem $dist -File | ForEach-Object { '{0,-36} {1,10:N0} bytes' -f $_.Name, $_.Length }
