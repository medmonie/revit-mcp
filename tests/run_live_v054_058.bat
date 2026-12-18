@echo off
rem Runs the 0.54 to 0.58 live tests one after the other (each writes its own results file).
for %%v in (054 055 056 057 058) do call "%~dp0run_live_v%%v.bat"
