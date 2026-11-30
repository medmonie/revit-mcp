@echo off
rem 0.33.0 live test (phase 11 remainder) in a scratch project. Output: tests\results\live_v033.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v033.py" > "%~dp0results\live_v033.txt" 2>&1
