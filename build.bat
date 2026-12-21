@echo off
rem Builds dl.exe and Tests.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
rem aria2c.exe has to be in the "aria2" folder (GitHub Actions downloads it there); it is copied next to dl.exe.
rem Output goes to the "build" folder.
rem   build.bat        build
rem   build.bat test   build and run the tests
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist build mkdir build
set "REFS=/r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll"

echo Building dl.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /out:build\dl.exe /win32icon:src\dl.ico /win32manifest:src\dl.manifest %REFS% src\*.cs
if errorlevel 1 exit /b 1

echo Building Tests.exe ...
"%CSC%" /nologo /target:exe /out:build\Tests.exe /r:build\dl.exe %REFS% tests\*.cs
if errorlevel 1 exit /b 1

if exist aria2\aria2c.exe (
  copy /y aria2\aria2c.exe build\ >nul
) else (
  echo aria2\aria2c.exe is missing - dl.exe needs it next to it. Get aria2-1.37.0-win-64bit-build1.zip from https://github.com/aria2/aria2/releases
)

if /i "%~1"=="test" (
  echo Running tests ...
  build\Tests.exe
  if errorlevel 1 exit /b 1
)
echo Done - see the build folder.
