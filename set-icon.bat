@echo off
rem Drag a picture (PNG/JPG) onto this file to use it as the Graxear icon.
rem Run it without a picture to go back to the default Graxear icon.
cd /d "%~dp0"
tasklist /fi "imagename eq Graxear.exe" | find /i "Graxear.exe" >nul && (
  echo Tutup Graxear dulu, lalu coba lagi. / Close Graxear first, then try again.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make-icon.ps1" "%~1" || (pause & exit /b 1)
call "%~dp0build.bat" || (pause & exit /b 1)
ie4uinit.exe -show >nul 2>&1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make-icon.ps1" -RefreshShell "%~dp0Graxear.exe" >nul 2>&1
echo Ikon Graxear sudah diganti. / Graxear icon updated.
pause
