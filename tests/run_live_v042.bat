@echo off
rem 0.42.0 test on the open KTR15 G26 models (E, HV, PL, FF): reads and dry runs only. Output: tests\results\live_v042.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v042.py" > "%~dp0results\live_v042.txt" 2>&1
