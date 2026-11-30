@echo off
rem 0.41.0 steel connections, dry runs on the open model. Output: tests\results\live_v041_steel.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v041_steel.py" > "%~dp0results\live_v041_steel.txt" 2>&1
