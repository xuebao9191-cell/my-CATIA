# 更新日志（CHANGELOG）

记录本仓库（尤其是 `CatiaAICADCAM` 桌面软件与 `CatiaMcpServer` MCP 服务）每一次推送的功能新增、问题修复与实机验证情况。

---

## v2.1.0（2026-12-26）— 新增全平台通用 CATIA V5 双模 MCP Server
### 新增功能
- **新增零依赖原生 MCP Server**（`CatiaAICADCAM/CatiaMcpServer.exe`，源码 `src/mcp/CatiaMcpServer.cs` & `CatiaMcpTools.cs`）：
  - **双传输协议支持**：默认标准 **MCP `stdio`**（JSON-RPC 2.0，UTF-8 无 BOM + 专用 STA COM 线程调度），并支持 `--http --port 8765` 启动 **Streamable HTTP（MCP 2025-03-26）** 服务（`/mcp`、`/health`、CORS）。
  - **内置 8 个 CATIA V5 MCP 工具**：`catia_status`、`catia_build_part`、`catia_build_from_text`、`catia_build_from_image_or_dxf`、`catia_generate_cam_and_gcode`、`catia_measure_part`、`catia_export_cad`（导出 STEP/STL/IGES）、`catia_run_catscript`（任意自定义 CATScript 执行）。
- **新增全平台接入模板与指南**：
  - `CatiaAICADCAM/MCP_GUIDE.md`：涵盖 Antigravity、Claude Desktop/Code、Gemini CLI、OpenAI Codex/GPT、以及通过 Cherry Studio / Trae / Cursor 统一接入 **豆包、DeepSeek、DSH、Gemini、GPT、Claude** 的详细步骤。
  - `CatiaAICADCAM/mcp_configs/`：`mcp_universal_stdio.json`、`mcp_universal_http.json`、`codex_config.toml`。
  - `CatiaAICADCAM/启动MCP_HTTP服务.bat` 与 `build_mcp.bat`（并集成到 `build.bat` 一键双端编译）。
- **代码架构重构**：抽离公共管线模块 `src/PipelineRunner.cs`，让桌面端与 MCP 端共用同一套经过验证的 CATIA V5 CAD/CAM 引擎。

### 修复与优化
- 修复 `LocalTextParser.cs` 中当中文描述出现逗号分隔修饰语（如 `圆周均布6个直径8通孔，分度圆68`）时误拆为两组孔阵列的问题，自动合并修饰子句。

### 实机验证（CATIA V5R20）
- 通过真实 MCP `stdio` JSON-RPC 2.0 连续调用 `initialize` → `tools/list` → `catia_status` → `catia_build_from_text` → `catia_measure_part`（体积 `98,825.87 mm³` / 表面积 `20,424.28 mm²`）→ `catia_export_cad`（导出 `Local_Flange.stp`，`30,072 bytes`），全部一次通过。
- 通过 `Streamable HTTP` 模式（`--http`）实测 `GET /health`、`POST /mcp`（`initialize` & `tools/list`）返回 `200 OK`。

---

## v2.0.1（2026-12-24）
### 新增与调整
- 将灭霸金边圆角高清多分辨率图标 `CatiaAICADCAM/assets/thanos_icon.ico` 纳入仓库管理（从 `.gitignore` 移除忽略规则）。
- 新增 `CatiaAICADCAM/创建桌面快捷方式.bat`：在任意 Windows 电脑拉取仓库后，双击即可一键在桌面生成带自定义图标的快捷方式。
- 新增本更新日志文件 `CHANGELOG.md`，后续每次推送均同步记录详细更新说明。

---

## v2.0.0（2026-12-24）— 纯本地离线优先重大升级
### 新增功能
- **彻底解耦建模与加工**：新增独立绿色主按钮 **「▶ 仅生成 3D 零件 (.CATPart)」**（极速纯建模，不生成 `.CATProcess` 刀路与 G 代码），将加工与 G 代码拆分为独立按钮。
- **本地离线中文描述解析引擎**（`LocalTextParser.cs`）：0 AI、0 API Key、毫秒级将中文机械描述（底板、法兰、阶梯轴、型腔、腰形槽、沉头孔、圆周/矩形阵列孔等）直接转为参数化特征与可选工艺。
- **本地离线图片轮廓/圆孔提取 & DXF 1:1 转 3D 引擎**（`LocalImageAndDxfEngine.cs`）：
  - 2D 平面图/黑白线稿/俯视图：内置 Otsu 自适应阈值二值化 + Moore 边界追踪 + Douglas-Peucker 多边形拟合 + 圆度自动分类，支持实时红/绿/橙叠加预览并一键拉伸生成 3D 实体。
  - DXF 图纸导入：纯本地解析 `LWPOLYLINE` / `LINE` / `CIRCLE`，1:1 零误差转 3D 零件。
- **可视化「特征积木」编辑器**（`FeatureEditorDialog.cs`）：支持可视化增删改排任意 3D 特征，无需手写 JSON。
- **AI 助手退居独立可选标签页**：保留 DeepSeek API / 视觉兼容接口 / 免 Key 网页提示词，平时画普通零件完全不打扰。

### 实机验证（CATIA V5R20）
- 离线中文描述（底板 + 腰形槽 + 四角沉头孔）纯 3D 生成通过，实测体积 `114,506.56 mm³`。
- 离线 2D 垫片图片自动分离 8 边形外轮廓 + 3 圆孔 + 1 矩形内孔并建模通过，实测体积 `98,430.37 mm³`。
- 离线 DXF 1:1 L 型支架导入建模通过，实测体积 `55,738.05 mm³`（与理论值零误差）。

---

## v1.0.1（2026-12-23）
### 修复与优化
- 修复 WinForms `SplitContainer` 在窗口 `Load` 前设置 `SplitterDistance` 导致左侧栏被截断的问题，将左侧栏默认宽度调整为 `515px` 并支持自由拖拽。
- 优化 `build.bat` 支持自动嵌入 `/win32icon` 程序图标，同步在窗口左上角与任务栏显示自定义图标。

---

## v1.0.0（2026-12-23）— 首个可用版本发布
### 新增功能
- 基于 Windows 自带 `.NET Framework 4.x` 开发的免安装原生桌面软件 `CatiaAICADCAM.exe`（零 Python/Node 依赖）。
- CATIA V5R20 通用参数化 3D 建模引擎（兼容中/英文界面，支持凸台/凹槽/槽/孔系/阵列/回转体及 `.CATScript` 离线宏导出）。
- CATIA V5R20 加工工艺（`.CATProcess`）与原生 APT（`IManufacturingAPTGenerator`）导出引擎。
- 内置 **Fanuc 法兰克** 与 **广数 GSK / 凯恩帝 KND** 铣床/车床后处理器（支持顶面 Z0 / 底面 Z0 一键切换与防撞快移拆分）。
- 内置 3 套实机验证预设（综合铣削安装板、三阶梯车削轴、圆盘法兰盘）及 DeepSeek API / 视觉兼容接口 / 免 Key 网页 AI 三合一接入。
- 添加 `.gitignore` 保护本地 `config.json`（API Key）与 `output/` 目录不误传至公开仓库。
