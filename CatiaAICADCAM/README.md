# CatiaAICADCAM v2.1 — CATIA V5 离线建模 · 图片/DXF转3D · 加工G代码 · 通用 MCP Server

## 参数化 MCP

新增 [参数化 MCP](PARAMETRIC_MCP.md)，可读写原生尺寸、校验参数表、在副本改参并比较测量结果。提供离线轮廓图和 CATIA 实际视图。先运行 `build.bat` 从源码编译三个程序，或用 `build_parametric_mcp.bat` 单独生成 `CatiaParametricMcp.exe`。旧版二进制文件不含这些更改。

- `.\CatiaParametricMcp.exe --print-config codex` 或 `--print-config json` 按本机目录生成配置。
- `uv run examples/mcp_client.py --set tip_span=6300` 可离线查看机翼轮廓。
- 通用 MCP 的任意脚本默认关闭，HTTP 限本机。新建零件会检查同名输出。详情见 [MCP 接入指南](MCP_GUIDE.md)。

## 桌面应用

面向 **CATIA V5 全系列（V5R19 ~ V5-6R2024，兼容中/英文界面）** 的零依赖 Windows 原生工具套件：
- **桌面端**（`CatiaAICADCAM.exe`）：无需 AI、无需 API Key、断网即可独立完成日常 3D 建模与数控编程。
- **MCP 服务端**（`CatiaMcpServer.exe`）：双模标准 MCP Server（`stdio` + `Streamable HTTP`），可直接接入 **Antigravity、Claude、Gemini、GPT、以及通过 Cherry Studio / Trae / Cursor 使用的豆包、DeepSeek、DSH** 等任意大模型，详见 [**MCP 全平台接入指南 (MCP_GUIDE.md)**](MCP_GUIDE.md)。

> 零外部依赖：基于 Windows 自带 `.NET Framework 4.x` 编译，无需安装 Python 或 Node.js，双击 `CatiaAICADCAM.exe` 即可运行。

---

## v2.0 核心升级亮点（告别强依赖 AI 与强制算刀路）

1. **建模与加工彻底分离（两大独立主按钮）**
   - **`▶ 仅生成 3D 零件 (.CATPart)`**：极速纯建模模式，2 秒在 CATIA V5R20 中生成带完整可编辑特征树的 3D 零件，**不建工艺、不算刀路、不生成 G 代码**。
   - **`⚙ 建模 + 生成加工工艺 + G 代码 (全套)`** / **`📄 仅输出 G 代码`**：仅当你需要加工刀路时才生成 `.CATProcess`、`.aptsource` 与 Fanuc / 广数 GSK G 代码。

2. **1. 本地离线中文描述直出 3D 零件（0 AI / 0 Key / 毫秒级）**
   - 直接输入中文机械描述（如 `做一个120x80x18的铝合金底板，中心铣一个60x40深8圆角R5的凹槽，四角打4个直径8通孔，孔距100x60` 或 `阶梯轴：直径30长25，直径44长30，直径56长25，退刀槽宽4底径25`），点击 **【本地解析文字】** 即刻生成参数化特征方案与可选加工工艺。

3. **2. 本地离线图片轮廓/圆孔提取 & DXF 1:1 转 3D（0 AI / 0 Key）**
   - **2D 图片 → 3D 零件**：拖入 2D 平面图/黑白线稿/零件俯视图，内置 Otsu 自适应阈值二值化 + Moore 边界追踪 + Douglas-Peucker 多边形拟合 + 圆度自动分类算法，实时叠加预览（绿线=外轮廓、红圈=圆孔、橙线=异形内孔），指定总长与拉伸厚度即可一键生成 CATIA 3D 实体。
   - **`.DXF` 图纸 → 3D 零件**：纯本地解析 `LWPOLYLINE` / `LINE` / `CIRCLE`，1:1 零误差导入外轮廓、内孔与圆孔特征。

4. **3. 可视化「特征积木」编辑器（告别手改 JSON）**
   - 在右侧【特征积木】表格中直接可视化新增、双击编辑、上下排序或删除任意特征（矩形/圆形/多边形凸台、矩形/圆形型腔、腰形槽、单孔/沉头孔/锪孔/螺纹孔、圆周/矩形阵列孔、车削阶梯轴、车削退刀槽），修改完毕直接一键生成 3D 零件。

5. **4. 可选 AI 助手（不打扰主界面）**
   - 遇到复杂斜拍实物照或自由长描述时，可切到第 3 个标签页【AI 助手 (可选)】，继续支持 **免 Key 网页 AI 提示词**、**DeepSeek API**、**视觉识图兼容接口**及**报错自动修复**。

---

## 快速开始

1. 双击运行 **`CatiaAICADCAM.exe`**（桌面快捷方式可直接启动）。
2. **仅画普通 3D 零件**：
   - 在左侧 **【1. 本地文字建模】** 输入描述点 **【本地解析文字】**，或在 **【2. 图片/DXF转3D】** 拖入图片/DXF 提取轮廓，或在右侧 **【特征积木】** 自由搭积木；
   - 点击绿色大按钮 **【▶ 仅生成 3D 零件 (.CATPart)】** 即可！
3. **需要加工与 G 代码**：在顶部选好 `Fanuc` 或 `广数 GSK`（铣床/车床）以及 `Z0 基准（顶面/底面）`，点 **【⚙ 建模 + 生成加工工艺 + G 代码】**。
4. **自行重编译**：修改 `src/*.cs` 后双击 **`build.bat`** 即可。

---

## 命令行批处理模式（支持自动化调用）

```bat
:: 1. 离线中文描述 -> 仅生成 3D 零件
CatiaAICADCAM.exe --run-text "120x80x18底板，中心凹槽60x40深8 R5，四角4个直径8通孔" --part-only --outdir output

:: 2. 离线图片轮廓+圆孔提取 -> 仅生成 3D 零件
CatiaAICADCAM.exe --run-image gasket.png --len 120 --thick 12 --part-only --outdir output

:: 3. DXF 1:1 导入 -> 仅生成 3D 零件
CatiaAICADCAM.exe --run-dxf bracket.dxf --thick 10 --part-only --outdir output

:: 4. 预设 JSON -> 完整建模 + 加工 + G 代码
CatiaAICADCAM.exe --run-json presets\01_milling_plate.json --controller FANUC_MILL --zzero top --outdir output
```

---

## 安全须知
- `config.json` 与 `output/` 已列入 `.gitignore`，不会上传个人 API Key 或临时输出。
- 自动生成的 G 代码在真实数控机床上加工前，请务必通过仿真软件或空运行核对坐标系（G54）、刀长补偿（H 值）、夹具位置与转速进给。
