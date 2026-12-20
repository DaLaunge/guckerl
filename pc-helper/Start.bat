@echo off
cd /d "%~dp0"
rem every Guckerl Helper that is still running (any version, from any folder) is closed first: restart, and no locked file when rebuilding
taskkill /f /im GuckerlHelper* >nul 2>&1
ping -n 2 127.0.0.1 >nul
rem the version number is in the name of the program, so that it is always clear which file is open
set "GH_VER=Entwicklung"
for /f "tokens=5 delims==; " %%v in ('findstr /c:"public const string Version" "Quellcode\Version.cs"') do set "GH_VER=%%~v"
set "GH_EXE=GuckerlHelper-%GH_VER%.exe"
fc /b "Quellcode\Version.cs" "GuckerlHelper.built.cs" >nul 2>&1
if errorlevel 1 goto build
if exist "%GH_EXE%" goto run
:build
echo Guckerl Helper %GH_VER% wird erstellt (beim ersten Start und nach einem Update). Das dauert einige Sekunden ...
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto nocsc
"%CSC%" /nologo /target:winexe /win32icon:Quellcode\guckerl.ico /nowarn:649 /out:"%GH_EXE%" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.FileSystem.dll Quellcode\GuckerlHelper.cs Quellcode\Version.cs
if errorlevel 1 goto failed
copy /y "Quellcode\Version.cs" "GuckerlHelper.built.cs" >nul
rem older versions of the program in this folder are removed, only the current one stays
for %%f in (GuckerlHelper-*.exe GuckerlHelper.exe) do if /i not "%%f"=="%GH_EXE%" del /q "%%f" >nul 2>&1
:run
start "" "%GH_EXE%"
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
