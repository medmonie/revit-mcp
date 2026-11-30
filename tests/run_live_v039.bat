@echo off
rem 0.39.0 live test (phase 23 MEP). Output: tests\results\live_v039.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v039.py" > "%~dp0results\live_v039.txt" 2>&1
