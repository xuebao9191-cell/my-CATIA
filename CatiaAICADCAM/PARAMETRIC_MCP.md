# CATIA 参数化 MCP

给定一组尺寸，可以先看轮廓，再建零件。给定一个已经保存的工作台零件，可以读取它的参数和特征，用新尺寸另存副本，对比两份零件的实测结果。每次调用都明确指定模板或本机文件，不依赖之前的聊天内容。

## 快速连接

Windows 上在 `CatiaAICADCAM` 目录运行以下命令。已有本地编译结果时可跳过第一行。

```powershell
.\build_parametric_mcp.bat
.\CatiaParametricMcp.exe --print-config codex
.\CatiaParametricMcp.exe --print-config json
```

按客户端选择一种配置，合并到现有配置中，避免重复添加同名服务。路径由程序按实际安装目录生成，移动文件夹后请重新生成。默认由客户端通过 stdio 启动服务，直接双击会打开一个等待输入的控制台。

- `--read-only --print-config codex` 生成只读配置。只读模式隐藏并拒绝 `build`、`batch`、`derive`。读取和查看已保存的文件仍会调用 CATIA。
- 可选本机 HTTP 入口为 `.\CatiaParametricMcp.exe --http --port 8766`。客户端连接 `http://127.0.0.1:8766/mcp`，状态页为 `http://127.0.0.1:8766/health`。按 Ctrl+C 退出。仅面向本机桌面客户端，不接受浏览器页面跨域请求。没有远程鉴权，不应转发到其他主机。
- 服务器使用 Windows .NET Framework 及 CATIA V5 Automation。列模板、校验、轮廓预览不需要启动 CATIA。实际建模、回读、测量与真实视图需要可用的 CATIA V5、相关曲面和测量模块。服务器本身不需要 Python 或模型 API 密钥。

## 工具

| 工具 | 输入 | 结果 |
| --- | --- | --- |
| `catia_param_templates` | `{}` | 可用模板、毫米默认值、中文标签和约束 |
| `catia_param_validate` | 单件、同模板的 `variants` 数组或 `csv_path` | 补齐默认尺寸、生成文件名、步骤数和输出名。传入 `output_dir` 时也检查重名 |
| `catia_param_preview` | `template`、可选 `part_name` 和 `parameters_mm` | 离线轮廓 PNG 和尺寸。只示意截面、连线或轮廓 |
| `catia_param_build` | `template`、`part_name`、可选尺寸和输出目录 | 新 CATPart、对应的 `.plan.json` 与实测值 |
| `catia_param_batch` | `template` 和 `variants`，或单独 `csv_path`。可指定输出目录 | 先校验所有行，再依序建模。几何失败时停止并保留已完成文件 |
| `catia_param_inspect` | `source_path` | 原生长度、关系数量、特征树摘要、各项实测面积和体积 |
| `catia_param_derive` | `source_path`、`part_name`、`parameters_mm`、可选输出目录 | 通过 CATIA `Documents.NewFrom` 在副本改参，更新并回读后另存一个新 CATPart |
| `catia_param_compare` | `before_path` 和 `after_path` | 参数差、关系数、每项输出和合计的面积与体积差。数值为后者减前者 |
| `catia_param_view` | `source_path` 和可选 `view` | 指定 CATPart 临时副本的真实 CATIA 视图 PNG。默认 `isometric`，还支持 `front/back/left/right/top/bottom/saved` |

成功的结果含 `structuredContent` 和 `content[0].text`。预览与实际视图在 `content[1]` 返回 PNG，客户端可直接显示或保存。失败检查 `isError`。文件路径请用本机盘符开头的绝对路径。参数化版不执行任意脚本，也不生成刀路。

## 试做一件机翼

先调用 `catia_param_templates`，再将下面的同一组参数依次传给 `catia_param_validate`、`catia_param_preview`、`catia_param_build`。示例中的 `tip_span` 是从翼根到翼尖的半翼展。

```json
{
  "template": "06_surface_two_panel_wing",
  "part_name": "Wing_6000",
  "parameters_mm": { "tip_span": 6000, "break_span": 2500, "tip_chord": 800 }
}
```

用建模结果中的 `rows[0].part_path` 替换下一段的示例路径。向 `catia_param_derive` 传入下面的参数。

```json
{
  "source_path": "C:\\CAD\\Wing_6000.CATPart",
  "part_name": "Wing_6300",
  "parameters_mm": { "tip_span": 6300 }
}
```

把两次返回的 `part_path` 分别用作 `catia_param_compare` 的 `before_path` 和 `after_path`。还可以将新路径作为 `catia_param_view` 的 `source_path`，用 `"view": "top"` 核对俯视图。

本地 V5R21 测试中，半翼展从 6000 mm 改为 6300 mm 后，9 条关系保留，曲面实测面积从 12.38484410 m² 变为 12.94839694 m²。此面积是翼面几何的测量值，不能用作机翼平面投影面积。

## 一次生成多个变型

见 [机翼 CSV](examples/wing_variants.csv) 和 [座椅 CSV](examples/seat_variants.csv)。同一张表用同一模板，前两列固定为 `template,part_name`，其余是尺寸参数名。可省略整列以沿用模板默认值，保留的列每行都须填写数字。小数点使用 `.`。先校验 `csv_path`，再用同一路径调用 `catia_param_batch`。也可直接提供数组。

```json
{
  "template": "05_surface_seat",
  "variants": [
    { "part_name": "Seat_560", "parameters_mm": { "seat_width": 560, "shell_thickness": 9 } },
    { "part_name": "Seat_610", "parameters_mm": { "seat_width": 610, "shell_thickness": 12 } }
  ]
}
```

## 行为边界

- 默认写入程序旁的 `output/parametric`。已有目标会拒绝覆盖。输入源以磁盘上最后保存的版本为准，未保存的窗口改动不会带入新件。原生改参只另存 CATPart，不凭空重建原始参数方案。
- 两个内置模板分别是 NACA 4412 双段半翼与四个实体组成的座椅。可在 `presets` 增加含 `surface_workflow.parameters_mm` 的有效 JSON。模板中的 `parameter_info` 可定义 `label`、`positive` 和 `greater_than`。尺寸校验不能保证 CATIA 的放样、修剪和加厚一定成功。
- `inspect/derive/compare` 面向含工作台参数标记的通用曲面零件，兼容两套已知的旧模板。任意 CATPart 可尝试 `view`，不会自动获得命名参数或完整的设计意图。对比要求参数集、输出名称和类型相符，不能证明拓扑一致。
- 长度以 mm 计。建模的独立曲面面积为 `surface_area_m2`，读取和对比返回 `surface_area_mm2` 或 `*_area_mm2`，体积使用 mm³。纯曲面体积为 `null`。多实体体积逐项求和，重合区域不去重。总值与分项独立取整。实测中，座椅同一目标尺寸直接建模和修改原生参数后，座壳加厚造成总量约 0.0062% 的差异，需按用途检查。
- 同一 Windows 会话里，工作台和两套 MCP 对 CATIA 操作互斥。收到忙碌提示时，请等当前任务结束再调用。大批量任务应设置充足的客户端超时时间。连接中断后请先检查已生成的文件。

## 可复用的官方 SDK 客户端

[示例程序](examples/mcp_client.py) 和 [协议测试](tests/mcp_sdk.py) 使用 [MCP Python SDK](https://github.com/modelcontextprotocol/python-sdk)。以下示例使用 uv，首次运行时需从 Python 包索引获取依赖。每次示例都写入新的结果目录。

```powershell
uv run examples/mcp_client.py --set tip_span=6300
uv run examples/mcp_client.py --name Wing_6000 --build
uv run examples/mcp_client.py --source "C:\CAD\Wing_6000.CATPart" --derive --name Wing_6300 --set tip_span=6300
uv run tests/mcp_sdk.py
uv run tests/mcp_sdk.py --catia "C:\CAD\new-mcp-test"
```

服务复用本仓库通用 MCP 的传输和 STA 调度，工作台的尺寸规则、曲面引擎与轮廓绘制共用一份实现。设计参考 [Blender MCP 的场景和视图查询](https://github.com/ahujasid/mcp-for-blender/blob/ed60f22a78d1a30e57178622092dcb6bda0fa9e6/src/blender_mcp/server.py)、[FreeCAD MCP 的工具分组和只读调用限制](https://github.com/neka-nat/freecad-mcp/blob/771b7f10184c67bca6d1b1fad293408f0260dec7/src/freecad_mcp/server.py) 和 [CATIA V5 MCP 的整批预检](https://github.com/AstroQuestStudio/catia-v5-mcp/blob/dd6ec37e0f61d2619988eeb851c7f128f9fdfae8/catia_mcp/batch.py)。不需要安装这三个项目。
