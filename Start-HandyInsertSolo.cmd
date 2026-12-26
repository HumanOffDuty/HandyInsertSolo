@echo off
setlocal
set "APP=%~dp0HandyInsertSolo\HandyInsertSolo.exe"
if not exist "%APP%" (
    call "%~dp0HandyInsertSolo\Build.cmd"
    if errorlevel 1 goto failed
)
start "" /D "%~dp0HandyInsertSolo" "%APP%"
if not errorlevel 1 exit /b 0
:failed
echo Could not start Handy Insert Solo. Check HandyInsertSolo\README.md.
pause
exit /b 1
