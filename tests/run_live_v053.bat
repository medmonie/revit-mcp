@echo off
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v053.py" %* > "%~dp0results\live_v053.txt" 2>&1
