@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "ERRORLEVEL="
pushd "%~dp0" || goto :failedWithoutPush
set "FRAME=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=%FRAME%\csc.exe"
if not exist "%CSC%" (
    echo Requires 64-bit Windows with .NET Framework 4.8.
    goto :failed
)
if not exist build mkdir build
if not exist build\ goto :failed
if not exist build\bridge mkdir build\bridge
if not exist build\bridge\ goto :failed
"%CSC%" /nologo /warnaserror+ /codepage:65001 /out:build\IconBuilder.exe /r:System.Drawing.dll tools\Icon.cs || goto :failed
build\IconBuilder.exe build\app.ico || goto :failed
for %%F in (probe.py diagnose.py home_regions.tsv grant.py readiness.py one_shot.py review.py notify.py requirements-win-py312.lock) do (
    copy /y /b bridge\%%F build\bridge\%%F >nul || goto :failed
)
set "OPTS=/nologo /platform:x64 /optimize+ /warnaserror+ /codepage:65001 /utf8output /lib:%FRAME%\WPF /r:WindowsBase.dll,PresentationFramework.dll,PresentationCore.dll,System.Xaml.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Web.Extensions.dll /resource:src\Shell.xaml,shell.xaml /resource:bridge\requirements-win-py312.lock,dependencies /resource:bridge\probe.py,probe.py /resource:bridge\diagnose.py,diagnose.py /resource:bridge\grant.py,grant.py /resource:bridge\readiness.py,readiness.py /resource:bridge\one_shot.py,one_shot.py /win32icon:build\app.ico /win32manifest:app.manifest"
set "OPTS=%OPTS% /resource:src\runtime.sha256,runtime-root /resource:bridge\home_regions.tsv,home-regions /resource:bridge\review.py,review.py /resource:bridge\runtime_probe.py,runtime-probe"
set "OPTS=%OPTS% /resource:src\English.tsv,english /resource:bridge\notify.py,notify.py"
"%CSC%" %OPTS% /target:winexe /out:build\CapacityWatch.exe /main:CapacityWatch.Program src\*.cs || goto :failed
if /i not "%~1"=="tests" goto :done
"%CSC%" %OPTS% /target:exe /out:build\Checks.exe /main:CapacityWatch.Tests src\*.cs tests\*.cs || goto :failed
"%CSC%" %OPTS% /target:exe /out:build\LocalChecks.exe /main:CapacityWatch.LocalChecks src\*.cs tests\*.cs || goto :failed
"%CSC%" %OPTS% /target:exe /out:build\StabilityChecks.exe /main:CapacityWatch.StabilityChecks src\*.cs tests\*.cs || goto :failed
:done
echo Built build\CapacityWatch.exe
popd
exit /b 0
:failed
popd
:failedWithoutPush
exit /b 1
