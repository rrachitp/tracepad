@echo off
setlocal
cd /d "%~dp0"
echo Publishing a self-contained Windows build to dist\tracepad ...
dotnet publish src\Tracepad.App\Tracepad.App.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist\tracepad || exit /b 1
dotnet publish src\Tracepad.Cli\Tracepad.Cli.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist\tracepad || exit /b 1
del /q dist\tracepad\*.pdb 2>nul
echo.
echo Done: dist\tracepad\tracepad.exe and dist\tracepad\tracepad-cli.exe
