@echo off
rem 0.37.0 live test (phase 22 completion). Output: tests\results\live_v037.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v037.py" > "%~dp0results\live_v037.txt" 2>&1
