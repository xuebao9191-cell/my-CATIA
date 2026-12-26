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

        private static string DefaultOutDir()
        {
            string d = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output", "mcp");
            Directory.CreateDirectory(d);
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
            }
            return defVal;
        }

        public static List<object> GetToolDefinitions()
        {
            var tools = new List<object>();

            tools.Add(MakeTool(
                "catia_status",
                "连接或自动启动本地 CATIA V5（兼容 V5R19~V5-6R2024），查询版本信息、当前活动文档以及已打开文档列表。Connect/launch local CATIA V5 and inspect version and open documents.",
                new Dictionary<string, object>
                {
                    { "launch_if_closed", Prop("boolean", "若 CATIA 未打开是否自动启动（默认 true）") }
                },
                new string[0]
            ));

            tools.Add(MakeTool(
                "catia_build_part",
                "在 CATIA V5 中根据结构化 JSON 参数化特征仅生成可编辑 3D 零件（.CATPart，不算刀路），并返回实测体积(mm³)和特征数。支持特征类型：pad_rect, pad_circle, pad_polygon, pocket_rect, pocket_circle, pocket_slot, pocket_polygon, hole, hole_pattern_circular, hole_pattern_rect, shaft_revolve, groove_revolve。",
                new Dictionary<string, object>
                {
                    { "project_json", Prop("string", "完整的 PartProjectSpec JSON 字符串，包含 part_name, machine_type(mill_3axis|lathe_2axis), stock, features 数组（单位 mm）。") },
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
                "测量当前 CATIA V5 活动零件的实体体积(mm³)、表面积(mm²)，并列出主零件体（MainBody）中的全部特征树节点。",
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

            tools.Add(MakeTool(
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
            return new Dictionary<string, object>
            {
                { "name", name },
                { "description", desc },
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

                case "catia_build_part":
                {
                    string json = GetStr(args, "project_json", "");
                    string outDir = GetStr(args, "output_dir", DefaultOutDir());
                    var spec = JsonFormatter.DeserializeProject(json);
                    var cfg = AppConfig.Load();
                    cfg.GenerateCatiaProcess = false;
                    var res = PipelineRunner.ExecuteProject(spec, cfg, outDir, true, log);
                    return JsonFormatter.Format(js.Serialize(new Dictionary<string, object>
                    {
                        { "success", res.Success },
                        { "part_name", spec.part_name },
                        { "part_path", res.PartPath },
                        { "catscript_path", res.CatScriptPath },
                        { "feature_count", res.CreatedFeatureCount },
                        { "measured_volume_mm3", Math.Round(res.MeasuredVolumeMm3, 2) },
                        { "logs", logLines }
                    }));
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
                            imgRes.PreviewOverlay.Save(overlayPath);
                            imgRes.PreviewOverlay.Dispose();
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
                    object mainBody = ComHelper.GetProp(part, "MainBody");

                    object spa = ComHelper.Call(activeDoc, "GetWorkbench", "SPAWorkbench");
                    object refBody = ComHelper.Call(part, "CreateReferenceFromObject", mainBody);
                    object meas = ComHelper.Call(spa, "GetMeasurable", refBody);
                    double volMm3 = Convert.ToDouble(ComHelper.GetProp(meas, "Volume")) * 1e9;
                    double areaMm2 = Convert.ToDouble(ComHelper.GetProp(meas, "Area")) * 1e6;

                    var featList = new List<string>();
                    object shapes = ComHelper.GetProp(mainBody, "Shapes");
                    int sc = Convert.ToInt32(ComHelper.GetProp(shapes, "Count"));
                    for (int i = 1; i <= sc; i++)
                    {
                        object sh = ComHelper.Call(shapes, "Item", i);
                        featList.Add(Convert.ToString(ComHelper.GetProp(sh, "Name")));
                    }

                    return JsonFormatter.Format(js.Serialize(new Dictionary<string, object>
                    {
                        { "document", docName },
                        { "volume_mm3", Math.Round(volMm3, 2) },
                        { "surface_area_mm2", Math.Round(areaMm2, 2) },
                        { "feature_count", featList.Count },
                        { "features", featList }
                    }));
                }

                case "catia_export_cad":
                {
                    string fmt = GetStr(args, "format", "stp").Trim().TrimStart('.').ToLowerInvariant();
                    string srcPath = GetStr(args, "source_path", "");
                    string outPath = GetStr(args, "output_path", "");

                    object catia = ComHelper.ConnectOrLaunchCatia(log);
                    object doc = !string.IsNullOrEmpty(srcPath) && File.Exists(srcPath)
                        ? ComHelper.Call(ComHelper.GetProp(catia, "Documents"), "Open", srcPath)
                        : ComHelper.GetProp(catia, "ActiveDocument");

                    string docName = Convert.ToString(ComHelper.GetProp(doc, "Name"));
                    string baseName = Path.GetFileNameWithoutExtension(docName);
                    if (string.IsNullOrEmpty(outPath))
                        outPath = Path.Combine(DefaultOutDir(), baseName + "." + fmt);
                    Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                    if (File.Exists(outPath)) File.Delete(outPath);

                    ComHelper.Call(doc, "ExportData", outPath, fmt);
                    long size = File.Exists(outPath) ? new FileInfo(outPath).Length : 0;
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
