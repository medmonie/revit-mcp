@echo off
rem 0.40.0 live test (phase 23 electrical). Output: tests\results\live_v040.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v040.py" > "%~dp0results\live_v040.txt" 2>&1
