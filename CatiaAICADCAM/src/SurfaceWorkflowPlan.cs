using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CatiaAICADCAM
{
    internal enum SurfaceGeometryKind { Point, Plane, Curve, Surface, Solid }

    internal sealed class SurfaceWorkflowPlan
    {
        private static readonly Regex Identifier = new Regex(@"\A[A-Za-z][A-Za-z0-9_]{0,47}\z");
        private readonly Dictionary<string, SurfaceGeometryKind> _kinds =
            new Dictionary<string, SurfaceGeometryKind>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _consumedSolids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly SurfaceWorkflowSpec _spec;

        private SurfaceWorkflowPlan(SurfaceWorkflowSpec spec)
        {
            _spec = spec;
        }

        internal static SurfaceWorkflowPlan Validate(PartProjectSpec project)
        {
            if (project.wing_surface != null || project.features.Count > 0 || project.machining.Count > 0)
                throw new ArgumentException("曲面流程请独立使用 surface_workflow。");
            var plan = new SurfaceWorkflowPlan(project.surface_workflow);
            plan.Validate();
            return plan;
        }

        internal static void ValidateDimensions(SurfaceWorkflowSpec workflow)
        {
            if (workflow.parameters_mm == null)
                throw new ArgumentException("parameters_mm 应为参数名到毫米数值的对象。");
            var parameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in workflow.parameters_mm)
            {
                if (string.Equals(item.Key, "WB_OutputNames", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(item.Key, "WB_ParameterInfo", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("工作台保留参数名 " + item.Key);
                if (!Identifier.IsMatch(item.Key) || !parameterNames.Add(item.Key) || !IsFinite(item.Value))
                    throw new ArgumentException("参数名须使用英文字母开头，且数值须有限：" + item.Key);
            }
            if (workflow.parameter_info != null)
            {
                foreach (var item in workflow.parameter_info)
                {
                    double value;
                    var rule = item.Value;
                    if (rule == null || !workflow.parameters_mm.TryGetValue(item.Key, out value))
                        throw new ArgumentException("参数说明缺少对应尺寸 " + item.Key);
                    string label = string.IsNullOrEmpty(rule.label) ? item.Key : rule.label + " (" + item.Key + ")";
                    if (rule.positive) FeatureRules.Positive(value, label);
                    if (!string.IsNullOrEmpty(rule.greater_than))
                    {
                        double bound;
                        if (!workflow.parameters_mm.TryGetValue(rule.greater_than, out bound) || value <= bound)
                            throw new ArgumentException(label + " 须大于 " + rule.greater_than + "。");
                    }
                }
            }
        }

        private void Validate()
        {
            ValidateDimensions(_spec);
            if (Count(_spec.steps) == 0 || Count(_spec.results) == 0)
                throw new ArgumentException("曲面流程至少需要一个 steps 步骤和一个 results 输出。");

            foreach (SurfaceStepSpec step in _spec.steps)
            {
                if (step == null || !Identifier.IsMatch(step.id ?? ""))
                    throw new ArgumentException("步骤 id 须使用英文字母开头，只含字母、数字和下划线。");
                if (_kinds.ContainsKey(step.id))
                    throw new ArgumentException("重复的步骤 id：" + step.id);
                try
                {
                    _kinds.Add(step.id, ValidateStep(step));
                }
                catch (ArgumentException ex)
                {
                    throw new ArgumentException("步骤 " + step.id + "（" + step.type + "）： " + ex.Message, ex);
                }
            }
            var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string result in _spec.results)
            {
                if (string.IsNullOrEmpty(result) || !outputs.Add(result))
                    throw new ArgumentException("results 须指定唯一的输出步骤。");
                RequireKind(result, SurfaceGeometryKind.Surface, SurfaceGeometryKind.Solid);
                if (_consumedSolids.Contains(result))
                    throw new ArgumentException("结果 " + result + " 已继续加工，请使用该实体的最后一个步骤。");
            }
        }

        private SurfaceGeometryKind ValidateStep(SurfaceStepSpec step)
        {
            if (step.color != null && (step.color.Count != 3 || step.color.Exists(c => c < 0 || c > 255)))
                throw new ArgumentException("color 须为三个 0 至 255 的 RGB 数值。");
            if (step.type != "loft" && (Count(step.guides) != 0 || Count(step.closing_points) != 0))
                throw new ArgumentException("guides 与 closing_points 用于放样步骤。");
            switch (step.type)
            {
                case "point":
                    RequireCount(step.inputs, 0, "inputs");
                    RequireCount(step.points, 1, "points");
                    Coordinates(step.points[0]);
                    return SurfaceGeometryKind.Point;
                case "plane":
                    RequireCount(step.inputs, 0, "inputs");
                    Direction(step.direction);
                    ReadLength(step.distance_mm);
                    return SurfaceGeometryKind.Plane;
                case "line":
                    RequireCount(step.inputs, 2, "inputs");
                    RequireKinds(step.inputs, SurfaceGeometryKind.Point);
                    return SurfaceGeometryKind.Curve;
                case "spline":
                case "polyline":
                    int minimum = step.closed || step.type == "spline" ? 3 : 2;
                    bool inline = Count(step.points) != 0;
                    if ((inline && Count(step.inputs) != 0) || (inline ? Count(step.points) : Count(step.inputs)) < minimum)
                        throw new ArgumentException("请用 points 或 inputs 提供至少 " + minimum + " 个点。");
                    if (inline)
                    {
                        foreach (var point in step.points)
                            Coordinates(point);
                    }
                    else
                        RequireKinds(step.inputs, SurfaceGeometryKind.Point);
                    return SurfaceGeometryKind.Curve;
                case "naca4412":
                    RequireCount(step.inputs, 0, "inputs");
                    return SurfaceGeometryKind.Curve;
                case "extremum":
                    RequireCount(step.inputs, 1, "inputs");
                    RequireKinds(step.inputs, SurfaceGeometryKind.Curve);
                    Direction(step.direction);
                    RequireSide(step);
                    return SurfaceGeometryKind.Point;
                case "scale":
                    RequireCount(step.inputs, 2, "inputs");
                    SurfaceGeometryKind scaled = RequireKind(step.inputs[0], SurfaceGeometryKind.Curve, SurfaceGeometryKind.Surface);
                    RequireKind(step.inputs[1], SurfaceGeometryKind.Point);
                    Positive(step.distance_mm);
                    if (!IsFinite(step.base_mm) || step.base_mm <= 0)
                        throw new ArgumentException("base_mm 须大于零。");
                    return scaled;
                case "rotate":
                    RequireCount(step.inputs, 2, "inputs");
                    SurfaceGeometryKind rotated = RequireKind(step.inputs[0], SurfaceGeometryKind.Curve, SurfaceGeometryKind.Surface);
                    if (step.direction == null)
                        RequireKind(step.inputs[1], SurfaceGeometryKind.Curve);
                    else
                    {
                        Direction(step.direction);
                        RequireKind(step.inputs[1], SurfaceGeometryKind.Point);
                    }
                    if (!IsFinite(step.angle_deg))
                        throw new ArgumentException("angle_deg 须为有限数值。");
                    return rotated;
                case "translate":
                    RequireCount(step.inputs, 3, "inputs");
                    SurfaceGeometryKind moved = RequireKind(step.inputs[0], SurfaceGeometryKind.Curve, SurfaceGeometryKind.Surface);
                    RequireKind(step.inputs[1], SurfaceGeometryKind.Point);
                    RequireKind(step.inputs[2], SurfaceGeometryKind.Point);
                    return moved;
                case "loft":
                    RequireMinimum(step.inputs, 2, "截面");
                    RequireKinds(step.inputs, SurfaceGeometryKind.Curve);
                    RequireKinds(step.guides, SurfaceGeometryKind.Curve);
                    if (Count(step.closing_points) != 0)
                    {
                        RequireCount(step.closing_points, step.inputs.Count, "closing_points");
                        RequireKinds(step.closing_points, SurfaceGeometryKind.Point);
                    }
                    return SurfaceGeometryKind.Surface;
                case "sweep":
                    RequireCount(step.inputs, 2, "inputs");
                    RequireKinds(step.inputs, SurfaceGeometryKind.Curve);
                    return SurfaceGeometryKind.Surface;
                case "fill":
                    RequireMinimum(step.inputs, 1, "边界");
                    RequireKinds(step.inputs, SurfaceGeometryKind.Curve);
                    return SurfaceGeometryKind.Surface;
                case "join":
                    RequireMinimum(step.inputs, 2, "接合对象");
                    SurfaceGeometryKind first = RequireKind(step.inputs[0], SurfaceGeometryKind.Curve, SurfaceGeometryKind.Surface);
                    RequireKinds(step.inputs, first);
                    return first;
                case "split":
                    RequireCount(step.inputs, 2, "inputs");
                    SurfaceGeometryKind split = RequireKind(step.inputs[0], SurfaceGeometryKind.Surface, SurfaceGeometryKind.Curve);
                    RequireKind(step.inputs[1], SurfaceGeometryKind.Plane, SurfaceGeometryKind.Surface);
                    RequireSide(step);
                    return split;
                case "thicken":
                    RequireCount(step.inputs, 1, "inputs");
                    RequireKinds(step.inputs, SurfaceGeometryKind.Surface);
                    RequireSide(step);
                    if (ReadLength(step.distance_mm).Value < 0 || ReadLength(step.other_mm).Value < 0
                        || ReadLength(step.distance_mm).Value + ReadLength(step.other_mm).Value <= 0)
                        throw new ArgumentException("加厚距离须非负，且总厚度须大于零。");
                    return SurfaceGeometryKind.Solid;
                case "fillet":
                    RequireCount(step.inputs, 2, "inputs");
                    RequireKind(step.inputs[0], SurfaceGeometryKind.Solid);
                    RequireKind(step.inputs[1], SurfaceGeometryKind.Point);
                    Positive(step.distance_mm);
                    if (!IsFinite(step.tolerance_mm) || step.tolerance_mm <= 0)
                        throw new ArgumentException("tolerance_mm 须大于零。");
                    if (!_consumedSolids.Add(step.inputs[0]))
                        throw new ArgumentException("同一实体的下一步须引用该实体最后生成的特征。");
                    return SurfaceGeometryKind.Solid;
                default:
                    throw new ArgumentException("当前版本没有此操作。");
            }
        }

        internal SurfaceLength[] Coordinates(IList<object> entries)
        {
            RequireCount(entries, 3, "点坐标");
            if (entries[0] == null || entries[1] == null || entries[2] == null)
                throw new ArgumentException("点坐标不能留空。");
            return new[] { ReadLength(entries[0]), ReadLength(entries[1]), ReadLength(entries[2]) };
        }

        internal static double[] Direction(IList<double> direction)
        {
            RequireCount(direction, 3, "direction");
            double x = direction[0], y = direction[1], z = direction[2];
            double length = Math.Sqrt(x * x + y * y + z * z);
            if (!IsFinite(length) || length <= 0)
                throw new ArgumentException("direction 须为非零方向向量。");
            return new[] { x / length, y / length, z / length };
        }

        internal SurfaceLength ReadLength(object raw)
        {
            var length = new SurfaceLength { Factor = 1 };
            if (raw == null) return length;
            string name = raw as string;
            var fields = raw as Dictionary<string, object>;
            if (name != null && name.StartsWith("$", StringComparison.Ordinal))
                length.Parameter = name.Substring(1);
            else if (fields != null)
            {
                object entry;
                if (!fields.TryGetValue("parameter", out entry) || !(entry is string))
                    throw new ArgumentException("尺寸引用需要 parameter 参数名。");
                length.Parameter = (string)entry;
                if (fields.TryGetValue("factor", out entry))
                    length.Factor = Number(entry);
                if (fields.TryGetValue("offset_mm", out entry))
                    length.Offset = Number(entry);
            }
            else
            {
                length.Value = Number(raw);
                return length;
            }
            double parameter;
            if (!_spec.parameters_mm.TryGetValue(length.Parameter, out parameter))
                throw new ArgumentException("找不到尺寸参数 " + length.Parameter);
            length.Value = parameter * length.Factor + length.Offset;
            if (!IsFinite(length.Value))
                throw new ArgumentException("尺寸超出有效数值范围。");
            return length;
        }

        private void Positive(object raw)
        {
            if (ReadLength(raw).Value <= 0)
                throw new ArgumentException("distance_mm 须大于零。");
        }

        private static double Number(object raw)
        {
            if (!(raw is int || raw is long || raw is double || raw is decimal))
                throw new ArgumentException("尺寸须为数值或参数引用。");
            double value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
            if (!IsFinite(value))
                throw new ArgumentException("尺寸须为有限数值。");
            return value;
        }

        private SurfaceGeometryKind RequireKind(string id, params SurfaceGeometryKind[] accepted)
        {
            SurfaceGeometryKind kind;
            if (string.IsNullOrEmpty(id) || !_kinds.TryGetValue(id, out kind))
                throw new ArgumentException("引用 " + (id ?? "（空）") + " 须已在前面的步骤定义。");
            if (Array.IndexOf(accepted, kind) < 0)
                throw new ArgumentException("引用 " + id + " 的几何类型不符合该操作。");
            return kind;
        }

        private void RequireKinds(IList<string> ids, SurfaceGeometryKind kind)
        {
            if (ids == null) return;
            foreach (string id in ids)
                RequireKind(id, kind);
        }

        private static void RequireCount<T>(IList<T> values, int count, string name)
        {
            if (Count(values) != count)
                throw new ArgumentException(name + " 应有 " + count + " 项。");
        }

        private static void RequireMinimum<T>(IList<T> values, int count, string name)
        {
            if (Count(values) < count)
                throw new ArgumentException(name + " 至少需要 " + count + " 项。");
        }

        private static int Count<T>(IList<T> values)
        {
            return values == null ? 0 : values.Count;
        }

        private static void RequireSide(SurfaceStepSpec step)
        {
            if (step.side != 1 && step.side != -1)
                throw new ArgumentException("side 须为 1 或 -1。");
        }

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }

    internal struct SurfaceLength
    {
        internal double Value;
        internal string Parameter;
        internal double Factor;
        internal double Offset;
    }
}
