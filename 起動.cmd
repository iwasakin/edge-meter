@echo off
cd /d "%~dp0"
if exist "EdgeMeter.exe" (
    start "" "EdgeMeter.exe"
    exit /b
)
if exist "dist\EdgeMeter.exe" (
    start "" "dist\EdgeMeter.exe"
    exit /b
)
dotnet build -c Release --nologo
if errorlevel 1 (
    pause
    exit /b 1
)
start "" "bin\Release\net10.0-windows\EdgeMeter.exe"
