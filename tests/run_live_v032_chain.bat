@echo off
rem Phase 7 closing run in one Revit session (2024 or 2027). Output: tests\results\live_v032_chain.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v032_chain.py" > "%~dp0results\live_v032_chain.txt" 2>&1
