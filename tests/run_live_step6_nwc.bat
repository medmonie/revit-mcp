@echo off
rem Step 6 (Revit 2027): export a scratch to NWC and link it as a coordination model. Scratch projects only, never saved.
rem Output: tests\results\live_step6_nwc.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_step6_nwc.py" > "%~dp0results\live_step6_nwc.txt" 2>&1
