@echo off
setlocal

rem Self-elevate once so all 6 add-in registrations run in one window with one UAC prompt.
net session >nul 2>&1
if errorlevel 1 (
    powershell.exe -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b %ERRORLEVEL%
)

set "LAUNCHER_ROOT=%~dp0"
for %%I in ("%~dp0..") do set "REPOS=%%~fI"

echo ============================================================
echo  Rray Tools - Rebuild and Reinstall All SolidWorks Add-ins
echo ============================================================

rem Ensure SolidWorks is closed before compiling or registering DLLs.
tasklist /FI "IMAGENAME eq SLDWORKS.exe" 2>nul | find /I "SLDWORKS.exe" >nul
if not errorlevel 1 (
    echo.
    echo [ERROR] SolidWorks is currently running. Close SolidWorks and run this again.
    pause
    exit /b 1
)

echo.
echo [1/6] Building and registering Rray Tools Host Add-in...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%LAUNCHER_ROOT%scripts\Build-SwAddin.ps1" -Register
if errorlevel 1 goto :fail

echo.
echo [2/6] Building and installing PDM (FastFeatureTree)...
call "%REPOS%\PDM\install.cmd" Debug
if errorlevel 1 goto :fail

echo.
echo [3/6] Building and installing BOM...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%REPOS%\BOM\scripts\Build.ps1"
if errorlevel 1 goto :fail
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%REPOS%\BOM\scripts\Install.ps1"
if errorlevel 1 goto :fail

echo.
echo [4/6] Building and installing CutList...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%REPOS%\CutList\scripts\Build.ps1"
if errorlevel 1 goto :fail
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%REPOS%\CutList\scripts\Install.ps1"
if errorlevel 1 goto :fail

echo.
echo [5/6] Building and installing Export...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%REPOS%\Export\scripts\Build.ps1"
if errorlevel 1 goto :fail
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%REPOS%\Export\scripts\Install.ps1"
if errorlevel 1 goto :fail

echo.
echo [6/6] Building and installing Drawing...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%REPOS%\Drawing\scripts\build.ps1"
if errorlevel 1 goto :fail
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%REPOS%\Drawing\scripts\install.ps1"
if errorlevel 1 goto :fail

echo.
echo ============================================================
echo  ALL 6 ADD-INS REBUILT AND REINSTALLED SUCCESSFULLY!
echo  You can now open SolidWorks.
echo ============================================================
pause
exit /b 0

:fail
echo.
echo ============================================================
echo  FAILED! See the error above.
echo ============================================================
pause
exit /b 1
