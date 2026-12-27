using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CatiaAICADCAM.Mcp
{
    // Read saved data in a new document. No user document is closed, written, or activated for editing.
    internal static class NativePart
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal sealed class Measurement
        {
            public string name { get; set; }
            public double surface_area_mm2 { get; set; }
            public double? volume_mm3 { get; set; }
        }

        internal sealed class Snapshot
        {
            public string part_path;
            public Dictionary<string, double> parameters_mm;
            public Dictionary<string, ParameterInfoSpec> parameter_info;
            public int relation_count;
            public double surface_area_mm2;
            public double? volume_mm3;
            public List<Measurement> outputs;
            public object feature_tree;
        }

        private static Dictionary<string, ParameterInfoSpec> Inputs(object parameters, JavaScriptSerializer js)
        {
            object marker = CatiaMeasurements.OptionalItem(parameters, "WB_ParameterInfo");
            if (marker != null)
            {
                var rules = js.Deserialize<Dictionary<string, ParameterInfoSpec>>(Convert.ToString(ComHelper.GetProp(marker, "Value")));
                if (rules != null && rules.Count > 0) return rules;
                throw new ArgumentException("零件的工作台参数说明无效。");
            }
            // Early workbench files predate the metadata. Recognize only the known native feature sets.
            foreach (var pair in new[] { new[] { "tip_span", "06_surface_two_panel_wing" }, new[] { "seat_width", "05_surface_seat" } })
            {
                if (CatiaMeasurements.OptionalItem(parameters, pair[0]) == null) continue;
                var info = ParameterTable.Open(pair[1]).Source.surface_workflow.parameter_info;
                if (info != null) return info;
            }
            throw new ArgumentException("未找到可编辑的工作台长度参数。请使用通用曲面模板生成的 CATPart。");
        }

        private static Snapshot ReadSnapshot(object doc, string path, JavaScriptSerializer js, object part,
            SurfaceWorkflowSpec spec)
        {
            var data = js.Deserialize<Map>(CatiaMeasurements.MeasureOutputs(js, doc, Path.GetFileName(path), part));
            double area = Convert.ToDouble(data["surface_area_mm2"], Inv);
            double? volume = data["volume_mm3"] == null ? null : (double?)Convert.ToDouble(data["volume_mm3"], Inv);
            FeatureRules.Positive(area, "结果面积");
            if (volume.HasValue) FeatureRules.Positive(volume.Value, "结果体积");
            return new Snapshot {
                part_path = path, parameters_mm = spec.parameters_mm, parameter_info = spec.parameter_info,
                feature_tree = FeatureTree(part),
                relation_count = Convert.ToInt32(ComHelper.GetProp(ComHelper.GetProp(part, "Relations"), "Count"), Inv),
                surface_area_mm2 = area, volume_mm3 = volume, outputs = js.ConvertToType<List<Measurement>>(data["outputs"])
            };
        }

        private static List<object> FeatureTree(object part)
        {
            var groups = new List<object>();
            foreach (bool solid in new[] { false, true })
            {
                object sets = ComHelper.GetProp(part, solid ? "Bodies" : "HybridBodies");
                int count = Convert.ToInt32(ComHelper.GetProp(sets, "Count"), Inv);
                for (int i = 1; i <= Math.Min(count, 64); i++)
                {
                    object group = ComHelper.Call(sets, "Item", i);
                    string name = Convert.ToString(ComHelper.GetProp(group, "Name"));
                    object features = ComHelper.GetProp(group, solid ? "Shapes" : "HybridShapes");
                    int n = Convert.ToInt32(ComHelper.GetProp(features, "Count"), Inv);
                    if (n == 0) continue;
                    int limit = name == "Workflow construction" ? 3 : 100;
                    var names = new List<string>();
                    for (int j = 1; j <= Math.Min(n, limit); j++)
                        names.Add(Convert.ToString(ComHelper.GetProp(ComHelper.Call(features, "Item", j), "Name")));
                    groups.Add(new { name = name, kind = solid ? "body" : "geometry", count = n, features = names, truncated = n > limit });
                }
            }
            return groups;
        }

        internal static Snapshot Inspect(string path)
        {
            return InNewDocument(path, null, null);
        }

        internal static object Derive(string source, string directory, string partName, Dictionary<string, double> values)
        {
            if (values.Count == 0) throw new ArgumentException("请填写要修改的 parameters_mm。");
            partName = ParameterTable.ValidatePartName(partName);
            string file = Path.Combine(directory, CatiaCadEngine.SafeName(partName, "Variant", 1) + ".CATPart");
            PipelineRunner.CheckNewFile(file);
            var after = InNewDocument(source, file, values);
            return new { success = true, source_path = source, part_path = file, applied_mm = values, result = after };
        }

        private static Snapshot InNewDocument(string source, string target, Dictionary<string, double> edits)
        {
            return WithCopy(source, false, (catia, copy) =>
            {
                var js = new JavaScriptSerializer();
                object part = ComHelper.GetProp(copy, "Part");
                object parameters = ComHelper.GetProp(part, "Parameters");
                var spec = new SurfaceWorkflowSpec { parameter_info = Inputs(parameters, js) };
                var inputs = new Map();
                foreach (string key in spec.parameter_info.Keys)
                {
                    object p = CatiaMeasurements.OptionalItem(parameters, key);
                    if (p == null) throw new ArgumentException("找不到原生参数 " + key);
                    inputs.Add(key, p);
                    spec.parameters_mm.Add(key, Convert.ToDouble(ComHelper.GetProp(p, "Value"), Inv));
                }
                if (target == null) return ReadSnapshot(copy, source, js, part, spec);

                foreach (var pair in edits)
                {
                    if (!inputs.ContainsKey(pair.Key)) throw new ArgumentException("未声明的参数 " + pair.Key);
                    if (Convert.ToBoolean(ComHelper.GetProp(inputs[pair.Key], "ReadOnly"), Inv))
                        throw new InvalidOperationException("参数只读 " + pair.Key);
                    spec.parameters_mm[pair.Key] = pair.Value;
                }
                SurfaceWorkflowPlan.ValidateDimensions(spec);
                foreach (var pair in edits)
                    ComHelper.Call(inputs[pair.Key], "ValuateFromString", pair.Value.ToString("0.################", Inv) + "mm");
                ComHelper.Call(part, "Update");
                foreach (var pair in inputs)
                {
                    double actual = Convert.ToDouble(ComHelper.GetProp(pair.Value, "Value"), Inv);
                    if (!SurfaceWorkflowPlan.IsFinite(actual) || Math.Abs(actual - spec.parameters_mm[pair.Key]) > 1e-6)
                        throw new InvalidOperationException("CATIA 参数回读与目标不符 " + pair.Key);
                    spec.parameters_mm[pair.Key] = actual;
                }
                var result = ReadSnapshot(copy, target, js, part, spec);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                PipelineRunner.CheckNewFile(target);
                ComHelper.Call(copy, "SaveAs", target);
                if (!File.Exists(target) || new FileInfo(target).Length == 0) throw new IOException("CATPart 保存后未能验证。");
                return result;
            });
        }

        internal static T WithCopy<T>(string source, bool render, Func<object, object, T> action)
        {
            if (!File.Exists(source) || !Path.GetExtension(source).Equals(".CATPart", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请指定存在的 CATPart 文件。只读取磁盘上已保存的版本。");
            object catia = ComHelper.ConnectOrLaunchCatia(msg => Console.Error.WriteLine(msg));
            object docs = ComHelper.GetProp(catia, "Documents");
            object refresh = ComHelper.GetProp(catia, "RefreshDisplay");
            object copy = null;
            try
            {
                ComHelper.SetProp(catia, "RefreshDisplay", render);
                copy = ComHelper.Call(docs, "NewFrom", source);
                return action(catia, copy);
            }
            finally
            {
                try
                {
                    if (copy != null)
                    {
                        // Only this operation's new document is ever closed.
                        object alerts = ComHelper.GetProp(catia, "DisplayFileAlerts");
                        try { ComHelper.SetProp(catia, "DisplayFileAlerts", false); ComHelper.Call(copy, "Close"); }
                        finally { ComHelper.SetProp(catia, "DisplayFileAlerts", alerts); }
                    }
                }
                finally { ComHelper.SetProp(catia, "RefreshDisplay", refresh); }
            }
        }

        internal static object Compare(string beforePath, string afterPath)
        {
            Snapshot before = Inspect(beforePath), after = Inspect(afterPath);
            if (!new HashSet<string>(before.parameters_mm.Keys).SetEquals(after.parameters_mm.Keys) ||
                before.volume_mm3.HasValue != after.volume_mm3.HasValue)
                throw new ArgumentException("两份零件的参数名或结果类型不同，无法直接比较。");
            var changed = new Map();
            foreach (var pair in after.parameters_mm)
            {
                double initial = before.parameters_mm[pair.Key];
                if (Math.Abs(pair.Value - initial) > 1e-8)
                    changed.Add(pair.Key, new { before = initial, after = pair.Value, delta = Math.Round(pair.Value - initial, 9) });
            }
            var outputChanges = new List<object>();
            foreach (var item in after.outputs)
            {
                var old = before.outputs.Find(x => x.name == item.name);
                if (old == null || old.volume_mm3.HasValue != item.volume_mm3.HasValue)
                    throw new ArgumentException("两份零件的输出项不同，无法比较 " + item.name);
                outputChanges.Add(new {
                    name = item.name,
                    before_area_mm2 = old.surface_area_mm2, after_area_mm2 = item.surface_area_mm2,
                    delta_area_mm2 = Math.Round(item.surface_area_mm2 - old.surface_area_mm2, 2),
                    before_volume_mm3 = old.volume_mm3, after_volume_mm3 = item.volume_mm3,
                    delta_volume_mm3 = item.volume_mm3.HasValue ?
                        (double?)Math.Round(item.volume_mm3.Value - old.volume_mm3.Value, 2) : null
                });
            }
            if (before.outputs.Count != after.outputs.Count) throw new ArgumentException("两份零件的输出项数量不同，无法比较。");
            return new {
                before_path = beforePath, after_path = afterPath, changes_mm = changed,
                before_relations = before.relation_count, after_relations = after.relation_count, outputs = outputChanges,
                before_area_mm2 = before.surface_area_mm2, after_area_mm2 = after.surface_area_mm2,
                delta_area_mm2 = Math.Round(after.surface_area_mm2 - before.surface_area_mm2, 2),
                before_volume_mm3 = before.volume_mm3, after_volume_mm3 = after.volume_mm3,
                delta_volume_mm3 = before.volume_mm3.HasValue ? (double?)Math.Round(after.volume_mm3.Value - before.volume_mm3.Value, 2) : null
            };
        }
    }
}
