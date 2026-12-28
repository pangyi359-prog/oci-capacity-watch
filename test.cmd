@echo off
setlocal
pushd "%~dp0" || exit /b 1
call build.cmd tests || exit /b 1
build\Checks.exe || exit /b 1
for /f %%I in ('powershell.exe -NoLogo -NoProfile -NonInteractive -Command "[guid]::NewGuid().ToString('N')"') do set "FIX=ocw-reopen-%%I"
if not defined FIX exit /b 1
build\Checks.exe --restart-fixture "%FIX%" write || exit /b 1
build\Checks.exe --restart-fixture "%FIX%" read || exit /b 1
if /I "%~1"=="" goto done
if /I "%~2"=="--sdk" goto sdk
"%~1" -I -B -X utf8 tests\Provider.py || exit /b 1
goto done
:sdk
"%~1" -I -B -X utf8 tests\Provider.py --sdk || exit /b 1
"%~1" -I -B -X utf8 tests\Provision.py || exit /b 1
"%~1" -I -B -X utf8 tests\Diagnostics.py || exit /b 1
"%~1" -I -B -X utf8 tests\Beta.py || exit /b 1
"%~1" -I -B -X utf8 tests\HomeRegion.py || exit /b 1
"%~1" -I -B -X utf8 tests\HomeRace.py || exit /b 1
"%~1" -I -B -X utf8 tests\Setup.py || exit /b 1
"%~1" -I -B -X utf8 tests\Forwarding.py || exit /b 1
"%~1" -I -B -X utf8 tests\SlotRecovery.py "%FIX%" crash
if not "%errorlevel%"=="23" exit /b 1
"%~1" -I -B -X utf8 tests\SlotRecovery.py "%FIX%" reopen || exit /b 1
:done
popd
echo All selected offline suites completed.
exit /b 0
