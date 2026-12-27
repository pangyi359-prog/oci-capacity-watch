@echo off
setlocal DisableDelayedExpansion
set "CPY=%LOCALAPPDATA%\Programs\Python\Python312\python.exe"
if not exist "%CPY%" set "CPY=%ProgramFiles%\Python312\python.exe"
if not exist "%CPY%" goto missing
"%CPY%" -I -B -X utf8 "%~dp0setup_sdk.py"
set "RETURN_CODE=%ERRORLEVEL%"
echo.
pause
exit /b %RETURN_CODE%
:missing
echo CPython 3.12 x64 was not found in a standard installation folder.
echo See docs\CONNECT.md for the manual command. No changes were made.
pause
exit /b 1
