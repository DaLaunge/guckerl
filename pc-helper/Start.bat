@echo off
cd /d "%~dp0"
rem every Guckerl Helper that is still running (from any folder) is closed first: restart, and no locked file when rebuilding
taskkill /f /im GuckerlHelper.exe >nul 2>&1
ping -n 2 127.0.0.1 >nul
fc /b "Quellcode\Version.cs" "GuckerlHelper.built.cs" >nul 2>&1
if errorlevel 1 goto build
if exist "GuckerlHelper.exe" goto run
:build
echo Guckerl Helper wird erstellt (beim ersten Start und nach einem Update). Das dauert einige Sekunden ...
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto nocsc
"%CSC%" /nologo /target:winexe /win32icon:Quellcode\guckerl.ico /nowarn:649 /out:GuckerlHelper.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Quellcode\GuckerlHelper.cs Quellcode\Version.cs
if errorlevel 1 goto failed
copy /y "Quellcode\Version.cs" "GuckerlHelper.built.cs" >nul
:run
start "" "GuckerlHelper.exe"
exit /b 0
:nocsc
echo Der in Windows enthaltene Compiler wurde nicht gefunden.
pause
exit /b 1
:failed
echo Das Erstellen ist fehlgeschlagen.
echo Falls Guckerl Helper noch laeuft: Im Fenster auf "Programm beenden" klicken und Start.bat erneut doppelklicken.
pause
exit /b 1
