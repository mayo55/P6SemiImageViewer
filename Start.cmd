@echo off
setlocal
set "APP=%~dp0P6SemiImageViewer\bin\Release\P6SemiImageViewer.exe"
if not exist "%APP%" (
    call "%~dp0Build.cmd"
    if errorlevel 1 (
        pause
        exit /b 1
    )
)
start "" "%APP%" %*
