@echo off
setlocal
cd /d "%~dp0"
set "compiler=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" set "compiler=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%compiler%" (
    echo The .NET Framework C# compiler was not found.
    exit /b 1
)
"%compiler%" /nologo /target:winexe /optimize+ /codepage:65001 /out:Fyberrange.exe /win32icon:assets\Fyberrange.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ArrangeTool.cs Cleanup.cs RecycleBin.cs ArrangementHistory.cs FolderProtection.cs
exit /b %ERRORLEVEL%
