@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Windows .NET Framework compiler not found.
    goto failed
)
if /i "%~1"=="traytest" goto traytest
if exist "Tests\FakeTests.exe" (
    echo Tests\FakeTests.exe already exists. Leaving it untouched.
    goto failed
)
"%CSC%" /nologo /codepage:65001 /warnaserror+ /target:exe /out:Tests\FakeTests.exe SoloSettings.cs InsertHold.cs KeyDetection.cs Tests\FakeTests.cs
if errorlevel 1 goto failed
"Tests\FakeTests.exe"
set "RESULT=%ERRORLEVEL%"
del /q "Tests\FakeTests.exe"
if not "%RESULT%"=="0" goto failed
if /i "%~1"=="test" goto done
if not exist "obj\" mkdir "obj" || goto failed
"%CSC%" /nologo /codepage:65001 /warnaserror+ /optimize+ /platform:anycpu /target:winexe /out:obj\HandyInsertSolo.exe /win32icon:Insert.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll SoloSettings.cs InsertHold.cs KeyDetection.cs WindowsInput.cs MainForm.cs
if errorlevel 1 goto failed
move /y "obj\HandyInsertSolo.exe" "HandyInsertSolo.next.exe" >nul || goto failed
if /i "%~1"=="stage" (
    echo Staged the update. Exit the running app, then use Start-HandyInsertSolo.cmd.
    goto done
)
move /y "HandyInsertSolo.next.exe" "HandyInsertSolo.exe" >nul || goto failed
echo Built HandyInsertSolo.exe. The app was not started.
goto done
:traytest
if exist "Tests\TrayTests.exe" (
    echo Tests\TrayTests.exe already exists. Leaving it untouched.
    goto failed
)
"%CSC%" /nologo /codepage:65001 /warnaserror+ /target:exe /main:HandyInsertSolo.TrayTests /win32icon:Insert.ico /out:Tests\TrayTests.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll SoloSettings.cs InsertHold.cs KeyDetection.cs MainForm.cs Tests\TrayTests.cs
if errorlevel 1 goto failed
"Tests\TrayTests.exe"
set "RESULT=%ERRORLEVEL%"
del /q "Tests\TrayTests.exe"
if not "%RESULT%"=="0" goto failed
:done
popd
exit /b 0
:failed
popd
exit /b 1
