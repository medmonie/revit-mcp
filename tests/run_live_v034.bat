@echo off
rem 0.34.0 live test (phase 19) in a scratch project. Output: tests\results\live_v034.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v034.py" > "%~dp0results\live_v034.txt" 2>&1
