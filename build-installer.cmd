@echo off
setlocal
cd /d "%~dp0" || exit /b 1
set "RUNTIME=10.0.16"
set "SETUP=dist\PukeyModLoader-Setup.exe"
set "FIXTURE=%~f1"

call Reflux\build.cmd || exit /b 1
dotnet run --project installer\Pack -c Release -- %RUNTIME% || exit /b 1
if defined FIXTURE (
  dotnet run --project installer\Tests -c Release -- "%FIXTURE%" || exit /b 1
) else (
  dotnet run --project installer\Tests -c Release || exit /b 1
)
dotnet publish installer\Setup.csproj -c Release -r win-x64 --self-contained true ^
  -p:RuntimeFrameworkVersion=%RUNTIME% -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=None -p:SatelliteResourceLanguages=en -o installer\obj\published ^
  --source https://api.nuget.org/v3/index.json || exit /b 1
"installer\obj\published\PukeyModLoader-Setup.exe" --verify || exit /b 1
if defined FIXTURE (
  dotnet run --project installer\UpgradeTests -c Release -- "%FIXTURE%" || exit /b 1
)
if not exist dist mkdir dist || exit /b 1
copy /y "installer\obj\published\PukeyModLoader-Setup.exe" "%SETUP%" >nul || exit /b 1
dotnet run --project installer\Pack -c Release --no-build -- --hash "%SETUP%" || exit /b 1
echo Release ready in dist
type "%SETUP%.sha256"
exit /b 0
