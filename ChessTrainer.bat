@echo off
setlocal
title ChessTrainer
cd /d "%~dp0"
set "APP=ChessTrainer.App\bin\Release\net8.0-windows\ChessTrainer.App.exe"

"%SystemRoot%\System32\tasklist.exe" /FI "IMAGENAME eq ChessTrainer.App.exe" | "%SystemRoot%\System32\find.exe" /I "ChessTrainer.App.exe" >nul
if not errorlevel 1 (
    echo ChessTrainer is already running.
    "%SystemRoot%\System32\timeout.exe" /t 3 >nul
    exit /b 0
)

echo Preparing ChessTrainer...
dotnet build "ChessTrainer.App\ChessTrainer.App.csproj" -c Release -v q --nologo
if errorlevel 1 (
    echo.
    echo Build failed. See the messages above.
    pause
    exit /b 1
)

start "" "%APP%"
