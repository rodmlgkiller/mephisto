@echo off
rem Builds Mephisto.exe with the C# compiler that ships with Windows (.NET Framework 4.x). No SDK needed.
setlocal
cd /d "%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" (
  echo No se encuentra csc.exe de .NET Framework 4 ^(64 bits^).
  exit /b 1
)
set "WM=%WINDIR%\System32\WinMetadata"
set "ICON="
if exist "assets\icon.ico" set "ICON=/win32icon:assets\icon.ico"
set "REFS=/r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll"
rem Windows OCR (WinRT) through the metadata that every Windows 10/11 has
set "WINRT=/r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%WM%\Windows.Foundation.winmd" /r:"%WM%\Windows.Graphics.winmd" /r:"%WM%\Windows.Media.winmd" /r:"%WM%\Windows.Globalization.winmd" /r:"%WM%\Windows.Storage.winmd" /r:"%WM%\Windows.Security.winmd""
set "OPTS=/nologo /optimize+ /unsafe /platform:x64 /codepage:65001"

rem names of the templates this build needs, embedded in the exe: it checks them when it opens (Install.cs)
if not exist tools mkdir tools
type nul > tools\templates.lst
if exist assets\ui for /r assets\ui %%f in (*.png) do @>>tools\templates.lst echo(%%~nf
set "RES=/resource:tools\templates.lst,templates.lst"

"%FW%\csc.exe" %OPTS% /target:winexe /out:Mephisto.exe %ICON% %RES% %REFS% %WINRT% src\*.cs
if errorlevel 1 goto fail
rem console build of the same code for diagnostics (--cap, --find, --scan, --ocr ...)
"%FW%\csc.exe" %OPTS% /target:exe /out:tools\mcli.exe %RES% %REFS% %WINRT% src\*.cs
if errorlevel 1 goto fail
echo Built Mephisto.exe and tools\mcli.exe
exit /b 0
:fail
echo.
echo BUILD FAILED
exit /b 1
