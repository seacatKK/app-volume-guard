@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

echo ==========================================
echo   VolumeGuard - 构建并发布
echo ==========================================
echo.

dotnet publish "src\VolumeGuard.App\VolumeGuard.App.csproj" -c Release -o "dist"
if errorlevel 1 goto fail

echo.
echo 完成：%~dp0dist\VolumeGuard.exe
echo （运行时需要 .NET 8 Desktop Runtime）
echo.
pause
exit /b 0

:fail
echo.
echo 构建失败，请检查上面的错误信息。
pause
exit /b 1
