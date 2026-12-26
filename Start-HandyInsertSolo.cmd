@echo off
setlocal
set "APP=%~dp0HandyInsertSolo\HandyInsertSolo.exe"
set "NEXT=%~dp0HandyInsertSolo\HandyInsertSolo.next.exe"
if exist "%NEXT%" (
    move /y "%NEXT%" "%APP%" >nul
    if errorlevel 1 (
        echo Could not apply the update. Exit Handy Insert Solo from the tray and try again.
        goto failed
    )
)
if not exist "%APP%" (
    call "%~dp0HandyInsertSolo\Build.cmd"
    if errorlevel 1 goto failed
)
start "" /D "%~dp0HandyInsertSolo" "%APP%"
if not errorlevel 1 exit /b 0
:failed
echo Could not start Handy Insert Solo. Check the README.
pause
exit /b 1
