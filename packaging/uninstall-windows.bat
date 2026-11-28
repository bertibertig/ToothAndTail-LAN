@echo off
rem Stellt die originale ToothAndTail.exe wieder her / restores the original ToothAndTail.exe
cd /d "%~dp0"
TTLan.Patcher.exe --restore
pause
