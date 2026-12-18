@echo off
rem Drag a picture (PNG/JPG) onto this file to use it as the Graxify icon.
rem Run it without a picture to go back to the default Graxify icon.
cd /d "%~dp0"
tasklist /fi "imagename eq Graxify.exe" | find /i "Graxify.exe" >nul && (
  echo Tutup Graxify dulu, lalu coba lagi. / Close Graxify first, then try again.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make-icon.ps1" "%~1" || (pause & exit /b 1)
call "%~dp0build.bat" || (pause & exit /b 1)
ie4uinit.exe -show >nul 2>&1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make-icon.ps1" -RefreshShell "%~dp0Graxify.exe" >nul 2>&1
echo Ikon Graxify sudah diganti. / Graxify icon updated.
pause
