@echo off
setlocal
cd /d "%~dp0"

rem -m:1: HomeGuard.Common is built twice (for the WASM client and for the RID-specific
rem server) into the same obj folder; in parallel the two collide with CS2012.
echo Publishing HomeGuard.Api for linux-x64 (single file, self-contained)...
dotnet publish . -c Release -r linux-x64 --self-contained true -m:1 ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -o bin\publish-linux

if errorlevel 1 (
    echo.
    echo Publish failed.
    pause
    exit /b 1
)

echo.
echo Done: bin\publish-linux
echo Copy that folder to the target machine, then on Linux:
echo   chmod +x HomeGuard.Api run-dev.sh
echo   ./run-dev.sh
pause
