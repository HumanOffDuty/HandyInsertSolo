@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Windows .NET Framework compiler not found.
    goto failed
)
if not exist "obj\" mkdir "obj" || goto failed
set "FLAGS=/nologo /codepage:65001 /warnaserror+"
set "CORE=src\SoloSettings.cs src\KeyHold.cs src\KeyDetection.cs"
set "UI=/win32icon:src\Insert.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll src\ShortcutInput.cs src\MainForm.cs"

if /i "%~1"=="traytest" goto traytest
"%CSC%" %FLAGS% /target:exe /out:obj\FakeTests.exe %CORE% Tests\FakeTests.cs || goto failed
"obj\FakeTests.exe" || goto failed
if /i "%~1"=="test" goto done

"%CSC%" %FLAGS% /optimize+ /platform:anycpu /target:winexe /out:obj\HandyInsertSolo.exe %CORE% %UI% src\Program.cs src\WindowsInput.cs || goto failed
move /y "obj\HandyInsertSolo.exe" "HandyInsertSolo.next.exe" >nul || goto failed
if /i "%~1"=="stage" (
    echo Staged the update. Exit the running app, then use Start-HandyInsertSolo.cmd.
    goto done
)
move /y "HandyInsertSolo.next.exe" "HandyInsertSolo.exe" >nul || goto failed
echo Built HandyInsertSolo.exe. The app was not started.
goto done

:traytest
"%CSC%" %FLAGS% /target:exe /out:obj\TrayTests.exe %CORE% %UI% Tests\TrayTests.cs || goto failed
"obj\TrayTests.exe" || goto failed

:done
popd
exit /b 0
:failed
popd
exit /b 1
