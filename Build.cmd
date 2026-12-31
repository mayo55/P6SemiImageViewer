@echo off
setlocal
pushd "%~dp0P6SemiImageViewer" || exit /b 1
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo C# compiler not found. Install .NET Framework 4.8.
    goto fail
)
if not exist "bin\Release" mkdir "bin\Release"
"%CSC%" /noconfig /target:winexe /platform:anycpu /optimize+ /out:bin\Release\P6SemiImageViewer.exe @Sources.rsp
if errorlevel 1 goto fail
copy /y App.config bin\Release\P6SemiImageViewer.exe.config >nul || goto fail
echo Running self-tests...
start "" /wait "bin\Release\P6SemiImageViewer.exe" --self-test
if errorlevel 1 goto fail
echo Build and self-tests succeeded.
popd
exit /b 0
:fail
echo Build or self-test failed.
popd
exit /b 1
