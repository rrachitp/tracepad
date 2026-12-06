@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET 10 SDK was not found.
  echo Install it with:  winget install Microsoft.DotNet.SDK.10
  echo or download it from https://dotnet.microsoft.com/download
  exit /b 1
)
for /f "tokens=1 delims=." %%v in ('dotnet --version') do set MAJOR=%%v
if %MAJOR% LSS 10 (
  echo tracepad needs the .NET 10 SDK or newer. Found:
  dotnet --version
  exit /b 1
)
echo Restoring packages...
dotnet restore Tracepad.slnx || exit /b 1
echo Building...
dotnet build Tracepad.slnx -c Release --no-restore || exit /b 1
echo.
echo Done. Start the app with run.bat (or run_demo.bat for simulated data).
