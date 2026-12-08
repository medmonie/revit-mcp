@echo off
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v043_2024.py" > "%~dp0results\live_v043_2024.txt" 2>&1
