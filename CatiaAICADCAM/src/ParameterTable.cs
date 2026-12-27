using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.VisualBasic.FileIO;

namespace CatiaAICADCAM
{
    // One CSV is one family of parts. Omitted columns retain template defaults.
    internal sealed class ParameterTable
    {
        internal readonly string Template;
        internal readonly PartProjectSpec Source;
        internal readonly List<PartProjectSpec> Rows = new List<PartProjectSpec>();
        private readonly string _sourceJson;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private ParameterTable(string file)
        {
            Template = Path.GetFileNameWithoutExtension(file);
            _sourceJson = File.ReadAllText(file, Encoding.UTF8);
            Source = JsonFormatter.DeserializeProject(_sourceJson);
            if (Source.surface_workflow == null || Source.surface_workflow.parameters_mm == null ||
                Source.surface_workflow.parameters_mm.Count == 0)
                throw new ArgumentException("请选择包含尺寸参数的通用曲面模板。");
            SurfaceWorkflowPlan.Validate(Source);
        }

        internal static string PresetsDir
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "presets"); }
        }

        internal static ParameterTable Open(string template)
        {
            if (string.IsNullOrWhiteSpace(template) || template.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                template == "." || template == "..")
                throw new ArgumentException("模板名应是 presets 内的文件名，不含路径和扩展名。");
            string file = Path.Combine(PresetsDir, template + ".json");
            if (!File.Exists(file)) throw new ArgumentException("找不到参数模板 " + template);
            return new ParameterTable(file);
        }

        internal static List<object> Catalog()
        {
            var result = new List<object>();
            var paths = Directory.GetFiles(PresetsDir, "*.json");
            Array.Sort(paths, StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                var spec = JsonFormatter.DeserializeProject(File.ReadAllText(path, Encoding.UTF8));
                var wf = spec.surface_workflow;
                if (wf == null || wf.parameters_mm == null || wf.parameters_mm.Count == 0) continue;
                SurfaceWorkflowPlan.Validate(spec);
                result.Add(new { template = Path.GetFileNameWithoutExtension(path), label = wf.template_label,
                    part_name = spec.part_name, parameters_mm = wf.parameters_mm, parameter_info = wf.parameter_info });
            }
            return result;
        }

        internal static string Label(SurfaceWorkflowSpec wf, string key)
        {
            ParameterInfoSpec info;
            return wf.parameter_info != null && wf.parameter_info.TryGetValue(key, out info) && info != null &&
                !string.IsNullOrWhiteSpace(info.label) ? info.label : key;
        }

        internal static string ValidatePartName(string partName)
        {
            if (string.IsNullOrWhiteSpace(partName)) throw new ArgumentException("请填写零件名 part_name。");
            partName = partName.Trim();
            if (partName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || "=+-@".IndexOf(partName[0]) >= 0)
                throw new ArgumentException("零件名不能是路径或电子表格公式。");
            string safe = CatiaCadEngine.SafeName(partName, "", 0);
            if (safe == "_0" || System.Text.RegularExpressions.Regex.IsMatch(safe, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)
                || partName.EndsWith(".CATPart", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请填写有效零件名，不能使用 Windows 保留名或 .CATPart 扩展名。");
            return partName;
        }

        internal PartProjectSpec Create(string partName, IDictionary<string, double> values)
        {
            partName = ValidatePartName(partName);
            var spec = JsonFormatter.DeserializeProject(_sourceJson);
            spec.part_name = partName;
            spec.machine_type = "cad_only";
            var dimensions = spec.surface_workflow.parameters_mm;
            foreach (var pair in values)
            {
                if (!dimensions.ContainsKey(pair.Key)) throw new ArgumentException("模板中没有参数 " + pair.Key);
                dimensions[pair.Key] = pair.Value;
            }
            SurfaceWorkflowPlan.Validate(spec);
            return spec;
        }

        internal static ParameterTable FromCsv(string file)
        {
            using (var csv = new TextFieldParser(file, Encoding.UTF8, true))
            {
                csv.SetDelimiters(",");
                csv.HasFieldsEnclosedInQuotes = true;
                csv.TrimWhiteSpace = true;
                string[] header = csv.ReadFields();
                if (header == null || header.Length < 3 || header[0] != "template" || header[1] != "part_name")
                    throw new ArgumentException("参数表前两列应为 template,part_name，后接至少一个尺寸列（mm）。");
                if (new HashSet<string>(header, StringComparer.OrdinalIgnoreCase).Count != header.Length)
                    throw new ArgumentException("CSV 含重复列名。");
                ParameterTable table = null;
                while (!csv.EndOfData)
                {
                    long line = csv.LineNumber;
                    try
                    {
                        string[] fields = csv.ReadFields();
                        if (fields == null || fields.Length != header.Length) throw new ArgumentException("列数与表头不一致。");
                        if (table == null) table = Open(fields[0]);
                        if (fields[0] != table.Template) throw new ArgumentException("同一张表请使用同一个模板。");
                        var values = new Dictionary<string, double>();
                        for (int i = 2; i < fields.Length; i++)
                        {
                            double value;
                            if (!double.TryParse(fields[i], NumberStyles.Float, Inv, out value) || !SurfaceWorkflowPlan.IsFinite(value))
                                throw new ArgumentException(header[i] + " 需要有效数字，单位为 mm。");
                            values.Add(header[i], value);
                        }
                        table.Rows.Add(table.Create(fields[1], values));
                    }
                    catch (Exception ex) { throw new ArgumentException("CSV 第 " + line + " 行 · " + ex.Message, ex); }
                }
                if (table == null) throw new ArgumentException("CSV 缺少数据行。");
                table.CheckTargets(null);
                return table;
            }
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        internal string ToCsv()
        {
            CheckTargets(null);
            var keys = Source.surface_workflow.parameters_mm.Keys;
            var sb = new StringBuilder("template,part_name");
            foreach (string key in keys) sb.Append(',').Append(key);
            sb.AppendLine();
            foreach (var row in Rows)
            {
                sb.Append(Quote(Template)).Append(',').Append(Quote(row.part_name));
                foreach (string key in keys) sb.Append(',').Append(row.surface_workflow.parameters_mm[key].ToString("R", Inv));
                sb.AppendLine();
            }
            return sb.ToString();
        }

        internal void CheckTargets(string directory)
        {
            if (Rows.Count == 0) throw new ArgumentException("请至少保留一组参数。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in Rows)
            {
                SurfaceWorkflowPlan.Validate(row);
                string name = CatiaCadEngine.SafeName(row.part_name, "SurfaceModel", 1);
                if (!names.Add(name)) throw new ArgumentException("输出文件名重复：" + name);
                if (directory == null) continue;
                string target = Path.Combine(directory, name);
                PipelineRunner.CheckNewFile(target + ".CATPart");
                PipelineRunner.CheckNewFile(target + ".plan.json");
            }
        }

        internal List<ExecutionResult> BuildAll(string directory, AppConfig cfg, Action<string> log)
        {
            return CatiaOperation.Run(() => BuildCore(directory, cfg, log));
        }

        private List<ExecutionResult> BuildCore(string directory, AppConfig cfg, Action<string> log)
        {
            CheckTargets(directory);
            int completed = 0;
            var created = new List<ExecutionResult>();
            foreach (var row in Rows)
            {
                log(string.Format(Inv, "参数表 {0}/{1} · {2}", completed + 1, Rows.Count, row.part_name));
                try
                {
                    var res = PipelineRunner.ExecuteProject(row, cfg, directory, true, log);
                    var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    PipelineRunner.WriteNewFile(Path.ChangeExtension(res.PartPath, ".plan.json"),
                        JsonFormatter.Format(js.Serialize(row)), Encoding.UTF8);
                    log("已保存 " + res.PartPath + PipelineRunner.MeasurementText(res));
                    created.Add(res);
                    completed++;
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("已完成 " + completed + "/" + Rows.Count + " 组，停止于 " +
                        row.part_name + " · " + ex.Message, ex);
                }
            }
            return created;
        }
    }
}
