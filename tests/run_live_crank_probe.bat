@echo off
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_crank_probe.py" > "%~dp0results\live_crank_probe.txt" 2>&1
