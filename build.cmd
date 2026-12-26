@echo off
rem Builds DotClean.exe with the C# compiler included in Windows.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /warn:4 /target:winexe /platform:x64 /win32manifest:app.manifest /win32icon:DotClean.ico /resource:DotClean.ico /out:DotClean.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll DotClean.cs
exit /b %ERRORLEVEL%
