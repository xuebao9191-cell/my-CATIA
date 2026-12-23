using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace CatiaAICADCAM
{
    public static class ComHelper
    {
        public static object GetProp(object obj, string name, params object[] args)
        {
            return obj.GetType().InvokeMember(name, BindingFlags.GetProperty, null, obj, args);
        }
        public static void SetProp(object obj, string name, object val)
        {
            obj.GetType().InvokeMember(name, BindingFlags.SetProperty, null, obj, new object[] { val });
        }
        public static object Call(object obj, string name, params object[] args)
        {
            return obj.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, obj, args);
        }
        public static object ConnectOrLaunchCatia(Action<string> log)
        {
            object catia = null;
            try
            {
                catia = Marshal.GetActiveObject("CATIA.Application");
                log("已连接到正在运行的 CATIA V5 实例。");
            }
            catch
            {
                log("未检测到运行中的 CATIA，正在通过 COM 自动启动 CATIA V5R20（请稍候 10~20 秒）...");
                Type t = Type.GetTypeFromProgID("CATIA.Application");
                if (t == null) throw new Exception("未在系统中找到 CATIA.Application COM 注册，请确认已安装 CATIA V5。");
                catia = Activator.CreateInstance(t);
                log("CATIA V5 启动成功！");
            }
            SetProp(catia, "Visible", true);
            try { SetProp(catia, "DisplayFileAlerts", false); } catch { }
            return catia;
        }
    }

    public class CatiaCadEngine
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly Dictionary<string, object> _planeCache = new Dictionary<string, object>();
        private readonly StringBuilder _scriptLog = new StringBuilder();
        public readonly List<string> CreatedHoleNames = new List<string>();

        public string GeneratedCatScript { get { return _scriptLog.ToString(); } }

        private string SafeName(string raw, string fallback, int idx)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback + "_" + idx;
            var sb = new StringBuilder();
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '_') sb.Append(c);
                else sb.Append('_');
            }
            string s = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(s) ? (fallback + "_" + idx) : s;
        }

        private object GetOrCreateZPlane(object part, object geoSet, object hsf, object refPlaneXY, double zVal)
        {
            string key = zVal.ToString("0.###", Inv);
            if (_planeCache.ContainsKey(key)) return _planeCache[key];

            if (Math.Abs(zVal) < 1e-4)
            {
                _planeCache[key] = refPlaneXY;
                return refPlaneXY;
            }
            bool reverse = zVal < 0;
            double dist = Math.Abs(zVal);
            object pl = ComHelper.Call(hsf, "AddNewPlaneOffset", refPlaneXY, dist, reverse);
            string pName = "Plane_Z_" + key.Replace("-", "M").Replace(".", "p");
            ComHelper.SetProp(pl, "Name", pName);
            ComHelper.Call(geoSet, "AppendHybridShape", pl);
            ComHelper.Call(part, "Update");
            object refPl = ComHelper.Call(part, "CreateReferenceFromObject", pl);
            _planeCache[key] = refPl;

            _scriptLog.AppendLine(string.Format(Inv, "    Set pl = hsf.AddNewPlaneOffset(refXY, {0:0.###}, {1}) : pl.Name = \"{2}\" : geoSet.AppendHybridShape pl : part.Update", dist, reverse ? "True" : "False", pName));
            return refPl;
        }

        private void DrawRoundedRectInSketch(object f2d, double cx, double cy, double length, double width, double r)
        {
            double hx = length / 2.0;
            double hy = width / 2.0;
            r = Math.Max(0.0, Math.Min(r, Math.Min(hx - 0.05, hy - 0.05)));

            if (r < 0.05)
            {
                object p1 = ComHelper.Call(f2d, "CreatePoint", cx - hx, cy - hy);
                object p2 = ComHelper.Call(f2d, "CreatePoint", cx + hx, cy - hy);
                object p3 = ComHelper.Call(f2d, "CreatePoint", cx + hx, cy + hy);
                object p4 = ComHelper.Call(f2d, "CreatePoint", cx - hx, cy + hy);
                ConnectLine(f2d, cx - hx, cy - hy, cx + hx, cy - hy, p1, p2);
                ConnectLine(f2d, cx + hx, cy - hy, cx + hx, cy + hy, p2, p3);
                ConnectLine(f2d, cx + hx, cy + hy, cx - hx, cy + hy, p3, p4);
                ConnectLine(f2d, cx - hx, cy + hy, cx - hx, cy - hy, p4, p1);
                return;
            }

            double ix = hx - r;
            double iy = hy - r;
            double halfPi = Math.PI / 2.0;

            object ptB1 = ComHelper.Call(f2d, "CreatePoint", cx - ix, cy - hy);
            object ptB2 = ComHelper.Call(f2d, "CreatePoint", cx + ix, cy - hy);
            object ptR1 = ComHelper.Call(f2d, "CreatePoint", cx + hx, cy - iy);
            object ptR2 = ComHelper.Call(f2d, "CreatePoint", cx + hx, cy + iy);
            object ptT1 = ComHelper.Call(f2d, "CreatePoint", cx + ix, cy + hy);
            object ptT2 = ComHelper.Call(f2d, "CreatePoint", cx - ix, cy + hy);
            object ptL1 = ComHelper.Call(f2d, "CreatePoint", cx - hx, cy + iy);
            object ptL2 = ComHelper.Call(f2d, "CreatePoint", cx - hx, cy - iy);

            ConnectLine(f2d, cx - ix, cy - hy, cx + ix, cy - hy, ptB1, ptB2);
            ConnectArc(f2d, cx + ix, cy - iy, r, -halfPi, 0.0, ptB2, ptR1);
            ConnectLine(f2d, cx + hx, cy - iy, cx + hx, cy + iy, ptR1, ptR2);
            ConnectArc(f2d, cx + ix, cy + iy, r, 0.0, halfPi, ptR2, ptT1);
            ConnectLine(f2d, cx + ix, cy + hy, cx - ix, cy + hy, ptT1, ptT2);
            ConnectArc(f2d, cx - ix, cy + iy, r, halfPi, Math.PI, ptT2, ptL1);
            ConnectLine(f2d, cx - hx, cy + iy, cx - hx, cy - iy, ptL1, ptL2);
            ConnectArc(f2d, cx - ix, cy - iy, r, Math.PI, 3.0 * halfPi, ptL2, ptB1);
        }

        private void DrawSlotInSketch(object f2d, double x1, double y1, double x2, double y2, double width)
        {
            double dx = x2 - x1;
            double dy = y2 - y1;
            double len = Math.Sqrt(dx * dx + dy * dy);
            double r = width / 2.0;
            if (len < 1e-4)
            {
                ComHelper.Call(f2d, "CreateClosedCircle", x1, y1, r);
                return;
            }
            double ux = dx / len, uy = dy / len;
            double nx = -uy, ny = ux;
            double baseAngle = Math.Atan2(dy, dx);

            double ax1 = x1 + nx * r, ay1 = y1 + ny * r;
            double ax2 = x2 + nx * r, ay2 = y2 + ny * r;
            double bx2 = x2 - nx * r, by2 = y2 - ny * r;
            double bx1 = x1 - nx * r, by1 = y1 - ny * r;

            object pA1 = ComHelper.Call(f2d, "CreatePoint", ax1, ay1);
            object pA2 = ComHelper.Call(f2d, "CreatePoint", ax2, ay2);
            object pB2 = ComHelper.Call(f2d, "CreatePoint", bx2, by2);
            object pB1 = ComHelper.Call(f2d, "CreatePoint", bx1, by1);

            // CCW loop: B1 -> B2 -> Arc around P2 (-pi/2 to +pi/2 relative to baseAngle) -> A2 -> A1 -> Arc around P1 (+pi/2 to 3pi/2)
            ConnectLine(f2d, bx1, by1, bx2, by2, pB1, pB2);
            ConnectArc(f2d, x2, y2, r, baseAngle - Math.PI / 2.0, baseAngle + Math.PI / 2.0, pB2, pA2);
            ConnectLine(f2d, ax2, ay2, ax1, ay1, pA2, pA1);
            ConnectArc(f2d, x1, y1, r, baseAngle + Math.PI / 2.0, baseAngle + 1.5 * Math.PI, pA1, pB1);
        }

        private void DrawPolygonInSketch(object f2d, List<List<double>> pts)
        {
            if (pts == null || pts.Count < 3) throw new Exception("多边形至少需要 3 个顶点。");
            var clean = new List<double[]>();
            foreach (var p in pts)
            {
                if (p != null && p.Count >= 2)
                {
                    if (clean.Count > 0 && Math.Abs(clean[clean.Count - 1][0] - p[0]) < 1e-4 && Math.Abs(clean[clean.Count - 1][1] - p[1]) < 1e-4)
                        continue;
                    clean.Add(new double[] { p[0], p[1] });
                }
            }
            if (clean.Count > 1 && Math.Abs(clean[0][0] - clean[clean.Count - 1][0]) < 1e-4 && Math.Abs(clean[0][1] - clean[clean.Count - 1][1]) < 1e-4)
                clean.RemoveAt(clean.Count - 1);
            if (clean.Count < 3) throw new Exception("多边形有效顶点不足 3 个。");

            var comPts = new List<object>();
            foreach (var pt in clean)
                comPts.Add(ComHelper.Call(f2d, "CreatePoint", pt[0], pt[1]));

            for (int i = 0; i < clean.Count; i++)
            {
                int next = (i + 1) % clean.Count;
                ConnectLine(f2d, clean[i][0], clean[i][1], clean[next][0], clean[next][1], comPts[i], comPts[next]);
            }
        }

        private void ConnectLine(object f2d, double x1, double y1, double x2, double y2, object pStart, object pEnd)
        {
            object ln = ComHelper.Call(f2d, "CreateLine", x1, y1, x2, y2);
            ComHelper.SetProp(ln, "StartPoint", pStart);
            ComHelper.SetProp(ln, "EndPoint", pEnd);
        }

        private void ConnectArc(object f2d, double cx, double cy, double r, double a1, double a2, object pStart, object pEnd)
        {
            object arc = ComHelper.Call(f2d, "CreateCircle", cx, cy, r, a1, a2);
            ComHelper.SetProp(arc, "StartPoint", pStart);
            ComHelper.SetProp(arc, "EndPoint", pEnd);
        }

        private void CreateSingleHole(object sf, object refPlane, string hName, double x, double y, double zTop, double diameter, double depth, bool through, string holeType, double cbDiam, double cbDepth, double pitch)
        {
            double effDepth = depth > 0.1 ? depth : 20.0;
            object hole = ComHelper.Call(sf, "AddNewHoleFromPoint", x, y, zTop, refPlane, effDepth);
            ComHelper.SetProp(hole, "Name", hName);
            ComHelper.SetProp(ComHelper.GetProp(hole, "Diameter"), "Value", diameter);

            string ht = (holeType ?? "simple").ToLowerInvariant();
            if (ht == "counterbored" && cbDiam > diameter && cbDepth > 0)
            {
                ComHelper.SetProp(hole, "Type", 2); // catCounterboredHole
                ComHelper.SetProp(ComHelper.GetProp(hole, "HeadDiameter"), "Value", cbDiam);
                ComHelper.SetProp(ComHelper.GetProp(hole, "HeadDepth"), "Value", cbDepth);
            }
            else if (ht == "countersunk" && cbDiam > diameter)
            {
                ComHelper.SetProp(hole, "Type", 3); // catCountersunkHole
                ComHelper.SetProp(ComHelper.GetProp(hole, "HeadDiameter"), "Value", cbDiam);
                ComHelper.SetProp(ComHelper.GetProp(hole, "HeadAngle"), "Value", 90.0);
            }
            else
            {
                ComHelper.SetProp(hole, "Type", 0); // catSimpleHole
            }

            if (through)
            {
                ComHelper.SetProp(ComHelper.GetProp(hole, "BottomLimit"), "LimitMode", 2); // catUpToLastLimit
            }
            else
            {
                ComHelper.SetProp(ComHelper.GetProp(hole, "BottomLimit"), "LimitMode", 0); // catOffsetLimit
                ComHelper.SetProp(ComHelper.GetProp(ComHelper.GetProp(hole, "BottomLimit"), "Dimension"), "Value", effDepth);
            }

            if (ht == "tapped" && pitch > 0.1)
            {
                try
                {
                    ComHelper.SetProp(hole, "ThreadingMode", 0); // catThreadedHoleThreading
                    ComHelper.SetProp(ComHelper.GetProp(hole, "ThreadPitch"), "Value", pitch);
                }
                catch { }
            }

            CreatedHoleNames.Add(hName);
        }

        public object BuildPart(object catia, PartProjectSpec spec, string outDir, out string partPath, out double volumeMm3, out int featureCount, Action<string> log)
        {
            _planeCache.Clear();
            _scriptLog.Clear();
            CreatedHoleNames.Clear();

            string safePartName = SafeName(spec.part_name, "AI_Part", 1);
            Directory.CreateDirectory(outDir);
            partPath = Path.Combine(outDir, safePartName + ".CATPart");

            _scriptLog.AppendLine("Language=\"VBSCRIPT\"");
            _scriptLog.AppendLine("' Generated by CatiaAICADCAM for CATIA V5R20");
            _scriptLog.AppendLine("Sub CATMain()");
            _scriptLog.AppendLine("    Dim partDoc As PartDocument : Set partDoc = CATIA.Documents.Add(\"Part\")");
            _scriptLog.AppendLine("    Dim part As Part : Set part = partDoc.Part");
            _scriptLog.AppendLine("    Dim mainBody As Body : Set mainBody = part.MainBody");
            _scriptLog.AppendLine("    Dim sf As ShapeFactory : Set sf = part.ShapeFactory");
            _scriptLog.AppendLine("    Dim hsf As HybridShapeFactory : Set hsf = part.HybridShapeFactory");
            _scriptLog.AppendLine("    Dim geoSet As HybridBody : Set geoSet = part.HybridBodies.Add() : geoSet.Name = \"Ref_Geometry\"");
            _scriptLog.AppendLine("    Dim refXY As Reference : Set refXY = part.CreateReferenceFromObject(part.OriginElements.PlaneXY)");

            // Close existing document with same filename
            object docs = ComHelper.GetProp(catia, "Documents");
            int dCount = Convert.ToInt32(ComHelper.GetProp(docs, "Count"));
            for (int i = dCount; i >= 1; i--)
            {
                try
                {
                    object d = ComHelper.Call(docs, "Item", i);
                    string dn = Convert.ToString(ComHelper.GetProp(d, "Name"));
                    if (dn.Equals(safePartName + ".CATPart", StringComparison.OrdinalIgnoreCase))
                        ComHelper.Call(d, "Close");
                }
                catch { }
            }

            object partDoc = ComHelper.Call(docs, "Add", "Part");
            object part = ComHelper.GetProp(partDoc, "Part");
            object mainBody = ComHelper.GetProp(part, "MainBody");
            object sf = ComHelper.GetProp(part, "ShapeFactory");
            object hsf = ComHelper.GetProp(part, "HybridShapeFactory");

            object originElems = ComHelper.GetProp(part, "OriginElements");
            object planeXY = ComHelper.GetProp(originElems, "PlaneXY");
            object planeZX = ComHelper.GetProp(originElems, "PlaneZX");
            object refPlaneXY = ComHelper.Call(part, "CreateReferenceFromObject", planeXY);
            object refPlaneZX = ComHelper.Call(part, "CreateReferenceFromObject", planeZX);

            object geoSet = ComHelper.Call(ComHelper.GetProp(part, "HybridBodies"), "Add");
            ComHelper.SetProp(geoSet, "Name", "Ref_Geometry");
            ComHelper.SetProp(part, "InWorkObject", mainBody);

            // Always create Safety Plane for CAM
            double zSafe = spec.stock.z_safe > 10 ? spec.stock.z_safe : (spec.stock.height + 30.0);
            object plSafe = ComHelper.Call(hsf, "AddNewPlaneOffset", refPlaneXY, zSafe, false);
            ComHelper.SetProp(plSafe, "Name", "Plane_Safety");
            ComHelper.Call(geoSet, "AppendHybridShape", plSafe);
            ComHelper.SetProp(part, "InWorkObject", mainBody);
            ComHelper.Call(part, "Update");

            featureCount = 0;
            for (int i = 0; i < spec.features.Count; i++)
            {
                var f = spec.features[i];
                string fType = (f.type ?? "").Trim().ToLowerInvariant();
                string fName = SafeName(f.name, fType, i + 1);
                log(string.Format("  [建模 {0}/{1}] {2} ({3})...", i + 1, spec.features.Count, fName, fType));

                ComHelper.SetProp(part, "InWorkObject", mainBody);

                if (fType == "pad_rect" || fType == "pad_circle" || fType == "pad_polygon")
                {
                    object refPl = GetOrCreateZPlane(part, geoSet, hsf, refPlaneXY, f.z_start);
                    ComHelper.SetProp(part, "InWorkObject", mainBody);
                    object sk = ComHelper.Call(ComHelper.GetProp(mainBody, "Sketches"), "Add", refPl);
                    ComHelper.SetProp(sk, "Name", "Sk_" + fName);
                    object f2d = ComHelper.Call(sk, "OpenEdition");
                    if (fType == "pad_rect")
                        DrawRoundedRectInSketch(f2d, f.cx, f.cy, f.length, f.width, f.corner_radius);
                    else if (fType == "pad_circle")
                        ComHelper.Call(f2d, "CreateClosedCircle", f.cx, f.cy, f.diameter / 2.0);
                    else
                        DrawPolygonInSketch(f2d, f.points);
                    ComHelper.Call(sk, "CloseEdition");

                    object pad = ComHelper.Call(sf, "AddNewPad", sk, Math.Abs(f.height));
                    ComHelper.SetProp(pad, "Name", fName);
                    if (f.height < 0)
                        ComHelper.SetProp(pad, "DirectionOrientation", 1);
                    ComHelper.Call(part, "Update");
                    featureCount++;
                    _scriptLog.AppendLine("    ' Feature: " + fName + " (" + fType + ")");
                }
                else if (fType == "pocket_rect" || fType == "pocket_circle" || fType == "pocket_slot" || fType == "pocket_polygon")
                {
                    object refPl = GetOrCreateZPlane(part, geoSet, hsf, refPlaneXY, f.z_top);
                    ComHelper.SetProp(part, "InWorkObject", mainBody);
                    object sk = ComHelper.Call(ComHelper.GetProp(mainBody, "Sketches"), "Add", refPl);
                    ComHelper.SetProp(sk, "Name", "Sk_" + fName);
                    object f2d = ComHelper.Call(sk, "OpenEdition");
                    if (fType == "pocket_rect")
                        DrawRoundedRectInSketch(f2d, f.cx, f.cy, f.length, f.width, f.corner_radius);
                    else if (fType == "pocket_circle")
                        ComHelper.Call(f2d, "CreateClosedCircle", f.cx, f.cy, f.diameter / 2.0);
                    else if (fType == "pocket_slot")
                        DrawSlotInSketch(f2d, f.x1, f.y1, f.x2, f.y2, f.width);
                    else
                        DrawPolygonInSketch(f2d, f.points);
                    ComHelper.Call(sk, "CloseEdition");

                    object pocket = ComHelper.Call(sf, "AddNewPocket", sk, Math.Abs(f.depth));
                    ComHelper.SetProp(pocket, "Name", fName);
                    ComHelper.Call(part, "Update");
                    featureCount++;
                    _scriptLog.AppendLine("    ' Feature: " + fName + " (" + fType + ")");
                }
                else if (fType == "hole")
                {
                    object refPl = GetOrCreateZPlane(part, geoSet, hsf, refPlaneXY, f.z_top);
                    ComHelper.SetProp(part, "InWorkObject", mainBody);
                    CreateSingleHole(sf, refPl, fName, f.x, f.y, f.z_top, f.diameter, f.depth, f.through, f.hole_type, f.cb_diameter, f.cb_depth, f.thread_pitch);
                    ComHelper.Call(part, "Update");
                    featureCount++;
                }
                else if (fType == "hole_pattern_circular")
                {
                    object refPl = GetOrCreateZPlane(part, geoSet, hsf, refPlaneXY, f.z_top);
                    ComHelper.SetProp(part, "InWorkObject", mainBody);
                    int n = Math.Max(1, f.count);
                    double rad = f.pcd / 2.0;
                    for (int k = 0; k < n; k++)
                    {
                        double ang = (f.start_angle_deg + 360.0 * k / n) * Math.PI / 180.0;
                        double hx = f.cx + rad * Math.Cos(ang);
                        double hy = f.cy + rad * Math.Sin(ang);
                        CreateSingleHole(sf, refPl, fName + "_" + (k + 1), hx, hy, f.z_top, f.diameter, f.depth, f.through, f.hole_type, f.cb_diameter, f.cb_depth, f.thread_pitch);
                        featureCount++;
                    }
                    ComHelper.Call(part, "Update");
                }
                else if (fType == "hole_pattern_rect")
                {
                    object refPl = GetOrCreateZPlane(part, geoSet, hsf, refPlaneXY, f.z_top);
                    ComHelper.SetProp(part, "InWorkObject", mainBody);
                    int idx = 1;
                    for (int ix = 0; ix < Math.Max(1, f.nx); ix++)
                    {
                        for (int iy = 0; iy < Math.Max(1, f.ny); iy++)
                        {
                            double hx = f.x0 + ix * f.dx;
                            double hy = f.y0 + iy * f.dy;
                            CreateSingleHole(sf, refPl, fName + "_" + idx, hx, hy, f.z_top, f.diameter, f.depth, f.through, f.hole_type, f.cb_diameter, f.cb_depth, f.thread_pitch);
                            idx++;
                            featureCount++;
                        }
                    }
                    ComHelper.Call(part, "Update");
                }
                else if (fType == "shaft_revolve" || fType == "groove_revolve")
                {
                    // ZX plane in CATIA: local H = Z axis, local V = X axis (radius R)!
                    object sk = ComHelper.Call(ComHelper.GetProp(mainBody, "Sketches"), "Add", refPlaneZX);
                    ComHelper.SetProp(sk, "Name", "Sk_" + fName);
                    object f2d = ComHelper.Call(sk, "OpenEdition");
                    DrawPolygonInSketch(f2d, f.profile);
                    // Revolve axis along H (Z-axis in 3D!)
                    object axisLine = ComHelper.Call(f2d, "CreateLine", -500.0, 0.0, 500.0, 0.0);
                    ComHelper.SetProp(sk, "CenterLine", axisLine);
                    ComHelper.Call(sk, "CloseEdition");

                    object rev = (fType == "shaft_revolve")
                        ? ComHelper.Call(sf, "AddNewShaft", sk)
                        : ComHelper.Call(sf, "AddNewGroove", sk);
                    ComHelper.SetProp(rev, "Name", fName);
                    ComHelper.Call(part, "Update");
                    featureCount++;
                    _scriptLog.AppendLine("    ' Feature: " + fName + " (" + fType + ")");
                }
                else
                {
                    log("  [警告] 暂不支持的特征类型，已跳过: " + fType);
                }
            }

            // Hide Ref_Geometry so the 3D view is crisp and clean
            try
            {
                object sel = ComHelper.GetProp(partDoc, "Selection");
                ComHelper.Call(sel, "Clear");
                ComHelper.Call(sel, "Add", geoSet);
                ComHelper.Call(ComHelper.GetProp(sel, "VisProperties"), "SetShow", 1); // catVisPropertyNoShowAttr
                ComHelper.Call(sel, "Clear");
            }
            catch { }

            // Measure volume via SPAWorkbench
            volumeMm3 = 0.0;
            try
            {
                object spa = ComHelper.Call(partDoc, "GetWorkbench", "SPAWorkbench");
                object refBody = ComHelper.Call(part, "CreateReferenceFromObject", mainBody);
                object meas = ComHelper.Call(spa, "GetMeasurable", refBody);
                volumeMm3 = Convert.ToDouble(ComHelper.GetProp(meas, "Volume")) * 1e9;
            }
            catch { }

            try
            {
                object win = ComHelper.GetProp(catia, "ActiveWindow");
                object viewer = ComHelper.GetProp(win, "ActiveViewer");
                ComHelper.Call(viewer, "Reframe");
            }
            catch { }

            if (File.Exists(partPath)) File.Delete(partPath);
            ComHelper.Call(partDoc, "SaveAs", partPath);

            _scriptLog.AppendLine("    part.Update");
            _scriptLog.AppendLine("    partDoc.SaveAs \"" + partPath + "\"");
            _scriptLog.AppendLine("End Sub");

            log(string.Format(Inv, "3D 建模完成！特征数: {0} | 实测实体体积: {1:0.00} mm³ | 文件: {2}", featureCount, volumeMm3, partPath));
            return partDoc;
        }
    }
}
