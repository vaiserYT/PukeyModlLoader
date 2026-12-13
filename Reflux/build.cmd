@echo off
setlocal
cd /d "%~dp0" || exit /b 1
if /i "%~1"=="uninstall" goto uninstall
if /i "%~1"=="status" goto status
if not "%~1"=="" if /i not "%~1"=="auto-ins" (
  echo Usage: build.cmd [auto-ins^|uninstall^|status]
  exit /b 2
)
dotnet build Reflux.slnx -c Release || exit /b 1
dotnet publish src\Host -c Release -o bin -p:SatelliteResourceLanguages=en || exit /b 1
dotnet run --project tests -c Release --no-build || exit /b 1
if not exist "..\PUKEY_GODDESS_SHOT_TRICK.exe" goto standalone
if not exist loader.json copy /y loader.example.json loader.json >nul || exit /b 1
if /i "%~1"=="auto-ins" goto auto-ins
bin\Reflux.exe check
exit /b %errorlevel%

:standalone
if /i "%~1"=="auto-ins" (
  echo Copy the Reflux folder next to PUKEY_GODDESS_SHOT_TRICK.exe and run build.cmd auto-ins there.
  exit /b 1
)
echo Standalone build complete. Game checks require a local Steam installation.
exit /b 0

:auto-ins
bin\Reflux.exe install
exit /b %errorlevel%

:uninstall
bin\Reflux.exe uninstall
exit /b %errorlevel%

:status
bin\Reflux.exe status
exit /b %errorlevel%
