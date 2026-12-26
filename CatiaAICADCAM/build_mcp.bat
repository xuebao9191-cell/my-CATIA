@echo off
chcp 65001 >nul
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [错误] 未找到 .NET Framework 4.0 编译器 csc.exe
    pause
    exit /b 1
)

echo 正在编译 CatiaMcpServer.exe (双模 MCP Server: stdio + Streamable HTTP) ...
"%CSC%" /nologo /target:exe /optimize+ ^
  /out:"%~dp0CatiaMcpServer.exe" ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  /reference:System.Web.Extensions.dll ^
  "%~dp0src\Models.cs" ^
  "%~dp0src\LocalTextParser.cs" ^
  "%~dp0src\LocalImageAndDxfEngine.cs" ^
  "%~dp0src\CatiaCadEngine.cs" ^
  "%~dp0src\CamToolpathEngine.cs" ^
  "%~dp0src\CatiaCamEngine.cs" ^
  "%~dp0src\GCodePostProcessor.cs" ^
  "%~dp0src\PipelineRunner.cs" ^
  "%~dp0src\mcp\CatiaMcpTools.cs" ^
  "%~dp0src\mcp\CatiaMcpServer.cs"

if errorlevel 1 (
    echo [编译失败] 请检查上方错误信息。
    pause
    exit /b 1
)

echo [编译成功] 已生成: %~dp0CatiaMcpServer.exe
