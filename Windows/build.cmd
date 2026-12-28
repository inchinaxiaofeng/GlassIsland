@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem Build with the .NET Framework compiler when PowerShell scripts are disabled.
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%fx%\csc.exe" (
    echo Install .NET Framework 4.8 first.
    exit /b 1
)
pushd "%~dp0" || exit /b 1
set "out=..\.build"
if not exist "%out%\" mkdir "%out%"
set "options=/nologo /optimize+ /codepage:65001 /langversion:5 /target:winexe /win32icon:Island.ico /win32manifest:app.manifest"
"%fx%\csc.exe" %options% /main:ClawdIsland.Program /out:"%out%\ClawdIsland.exe" ^
    /resource:TeamMail.py,TeamMail.py ^
    /r:"%fx%\WPF\PresentationCore.dll" /r:"%fx%\WPF\PresentationFramework.dll" /r:"%fx%\WPF\WindowsBase.dll" ^
    /r:"%fx%\WPF\UIAutomationClient.dll" /r:"%fx%\WPF\UIAutomationTypes.dll" ^
    /resource:Assets\claude.png,Agents.claude.png /resource:Assets\codex.png,Agents.codex.png ^
    /resource:Assets\antigravity.png,Agents.antigravity.png ^
    /r:System.Xaml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll *.cs
if errorlevel 1 goto failed
"%fx%\csc.exe" %options% /out:"%out%\ClawdIsland-Setup.exe" /resource:"%out%\ClawdIsland.exe",ClawdIsland.exe ^
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll Setup\Setup.cs
if errorlevel 1 goto failed
echo Built %CD%\%out%\ClawdIsland-Setup.exe
popd
exit /b 0
:failed
popd
exit /b 1
