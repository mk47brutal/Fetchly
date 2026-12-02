@echo off
rem Builds the installer and portable zip into artifacts\installer.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-installer.ps1" %*
set "RC=%ERRORLEVEL%"
echo.
if "%RC%"=="0" (echo Finished.) else (echo Failed with exit code %RC%.)
pause
exit /b %RC%
