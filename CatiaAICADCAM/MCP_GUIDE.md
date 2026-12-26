# CATIA V5 通用 MCP Server 接入指南（全平台模型通用）

`CatiaMcpServer.exe` 是一个**零外部依赖、免装 Python/Node.js** 的 Windows 原生双模 MCP Server，支持 **CATIA V5 全系列（V5R19 ~ V5-6R2024）**。

- **模式 1（默认，`stdio` 本地协议）**：直接运行 `CatiaMcpServer.exe`，适配所有桌面 AI 客户端和 CLI。
- **模式 2（`Streamable HTTP`，MCP 2025-03-26）**：双击 `启动MCP_HTTP服务.bat`（或运行 `CatiaMcpServer.exe --http --port 8765`），暴露端点 `http://127.0.0.1:8765/mcp`（含 `/health` 健康检查与 CORS）。

---

## 一、 已暴露的 8 个 CATIA V5 MCP 工具

| 工具名 | 功能 |
| :--- | :--- |
| `catia_status` | 检测/启动 CATIA V5，返回版本号和已打开文档列表 |
| `catia_build_part` | 根据参数化 JSON **仅生成可编辑 3D 零件（`.CATPart`）**，返回实测体积（不算刀路） |
| `catia_build_from_text` | 用本地中文引擎直接一句话生成 3D 零件（可选是否附带加工） |
| `catia_build_from_image_or_dxf` | 读取本地 2D 图片或 `.dxf` 图纸离线提取轮廓与圆孔并转 3D 零件 |
| `catia_generate_cam_and_gcode` | 生成 `.CATProcess`、导出 `.aptsource` 并输出 **Fanuc / 广数 GSK** G 代码 |
| `catia_measure_part` | 测量当前活动零件的体积（`mm³`）、表面积（`mm²`）与特征树清单 |
| `catia_export_cad` | 一键导出当前零件为 `.stp` / `.stl` / `.igs` |
| `catia_run_catscript` | 直接在 CATIA 内部执行任意自定义 VBScript/CATScript（放样、扫掠、加强筋、装配等） |

---

## 二、 各大 AI 平台接入方法

> 请将下方路径中的 `你的目录` 替换为你本机实际存放 `CatiaMcpServer.exe` 的路径（例如 `C:\\Users\\15207\\.gemini\\antigravity\\scratch\\my-CATIA\\CatiaAICADCAM\\CatiaMcpServer.exe`）。

### 1. Antigravity（已自动为你配置好）
配置文件路径：`~/.gemini/config/mcp_config.json`（Windows：`C:\Users\你的用户名\.gemini\config\mcp_config.json`）
```json
{
  "mcpServers": {
    "catia-v5": {
      "command": "C:\\Users\\15207\\.gemini\\antigravity\\scratch\\my-CATIA\\CatiaAICADCAM\\CatiaMcpServer.exe",
      "args": []
    }
  }
}
```
> 在 Antigravity 右上角 `... → MCP Servers` 中即可查看并刷新已加载的 `catia-v5` 工具。

### 2. Claude Desktop / Claude Code
- **Claude Desktop**：编辑 `%APPDATA%\Claude\claude_desktop_config.json`，粘贴 `mcp_configs/mcp_universal_stdio.json` 内容，重启 Claude Desktop。
- **Claude Code**：在终端执行：
  ```bash
  claude mcp add catia-v5 -- "C:\Users\15207\.gemini\antigravity\scratch\my-CATIA\CatiaAICADCAM\CatiaMcpServer.exe"
  ```

### 3. Gemini CLI
编辑 `~/.gemini/settings.json`，加入 `mcpServers`：
```json
{
  "mcpServers": {
    "catia-v5": {
      "command": "C:\\Users\\15207\\.gemini\\antigravity\\scratch\\my-CATIA\\CatiaAICADCAM\\CatiaMcpServer.exe"
    }
  }
}
```

### 4. GPT（OpenAI Codex CLI / 支持 MCP 的桌面端）
- **OpenAI Codex CLI**：将 `mcp_configs/codex_config.toml` 的内容添加到 `~/.codex/config.toml`。
- **支持远程/本地 HTTP MCP 的客户端**：先双击 `启动MCP_HTTP服务.bat`，填入端点 `http://127.0.0.1:8765/mcp`。

### 5. 豆包 / DeepSeek / DSH / 通义千问 / GPT / Gemini / Claude 全模型统一接入（最推荐！）
> **说明**：纯浏览器打开的云端网页（如豆包网页版、DeepSeek 网页版、ChatGPT 网页版）受浏览器安全沙箱限制，无法直接访问你电脑本地的 `127.0.0.1` 或本地 EXE。

要让 **豆包（火山引擎）、DeepSeek、DSH、Gemini、GPT、Claude** 全部直接驱动你本机的 CATIA V5，最省心的方法是使用任一支持本地 MCP 的桌面聚合客户端：
- **Cherry Studio（开源免费，强烈推荐）**：
  1. 在模型服务商里启用 **豆包 / DeepSeek / Gemini / OpenAI / Claude / 自定义兼容服务（如 DSH）**；
  2. 打开 `设置 → MCP 服务器 → 添加服务器`：
     - 类型选 **`STDIO`**，命令填 `CatiaMcpServer.exe` 的完整路径；
     - 或先运行 `启动MCP_HTTP服务.bat`，类型选 **`Streamable HTTP`**，URL 填 `http://127.0.0.1:8765/mcp`；
  3. 聊天窗口勾选启用 `catia-v5` MCP，即可直接发文字或上传工程图纸让**任意模型**实时操控本机 CATIA V5！
- **Cursor / Windsurf / Trae（字节跳动出品，原生集成豆包与 DeepSeek）/ Cline**：均直接支持粘贴 `mcp_configs/mcp_universal_stdio.json` 或 `mcp_universal_http.json`。
