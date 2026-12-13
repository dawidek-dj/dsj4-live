@echo off
cd /d "%~dp0"
title DSJ4 Live
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0program\DSJ4-Live.ps1" %*
pause
