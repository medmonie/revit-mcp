@echo off
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v045.py" %* > "%~dp0results\live_v045.txt" 2>&1
