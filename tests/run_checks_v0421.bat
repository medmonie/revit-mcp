@echo off
rem 0.42.1 offline checks on this PC: smoke, stdio protocol and the three PowerShell harnesses (PowerShell 7).
rem Output: tests\results\checks_v0421.txt
if not exist "%~dp0results" mkdir "%~dp0results"
set "OUT=%~dp0results\checks_v0421.txt"
set "PY=%~dp0..\server\.venv\Scripts\python"
echo 0.42.1 checks %DATE% %TIME% > "%OUT%"
echo ===== smoke_test >> "%OUT%"
"%PY%" "%~dp0smoke_test.py" >> "%OUT%" 2>&1 && echo RESULT smoke OK >> "%OUT%" || echo RESULT smoke FAILED >> "%OUT%"
echo ===== stdio_protocol_test >> "%OUT%"
"%PY%" "%~dp0stdio_protocol_test.py" >> "%OUT%" 2>&1 && echo RESULT stdio OK >> "%OUT%" || echo RESULT stdio FAILED >> "%OUT%"
where pwsh >nul 2>nul || (echo PWSH_MISSING: PowerShell 7 is not installed, the three harnesses were not run >> "%OUT%" & goto done)
for %%T in (edit_receipts_test main_thread_test export_publication_test) do (
  echo ===== %%T >> "%OUT%"
  pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0%%T.ps1" >> "%OUT%" 2>&1 && echo RESULT %%T OK >> "%OUT%" || echo RESULT %%T FAILED >> "%OUT%"
)
:done
echo DONE >> "%OUT%"
