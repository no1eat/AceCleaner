@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

echo ============================================
echo  AceCleaner build
echo ============================================

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERROR] 未找到 dotnet SDK，请先安装 .NET 8 SDK
    pause
    exit /b 1
)

dotnet build AceCleaner.slnx -c Release -t:Rebuild --nologo
if errorlevel 1 (
    echo.
    echo [ERROR] 编译失败
    pause
    exit /b 1
)

rem slnx 级 Rebuild 不重建链接外部源文件的 CLI 项目，需单独重建
dotnet build src\AceCleaner.Cli\AceCleaner.Cli.csproj -c Release -t:Rebuild --nologo
if errorlevel 1 (
    echo.
    echo [ERROR] CLI 编译失败
    pause
    exit /b 1
)

echo.
echo [OK] 构建产物（已避开 OneDrive 同步目录）:
echo      %LOCALAPPDATA%\AceCleaner\build\bin\AceCleaner\Release\net8.0-windows\win-x64\AceCleaner.exe
echo      %LOCALAPPDATA%\AceCleaner\build\bin\AceCleaner.Cli\Release\net8.0-windows\acecli.exe
echo.
echo      需要同步到 dist 请运行 deploy.cmd
echo.
pause
