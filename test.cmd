@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "ERRORLEVEL="
pushd "%~dp0" || goto :failedWithoutPush
call build.cmd tests || goto :failed
build\Checks.exe || goto :failed
build\LocalChecks.exe || goto :failed
build\StabilityChecks.exe || goto :failed
for /f %%I in ('powershell.exe -NoLogo -NoProfile -NonInteractive -Command "[guid]::NewGuid().ToString('N')"') do set "FIX=ocw-reopen-%%I"
if not defined FIX goto :failed
build\Checks.exe --restart-fixture "%FIX%" write || goto :failed
build\Checks.exe --restart-fixture "%FIX%" read || goto :failed
if /I "%~1"=="" goto done
if /I "%~2"=="--sdk" goto sdk
"%~1" -I -B -X utf8 tests\Provider.py || goto :failed
goto done
:sdk
"%~1" -I -B -X utf8 tests\Provider.py --sdk || goto :failed
"%~1" -I -B -X utf8 tests\Provision.py || goto :failed
"%~1" -I -B -X utf8 tests\RecoveryWire.py || goto :failed
"%~1" -I -B -X utf8 tests\Diagnostics.py || goto :failed
"%~1" -I -B -X utf8 tests\Beta.py || goto :failed
"%~1" -I -B -X utf8 tests\HomeRegion.py || goto :failed
"%~1" -I -B -X utf8 tests\HomeRace.py || goto :failed
"%~1" -I -B -X utf8 tests\Setup.py || goto :failed
"%~1" -I -B -X utf8 tests\Forwarding.py || goto :failed
"%~1" -I -B -X utf8 tests\SlotRecovery.py "%FIX%" crash
if not "%errorlevel%"=="23" goto :failed
"%~1" -I -B -X utf8 tests\SlotRecovery.py "%FIX%" reopen || goto :failed
:done
popd
echo All selected offline suites completed.
exit /b 0
:failed
popd
:failedWithoutPush
exit /b 1
