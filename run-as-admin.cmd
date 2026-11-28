@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

if not exist "VolumeGuard.exe" (
    echo 请把本脚本和 VolumeGuard.exe 放在同一个文件夹里运行。
    pause
    exit /b 1
)

echo 正在以管理员身份启动 VolumeGuard（会弹出 UAC 提示）...
powershell -NoProfile -Command "Start-Process -FilePath '%~dp0VolumeGuard.exe' -Verb RunAs"
