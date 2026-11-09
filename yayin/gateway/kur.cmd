@echo off
rem Yonetici olarak calistirin (sag tik - Run as administrator).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0kur.ps1"
pause
