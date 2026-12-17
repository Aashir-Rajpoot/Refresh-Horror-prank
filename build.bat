@echo off
cd /d "%~dp0"
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%F%\csc.exe" set F=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
"%F%\csc.exe" /nologo /target:winexe /optimize+ /out:HorrorPrank.exe /r:"%F%\WPF\UIAutomationClient.dll" /r:"%F%\WPF\UIAutomationTypes.dll" /r:"%F%\WPF\WindowsBase.dll" HorrorPrank.cs
if errorlevel 1 (pause) else (start "" HorrorPrank.exe)
