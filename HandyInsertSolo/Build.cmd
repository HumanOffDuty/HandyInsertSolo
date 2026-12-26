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
"%CSC%" /nologo /codepage:65001 /warnaserror+ /target:exe /out:Tests\FakeTests.exe InsertHold.cs Tests\FakeTests.cs
if errorlevel 1 goto failed
"Tests\FakeTests.exe"
set "RESULT=%ERRORLEVEL%"
del /q "Tests\FakeTests.exe"
if not "%RESULT%"=="0" goto failed
if /i "%~1"=="test" goto done
"%CSC%" /nologo /codepage:65001 /warnaserror+ /optimize+ /platform:anycpu /target:winexe /out:HandyInsertSolo.exe /win32icon:Insert.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll InsertHold.cs WindowsInput.cs MainForm.cs
if errorlevel 1 goto failed
echo Built HandyInsertSolo.exe. The app was not started.
goto done
:traytest
if exist "Tests\TrayTests.exe" (
    echo Tests\TrayTests.exe already exists. Leaving it untouched.
    goto failed
)
"%CSC%" /nologo /codepage:65001 /warnaserror+ /target:exe /main:HandyInsertSolo.TrayTests /win32icon:Insert.ico /out:Tests\TrayTests.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll InsertHold.cs MainForm.cs Tests\TrayTests.cs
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
