@echo off
rem 0.41.0 live test (phases 23 arch, 14, 21). Output: tests\results\live_v041.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v041.py" > "%~dp0results\live_v041.txt" 2>&1
