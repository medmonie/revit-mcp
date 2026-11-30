@echo off
rem 0.32.0 live test alone (sloped / curved / slanted members, bars along curves, 2027 cranks and numbering). Output: tests\results\live_v032.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v032.py" > "%~dp0results\live_v032.txt" 2>&1
