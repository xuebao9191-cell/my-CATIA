@echo off
chcp 65001 >nul
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [错误] 未找到 .NET Framework 4.0 编译器 csc.exe
    pause
    exit /b 1
)

echo 正在编译 CatiaAICADCAM v2.0 ...
set ICON_ARG=
if exist "%~dp0assets\thanos_icon.ico" set ICON_ARG=/win32icon:"%~dp0assets\thanos_icon.ico"
"%CSC%" /nologo /target:winexe /optimize+ %ICON_ARG% ^
  /out:"%~dp0CatiaAICADCAM.exe" ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  /reference:System.Web.Extensions.dll ^
  "%~dp0src\Models.cs" ^
  "%~dp0src\PromptAndAiClient.cs" ^
  "%~dp0src\LocalTextParser.cs" ^
  "%~dp0src\LocalImageAndDxfEngine.cs" ^
  "%~dp0src\CatiaCadEngine.cs" ^
  "%~dp0src\CamToolpathEngine.cs" ^
  "%~dp0src\CatiaCamEngine.cs" ^
  "%~dp0src\GCodePostProcessor.cs" ^
  "%~dp0src\PipelineRunner.cs" ^
  "%~dp0src\FeatureEditorDialog.cs" ^
  "%~dp0src\MainForm.cs" ^
  "%~dp0src\Program.cs"

if errorlevel 1 (
    echo [编译失败] 请检查上方错误信息。
    pause
    exit /b 1
)

echo [编译成功] 已生成: %~dp0CatiaAICADCAM.exe
call "%~dp0build_mcp.bat"
