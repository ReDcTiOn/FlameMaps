@echo off
chcp 65001 >nul
title FlameMaps
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
  echo Не найден .NET 8 SDK. Установите: https://dotnet.microsoft.com/download/dotnet/8.0
  pause
  exit /b 1
)
if not exist ".env" echo Внимание: нет файла .env - вход админа не настроен, см. .env.example

echo Запуск FlameMaps: http://localhost:5080
echo Остановить - закрыть это окно или Ctrl+C.
echo.

rem Браузер откроется, когда сервис успеет подняться.
start "" /b cmd /c "timeout /t 10 >nul & start http://localhost:5080"

dotnet run --project src\FlameMaps.Web -c Release
pause
