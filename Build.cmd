@echo off
setlocal
set "DIR=%~dp0"
set "SRC=%DIR%src\"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "WPF=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF"

if not exist "%CSC%" (
    echo ERROR: .NET Framework 4.x C# compiler not found at %CSC%
    exit /b 1
)

"%CSC%" /nologo /utf8output /target:winexe /platform:x64 /optimize+ ^
    /out:"%DIR%Dag.exe" ^
    /win32icon:"%SRC%dag.ico" ^
    /r:System.dll ^
    /r:System.Core.dll ^
    /r:System.Drawing.dll ^
    /r:System.Net.Http.dll ^
    /r:System.Security.dll ^
    /r:System.Web.Extensions.dll ^
    /r:System.Xaml.dll ^
    /r:"%WPF%\WindowsBase.dll" ^
    /r:"%WPF%\PresentationCore.dll" ^
    /r:"%WPF%\PresentationFramework.dll" ^
    /r:"%WPF%\UIAutomationClient.dll" ^
    /r:"%WPF%\UIAutomationTypes.dll" ^
    "%SRC%Localization.cs" ^
    "%SRC%Config.cs" ^
    "%SRC%PerformanceProfile.cs" ^
    "%SRC%LatencyTrace.cs" ^
    "%SRC%MemoryStore.cs" ^
    "%SRC%SkillLearner.cs" ^
    "%SRC%FastReflexRouter.cs" ^
    "%SRC%ScreenCapture.cs" ^
    "%SRC%UiTreeInspector.cs" ^
    "%SRC%LocalTools.cs" ^
    "%SRC%WebResearchTool.cs" ^
    "%SRC%DesktopExecutor.cs" ^
    "%SRC%VoiceEngine.cs" ^
    "%SRC%OverlayWindow.cs" ^
    "%SRC%ApiClient.cs" ^
    "%SRC%AgentOrchestrator.cs" ^
    "%SRC%BottomBarWindow.cs" ^
    "%SRC%Tests.cs" ^
    "%SRC%Program.cs"

if errorlevel 1 exit /b %errorlevel%

if not exist "%DIR%ui_assets" mkdir "%DIR%ui_assets"
copy /Y "%SRC%ui_assets\*.png" "%DIR%ui_assets\" >nul

echo Built: %DIR%Dag.exe
exit /b 0
