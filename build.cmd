@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FRAME=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=%FRAME%\csc.exe"
if not exist "%CSC%" (
    echo Requires 64-bit Windows with .NET Framework 4.8.
    exit /b 1
)
if not exist build mkdir build
if not exist build\bridge mkdir build\bridge
"%CSC%" /nologo /warnaserror+ /codepage:65001 /out:build\IconBuilder.exe /r:System.Drawing.dll tools\Icon.cs || exit /b 1
build\IconBuilder.exe build\app.ico || exit /b 1
for %%F in (probe.py diagnose.py home_regions.tsv grant.py readiness.py one_shot.py review.py notify.py requirements-win-py312.lock) do (
    copy /y /b bridge\%%F build\bridge\%%F >nul || exit /b 1
)
set "OPTS=/nologo /platform:x64 /optimize+ /warnaserror+ /codepage:65001 /utf8output /lib:%FRAME%\WPF /r:WindowsBase.dll,PresentationFramework.dll,PresentationCore.dll,System.Xaml.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Web.Extensions.dll /resource:src\Shell.xaml,shell.xaml /resource:bridge\requirements-win-py312.lock,dependencies /resource:bridge\probe.py,probe.py /resource:bridge\diagnose.py,diagnose.py /resource:bridge\grant.py,grant.py /resource:bridge\readiness.py,readiness.py /resource:bridge\one_shot.py,one_shot.py /win32icon:build\app.ico /win32manifest:app.manifest"
set "OPTS=%OPTS% /resource:src\runtime.sha256,runtime-root /resource:bridge\home_regions.tsv,home-regions /resource:bridge\review.py,review.py /resource:bridge\runtime_probe.py,runtime-probe"
set "OPTS=%OPTS% /resource:src\English.tsv,english /resource:bridge\notify.py,notify.py"
"%CSC%" %OPTS% /target:winexe /out:build\CapacityWatch.exe /main:CapacityWatch.Program src\*.cs || exit /b 1
echo Built build\CapacityWatch.exe
if /i "%~1"=="tests" (
    "%CSC%" %OPTS% /target:exe /out:build\Checks.exe /main:CapacityWatch.Tests src\*.cs tests\*.cs || exit /b 1
)
popd
exit /b 0
