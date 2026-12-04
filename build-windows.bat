@echo off
setlocal
echo Building optimized blendQueue.exe (Windows x64 self-contained trimmed single-file)...
dotnet publish src\BlenderBatchRender.App\BlenderBatchRender.App.csproj ^
  -c Release ^
  -r win-x64 ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:PublishTrimmed=true ^
  -p:TrimMode=full ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none ^
  -o dist\win-x64

if errorlevel 1 (
    echo Build failed! Make sure the .NET 8 SDK is installed.
    pause
    exit /b 1
)

echo.
echo Build succeeded: dist\win-x64\blendQueue.exe
pause
