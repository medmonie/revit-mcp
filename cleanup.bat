@echo off
REM ============================================================
REM  revit-mcp cleanup - removes regenerable / scratch files only
REM  Everything removed here is gitignored and rebuilt by
REM  build.bat, build_package.bat or the live test scripts.
REM  Source, docs, .git, server\.venv, refs and plugin\prebuilt are NOT touched.
REM
REM  Usage:  cleanup.bat          -> safe tier (~430 MB)
REM          cleanup.bat full     -> also dist\ and plugin\bin\ (~+78 MB)
REM ============================================================
setlocal
cd /d "%~dp0"

echo.
echo This will delete:
echo   tests\results\            (test output: RVT copies, Revit backups, logs, exports)
echo   server\__pycache__\  tests\__pycache__\
echo   plugin\obj\               (MSBuild intermediates)
echo   build_result.txt publish_result.txt release_result.txt setup_result.txt package_build.txt
if /i "%~1"=="full" (
echo   dist\                     (release package - rebuild with build_package.bat)
echo   plugin\bin\               (build output - rebuild with build.bat)
)
echo.
set /p OK=Type YES to continue:
if /i not "%OK%"=="YES" ( echo Cancelled. & exit /b 1 )

if exist "tests\results"      rmdir /s /q "tests\results"
if exist "server\__pycache__" rmdir /s /q "server\__pycache__"
if exist "tests\__pycache__"  rmdir /s /q "tests\__pycache__"
if exist "plugin\obj"         rmdir /s /q "plugin\obj"
for %%F in (build_result.txt publish_result.txt release_result.txt setup_result.txt package_build.txt) do if exist "%%F" del /q "%%F"

if /i "%~1"=="full" (
  if exist "dist"       rmdir /s /q "dist"
  if exist "plugin\bin" rmdir /s /q "plugin\bin"
)

mkdir "tests\results" 2>nul
echo.
echo Done.
endlocal
