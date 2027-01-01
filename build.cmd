@echo off
setlocal
cd /d "%~dp0"
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "meta=%SystemRoot%\System32\WinMetadata"
if not exist "%fx%\csc.exe" exit /b 2
if not exist out mkdir out
set "notify="
if /i "%~1"=="--island" if exist "%LOCALAPPDATA%\ReWindowUI\ReWindow.exe" set "notify=%LOCALAPPDATA%\ReWindowUI\ReWindow.exe"
if defined notify "%notify%" --island build start ReWindow
set "target=/target:winexe /out:out\ReWindow.exe"
if "%~1"=="--checks" set "target=/target:exe /main:ReWindow.Dock /out:out\Checks.exe tests\*.cs"
"%fx%\csc.exe" /nologo /resource:src\Controls.xaml,Controls.xaml /codepage:65001 /optimize+ /platform:x64 /win32manifest:app.manifest /lib:"%fx%\WPF" ^
 /r:PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Drawing.dll,Microsoft.CSharp.dll,Accessibility.dll,System.Runtime.Serialization.dll ^
 /r:System.Runtime.dll,System.Runtime.InteropServices.WindowsRuntime.dll,System.Runtime.WindowsRuntime.dll,System.Numerics.dll,System.Numerics.Vectors.dll ^
 /lib:"%meta%" /r:Windows.UI.winmd,Windows.Foundation.winmd,Windows.System.winmd,Windows.Graphics.winmd,Windows.Media.winmd %target% src\*.cs
set "status=%errorlevel%"
if defined notify if "%status%"=="0" "%notify%" --island build done ReWindow
if defined notify if not "%status%"=="0" "%notify%" --island build failed ReWindow
exit /b %status%
