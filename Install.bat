@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
set "code=%ERRORLEVEL%"
echo.
if "%code%"=="0" (
    echo Installation completed.
    echo Select "Epson R330 CMYK Bridge" when printing.
) else (
    echo Installation failed with exit code %code%.
    echo Check "%TEMP%\R330InkBridge-install-error.log".
)
echo.
pause
exit /b %code%
