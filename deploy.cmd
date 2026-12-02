@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

set "BUILD_ROOT=%LOCALAPPDATA%\AceCleaner\build"
set "GUI=%BUILD_ROOT%\bin\AceCleaner\Release\net8.0-windows\win-x64"
set "CLI=%BUILD_ROOT%\bin\AceCleaner.Cli\Release\net8.0-windows"
set "DIST=%~dp0dist"

echo ============================================
echo  AceCleaner  build + deploy
echo ============================================
echo.

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERROR] 未找到 dotnet SDK，请先安装 .NET 8 SDK
    pause
    exit /b 1
)

rem AceCleaner.Cli 通过 Compile Include 链接 ..\AceCleaner\Core\*.cs：
rem  1) 外部链接文件的改动不触发增量编译；
rem  2) slnx 级别的 -t:Rebuild 也不会重建它。
rem 所以必须对 CLI 项目单独 rebuild，否则 dist 里会留下旧版 acecli.exe。
dotnet build AceCleaner.slnx -c Release -t:Rebuild --nologo
if errorlevel 1 (
    echo.
    echo [ERROR] 编译失败
    pause
    exit /b 1
)

dotnet build src\AceCleaner.Cli\AceCleaner.Cli.csproj -c Release -t:Rebuild --nologo
if errorlevel 1 (
    echo.
    echo [ERROR] CLI 编译失败
    pause
    exit /b 1
)

if not exist "%DIST%" mkdir "%DIST%"

robocopy "%GUI%" "%DIST%" /E /NFL /NDL /NJH /NJS /NP >nul
robocopy "%CLI%" "%DIST%" acecli.* /NFL /NDL /NJH /NJS /NP >nul

echo.
echo [OK] dist 已更新: %DIST%
echo      构建缓存  : %BUILD_ROOT%
echo      双击 dist\AceCleaner.exe 启动
echo.
pause
