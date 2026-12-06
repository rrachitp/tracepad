@echo off
cd /d "%~dp0"
if not exist "src\Tracepad.App\bin\Release\net10.0\tracepad.exe" (
  echo tracepad is not built yet. Run setup.bat first.
  exit /b 1
)
start "" "src\Tracepad.App\bin\Release\net10.0\tracepad.exe" %*
