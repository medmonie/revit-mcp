@echo off
rem 0.38.0 live test (phase 20 leftovers). Output: tests\results\live_v038.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v038.py" > "%~dp0results\live_v038.txt" 2>&1
