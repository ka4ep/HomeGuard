@echo off
setlocal
cd /d "%~dp0"

dotnet build-server shutdown
pushd ..
FOR /f "tokens=*" %%a in ('dir bin.* /A:D /B /S') DO RMDIR /S /Q %%a
FOR /f "tokens=*" %%a in ('dir obj.* /A:D /B /S') DO RMDIR /S /Q %%a
popd

rem -m:1: HomeGuard.Common is built twice (for the WASM client and for the RID-specific
rem server) into the same obj folder; in parallel the two collide with CS2012.
echo Publishing HomeGuard.Api for win-x64 (single file, self-contained)...
dotnet publish . -c Release -r win-x64 --self-contained true -m:1 ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -o bin\publish-win

if errorlevel 1 (
    echo.
    echo Publish failed.
    pause
    exit /b 1
)

echo.
echo Done: bin\publish-win
echo Copy that folder to the target machine and run run-dev.bat, or HomeGuard.Api.exe directly.
pause
