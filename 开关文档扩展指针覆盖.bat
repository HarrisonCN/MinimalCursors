@echo off
chcp 65001 >nul
start "" "%~dp0CursorTrail.exe" --toggle-guard
