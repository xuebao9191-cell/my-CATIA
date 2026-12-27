using System;
using System.Collections.Generic;

namespace CatiaAICADCAM
{
    internal static class FeatureRules
    {
        internal static readonly string[] Types = {
            "pad_rect", "pad_circle", "pad_polygon", "shaft_revolve",
            "pocket_rect", "pocket_circle", "pocket_slot", "pocket_polygon",
            "hole", "hole_pattern_circular", "hole_pattern_rect", "groove_revolve"
        };

        internal static void Validate(IList<CadFeatureSpec> features)
        {
            if (features == null || features.Count == 0)
                throw new ArgumentException("方案中没有可建模的特征。请先添加拉伸、回转或选择参数模板。");
            for (int i = 0; i < features.Count; i++)
            {
                try
                {
                    var f = features[i];
                    if (f == null) throw new ArgumentException("特征不能为空。");
                    int index = Array.IndexOf(Types, (f.type ?? "").Trim().ToLowerInvariant());
                    if (index < 0) throw new ArgumentException("不支持的特征类型 " + f.type);
                    if (i == 0 && index > 3)
                        throw new ArgumentException("首个特征须为拉伸或回转。");
                    ValidateDimensions(f);
                }
                catch (ArgumentException ex)
                {
                    throw new ArgumentException("第 " + (i + 1) + " 个特征 · " + ex.Message, ex);
                }
            }
        }

        internal static void ValidateDimensions(CadFeatureSpec f)
        {
            string type = (f.type ?? "").Trim().ToLowerInvariant();
            if (type == "pad_rect" || type == "pocket_rect")
            {
                Positive(f.length, "长度");
                Positive(f.width, "宽度");
                if (f.corner_radius < 0 || f.corner_radius > Math.Min(f.length, f.width) / 2)
                    throw new ArgumentException("圆角半径应在零到短边一半之间。");
            }
            if (type.StartsWith("pad_")) Positive(Math.Abs(f.height), "拉伸高度的绝对值");
            if (type.StartsWith("pocket_")) Positive(f.depth, "切除深度");
            if (type == "pocket_slot") Positive(f.width, "槽宽");
            if (type.EndsWith("_circle") || type.StartsWith("hole")) Positive(f.diameter, "直径");
            if (type.StartsWith("hole"))
            {
                if (!f.through) Positive(f.depth, "孔深");
                if (type == "hole_pattern_circular")
                {
                    Positive(f.count, "圆周孔数");
                    Positive(f.pcd, "分度圆直径");
                }
                if (type == "hole_pattern_rect" &&
                    (f.nx < 1 || f.ny < 1 || (f.nx > 1 && f.dx == 0) || (f.ny > 1 && f.dy == 0)))
                    throw new ArgumentException("各方向的数量须至少为 1，多孔时孔间距不能为 0。");
            }
            bool revolve = type.EndsWith("_revolve");
            if (revolve || type.EndsWith("_polygon"))
            {
                var points = revolve ? f.profile : f.points;
                if (points == null || points.Count < 3)
                    throw new ArgumentException("轮廓至少需要 3 个顶点。");
                foreach (var p in points)
                    if (p == null || p.Count != 2 || !SurfaceWorkflowPlan.IsFinite(p[0]) ||
                        !SurfaceWorkflowPlan.IsFinite(p[1]) || (revolve && p[1] < 0))
                        throw new ArgumentException("每个顶点需含两个有效数值，回转半径不能为负。");
            }
        }

        internal static void Positive(double value, string label)
        {
            if (!SurfaceWorkflowPlan.IsFinite(value) || value <= 0)
                throw new ArgumentException(label + "须是大于 0 的有效数值。");
        }
    }
}
