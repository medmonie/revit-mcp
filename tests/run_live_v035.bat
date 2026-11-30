@echo off
rem 0.35.0 live test (phase 20) in a scratch project. Output: tests\results\live_v035.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v035.py" > "%~dp0results\live_v035.txt" 2>&1
