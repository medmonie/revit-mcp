@echo off
rem Runs the 0.55 and 0.56 live tests one after the other.
for %%v in (055 056) do call "%~dp0run_live_v%%v.bat"
