@echo off
rem Builds SnapMeasure.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
rem No SDK, no admin rights, no installer needed.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (echo C# compiler not found & exit /b 1)

set REFS=/r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll

rem Windows 10/11 built-in PDF renderer and text recognition (no SDK needed: the metadata ships with Windows)
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%FW%\System.Runtime.WindowsRuntime.dll" set FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
set WM=%WINDIR%\System32\WinMetadata
set REFS=%REFS% /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll"
set REFS=%REFS% /r:"%WM%\Windows.Foundation.winmd" /r:"%WM%\Windows.Data.winmd" /r:"%WM%\Windows.Storage.winmd"
set REFS=%REFS% /r:"%WM%\Windows.Graphics.winmd" /r:"%WM%\Windows.Media.winmd" /r:"%WM%\Windows.Globalization.winmd" /r:"%WM%\Windows.ApplicationModel.winmd"
set OPTS=/nologo /target:winexe /optimize+ /highentropyva+ /platform:anycpu /codepage:65001 /win32manifest:app.manifest
rem "build.cmd test" builds SnapMeasure.test.exe with the self-test (SnapMeasure.test.exe --selftest <folder>); SnapMeasure.exe, the one that is released, never holds it
set OUT=SnapMeasure.exe
if /i "%~1"=="test" (set OPTS=%OPTS% /define:SELFTEST& set OUT=SnapMeasure.test.exe)
rem user-interface translations (lang\<code>.txt)
set OPTS=%OPTS% /resource:lang\ko.txt,SnapMeasure.ko.txt /resource:lang\ja.txt,SnapMeasure.ja.txt /resource:lang\es.txt,SnapMeasure.es.txt /resource:lang\zh.txt,SnapMeasure.zh.txt

if not exist app.ico (
  "%CSC%" %OPTS% %REFS% /out:%OUT% src\*.cs || exit /b 1
  .\%OUT% --write-icon app.ico
)
"%CSC%" %OPTS% /win32icon:app.ico %REFS% /out:%OUT% src\*.cs || exit /b 1
echo Built %CD%\%OUT%
