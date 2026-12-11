@echo off
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Apply-Theme.ps1" -ThemeName "RESTORE_DEFAULT"
pause
