using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CatiaAICADCAM.Mcp
{
    // This executable deliberately exposes only template and native-dimension operations.
    internal static class ParametricTools
    {
        private static Map Text(string hint)
        {
            return new Map { { "type", "string" }, { "minLength", 1 }, { "description", hint } };
        }

        private static Map Fields(Map props, params string[] required)
        {
            return new Map { { "type", "object" }, { "properties", props }, { "required", required }, { "additionalProperties", false } };
        }

        private static Map Tool(string name, string description, Map schema, bool readOnly)
        {
            return new Map {
                { "name", "catia_param_" + name }, { "description", description }, { "inputSchema", schema },
                { "annotations", new Map { { "readOnlyHint", readOnly }, { "destructiveHint", false }, { "openWorldHint", false } } }
            };
        }

        internal static List<object> GetToolDefinitions()
        {
            var template = Text("来自 catia_param_templates 的模板 ID。");
            var name = Text("新零件名，不含目录或扩展名。已有文件不会被替换。");
            var output = Text("可选输出文件夹的绝对路径，默认 output/parametric。");
            var source = Text("工作台参数化 CATPart 文件的本机绝对路径。");
            var dims = new Map { { "type", "object" }, { "description", "只填写要改动的参数，值为毫米数值。" },
                { "additionalProperties", new { type = "number" } } };
            var row = Fields(new Map { { "part_name", name }, { "parameters_mm", dims } }, "part_name");
            var many = new Map { { "type", "array" }, { "items", row }, { "minItems", 1 } };
            var csv = Text("模板参数表 CSV 的本机绝对路径。和 template、variants 二选一。");
            var viewpoint = Text("CATIA 标准方向，默认 isometric。saved 使用文件中保存的视角。");
            viewpoint["enum"] = PartImages.Views;
            var check = Fields(new Map { { "template", template }, { "part_name", name }, { "parameters_mm", dims },
                { "variants", many }, { "csv_path", csv }, { "output_dir", output } });
            var batch = Fields(new Map { { "template", template }, { "variants", many }, { "csv_path", csv }, { "output_dir", output } });
            return new List<object>
            {
                Tool("templates", "列出本地曲面模板、默认参数、单位和参数约束，不需要 CATIA。", Fields(new Map()), true),
                Tool("validate", "不启动 CATIA。校验单件、批量参数或 CSV，返回补全的尺寸。提供输出目录时也查重。", check, true),
                Tool("preview", "在内存里画一组参数的轮廓示意 PNG，不启动 CATIA。实际成型后请用 view 核实。",
                    Fields(new Map { { "template", template }, { "part_name", name }, { "parameters_mm", dims } }, "template"), true),
                Tool("build", "从模板建一个新 CATPart 并保存可复用的 .plan.json，返回实测值。",
                    Fields(new Map { { "template", template }, { "part_name", name }, { "parameters_mm", dims },
                        { "output_dir", output } }, "template", "part_name"), false),
                Tool("batch", "按 template 和 variants 数组或 csv_path 批量建模。所有行校验通过才启动 CATIA。", batch, false),
                Tool("inspect", "读取已保存的工作台零件，返回实际尺寸、约束、关系数量、特征树摘要、面积或体积。不会保存源文件。",
                    Fields(new Map { { "source_path", source } }, "source_path"), true),
                Tool("view", "通过 CATIA 自带的视口获取指定 CATPart 的 PNG 视图。不拍摄桌面，不修改保存的源文件。",
                    Fields(new Map { { "source_path", Text("已保存 CATPart 的本机绝对路径。") }, { "view", viewpoint } }, "source_path"), true),
                Tool("derive", "基于已保存的工作台零件创建新副本，修改原生长度参数并更新几何，实测后另存到新路径。",
                    Fields(new Map { { "source_path", source }, { "part_name", name }, { "parameters_mm", dims },
                        { "output_dir", output } }, "source_path", "part_name", "parameters_mm"), false),
                Tool("compare", "读取两个同类零件，列出尺寸变化、关系数量、各输出和合计的面积及体积差值（后者减前者）。",
                    Fields(new Map { { "before_path", source }, { "after_path", source } }, "before_path", "after_path"), true)
            };
        }

        private static string Required(Map args, string key)
        {
            object value;
            if (!args.TryGetValue(key, out value) || !(value is string) || string.IsNullOrWhiteSpace((string)value))
                throw new ArgumentException("缺少有效的 " + key);
            return ((string)value).Trim();
        }

        internal static string LocalPath(string path)
        {
            if (path.Length < 3 || !char.IsLetter(path[0]) || path[1] != ':' ||
                (path[2] != '\\' && path[2] != '/') || path.IndexOf(':', 2) >= 0)
                throw new ArgumentException("请使用本机盘符开头的绝对路径。");
            return Path.GetFullPath(path);
        }

        private static Dictionary<string, double> Values(Map args)
        {
            var result = new Dictionary<string, double>();
            if (!args.ContainsKey("parameters_mm")) return result;
            var raw = args["parameters_mm"] as Map;
            if (raw == null) throw new ArgumentException("parameters_mm 须为参数对象。");
            foreach (var item in raw)
            {
                var v = item.Value;
                if (!(v is int || v is long || v is decimal || v is double))
                    throw new ArgumentException(item.Key + " 须填写毫米数值，不含单位。");
                var value = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (!SurfaceWorkflowPlan.IsFinite(value)) throw new ArgumentException("非有限尺寸 " + item.Key);
                result.Add(item.Key, value);
            }
            return result;
        }

        private static void CheckFields(string name, Map args)
        {
            foreach (Map tool in GetToolDefinitions())
            {
                if ((string)tool["name"] != name) continue;
                var schema = (Map)tool["inputSchema"];
                foreach (string key in args.Keys)
                    if (!((Map)schema["properties"]).ContainsKey(key)) throw new ArgumentException("未知字段 " + key);
                foreach (string key in (string[])schema["required"])
                    if (!args.ContainsKey(key)) throw new ArgumentException("缺少字段 " + key);
                return;
            }
            throw new ArgumentException("未知的参数化工具 " + name);
        }

        private static ParameterTable ReadTable(Map args, bool mustBatch)
        {
            if (args.ContainsKey("csv_path"))
            {
                if (args.ContainsKey("variants") || args.ContainsKey("template") || args.ContainsKey("part_name") || args.ContainsKey("parameters_mm"))
                    throw new ArgumentException("csv_path 不能与手填方案混用。");
                string file = LocalPath(Required(args, "csv_path"));
                if (!string.Equals(Path.GetExtension(file), ".csv", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("请指定 CSV 文件。");
                return ParameterTable.FromCsv(file);
            }
            var table = ParameterTable.Open(Required(args, "template"));
            if (!args.ContainsKey("variants"))
            {
                if (mustBatch) throw new ArgumentException("批量生成须提供 variants 或 csv_path。");
                table.Rows.Add(table.Create(Required(args, "part_name"), Values(args)));
            }
            else
            {
                var rows = args["variants"] as IList;
                if (rows == null || rows.Count == 0 || args.ContainsKey("part_name") || args.ContainsKey("parameters_mm"))
                    throw new ArgumentException("variants 必须为非空数组，零件名及尺寸应放在数组各项内。");
                for (int i = 0; i < rows.Count; i++)
                {
                    try
                    {
                        var r = rows[i] as Map;
                        if (r == null) throw new ArgumentException("每行应包含 part_name 和可选的 parameters_mm。");
                        foreach (string key in r.Keys)
                            if (key != "part_name" && key != "parameters_mm") throw new ArgumentException("未知字段 " + key);
                        table.Rows.Add(table.Create(Required(r, "part_name"), Values(r)));
                    }
                    catch (Exception ex) { throw new ArgumentException("第 " + (i+1) + " 组 · " + ex.Message); }
                }
            }
            return table;
        }

        internal static McpAnswer ExecuteTool(string tool, Map args)
        {
            CheckFields(tool, args);
            var js = new JavaScriptSerializer { MaxJsonLength = 4194304 };
            string directory = args.ContainsKey("output_dir") ? LocalPath(Required(args, "output_dir")) :
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output", "parametric");
            switch (tool)
            {
                case "catia_param_templates":
                    return js.Serialize(new { unit = "mm", templates = ParameterTable.Catalog() });
                case "catia_param_preview":
                    var tableForImage = ParameterTable.Open(Required(args, "template"));
                    var previewPlan = tableForImage.Create(args.ContainsKey("part_name") ? Required(args, "part_name") :
                        tableForImage.Source.part_name, Values(args));
                    return PartImages.Preview(previewPlan, tableForImage.Template);
                case "catia_param_view":
                    return PartImages.Capture(LocalPath(Required(args, "source_path")),
                        args.ContainsKey("view") ? Required(args, "view") : "isometric");
                case "catia_param_inspect":
                    return js.Serialize(NativePart.Inspect(LocalPath(Required(args, "source_path"))));
                case "catia_param_compare":
                    return js.Serialize(NativePart.Compare(LocalPath(Required(args, "before_path")), LocalPath(Required(args, "after_path"))));
                case "catia_param_derive":
                    return js.Serialize(NativePart.Derive(LocalPath(Required(args, "source_path")), directory,
                        Required(args, "part_name"), Values(args)));
            }

            var table = ReadTable(args, tool == "catia_param_batch");
            bool check = tool == "catia_param_validate";
            table.CheckTargets(check && !args.ContainsKey("output_dir") ? null : directory);
            var rows = new List<object>();
            if (check)
            {
                foreach (var row in table.Rows)
                    rows.Add(new { part_name = row.part_name, file_name = CatiaCadEngine.SafeName(row.part_name, "SurfaceModel", 1) + ".CATPart",
                        parameters_mm = row.surface_workflow.parameters_mm,
                        steps = row.surface_workflow.steps.Count, outputs = row.surface_workflow.results });
            }
            else
            {
                var results = table.BuildAll(directory, new AppConfig(), s => Console.Error.WriteLine(s));
                for (int i = 0; i < results.Count; i++)
                {
                    var res = results[i];
                    var row = table.Rows[i];
                    rows.Add(new { part_name = row.part_name, parameters_mm = row.surface_workflow.parameters_mm,
                        part_path = res.PartPath, plan_path = Path.ChangeExtension(res.PartPath, ".plan.json"),
                        surface_area_m2 = res.SurfaceAreaM2,
                        volume_mm3 = res.MeasuredVolumeMm3 > 0 ? (double?)Math.Round(res.MeasuredVolumeMm3, 2) : null });
                }
            }
            return js.Serialize(new { success = true, check_only = check, template = table.Template, count = rows.Count, rows = rows });
        }
    }
}
