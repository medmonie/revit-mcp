@echo off
rem 0.36.0 live test (phase 22) in a scratch project. Output: tests\results\live_v036.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v036.py" > "%~dp0results\live_v036.txt" 2>&1
