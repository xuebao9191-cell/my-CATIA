using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CatiaAICADCAM
{
    // A diagram of the input curves, not a replacement for CATIA's exact geometry.
    internal sealed class PlanPreview : Control
    {
        private class Path2D
        {
            public PointF[] Points;
            public bool Fill, Cut, Smooth;
        }

        private readonly List<Path2D> _paths = new List<Path2D>();
        internal bool HasGeometry { get { return _paths.Count > 0; } }
        private string _message;
        internal string Description { get; private set; }
        internal string Caption { get; private set; }

        internal PlanPreview()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(245, 249, 251);
            AccessibleName = "参数轮廓示意";
        }

        internal void UpdatePlan(PartProjectSpec plan)
        {
            _paths.Clear();
            _message = null;
            Caption = "轮廓示意";
            Description = "选择模板或添加一个基础特征。";
            try
            {
                if (plan == null) return;
                if (plan.wing_surface != null) Stations(plan);
                else if (plan.surface_workflow != null) Surface(plan);
                else Solid(plan);
                if (_paths.Count == 0) _message = "此方案请在 CATIA 中查看几何结果。";
            }
            catch (Exception ex)
            {
                _paths.Clear();
                _message = "请检查方案参数";
                Description = ex.Message;
            }
            finally { Invalidate(); }
        }

        private void Add(PointF[] points, bool fill = false, bool cut = false, bool smooth = false)
        {
            if (points.Length > 1)
                _paths.Add(new Path2D { Points = points, Fill = fill, Cut = cut, Smooth = smooth });
        }

        private static PointF P(double x, double y) { return new PointF((float)x, (float)y); }

        private void Stations(PartProjectSpec plan)
        {
            var wing = plan.wing_surface;
            var stations = WingSurfaceEngine.GetValidatedStations(plan, wing);
            double x = 0, z = 0, span = 0;
            var sections = new List<double[]>();
            foreach (var station in stations)
            {
                double delta = station.span_mm - span;
                x += delta * Math.Tan(station.sweep_deg * Math.PI / 180);
                z += delta * Math.Tan(station.dihedral_deg * Math.PI / 180);
                span = station.span_mm;
                sections.Add(new[] { x, span, z, station.chord_mm, station.incidence_deg });
            }
            Wing(sections);
        }

        private void Wing(List<double[]> sections)
        {
            // Oblique projection of the NACA sections and the corresponding spanwise lines.
            PointF[] previous = null;
            foreach (var section in sections)
            {
                double a = section[4] * Math.PI / 180;
                var profile = new PointF[81];
                for (int i = 0; i <= 80; i++)
                {
                    double x, z;
                    double t = (1 - Math.Cos((i - 40) * Math.PI / 40)) / 2;
                    WingSurfaceEngine.AirfoilPoint(t, i <= 40, out x, out z);
                    double chordX = section[0] + section[3] * (x * Math.Cos(a) + z * Math.Sin(a));
                    double height = section[2] + section[3] * (z * Math.Cos(a) - x * Math.Sin(a));
                    profile[i] = P(section[1] - chordX * .48, chordX * .69 - section[1] * .15 - height * .86);
                }
                if (previous != null)
                {
                    Add(new[] { previous[40], profile[40], profile[0], previous[0] }, true);
                    foreach (int k in new[] { 8, 17, 24, 31, 36 })
                        Add(new[] { previous[k], profile[k] }, false, true);
                }
                Add(profile);
                previous = profile;
            }
            var root = sections[0];
            var tip = sections[sections.Count - 1];
            Caption = "机翼截面与展向连线";
            Description = string.Format("半翼展  {0:0.##} mm      截面  {1} 个\r\n翼根弦长  {2:0.##} mm      翼尖弦长  {3:0.##} mm",
                tip[1] - root[1], sections.Count, root[3], tip[3]);
        }

        private void Surface(PartProjectSpec plan)
        {
            var workflow = plan.surface_workflow;
            var rules = SurfaceWorkflowPlan.Validate(plan);
            var points = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            var profiles = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            var sections = new List<double[]>();
            int curves = 0;
            foreach (var step in workflow.steps)
            {
                if (step.type == "naca4412") profiles[step.id] = new[] { 1000.0, 0.0 };
                if (step.type == "point")
                {
                    var xyz = rules.Coordinates(step.points[0]);
                    points[step.id] = new[] { xyz[0].Value, xyz[1].Value, xyz[2].Value };
                }
                if (step.type == "scale" || step.type == "rotate" || step.type == "translate")
                {
                    double[] source;
                    if (!profiles.TryGetValue(step.inputs[0], out source)) continue;
                    if (step.type == "scale")
                        profiles[step.id] = new[] { source[0] * rules.ReadLength(step.distance_mm).Value / step.base_mm, source[1] };
                    else if (step.type == "rotate" && step.direction != null && step.direction[0] == 0 && step.direction[2] == 0)
                        profiles[step.id] = new[] { source[0], source[1] + Math.Sign(step.direction[1]) * step.angle_deg };
                    else if (step.type == "translate" && points.ContainsKey(step.inputs[2]))
                    {
                        var origin = points[step.inputs[2]];
                        sections.Add(new[] { origin[0], origin[1], origin[2], source[0], source[1] });
                    }
                }
                if (step.type != "spline" && step.type != "polyline" && step.type != "line") continue;
                var path = new List<PointF>();
                if (step.points != null && step.points.Count > 0)
                {
                    foreach (var entry in step.points)
                    {
                        var xyz = rules.Coordinates(entry);
                        path.Add(Project(xyz[0].Value, xyz[1].Value, xyz[2].Value));
                    }
                }
                else if (step.inputs != null)
                {
                    foreach (string id in step.inputs)
                    {
                        double[] pt;
                        if (points.TryGetValue(id, out pt)) path.Add(Project(pt[0], pt[1], pt[2]));
                    }
                }
                if (path.Count < 2) continue;
                if (step.closed) path.Add(path[0]);
                Add(path.ToArray(), step.closed, false, step.type == "spline");
                curves++;
            }
            if (sections.Count >= 2)
            {
                _paths.Clear();
                Wing(sections);
                return;
            }
            Caption = (workflow.template_label ?? "通用曲面") + " · 输入曲线";
            var summary = new List<string>();
            foreach (var pair in workflow.parameters_mm)
            {
                if (summary.Count == 2) break;
                summary.Add(ParameterTable.Label(workflow, pair.Key) + "  " + pair.Value.ToString("0.##") + " mm");
            }
            Description = string.Join("      ", summary) + "\r\n" + curves + " 条轮廓线      " + workflow.steps.Count + " 个步骤      " + workflow.results.Count + " 项输出";
        }

        private static PointF Project(double x, double y, double z)
        {
            return P(x * .80 - y * .60, x * .24 + y * .32 - z * .9165);
        }

        private void Circle(double x, double y, double d, bool cut)
        {
            var pts = new PointF[49];
            for (int k = 0; k < pts.Length; k++)
            {
                double a = k * Math.PI / 24;
                pts[k] = P(x + d * Math.Cos(a) / 2, -y + d * Math.Sin(a) / 2);
            }
            Add(pts, true, cut);
        }

        private void Solid(PartProjectSpec plan)
        {
            if (plan.features.Count == 0) return;
            FeatureRules.Validate(plan.features);
            var features = plan.features;
            bool lathe = features[0].type == "shaft_revolve";
            Caption = lathe ? "回转轮廓 · 轴向截面" : "基础特征 · 俯视轮廓";
            Description = features.Count + " 组特征      " + (PipelineRunner.CanMachine(plan) ? plan.machining.Count + " 道加工工序" : "仅建模") +
                "\r\n首个特征    " + features[0].name;
            foreach (var f in features)
            {
                bool cut = f.type.StartsWith("pocket_") || f.type == "groove_revolve";
                double x = f.cx, y = -f.cy, a = f.length / 2, b = f.width / 2;
                switch (f.type)
                {
                    case "pad_rect": case "pocket_rect":
                        var corners = new List<PointF>();
                        double radius = f.corner_radius;
                        for (int j = 0; j < 4; j++)
                        {
                            double cx = x + (j == 0 || j == 3 ? 1 : -1) * (a - radius);
                            double cy = y + (j < 2 ? 1 : -1) * (b - radius);
                            for (int k = 0; k <= (radius == 0 ? 0 : 6); k++)
                            {
                                double angle = Math.PI / 2 * (j + k / 6.0);
                                corners.Add(P(cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle)));
                            }
                        }
                        corners.Add(corners[0]);
                        Add(corners.ToArray(), true, cut);
                        break;
                    case "pad_circle": case "pocket_circle": Circle(f.cx, f.cy, f.diameter, cut); break;
                    case "hole": Circle(f.x, f.y, f.diameter, true); break;
                    case "hole_pattern_rect":
                        if ((long)f.nx * f.ny > 2000) throw new ArgumentException("阵列较大，已暂停预览。");
                        for (int i = 0; i < f.nx; i++) for (int j = 0; j < f.ny; j++)
                            Circle(f.x0 + f.dx*i, f.y0 + f.dy*j, f.diameter, true);
                        break;
                    case "hole_pattern_circular":
                        if (f.count > 2000) throw new ArgumentException("阵列较大，已暂停预览。");
                        for (int i = 0; i < f.count; i++)
                        {
                            double theta = (f.start_angle_deg + 360.0 * i / f.count) * Math.PI / 180;
                            Circle(f.cx + f.pcd * Math.Cos(theta) / 2, f.cy + f.pcd * Math.Sin(theta) / 2, f.diameter, true);
                        }
                        break;
                    case "pocket_slot":
                        var slot = new List<PointF>();
                        double angle0 = -Math.Atan2(f.y2 - f.y1, f.x2 - f.x1) - Math.PI / 2;
                        for (int i = 0; i < 2; i++) for (int j = 0; j <= 16; j++)
                        {
                            double theta = angle0 + (i + j / 16.0) * Math.PI;
                            slot.Add(P((i == 0 ? f.x2 : f.x1) + b * Math.Cos(theta), -(i == 0 ? f.y2 : f.y1) + b * Math.Sin(theta)));
                        }
                        slot.Add(slot[0]);
                        Add(slot.ToArray(), true, true);
                        break;
                    default:
                        bool revolve = f.type.EndsWith("_revolve");
                        var pts = (revolve ? f.profile : f.points).ConvertAll(pt => P(pt[0], -pt[1]));
                        pts.Add(pts[0]);
                        Add(pts.ToArray(), true, cut);
                        if (revolve) Add(pts.ConvertAll(pt => new PointF(pt.X, -pt.Y)).ToArray(), true, cut);
                        break;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 50 || Height < 30) return;
            if (_paths.Count == 0)
            {
                TextRenderer.DrawText(e.Graphics, _message ?? "等待输入尺寸", Font, ClientRectangle, ForeColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var path in _paths)
                foreach (PointF p in path.Points)
                {
                    minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
                    maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
                }
            float scale = Math.Min((Width-32) / Math.Max(.01f, maxX-minX), (Height-22) / Math.Max(.01f, maxY-minY));
            if (float.IsInfinity(scale) || float.IsNaN(scale) || scale <= 0) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.FromArgb(14, 90, 101), 1.7f))
            using (var guide = new Pen(Color.FromArgb(126, 64, 131, 148), 1f))
            using (var tint = new SolidBrush(Color.FromArgb(92, 103, 196, 190)))
            using (var blank = new SolidBrush(BackColor))
            {
                foreach (var path in _paths)
                {
                    var pts = Array.ConvertAll(path.Points, p => new PointF(Width/2f + (p.X-minX-(maxX-minX)/2)*scale,
                        Height/2f + (p.Y-minY-(maxY-minY)/2)*scale));
                    if (path.Fill && pts.Length >= 3)
                    {
                        g.FillPolygon(path.Cut ? blank : tint, pts);
                        g.DrawPolygon(pen, pts);
                    }
                    else if (path.Smooth && pts.Length > 2) g.DrawCurve(pen, pts, .4f);
                    else g.DrawLines(path.Cut ? guide : pen, pts);
                }
            }
        }
    }
}
