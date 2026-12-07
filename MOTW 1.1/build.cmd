@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Could not find csc.exe from the .NET Framework 4.x that ships with Windows.
  exit /b 1
)
echo Building MOTW.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /out:MOTW.exe /win32icon:src\MOTW.ico /win32manifest:src\app.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll src\MOTW.cs
if errorlevel 1 (
  echo.
  echo Build FAILED.
  exit /b 1
)
echo Built: %CD%\MOTW.exe
endlocal
