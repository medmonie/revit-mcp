@echo off
rem Step 5 (Revit 2024): HV with the block B architecture and structure models linked. Edits stay in memory; HV is never saved.
rem Output: tests\results\live_step5_links.txt
if not exist "%~dp0results" mkdir "%~dp0results"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_step5_links.py" > "%~dp0results\live_step5_links.txt" 2>&1
