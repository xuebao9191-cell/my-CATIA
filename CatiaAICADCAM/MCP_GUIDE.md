# 在 Windows 上连接 CATIA V5

本仓库提供两个可以独立使用的 MCP 服务。只想用尺寸表、查看模型或比较两个变型时，先用[参数化服务](PARAMETRIC_MCP.md)即可。两套服务都复用同一组 CATIA V5 Automation 建模与测量代码。

| 任务 | 可执行文件 | stdio 服务名 | 可选本机 HTTP 地址 |
| --- | --- | --- | --- |
| 模板、批量变型、改参另存、实测对比、PNG 视图 | `CatiaParametricMcp.exe` | `catia-parametric` | `http://127.0.0.1:8766/mcp` |
| 基础建模、测量、格式导出、加工工艺 | `CatiaMcpServer.exe` | `catia-v5` | `http://127.0.0.1:8765/mcp` |

## 连接方法

在 Windows 的 `CatiaAICADCAM` 目录下运行，使用 .NET Framework 4.x 编译器。使用源码更新后先重新编译，仓库中已有的旧 EXE 可能不包含新增工具。

```powershell
.\build.bat
.\CatiaParametricMcp.exe --print-config codex
.\CatiaMcpServer.exe --print-config codex
```

根据需要把一段或两段输出合并到 [Codex 的 MCP 配置](https://developers.openai.com/codex/mcp/) 中，保留其他服务。需要 `mcpServers` JSON 的客户端，把 `codex` 换成 `json`，把相应服务放在同一个 `mcpServers` 对象中。`--print-config` 只打印配置，不会改动客户端设置。配置仅包含程序路径、启动参数和可选超时值，不需要填写模型 API 密钥。

优先使用 stdio，客户端按需启动程序。控制台只输出 JSON-RPC 消息，诊断信息走标准错误流。首次连接可以先调用 `catia_list_templates` 或 `catia_param_templates`，这两个调用不会启动 CATIA。需要只读会话时在输出配置前加 `--read-only`，例如 `.\CatiaParametricMcp.exe --read-only --print-config json`。只读模式同时限制工具列表和实际调用。

## 通用版工具

| 工具 | 操作 |
| --- | --- |
| `catia_status` | 检查本机 CATIA 版本和打开的文档。传 `{"launch_if_closed":false}` 可避免自动启动 |
| `catia_list_templates` | 列出曲面模板、默认尺寸和约束 |
| `catia_build_from_template` | 接收 `template`、`part_name`、`parameters_mm`，可用 `check_only:true` 先离线校验 |
| `catia_build_part` | 用 `project_json` 字符串生成零件。支持基础特征、站位机翼或通用曲面流程 |
| `catia_build_from_text` | 解析本地中文机械描述。默认只生成零件 |
| `catia_build_from_image_or_dxf` | 尝试从简单平面轮廓图片或 ASCII DXF 拉伸，须核对尺寸、孔和轮廓 |
| `catia_measure_part` | 读取当前活动 CATPart 的主实体或工作台记录的输出 |
| `catia_export_cad` | 将活动零件或指定 CATPart 导出为 `stp`、`igs` 或 `stl`，目标文件必须尚不存在 |
| `catia_generate_cam_and_gcode` | 对含加工工序的基础零件生成工艺和加工文件，实际加工前须另行仿真和审查 |

通用版只读会话仅提供状态、模板列表和测量。通用版 stdio 另有 `--allow-scripts` 选项，默认关闭。启用后客户端可运行自定义 CATScript，限可信的本机客户端和已审阅的脚本。HTTP、只读会话和参数化版不提供该执行入口。

## 可选 HTTP

```powershell
.\CatiaMcpServer.exe --http --port 8765
.\CatiaParametricMcp.exe --http --port 8766
```

每条命令独立运行。用 `GET /health` 查看服务名称、版本、只读状态和开放的工具数。客户端向 `/mcp` 发送 `application/json` 请求。服务为无会话的本机 Streamable HTTP 模式，不提供独立的 GET 事件流，收到通知返回 202。只绑定 `127.0.0.1`，拒绝带浏览器 Origin 的请求。此模式没有远程访问鉴权，不要进行公网转发。按 Ctrl+C 停止服务。

## 常见问题

- 查不到参数工具时，确认已重新编译并选中了 `CatiaParametricMcp.exe`。移动目录后重新生成配置。
- 显示输出已存在时，请更改零件名或使用新的输出目录。两套服务与桌面端串行使用 CATIA。另一个服务正操作 CATIA 时请稍后重试。
- 新生成的曲面没有实体体积。面积单位以返回值的字段后缀为准。查看图形时，`preview` 是输入轮廓，`view` 来自 CATIA 临时副本的实际视口。
- 首次启动 CATIA、复杂放样和整表建模需要时间，客户端超时后先检查输出目录，避免重复创建。支持范围以本机 CATIA 版本和许可为准。

可用 `uv run tests/mcp_sdk.py` 通过官方 Python SDK 验证两套服务、两种传输和只读限制。实机示例与参数字典见[参数化版指南](PARAMETRIC_MCP.md)。
