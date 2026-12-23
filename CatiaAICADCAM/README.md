# CatiaAICADCAM — CATIA V5R20 智能建模 · 加工 · G 代码桌面软件

面向 **CATIA V5R20（兼容中/英文界面）** 的免安装 Windows 原生桌面软件：根据**自然语言描述或工程图纸/照片**，一键生成带完整可编辑特征树的 3D 零件（`.CATPart`）、CATIA 加工工艺（`.CATProcess`）、原生刀位源文件（`.aptsource`）、离线宏（`.CATScript`）以及 **Fanuc 法兰克 / 广数 GSK / 凯恩帝 KND** 铣床与车床 G 代码（`.nc`）。

> 零外部依赖：基于 Windows 自带 `.NET Framework 4.x` 编译，无需安装 Python 或 Node.js，双击 `CatiaAICADCAM.exe` 即可运行。

---

## 核心功能

1. **三种 AI 使用模式（全覆盖）**
   - **DeepSeek API 模式**：内置 `https://api.deepseek.com/v1`（`deepseek-chat`）预设，填入 API Key 即可根据文字直接生成建模与加工方案。
   - **图纸/照片识图模式**：DeepSeek 官方文本 API 暂不支持直接上传图片，软件内置了**视觉兼容接口配置**（支持通义千问 `qwen-vl-max` / 硅基流动 / OpenRouter / Gemini 等 OpenAI 格式接口），传图时自动切换视觉模型识图提取尺寸。
   - **免 Key 模式（零成本）**：点击 **【免Key：复制提示词】** → 打开任意网页版 AI（DeepSeek 网页版 / 豆包 / Kimi / ChatGPT / Gemini）粘贴发送（可附带图纸/照片） → 复制 AI 返回的 JSON → 回到软件点 **【粘贴导入方案】** → 一键在 CATIA 执行！

2. **通用 3D 参数化建模引擎（真实特征树）**
   - 凸台：`pad_rect`（矩形/圆角矩形）、`pad_circle`（圆柱）、`pad_polygon`（任意多边形轮廓）
   - 凹槽/型腔：`pocket_rect`（矩形/圆角矩形型腔）、`pocket_circle`（圆形型腔/中心孔）、`pocket_slot`（腰形槽/键槽）、`pocket_polygon`（多边形凹槽）
   - 孔系：`hole`（通孔/盲孔/沉头孔/锪孔/螺纹孔）、`hole_pattern_circular`（圆周阵列孔）、`hole_pattern_rect`（矩形阵列孔）
   - 车削回转体：`shaft_revolve`（多级阶梯轴/盘套/锥面）、`groove_revolve`（退刀槽/密封槽）
   - 自动通过 CATIA `SPAWorkbench` 测量实体体积进行几何校验。

3. **通用加工工艺（CAM）与 G 代码后处理**
   - **3 轴铣床（Fanuc / 广数 GSK / 凯恩帝 KND）**：顶面面铣、矩形/圆角/圆形型腔分层环切、内外轮廓铣、键槽铣、原生 CATIA 特征钻孔/深孔啄钻（`G81`/`G83`）与刚性攻丝（`G84`）。
   - **2 轴车床（Fanuc / 广数 GSK / 凯恩帝 KND）**：端面车削、外圆多刀粗车+精车轮廓（直径编程 X）、切槽（含孔底暂停 `G04`）、中心啄钻与 `G92` 螺纹车削。
   - **车间安全特性**：支持**工件顶面 Z0 / 底面 Z0** 一键切换与即时重新后处理；所有快速定位 `G00` 自动拆分为“下刀先走 XY 再下 Z、抬刀先抬 Z 再移 XY”，避免斜插撞刀。

---

## 快速开始

1. 确保电脑已安装 **CATIA V5R20**（软件可自动连接已打开的 CATIA，或自动启动它）。
2. 双击运行 **`CatiaAICADCAM.exe`**。
3. **最快体验**：在左上角【快速演示预设】中任选一个内置案例（安装板 / 车削阶梯轴 / 圆盘法兰盘），直接点击绿色大按钮 **【一键在 CATIA V5R20 建模 + 生成加工 + 输出 G 代码】**。
4. **自行编译**：如修改了 `src/*.cs` 源码，双击 **`build.bat`** 即可重新编译生成 `CatiaAICADCAM.exe`。
5. **命令行批处理模式**（支持自动化脚本调用）：
   ```bat
   CatiaAICADCAM.exe --run-json presets\01_milling_plate.json --controller FANUC_MILL --zzero top --outdir output
   ```

---

## 目录结构

- `CatiaAICADCAM.exe`：编译好的免安装桌面软件
- `build.bat`：一键编译脚本（调用系统自带 `.NET 4.x csc.exe`）
- `presets/`：内置 3 套实机验证通过的典型工程案例 JSON
  - `01_milling_plate.json`：100×80×20mm 综合铣削安装板
  - `02_turning_step_shaft.json`：Ø56×80mm 三阶梯车削轴（含退刀槽、端面、外圆粗精车、切槽、中心钻）
  - `03_flange_circular.json`：Ø100mm 圆盘法兰（含顶台肩、中心通孔、6×Ø8.5 圆周孔系）
- `src/`：全部 C# 源代码（模块化拆分）
  - `Models.cs`：参数化 CAD/CAM JSON 工程方案模型与配置持久化
  - `PromptAndAiClient.cs`：DeepSeek API、视觉兼容 API、免 Key 提示词与报错自动修复
  - `CatiaCadEngine.cs`：CATIA V5R20 通用参数化 3D 建模引擎与 CATScript 导出
  - `CamToolpathEngine.cs`：通用 2.5D 铣削与车削刀路计算内核
  - `CatiaCamEngine.cs`：CATIA V5R20 `.CATProcess` 工艺构建与 `IManufacturingAPTGenerator` APT 导出
  - `GCodePostProcessor.cs`：Fanuc / 广数 GSK 铣床与车床 G 代码后处理器
  - `MainForm.cs` & `Program.cs`：桌面软件界面与 CLI 入口

---

## 安全与注意事项

- **API Key 安全**：软件保存的 `config.json` 已被 `.gitignore` 忽略，不会随 `git push` 上传到公开仓库。
- **机床加工安全**：自动生成的任何 G 代码在真实 CNC 机床上加工前，**务必**在机床空运行或 CNC 仿真软件（如斯沃、VERICUT 等）中核对毛坯坐标系（G54）、刀长补正（H 值）、夹具位置与转速进给参数。
