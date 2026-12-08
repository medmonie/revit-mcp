@echo off
rem 0.42.x test on whichever E / HV / PL / FF models are open (any Revit year): reads and dry runs only.
rem Output: tests\results\live_v042b.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v042b.py" > "%~dp0results\live_v042b.txt" 2>&1
