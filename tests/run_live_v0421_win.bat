@echo off
rem 0.42.1 Windows checks (scratch project). Temporarily limits Claude to tests\results\win_checks through
rem %LOCALAPPDATA%\RevitMcpBridge\allowed_roots.txt (an existing file is backed up and put back), with a junction
rem win_checks\link -> win_checks\real. Output: tests\results\live_v0421_win.txt
setlocal
set "W=%~dp0results\win_checks"
set "ROOTS=%LOCALAPPDATA%\RevitMcpBridge\allowed_roots.txt"
set "OUT=%~dp0results\live_v0421_win.txt"
if exist "%W%\real\export" rmdir /S /Q "%W%\real\export"
if not exist "%W%\real" mkdir "%W%\real"
if exist "%W%\link" rmdir "%W%\link"
mklink /J "%W%\link" "%W%\real" > "%OUT%" 2>&1
set "HADROOTS=0"
if exist "%ROOTS%" (set "HADROOTS=1" & copy /Y "%ROOTS%" "%ROOTS%.mcp_backup" >nul)
if not exist "%LOCALAPPDATA%\RevitMcpBridge" mkdir "%LOCALAPPDATA%\RevitMcpBridge"
> "%ROOTS%" echo # temporary, written by run_live_v0421_win.bat
>> "%ROOTS%" echo %W%
set "MCP_ROOTS_SET=1"
"%~dp0..\server\.venv\Scripts\python" "%~dp0live_v0421_win.py" >> "%OUT%" 2>&1
if "%HADROOTS%"=="1" (move /Y "%ROOTS%.mcp_backup" "%ROOTS%" >nul) else (del /Q "%ROOTS%")
rmdir "%W%\link"
if exist "%ROOTS%" (echo allowed_roots.txt restored >> "%OUT%") else (echo allowed_roots.txt removed: no folder limit, as before >> "%OUT%")
endlocal
