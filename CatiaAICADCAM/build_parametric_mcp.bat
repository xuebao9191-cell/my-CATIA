@echo off
chcp 65001 >nul
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [错误] 未找到 .NET Framework 4.0 编译器 csc.exe
    exit /b 1
)

echo 正在编译 CatiaParametricMcp.exe (双模 MCP Server: stdio + Streamable HTTP) ...
"%CSC%" /nologo /define:PARAMETRIC_MCP /target:exe /optimize+ ^
  /out:"%~dp0CatiaParametricMcp.exe" ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:Microsoft.VisualBasic.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  /reference:System.Web.Extensions.dll ^
  "%~dp0src\Models.cs" ^
  "%~dp0src\mcp\ClientConfig.cs" ^
  "%~dp0src\FeatureRules.cs" ^
  "%~dp0src\ParameterTable.cs" ^
  "%~dp0src\CatiaCadEngine.cs" ^
  "%~dp0src\WingSurfaceEngine.cs" ^
  "%~dp0src\SurfaceFeatures.cs" ^
  "%~dp0src\SurfaceWorkflowPlan.cs" ^
  "%~dp0src\SurfaceWorkflowEngine.cs" ^
  "%~dp0src\CamToolpathEngine.cs" ^
  "%~dp0src\CatiaCamEngine.cs" ^
  "%~dp0src\GCodePostProcessor.cs" ^
  "%~dp0src\PipelineRunner.cs" ^
  "%~dp0src\mcp\CatiaMeasurements.cs" ^
  "%~dp0src\mcp\ParametricTools.cs" ^
  "%~dp0src\mcp\NativePart.cs" ^
  "%~dp0src\PlanPreview.cs" ^
  "%~dp0src\mcp\PartImages.cs" ^
  "%~dp0src\mcp\CatiaMcpServer.cs"

if errorlevel 1 (
    echo [编译失败] 请检查上方错误信息。
    exit /b 1
)

echo [编译成功] 已生成: %~dp0CatiaParametricMcp.exe
