@echo off
cd /d "%~dp0"
if exist "GuckerlHelper.exe" goto run
echo Guckerl Helper wird einmalig erstellt. Das dauert einige Sekunden ...
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto nocsc
"%CSC%" /nologo /target:winexe /win32icon:Quellcode\guckerl.ico /out:GuckerlHelper.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Quellcode\GuckerlHelper.cs
if errorlevel 1 goto failed
:run
start "" "GuckerlHelper.exe"
exit /b 0
:nocsc
echo Der in Windows enthaltene Compiler wurde nicht gefunden.
pause
exit /b 1
:failed
echo Das Erstellen ist fehlgeschlagen.
pause
exit /b 1
