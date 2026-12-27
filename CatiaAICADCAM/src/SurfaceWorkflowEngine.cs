using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CatiaAICADCAM
{
    internal sealed class SurfaceWorkflowEngine
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly object _doc;
        private readonly object _part;
        private readonly object _factory;
        private readonly object _parameters;
        private readonly object _relations;
        private readonly object _construction;
        private readonly object _geometry;
        private readonly SurfaceWorkflowPlan _plan;
        private readonly Dictionary<string, object> _features = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, object> _bodies = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _parameterNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private int _formulaNumber;

        private SurfaceWorkflowEngine(object doc, SurfaceWorkflowPlan plan)
        {
            _doc = doc;
            _part = ComHelper.GetProp(doc, "Part");
            _factory = ComHelper.GetProp(_part, "HybridShapeFactory");
            _parameters = ComHelper.GetProp(_part, "Parameters");
            _relations = ComHelper.GetProp(_part, "Relations");
            _plan = plan;
            _construction = AddSet("Workflow construction");
            _geometry = AddSet("Workflow geometry");
        }

        internal static ExecutionResult Execute(PartProjectSpec project, string outDir, Action<string> log)
        {
            SurfaceWorkflowPlan plan = SurfaceWorkflowPlan.Validate(project);
            SurfaceWorkflowSpec workflow = project.surface_workflow;
            outDir = Path.GetFullPath(outDir);
            string name = CatiaCadEngine.SafeName(project.part_name, "SurfaceModel", 1);
            string path = Path.Combine(outDir, name + ".CATPart");
            PipelineRunner.CheckNewFile(path);
            Directory.CreateDirectory(outDir);

            log("开始运行曲面流程，" + workflow.steps.Count + " 个命名步骤。");
            object catia = ComHelper.ConnectOrLaunchCatia(log, false);
            object doc = ComHelper.Call(ComHelper.GetProp(catia, "Documents"), "Add", "Part");
            object refreshDisplay = ComHelper.GetProp(catia, "RefreshDisplay");
            bool saved = false;
            try
            {
                ComHelper.SetProp(catia, "RefreshDisplay", false);
                var engine = new SurfaceWorkflowEngine(doc, plan);
                ExecutionResult result = engine.Build(workflow, log);
                PipelineRunner.CheckNewFile(path);
                ComHelper.Call(doc, "SaveAs", path);
                saved = true;
                result.PartPath = path;
                result.Success = true;
                log("曲面流程已保存：" + path);
                return result;
            }
            finally
            {
                ComHelper.SetProp(catia, "RefreshDisplay", refreshDisplay);
                if (saved)
                {
                    try
                    {
                        ComHelper.Call(doc, "Activate");
                        object viewer = ComHelper.GetProp(ComHelper.GetProp(catia, "ActiveWindow"), "ActiveViewer");
                        ComHelper.Call(viewer, "Reframe");
                    }
                    catch (Exception ex) { log("已保存模型，视图刷新失败：" + ex.Message); }
                }
                else
                {
                    try { ComHelper.Call(doc, "Close"); }
                    catch (Exception ex) { log("临时零件关闭失败：" + ex.Message); }
                }
            }
        }

        private ExecutionResult Build(SurfaceWorkflowSpec workflow, Action<string> log)
        {
            foreach (var pair in workflow.parameters_mm)
            {
                object parameter = ComHelper.Call(_parameters, "CreateDimension", pair.Key, "LENGTH", 0.0);
                ComHelper.Call(parameter, "ValuateFromString", LengthNumber(pair.Value) + "mm");
                _parameterNames.Add(pair.Key, Convert.ToString(ComHelper.Call(_parameters, "GetNameToUseInRelation", parameter)));
            }
            foreach (SurfaceStepSpec step in workflow.steps)
            {
                log("  " + step.id + " · " + step.type);
                try
                {
                    object shape = Create(step);
                    ComHelper.SetProp(shape, "Name", string.IsNullOrWhiteSpace(step.name) ? step.id : step.id + " - " + step.name);
                    Update(shape);
                    _features.Add(step.id, shape);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("CATIA 步骤 " + step.id + "（" + step.type + "）执行失败：" + ex.Message, ex);
                }
            }
            ComHelper.Call(_part, "Update");
            var result = new ExecutionResult { CreatedFeatureCount = workflow.steps.Count };
            object spa = ComHelper.Call(_doc, "GetWorkbench", "SPAWorkbench");
            var finalShapes = new HashSet<object>();
            var outputNames = new List<string>();
            double area = 0.0;
            double volume = 0.0;
            foreach (string id in workflow.results)
            {
                object shape;
                bool solid = _bodies.TryGetValue(id, out shape);
                if (!solid)
                    shape = _features[id];
                if (!finalShapes.Add(shape))
                    throw new ArgumentException("结果 " + id + " 与另一个输出属于同一个实体。");
                outputNames.Add((solid ? "B:" : "S:") + Convert.ToString(ComHelper.GetProp(shape, "Name")));
                object measured = ComHelper.Call(spa, "GetMeasurable", Reference(shape));
                double value = Convert.ToDouble(ComHelper.GetProp(measured, solid ? "Volume" : "Area"), Invariant);
                if (!SurfaceWorkflowPlan.IsFinite(value) || value <= 0)
                    throw new InvalidOperationException("结果 " + id + " 没有有效的" + (solid ? "体积。" : "面积。"));
                if (solid)
                    volume += value;
                else
                    area += value;
                log(string.Format(Invariant, "  输出 {0} · {1:0.####} {2}", id, solid ? value * 1e9 : value, solid ? "mm³" : "m²"));
            }
            result.MeasuredVolumeMm3 = volume * 1e9;
            if (area > 0.0)
                result.SurfaceAreaM2 = area;
            if (workflow.parameters_mm.Count > 0)
            {
                var info = new Dictionary<string, ParameterInfoSpec>();
                foreach (string key in workflow.parameters_mm.Keys)
                {
                    ParameterInfoSpec rule;
                    info[key] = workflow.parameter_info != null && workflow.parameter_info.TryGetValue(key, out rule) ?
                        rule : new ParameterInfoSpec();
                }
                ComHelper.Call(_parameters, "CreateString", "WB_ParameterInfo",
                    new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(info));
            }
            // Keep the selected output names so a later measurement never counts construction lofts.
            ComHelper.Call(_parameters, "CreateString", "WB_OutputNames",
                new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(outputNames));
            SetVisibility(workflow, finalShapes);
            return result;
        }

        private object Create(SurfaceStepSpec step)
        {
            List<object> inputs = References(step.inputs);
            switch (step.type)
            {
                case "point":
                    return AddPoint(step.id, _plan.Coordinates(step.points[0]), _geometry);
                case "plane":
                    SurfaceLength distance = _plan.ReadLength(step.distance_mm);
                    double[] normal = SurfaceWorkflowPlan.Direction(step.direction);
                    object plane = ComHelper.Call(_factory, "AddNewPlaneEquation", normal[0], normal[1], normal[2], distance.Value);
                    Append(_geometry, plane);
                    Bind(plane, "D", distance);
                    return plane;
                case "line":
                    return Append(_geometry, ComHelper.Call(_factory, "AddNewLinePtPt", inputs[0], inputs[1]));
                case "spline":
                case "polyline":
                    return BuildCurve(step, inputs);
                case "naca4412":
                    return BuildAirfoil(step.id);
                case "extremum":
                    double[] v = SurfaceWorkflowPlan.Direction(step.direction);
                    object direction = ComHelper.Call(_factory, "AddNewDirectionByCoord", v[0], v[1], v[2]);
                    return Append(_geometry, ComHelper.Call(_factory, "AddNewExtremum", inputs[0], direction, step.side < 0 ? 0 : 1));
                case "scale":
                    SurfaceLength target = _plan.ReadLength(step.distance_mm);
                    object scaling = ComHelper.Call(_factory, "AddNewHybridScaling", inputs[0], inputs[1], target.Value / step.base_mm);
                    Append(_geometry, scaling);
                    Bind(scaling, "Ratio", target, step.base_mm);
                    return scaling;
                case "rotate":
                    object axis = inputs[1];
                    if (step.direction != null)
                    {
                        double[] vector = SurfaceWorkflowPlan.Direction(step.direction);
                        object axisDirection = ComHelper.Call(_factory, "AddNewDirectionByCoord", vector[0], vector[1], vector[2]);
                        object axisLine = Append(_construction, ComHelper.Call(_factory, "AddNewLinePtDir", axis, axisDirection, -100.0, 100.0, false));
                        Update(axisLine);
                        axis = Reference(axisLine);
                    }
                    return Append(_geometry, ComHelper.Call(_factory, "AddNewRotate", inputs[0], axis, step.angle_deg));
                case "translate":
                    object moved = ComHelper.Call(_factory, "AddNewEmptyTranslate");
                    ComHelper.SetProp(moved, "ElemToTranslate", inputs[0]);
                    ComHelper.SetProp(moved, "VectorType", 1);
                    ComHelper.SetProp(moved, "FirstPoint", inputs[1]);
                    ComHelper.SetProp(moved, "SecondPoint", inputs[2]);
                    return Append(_geometry, moved);
                case "loft":
                    return Append(_geometry, SurfaceFeatures.Loft(_factory, inputs, References(step.closing_points), References(step.guides)));
                case "sweep":
                    return Append(_geometry, ComHelper.Call(_factory, "AddNewSweepExplicit", inputs[0], inputs[1]));
                case "fill":
                    object fill = ComHelper.Call(_factory, "AddNewFill");
                    foreach (object boundary in inputs)
                        ComHelper.Call(fill, "AddBound", boundary);
                    return Append(_geometry, fill);
                case "join":
                    return Append(_geometry, SurfaceFeatures.Join(_factory, inputs));
                case "split":
                    return Append(_geometry, ComHelper.Call(_factory, "AddNewHybridSplit", inputs[0], inputs[1], step.side));
                case "thicken":
                    return Thicken(step, inputs[0]);
                case "fillet":
                    return Fillet(step, inputs[1]);
                default:
                    throw new InvalidOperationException("未实现的曲面操作：" + step.type);
            }
        }

        private object BuildCurve(SurfaceStepSpec step, List<object> inputs)
        {
            if (step.points != null && step.points.Count > 0)
            {
                for (int i = 0; i < step.points.Count; i++)
                {
                    object point = AddPoint(step.id + "_p" + (i + 1).ToString("00", Invariant),
                        _plan.Coordinates(step.points[i]), _construction);
                    inputs.Add(Reference(point));
                }
            }
            if (step.type == "spline")
            {
                object spline = ComHelper.Call(_factory, "AddNewSpline");
                foreach (object point in inputs)
                    ComHelper.Call(spline, "AddPoint", point);
                ComHelper.Call(spline, "SetClosing", step.closed ? 1 : 0);
                return Append(_geometry, spline);
            }
            object polyline = ComHelper.Call(_factory, "AddNewPolyline");
            for (int i = 0; i < inputs.Count; i++)
                ComHelper.Call(polyline, "InsertElement", inputs[i], i + 1);
            ComHelper.SetProp(polyline, "Closure", step.closed);
            return Append(_geometry, polyline);
        }

        private object BuildAirfoil(string id)
        {
            object spline = ComHelper.Call(_factory, "AddNewSpline");
            const int intervals = 70;
            object upperTail = null;
            object lowerTail = null;
            for (int i = intervals; i >= -intervals; i--)
            {
                double station = (1.0 - Math.Cos(Math.PI * Math.Abs(i) / intervals)) / 2.0;
                double x, z;
                WingSurfaceEngine.AirfoilPoint(station, i >= 0, out x, out z);
                object point = ComHelper.Call(_factory, "AddNewPointCoord", x * 1000.0, 0.0, z * 1000.0);
                Append(_construction, point);
                object reference = Reference(point);
                if (i == intervals) upperTail = reference;
                if (i == -intervals) lowerTail = reference;
                ComHelper.Call(spline, "AddPoint", reference);
            }
            ComHelper.SetProp(spline, "Name", id + "_spline");
            Append(_construction, spline);
            Update(spline);
            object tail = ComHelper.Call(_factory, "AddNewLinePtPt", lowerTail, upperTail);
            ComHelper.SetProp(tail, "Name", id + "_trailing_edge");
            Append(_construction, tail);
            Update(tail);
            return Append(_geometry, SurfaceFeatures.Join(_factory, new[] { Reference(spline), Reference(tail) }));
        }

        private object Thicken(SurfaceStepSpec step, object surface)
        {
            object body = ComHelper.Call(ComHelper.GetProp(_part, "Bodies"), "Add");
            ComHelper.SetProp(body, "Name", step.id + "_body");
            ComHelper.SetProp(_part, "InWorkObject", body);
            SurfaceLength top = _plan.ReadLength(step.distance_mm);
            SurfaceLength bottom = _plan.ReadLength(step.other_mm);
            object shape = ComHelper.Call(ComHelper.GetProp(_part, "ShapeFactory"), "AddNewThickSurface",
                surface, step.side, top.Value, bottom.Value);
            Bind(shape, "TopOffset", top);
            Bind(shape, "BotOffset", bottom);
            _bodies.Add(step.id, body);
            return shape;
        }

        private object Fillet(SurfaceStepSpec step, object probe)
        {
            object source = _features[step.inputs[0]];
            object body = _bodies[step.inputs[0]];
            object selection = ComHelper.GetProp(_doc, "Selection");
            object spa = ComHelper.Call(_doc, "GetWorkbench", "SPAWorkbench");
            object edge = null;
            try
            {
                ComHelper.Call(selection, "Clear");
                ComHelper.Call(selection, "Add", source);
                ComHelper.Call(selection, "Search", "Topology.CGMEdge,sel");
                int count = Convert.ToInt32(ComHelper.GetProp(selection, "Count2"), Invariant);
                for (int i = 1; i <= count; i++)
                {
                    object candidate = ComHelper.GetProp(ComHelper.Call(selection, "Item2", i), "Reference");
                    object measure = ComHelper.Call(spa, "GetMeasurable", candidate);
                    double distance = Convert.ToDouble(ComHelper.Call(measure, "GetMinimumDistance", probe), Invariant);
                    if (distance > step.tolerance_mm) continue;
                    if (edge != null)
                        throw new ArgumentException("探测点附近有多条边，请在单条边的中部放置探测点。");
                    edge = candidate;
                }
            }
            finally
            {
                ComHelper.Call(selection, "Clear");
            }
            if (edge == null)
                throw new ArgumentException("探测点附近没有可圆角的边。");
            ComHelper.SetProp(_part, "InWorkObject", source);
            SurfaceLength radius = _plan.ReadLength(step.distance_mm);
            object fillet = ComHelper.Call(ComHelper.GetProp(_part, "ShapeFactory"), "AddNewEdgeFilletWithConstantRadius",
                edge, 0, radius.Value);
            Bind(fillet, "Radius", radius);
            _bodies.Add(step.id, body);
            return fillet;
        }

        private void SetVisibility(SurfaceWorkflowSpec spec, HashSet<object> visible)
        {
            object selection = ComHelper.GetProp(_doc, "Selection");
            object properties = ComHelper.GetProp(selection, "VisProperties");
            ComHelper.Call(selection, "Clear");
            ComHelper.Call(selection, "Add", _construction);
            object origin = ComHelper.GetProp(_part, "OriginElements");
            foreach (string plane in new[] { "PlaneXY", "PlaneYZ", "PlaneZX" })
                ComHelper.Call(selection, "Add", ComHelper.GetProp(origin, plane));
            foreach (var item in _features)
                if (!_bodies.ContainsKey(item.Key) && !visible.Contains(item.Value))
                    ComHelper.Call(selection, "Add", item.Value);
            var hiddenBodies = new HashSet<object>();
            foreach (object body in _bodies.Values)
                if (!visible.Contains(body) && hiddenBodies.Add(body))
                    ComHelper.Call(selection, "Add", body);
            ComHelper.Call(properties, "SetShow", 1);
            ComHelper.Call(selection, "Clear");

            var results = new HashSet<string>(spec.results, StringComparer.OrdinalIgnoreCase);
            foreach (SurfaceStepSpec step in spec.steps)
            {
                if (step.color == null || !results.Contains(step.id)) continue;
                object item;
                if (!_bodies.TryGetValue(step.id, out item))
                    item = _features[step.id];
                ComHelper.Call(selection, "Add", item);
                ComHelper.Call(properties, "SetRealColor", step.color[0], step.color[1], step.color[2], 1);
                ComHelper.Call(selection, "Clear");
            }
        }

        private object AddPoint(string name, SurfaceLength[] xyz, object group)
        {
            object point = ComHelper.Call(_factory, "AddNewPointCoord", xyz[0].Value, xyz[1].Value, xyz[2].Value);
            ComHelper.SetProp(point, "Name", name);
            Append(group, point);
            Bind(point, "X", xyz[0]);
            Bind(point, "Y", xyz[1]);
            Bind(point, "Z", xyz[2]);
            return point;
        }

        private void Bind(object feature, string property, SurfaceLength length, double divisor = 0.0)
        {
            if (length.Parameter == null) return;
            string formula = _parameterNames[length.Parameter] + " * (" + LengthNumber(length.Factor) + ")";
            if (length.Offset != 0.0)
                formula += " + (" + LengthNumber(length.Offset) + "mm)";
            if (divisor > 0.0)
                formula = "(" + formula + ") / (" + LengthNumber(divisor) + "mm)";
            string id = "WF_" + (++_formulaNumber).ToString("000", Invariant);
            ComHelper.Call(_relations, "CreateFormula", id, "", ComHelper.GetProp(feature, property), formula);
        }

        private static string LengthNumber(double number)
        {
            return number.ToString("0.################", Invariant);
        }

        private object AddSet(string name)
        {
            object set = ComHelper.Call(ComHelper.GetProp(_part, "HybridBodies"), "Add");
            ComHelper.SetProp(set, "Name", name);
            return set;
        }

        private object Append(object group, object shape)
        {
            ComHelper.Call(group, "AppendHybridShape", shape);
            return shape;
        }

        private void Update(object feature)
        {
            ComHelper.Call(_part, "UpdateObject", feature);
            if (!Convert.ToBoolean(ComHelper.Call(_part, "IsUpToDate", feature)))
                throw new InvalidOperationException("该特征更新未完成。");
        }

        private object Reference(object feature)
        {
            return ComHelper.Call(_part, "CreateReferenceFromObject", feature);
        }

        private List<object> References(IList<string> ids)
        {
            var references = new List<object>();
            if (ids == null) return references;
            foreach (string id in ids)
                references.Add(Reference(_features[id]));
            return references;
        }
    }
}
