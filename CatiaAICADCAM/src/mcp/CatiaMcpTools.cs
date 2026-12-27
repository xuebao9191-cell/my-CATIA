using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CatiaAICADCAM.Mcp
{
    public static class CatiaMcpTools
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal static bool AllowScripts { get; set; }

        private static string DefaultOutDir()
        {
            string d = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output", "mcp");
            return d;
        }

        private static string GetStr(Dictionary<string, object> args, string key, string defVal)
        {
            object v;
            if (args != null && args.TryGetValue(key, out v) && v != null)
            {
                string s = Convert.ToString(v);
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
            return defVal;
        }

        private static double GetDbl(Dictionary<string, object> args, string key, double defVal)
        {
            object v;
            if (args != null && args.TryGetValue(key, out v) && v != null)
            {
                double d;
                if (double.TryParse(Convert.ToString(v, Inv), NumberStyles.Float, Inv, out d)) return d;
                throw new ArgumentException(key + " 需要数值。");
            }
            return defVal;
        }

        private static bool GetBool(Dictionary<string, object> args, string key, bool defVal)
        {
            object v;
            if (args != null && args.TryGetValue(key, out v) && v != null)
            {
                if (v is bool) return (bool)v;
                bool b;
                if (bool.TryParse(Convert.ToString(v), out b)) return b;
                throw new ArgumentException(key + " 需要布尔值。");
            }
            return defVal;
        }

        public static List<object> GetToolDefinitions()
        {
            var tools = new List<object>();

            tools.Add(MakeTool(
                "catia_status",
                "连接或自动启动本地 CATIA V5，查询版本、活动文档与已打开文档列表。",
                new Dictionary<string, object>
                {
                    { "launch_if_closed", Prop("boolean", "若 CATIA 未打开是否自动启动（默认 true）") }
                },
                new string[0]
            ));

            tools.Add(MakeTool("catia_list_templates",
                "列出参数化曲面模板、默认尺寸（毫米）、名称与约束。只读，不启动 CATIA。",
                new Dictionary<string, object>(), new string[0]));
            tools.Add(MakeTool("catia_build_from_template",
                "选择本机模板，只覆盖需要变化的尺寸，生成新的可编辑 CATPart。check_only 可在连接 CATIA 前检查参数。",
                new Dictionary<string, object> {
                    { "template", Prop("string", "来自 catia_list_templates 的模板名，如 06_surface_two_panel_wing") },
                    { "part_name", Prop("string", "新零件名，不含路径与扩展名") },
                    { "parameters_mm", new Dictionary<string, object> {
                        { "type", "object" }, { "description", "毫米数值，如 tip_span 为 6300。省略的参数使用模板默认值。" },
                        { "additionalProperties", new Dictionary<string, object> { { "type", "number" } } }
                    } },
                    { "check_only", Prop("boolean", "只检查模板与尺寸，不生成文件，默认 false") },
                    { "output_dir", Prop("string", "可选输出目录") }
                }, new[] { "template", "part_name" }));

            tools.Add(MakeTool(
                "catia_build_part",
                "在 CATIA V5 中根据结构化 JSON 参数化特征仅生成可编辑 3D 零件（.CATPart，不算刀路），并返回实测体积(mm³)或曲面面积(m²)和特征数。支持独立 wing_surface、surface_workflow。支持特征类型：pad_rect, pad_circle, pad_polygon, pocket_rect, pocket_circle, pocket_slot, pocket_polygon, hole, hole_pattern_circular, hole_pattern_rect, shaft_revolve, groove_revolve。",
                new Dictionary<string, object>
                {
                    { "project_json", Prop("string", "完整的 PartProjectSpec JSON 字符串，包含 part_name, 以及 features、wing_surface、surface_workflow 三者之一（单位 mm）。") },
                    { "output_dir", Prop("string", "可选输出目录，默认输出到程序目录 output/mcp") }
                },
                new string[] { "project_json" }
            ));

            tools.Add(MakeTool(
                "catia_build_from_text",
                "使用本地机械中文解析引擎，根据一句话中文零件描述直接在 CATIA V5 中生成 3D 零件（可选是否附带加工工艺与 G 代码）。",
                new Dictionary<string, object>
                {
                    { "description", Prop("string", "中文零件描述，例如：做一个120x80x18底板，中心凹槽60x40深8圆角R5，四角打4个直径8通孔，孔距100x60") },
                    { "generate_cam", Prop("boolean", "是否同步生成加工工艺与 G 代码（默认 false，仅生成 3D 零件）") },
                    { "controller", Prop("string", "数控系统：FANUC_MILL / GSK_MILL / FANUC_LATHE / GSK_LATHE（默认 FANUC_MILL）") },
                    { "z_zero_mode", Prop("string", "铣削 Z0 基准：top（顶面Z0，默认）或 bottom（底面Z0）") },
                    { "output_dir", Prop("string", "可选输出目录") }
                },
                new string[] { "description" }
            ));

            tools.Add(MakeTool(
                "catia_build_from_image_or_dxf",
                "离线读取本地 2D 轮廓图片（.png/.jpg/.bmp）或 AutoCAD .dxf 图纸，自动提取外轮廓与内孔/圆孔并在 CATIA V5 中拉伸生成 3D 零件。",
                new Dictionary<string, object>
                {
                    { "file_path", Prop("string", "本地图片或 .dxf 文件的绝对路径") },
                    { "thickness_mm", Prop("number", "3D 拉伸厚度（mm，默认 15）") },
                    { "target_length_mm", Prop("number", "图片模式下的外轮廓基准总长（mm，默认 120；DXF 模式自动 1:1 忽略此项）") },
                    { "invert_mask", Prop("boolean", "图片模式是否反相（黑底白图设为 true，默认 false）") },
                    { "output_dir", Prop("string", "可选输出目录") }
                },
                new string[] { "file_path" }
            ));

            tools.Add(MakeTool(
                "catia_generate_cam_and_gcode",
                "根据工程方案 JSON 在 CATIA V5 中生成 3D 零件 + .CATProcess 加工工艺 + 原生 .aptsource + Fanuc 或 广数 GSK 铣床/车床 G 代码（.nc）。",
                new Dictionary<string, object>
                {
                    { "project_json", Prop("string", "完整的 PartProjectSpec JSON 字符串（需含 features 与 machining 数组）") },
                    { "controller", Prop("string", "数控系统：FANUC_MILL / GSK_MILL / FANUC_LATHE / GSK_LATHE（默认 FANUC_MILL）") },
                    { "z_zero_mode", Prop("string", "铣削 Z0 基准：top（顶面Z0，默认）或 bottom（底面Z0）") },
                    { "program_number", Prop("string", "G 代码程序号，默认 O0001") },
                    { "output_dir", Prop("string", "可选输出目录") }
                },
                new string[] { "project_json" }
            ));

            tools.Add(MakeTool(
                "catia_measure_part",
                "测量活动零件的工作台输出或主实体。按输出返回体积(mm³)、面积(mm²)和特征。独立曲面没有体积。",
                new Dictionary<string, object>(),
                new string[0]
            ));

            tools.Add(MakeTool(
                "catia_export_cad",
                "将当前 CATIA V5 活动文档（或指定 .CATPart 文件）导出为 STEP (.stp)、STL (.stl) 或 IGES (.igs) 格式。",
                new Dictionary<string, object>
                {
                    { "format", Prop("string", "导出格式：stp / stl / igs（默认 stp）") },
                    { "source_path", Prop("string", "可选：要打开导出的 .CATPart 绝对路径；省略则导出当前活动文档") },
                    { "output_path", Prop("string", "可选：导出目标文件绝对路径；省略则自动保存在 output/mcp 目录") }
                },
                new string[0]
            ));

            if (AllowScripts) tools.Add(MakeTool(
                "catia_run_catscript",
                "高级工具：直接在运行中的 CATIA V5 内部脚本引擎执行自定义 VBScript/CATScript 代码（适用于放样、扫掠、加强筋、抽壳、复杂倒角圆角、装配体等任意高级 CATIA 自动化）。",
                new Dictionary<string, object>
                {
                    { "script_code", Prop("string", "完整 CATScript 代码，必须包含 Sub CATMain() ... End Sub") }
                },
                new string[] { "script_code" }
            ));

            return tools;
        }

        private static Dictionary<string, object> Prop(string type, string desc)
        {
            return new Dictionary<string, object> { { "type", type }, { "description", desc } };
        }

        private static Dictionary<string, object> MakeTool(string name, string desc, Dictionary<string, object> props, string[] required)
        {
            bool readOnly = name == "catia_status" || name == "catia_list_templates" || name == "catia_measure_part";
            return new Dictionary<string, object>
            {
                { "name", name },
                { "description", desc },
                { "annotations", new Dictionary<string, object> { { "readOnlyHint", readOnly },
                    { "destructiveHint", name == "catia_run_catscript" }, { "openWorldHint", name == "catia_run_catscript" } } },
                {
                    "inputSchema", new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", props },
                        { "required", required }
                    }
                }
            };
        }

        public static string ExecuteTool(string toolName, Dictionary<string, object> args)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var logLines = new List<string>();
            Action<string> log = msg => logLines.Add(msg);

            switch (toolName)
            {
                case "catia_status":
                {
                    bool launch = GetBool(args, "launch_if_closed", true);
                    object catia = null;
                    try { catia = System.Runtime.InteropServices.Marshal.GetActiveObject("CATIA.Application"); }
                    catch
                    {
                        if (!launch)
                            return JsonFormatter.Format(js.Serialize(new Dictionary<string, object> { { "connected", false }, { "message", "CATIA V5 当前未运行。" } }));
                        catia = ComHelper.ConnectOrLaunchCatia(log);
                    }
                    object sysCfg = ComHelper.GetProp(catia, "SystemConfiguration");
                    string ver = "V5R" + ComHelper.GetProp(sysCfg, "Release") + " SP" + ComHelper.GetProp(sysCfg, "ServicePack");
                    string os = Convert.ToString(ComHelper.GetProp(sysCfg, "OperatingSystem"));
                    object docs = ComHelper.GetProp(catia, "Documents");
                    int count = Convert.ToInt32(ComHelper.GetProp(docs, "Count"));
                    var docNames = new List<string>();
                    for (int i = 1; i <= count; i++)
                    {
                        try { docNames.Add(Convert.ToString(ComHelper.GetProp(ComHelper.Call(docs, "Item", i), "Name"))); } catch { }
                    }
                    string activeName = "";
                    try { activeName = Convert.ToString(ComHelper.GetProp(ComHelper.GetProp(catia, "ActiveDocument"), "Name")); } catch { }

                    return JsonFormatter.Format(js.Serialize(new Dictionary<string, object>
                    {
                        { "connected", true },
                        { "version", ver },
                        { "platform", os },
                        { "active_document", activeName },
                        { "open_documents", docNames }
                    }));
                }

                case "catia_list_templates":
                    return js.Serialize(new { templates = ParameterTable.Catalog() });

                case "catia_build_from_template":
                case "catia_build_part":
                {
                    PartProjectSpec spec;
                    if (toolName == "catia_build_from_template")
                    {
                        var template = ParameterTable.Open(GetStr(args, "template", ""));
                        var values = new Dictionary<string, double>();
                        object raw;
                        if (args.TryGetValue("parameters_mm", out raw))
                        {
                            var inputs = raw as Dictionary<string, object>;
                            if (inputs == null) throw new ArgumentException("parameters_mm 必须是对象。");
                            foreach (var pair in inputs)
                            {
                                object n = pair.Value;
                                if (!(n is int || n is long || n is double || n is decimal))
                                    throw new ArgumentException(pair.Key + " 应为毫米数值。");
                                values.Add(pair.Key, Convert.ToDouble(n, Inv));
                            }
                        }
                        spec = template.Create(GetStr(args, "part_name", ""), values);
                        if (GetBool(args, "check_only", false))
                            return js.Serialize(new { success = true, check_only = true, part_name = spec.part_name,
                                parameters_mm = spec.surface_workflow.parameters_mm });
                    }
                    else spec = JsonFormatter.DeserializeProject(GetStr(args, "project_json", ""));

                    var res = PipelineRunner.ExecuteProject(spec, AppConfig.Load(), GetStr(args, "output_dir", DefaultOutDir()), true, log);
                    return js.Serialize(new {
                        success = res.Success, part_name = spec.part_name, part_path = res.PartPath,
                        catscript_path = res.CatScriptPath, feature_count = res.CreatedFeatureCount,
                        parameters_mm = spec.surface_workflow == null ? null : spec.surface_workflow.parameters_mm,
                        measured_volume_mm3 = res.MeasuredVolumeMm3 > 0 ? (double?)Math.Round(res.MeasuredVolumeMm3, 2) : null,
                        surface_area_m2 = res.SurfaceAreaM2, logs = logLines
                    });
                }

                case "catia_build_from_text":
                {
                    string desc = GetStr(args, "description", "");
                    bool genCam = GetBool(args, "generate_cam", false);
                    string outDir = GetStr(args, "output_dir", DefaultOutDir());
                    string sum;
                    var spec = LocalTextParser.ParseChineseDescription(desc, out sum);
                    log(sum);

                    var cfg = AppConfig.Load();
                    cfg.Controller = GetStr(args, "controller", cfg.Controller);
                    cfg.ZZeroMode = GetStr(args, "z_zero_mode", "top");
                    cfg.GenerateCatiaProcess = genCam;

                    var res = PipelineRunner.ExecuteProject(spec, cfg, outDir, !genCam, log);
                    var ret = new Dictionary<string, object>
                    {
                        { "success", res.Success },
                        { "parse_summary", sum },
                        { "part_path", res.PartPath },
                        { "feature_count", res.CreatedFeatureCount },
                        { "measured_volume_mm3", Math.Round(res.MeasuredVolumeMm3, 2) }
                    };
                    if (genCam)
                    {
                        ret["process_path"] = res.ProcessPath;
                        ret["apt_path"] = res.AptPath;
                        ret["gcode_path"] = res.GCodePath;
                    }
                    ret["logs"] = logLines;
                    return JsonFormatter.Format(js.Serialize(ret));
                }

                case "catia_build_from_image_or_dxf":
                {
                    string filePath = GetStr(args, "file_path", "");
                    double thick = GetDbl(args, "thickness_mm", 15.0);
                    double targetLen = GetDbl(args, "target_length_mm", 120.0);
                    bool invMask = GetBool(args, "invert_mask", false);
                    string outDir = GetStr(args, "output_dir", DefaultOutDir());
                    Directory.CreateDirectory(outDir);

                    PartProjectSpec spec;
                    string sum;
                    string overlayPath = "";
                    if (Path.GetExtension(filePath).Equals(".dxf", StringComparison.OrdinalIgnoreCase))
                    {
                        spec = LocalImageAndDxfEngine.ImportDxfToPart(filePath, thick, out sum);
                    }
                    else
                    {
                        var imgRes = LocalImageAndDxfEngine.ExtractPartFromImage(filePath, targetLen, thick, invMask, 0);
                        spec = imgRes.Spec;
                        sum = imgRes.Summary;
                        if (imgRes.PreviewOverlay != null)
                        {
                            overlayPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(filePath) + "_overlay.png");
                            using (var overlay = imgRes.PreviewOverlay)
                            using (var file = new FileStream(overlayPath, FileMode.CreateNew))
                                overlay.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    log(sum);
                    var cfg = AppConfig.Load();
                    var res = PipelineRunner.ExecuteProject(spec, cfg, outDir, true, log);
                    return JsonFormatter.Format(js.Serialize(new Dictionary<string, object>
                    {
                        { "success", res.Success },
                        { "extract_summary", sum },
                        { "overlay_preview_path", overlayPath },
                        { "part_path", res.PartPath },
                        { "feature_count", res.CreatedFeatureCount },
                        { "measured_volume_mm3", Math.Round(res.MeasuredVolumeMm3, 2) },
                        { "logs", logLines }
                    }));
                }

                case "catia_generate_cam_and_gcode":
                {
                    string json = GetStr(args, "project_json", "");
                    string outDir = GetStr(args, "output_dir", DefaultOutDir());
                    var spec = JsonFormatter.DeserializeProject(json);
                    var cfg = AppConfig.Load();
                    cfg.Controller = GetStr(args, "controller", "FANUC_MILL");
                    cfg.ZZeroMode = GetStr(args, "z_zero_mode", "top");
                    cfg.ProgramNumber = GetStr(args, "program_number", "O0001");
                    if (!PipelineRunner.CanMachine(spec))
                        throw new ArgumentException("当前方案没有可用加工工序。请使用 catia_build_part。");
                    cfg.GenerateCatiaProcess = true;

                    var res = PipelineRunner.ExecuteProject(spec, cfg, outDir, false, log);
                    string preview = res.GCodeContent ?? "";
                    if (preview.Length > 3500) preview = preview.Substring(0, 3500) + "\r\n... (已截断预览，完整 G 代码见 gcode_path)";

                    return JsonFormatter.Format(js.Serialize(new Dictionary<string, object>
                    {
                        { "success", res.Success },
                        { "part_path", res.PartPath },
                        { "process_path", res.ProcessPath },
                        { "apt_path", res.AptPath },
                        { "gcode_path", res.GCodePath },
                        { "measured_volume_mm3", Math.Round(res.MeasuredVolumeMm3, 2) },
                        { "operation_count", res.CreatedOperationCount },
                        { "gcode_preview", preview },
                        { "logs", logLines }
                    }));
                }

                case "catia_measure_part":
                {
                    object catia = ComHelper.ConnectOrLaunchCatia(log);
                    object activeDoc = ComHelper.GetProp(catia, "ActiveDocument");
                    string docName = Convert.ToString(ComHelper.GetProp(activeDoc, "Name"));
                    object part = ComHelper.GetProp(activeDoc, "Part");
                    return CatiaMeasurements.MeasureOutputs(js, activeDoc, docName, part);
                }

                case "catia_export_cad":
                {
                    string fmt = GetStr(args, "format", "stp").Trim().TrimStart('.').ToLowerInvariant();
                    string srcPath = GetStr(args, "source_path", "");
                    string outPath = GetStr(args, "output_path", "");

                    if (fmt != "stp" && fmt != "stl" && fmt != "igs") throw new ArgumentException("导出格式应为 stp、stl 或 igs。");
                    if (!string.IsNullOrEmpty(srcPath) && (!File.Exists(srcPath) ||
                        !Path.GetExtension(srcPath).Equals(".CATPart", StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("请指定已有的 CATPart 文件。");
                    object catia = ComHelper.ConnectOrLaunchCatia(log);
                    object doc = !string.IsNullOrEmpty(srcPath)
                        ? ComHelper.Call(ComHelper.GetProp(catia, "Documents"), "Open", srcPath)
                        : ComHelper.GetProp(catia, "ActiveDocument");

                    string docName = Convert.ToString(ComHelper.GetProp(doc, "Name"));
                    string baseName = Path.GetFileNameWithoutExtension(docName);
                    if (string.IsNullOrEmpty(outPath))
                        outPath = Path.Combine(DefaultOutDir(), baseName + "." + fmt);
                    outPath = Path.GetFullPath(outPath);
                    if (!Path.GetExtension(outPath).Equals("." + fmt, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("目标文件扩展名应与格式一致。");
                    PipelineRunner.CheckNewFile(outPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(outPath));

                    ComHelper.Call(doc, "ExportData", outPath, fmt);
                    long size = File.Exists(outPath) ? new FileInfo(outPath).Length : 0;
                    if (size == 0) throw new IOException("CATIA 未输出有效的 " + fmt + " 文件。请确认导出模块可用。");
                    return JsonFormatter.Format(js.Serialize(new Dictionary<string, object>
                    {
                        { "success", File.Exists(outPath) },
                        { "source_document", docName },
                        { "format", fmt },
                        { "output_path", outPath },
                        { "file_size_bytes", size }
                    }));
                }

                case "catia_run_catscript":
                {
                    if (!AllowScripts) throw new InvalidOperationException("当前服务未启用自定义 CATScript。");
                    string code = GetStr(args, "script_code", "");
                    if (string.IsNullOrWhiteSpace(code))
                        throw new Exception("script_code 不能为空。");
                    if (code.IndexOf("Language=", StringComparison.OrdinalIgnoreCase) < 0)
                        code = "Language=\"VBSCRIPT\"\r\n" + code;

                    string scriptDir = Path.Combine(DefaultOutDir(), "scripts");
                    Directory.CreateDirectory(scriptDir);
                    string fileName = "mcp_script_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".CATScript";
                    string fullPath = Path.Combine(scriptDir, fileName);
                    File.WriteAllText(fullPath, code, Encoding.Default);

                    object catia = ComHelper.ConnectOrLaunchCatia(log);
                    object sysSvc = ComHelper.GetProp(catia, "SystemService");
                    ComHelper.Call(sysSvc, "ExecuteScript", scriptDir, 1, fileName, "CATMain", new object[0]);

                    return JsonFormatter.Format(js.Serialize(new Dictionary<string, object>
                    {
                        { "success", true },
                        { "script_path", fullPath },
                        { "message", "CATScript 已在 CATIA V5 中成功执行。" }
                    }));
                }

                default:
                    throw new Exception("未知 MCP 工具: " + toolName);
            }
        }
    }
}
