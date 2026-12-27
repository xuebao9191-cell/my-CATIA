using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace CatiaAICADCAM.Mcp
{
    internal static class CatiaMeasurements
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        internal static object OptionalItem(object collection, string name)
        {
            try { return ComHelper.Call(collection, "Item", name); }
            catch (System.Runtime.InteropServices.COMException) { return null; }
            catch (System.Reflection.TargetInvocationException ex)
            {
                if (!(ex.InnerException is System.Runtime.InteropServices.COMException)) throw;
                return null;
            }
        }

        internal static string MeasureOutputs(JavaScriptSerializer js, object doc, string name, object part)
        {
            var targets = new List<KeyValuePair<bool, object>>();
            object marker = OptionalItem(ComHelper.GetProp(part, "Parameters"), "WB_OutputNames");
            if (marker != null)
            {
                var ids = js.Deserialize<List<string>>(Convert.ToString(ComHelper.GetProp(marker, "Value")));
                foreach (string id in ids)
                {
                    bool solid = id.StartsWith("B:", StringComparison.Ordinal);
                    object collection = solid ? ComHelper.GetProp(part, "Bodies") :
                        ComHelper.GetProp(ComHelper.Call(ComHelper.GetProp(part, "HybridBodies"), "Item", "Workflow geometry"), "HybridShapes");
                    targets.Add(new KeyValuePair<bool, object>(solid, ComHelper.Call(collection, "Item", id.Substring(2))));
                }
            }
            else
            {
                object body = ComHelper.GetProp(part, "MainBody");
                object features = ComHelper.GetProp(body, "Shapes");
                if (Convert.ToInt32(ComHelper.GetProp(features, "Count")) != 0)
                    targets.Add(new KeyValuePair<bool, object>(true, body));
                else
                {
                    object sets = ComHelper.GetProp(part, "HybridBodies");
                    object wingSet = OptionalItem(sets, "Wing surface");
                    object workflow = OptionalItem(sets, "Workflow geometry");
                    if (wingSet != null)
                    {
                        object surfaces = ComHelper.GetProp(wingSet, "HybridShapes");
                        targets.Add(new KeyValuePair<bool, object>(false, ComHelper.Call(surfaces, "Item", Convert.ToInt32(ComHelper.GetProp(surfaces, "Count")))));
                    }
                    else if (workflow != null)
                    {
                        object wing = OptionalItem(ComHelper.GetProp(workflow, "HybridShapes"), "joined_wing - 双段机翼曲面");
                        if (wing != null) targets.Add(new KeyValuePair<bool, object>(false, wing));
                        else
                        {
                            var bodies = ComHelper.GetProp(part, "Bodies");
                            foreach (var id in new[] { "seat_shell_body", "frame_left_body", "frame_right_body", "front_bridge_body" })
                            {
                                object result = OptionalItem(bodies, id);
                                if (result == null) throw new InvalidOperationException("没有匹配的工作台输出记录。");
                                targets.Add(new KeyValuePair<bool, object>(true, result));
                            }
                        }
                    }
                    else throw new InvalidOperationException("未找到主实体或工作台输出记录。");
                }
            }

            var outputs = new List<object>();
            var featureNames = new List<string>();
            object spa = ComHelper.Call(doc, "GetWorkbench", "SPAWorkbench");
            double volume = 0, area = 0;
            foreach (var target in targets)
            {
                object shape = target.Value;
                string outputName = Convert.ToString(ComHelper.GetProp(shape, "Name"));
                object measure = ComHelper.Call(spa, "GetMeasurable", ComHelper.Call(part, "CreateReferenceFromObject", shape));
                double a = Convert.ToDouble(ComHelper.GetProp(measure, "Area"), Inv) * 1e6;
                double v = target.Key ? Convert.ToDouble(ComHelper.GetProp(measure, "Volume"), Inv) * 1e9 : 0;
                area += a;
                volume += v;
                outputs.Add(new { name = outputName, surface_area_mm2 = Math.Round(a, 2), volume_mm3 = target.Key ? (double?)Math.Round(v, 2) : null });
                if (!target.Key) { featureNames.Add(outputName); continue; }
                object shapes = ComHelper.GetProp(shape, "Shapes");
                int count = Convert.ToInt32(ComHelper.GetProp(shapes, "Count"));
                for (int i = 1; i <= count; i++)
                    featureNames.Add(Convert.ToString(ComHelper.GetProp(ComHelper.Call(shapes, "Item", i), "Name")));
            }
            return js.Serialize(new { document = name, volume_mm3 = volume > 0 ? (double?)Math.Round(volume, 2) : null,
                surface_area_mm2 = Math.Round(area, 2), feature_count = featureNames.Count, features = featureNames, outputs = outputs });
        }
    }
}
