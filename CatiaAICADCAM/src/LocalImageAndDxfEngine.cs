using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;

namespace CatiaAICADCAM
{
    /// <summary>
    /// 100% 离线本地「图片轮廓/圆孔提取 → 3D 零件」与「DXF 2D图纸 → 3D 零件」转换引擎（0 AI / 0 API Key）
    /// </summary>
    public static class LocalImageAndDxfEngine
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public class ImageExtractResult
        {
            public PartProjectSpec Spec;
            public Bitmap PreviewOverlay;
            public string Summary;
            public int OuterVertices;
            public int DetectedCircleHoles;
            public int DetectedPolyPockets;
        }

        // Otsu automatic optimal grayscale threshold
        private static int ComputeOtsuThreshold(byte[,] gray, int w, int h)
        {
            int[] hist = new int[256];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    hist[gray[x, y]]++;

            int total = w * h;
            double sum = 0;
            for (int t = 0; t < 256; t++) sum += t * hist[t];

            double sumB = 0, wB = 0, maxVar = -1;
            int bestT = 128;
            for (int t = 0; t < 256; t++)
            {
                wB += hist[t];
                if (wB == 0) continue;
                double wF = total - wB;
                if (wF == 0) break;
                sumB += t * hist[t];
                double mB = sumB / wB;
                double mF = (sum - sumB) / wF;
                double varBetween = wB * wF * (mB - mF) * (mB - mF);
                if (varBetween > maxVar)
                {
                    maxVar = varBetween;
                    bestT = t;
                }
            }
            return bestT;
        }

        // Moore-Neighbor contour tracing on a labeled mask
        private static List<PointF> TraceContour(int[,] labels, int w, int h, int targetLabel)
        {
            // Find top-most left-most pixel of targetLabel
            int sx = -1, sy = -1;
            for (int y = 0; y < h && sx < 0; y++)
                for (int x = 0; x < w; x++)
                    if (labels[x, y] == targetLabel) { sx = x; sy = y; break; }

            var pts = new List<PointF>();
            if (sx < 0) return pts;

            // 8-neighbors clockwise starting from West
            int[] dx = { -1, -1, 0, 1, 1, 1, 0, -1 };
            int[] dy = { 0, -1, -1, -1, 0, 1, 1, 1 };

            int cx = sx, cy = sy;
            int dir = 0; // came from West (outside)
            int maxSteps = w * h * 2;
            pts.Add(new PointF(cx, cy));

            for (int step = 0; step < maxSteps; step++)
            {
                bool found = false;
                for (int i = 0; i < 8; i++)
                {
                    int nd = (dir + i) % 8;
                    int nx = cx + dx[nd], ny = cy + dy[nd];
                    if (nx >= 0 && nx < w && ny >= 0 && ny < h && labels[nx, ny] == targetLabel)
                    {
                        cx = nx; cy = ny;
                        dir = (nd + 5) % 8; // backtrack direction
                        found = true;
                        break;
                    }
                }
                if (!found) break;
                if (cx == sx && cy == sy && pts.Count > 2) break;
                pts.Add(new PointF(cx, cy));
            }
            return pts;
        }

        private static double PointLineDist(PointF p, PointF a, PointF b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len2 = dx * dx + dy * dy;
            if (len2 < 1e-9) return Math.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
            double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
            t = Math.Max(0.0, Math.Min(1.0, t));
            double px = a.X + t * dx, py = a.Y + t * dy;
            return Math.Sqrt((p.X - px) * (p.X - px) + (p.Y - py) * (p.Y - py));
        }

        private static void DpRecursive(List<PointF> pts, int s, int e, double eps, bool[] keep)
        {
            double maxD = 0;
            int idx = -1;
            for (int i = s + 1; i < e; i++)
            {
                double d = PointLineDist(pts[i], pts[s], pts[e]);
                if (d > maxD) { maxD = d; idx = i; }
            }
            if (maxD > eps && idx > 0)
            {
                keep[idx] = true;
                DpRecursive(pts, s, idx, eps, keep);
                DpRecursive(pts, idx, e, eps, keep);
            }
        }

        private static List<PointF> SimplifyClosedPolygon(List<PointF> pts, double eps)
        {
            if (pts.Count <= 4) return pts;
            // Pick two farthest points to split closed loop cleanly
            int pA = 0, pB = pts.Count / 2;
            double bestDist2 = -1;
            int step = Math.Max(1, pts.Count / 40);
            for (int i = 0; i < pts.Count; i += step)
            {
                for (int j = i + step; j < pts.Count; j += step)
                {
                    double dx = pts[i].X - pts[j].X, dy = pts[i].Y - pts[j].Y;
                    double d2 = dx * dx + dy * dy;
                    if (d2 > bestDist2) { bestDist2 = d2; pA = i; pB = j; }
                }
            }
            var half1 = new List<PointF>();
            for (int i = pA; i <= pB; i++) half1.Add(pts[i]);
            var half2 = new List<PointF>();
            for (int i = pB; i < pts.Count; i++) half2.Add(pts[i]);
            for (int i = 0; i <= pA; i++) half2.Add(pts[i]);

            bool[] k1 = new bool[half1.Count]; k1[0] = true; k1[half1.Count - 1] = true;
            DpRecursive(half1, 0, half1.Count - 1, eps, k1);
            bool[] k2 = new bool[half2.Count]; k2[0] = true; k2[half2.Count - 1] = true;
            DpRecursive(half2, 0, half2.Count - 1, eps, k2);

            var res = new List<PointF>();
            for (int i = 0; i < half1.Count - 1; i++) if (k1[i]) res.Add(half1[i]);
            for (int i = 0; i < half2.Count - 1; i++) if (k2[i]) res.Add(half2[i]);
            return res;
        }

        private static int[,] LabelConnectedComponents(bool[,] mask, int w, int h, out List<int> areas, out List<Rectangle> bboxes, out List<PointF> centroids)
        {
            int[,] labels = new int[w, h];
            areas = new List<int> { 0 };
            bboxes = new List<Rectangle> { Rectangle.Empty };
            centroids = new List<PointF> { PointF.Empty };

            var qx = new Queue<int>();
            var qy = new Queue<int>();
            int curLabel = 0;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (!mask[x, y] || labels[x, y] != 0) continue;
                    curLabel++;
                    labels[x, y] = curLabel;
                    qx.Enqueue(x); qy.Enqueue(y);

                    int area = 0, minX = x, maxX = x, minY = y, maxY = y;
                    double sumX = 0, sumY = 0;

                    while (qx.Count > 0)
                    {
                        int cx = qx.Dequeue(), cy = qy.Dequeue();
                        area++;
                        sumX += cx; sumY += cy;
                        if (cx < minX) minX = cx; if (cx > maxX) maxX = cx;
                        if (cy < minY) minY = cy; if (cy > maxY) maxY = cy;

                        if (cx > 0 && mask[cx - 1, cy] && labels[cx - 1, cy] == 0) { labels[cx - 1, cy] = curLabel; qx.Enqueue(cx - 1); qy.Enqueue(cy); }
                        if (cx + 1 < w && mask[cx + 1, cy] && labels[cx + 1, cy] == 0) { labels[cx + 1, cy] = curLabel; qx.Enqueue(cx + 1); qy.Enqueue(cy); }
                        if (cy > 0 && mask[cx, cy - 1] && labels[cx, cy - 1] == 0) { labels[cx, cy - 1] = curLabel; qx.Enqueue(cx); qy.Enqueue(cy - 1); }
                        if (cy + 1 < h && mask[cx, cy + 1] && labels[cx, cy + 1] == 0) { labels[cx, cy + 1] = curLabel; qx.Enqueue(cx); qy.Enqueue(cy + 1); }
                    }
                    areas.Add(area);
                    bboxes.Add(new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1));
                    centroids.Add(new PointF((float)(sumX / area), (float)(sumY / area)));
                }
            }
            return labels;
        }

        private static double ContourPerimeter(List<PointF> pts)
        {
            double p = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % pts.Count];
                p += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            }
            return p;
        }

        public static ImageExtractResult ExtractPartFromImage(string imagePath, double targetLengthMm, double thicknessMm, bool invertMask, int manualThreshold)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                throw new Exception("请先选择一张 2D 轮廓图 / 俯视图 / 黑白图纸照片！");

            FeatureRules.Positive(targetLengthMm, "图片标定宽度");
            FeatureRules.Positive(thicknessMm, "拉伸厚度");
            Bitmap orig;
            using (var fs = new FileStream(imagePath, FileMode.Open, FileAccess.Read))
                orig = new Bitmap(fs);

            // Resize to working resolution (max 360px) for fast, noise-clean contour tracing
            int maxDim = 360;
            double scaleDown = Math.Min(1.0, (double)maxDim / Math.Max(orig.Width, orig.Height));
            int w = Math.Max(32, (int)Math.Round(orig.Width * scaleDown));
            int h = Math.Max(32, (int)Math.Round(orig.Height * scaleDown));

            Bitmap work = new Bitmap(w, h);
            using (var g = Graphics.FromImage(work))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(orig, 0, 0, w, h);
            }
            orig.Dispose();

            byte[,] gray = new byte[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = work.GetPixel(x, y);
                    // Treat transparent pixels as white background
                    int lum = (int)(0.299 * c.R + 0.587 * c.G + 0.114 * c.B);
                    if (c.A < 128) lum = 255;
                    gray[x, y] = (byte)lum;
                }
            }

            int thresh = (manualThreshold > 0 && manualThreshold < 255) ? manualThreshold : ComputeOtsuThreshold(gray, w, h);

            // Determine foreground mask (default: dark object on light background; invertMask flips it)
            bool[,] fg = new bool[w, h];
            int fgCount = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool isFg = invertMask ? (gray[x, y] > thresh) : (gray[x, y] <= thresh);
                    fg[x, y] = isFg;
                    if (isFg) fgCount++;
                }

            // Find largest foreground connected component (main part silhouette)
            List<int> fgAreas; List<Rectangle> fgBoxes; List<PointF> fgCentroids;
            int[,] fgLabels = LabelConnectedComponents(fg, w, h, out fgAreas, out fgBoxes, out fgCentroids);

            int bestFg = -1, bestArea = 0;
            for (int i = 1; i < fgAreas.Count; i++)
            {
                // Skip border-spanning full-frame artifacts if a nice interior object exists
                if (fgAreas[i] > bestArea && fgAreas[i] > 50)
                {
                    bestArea = fgAreas[i];
                    bestFg = i;
                }
            }
            if (bestFg < 0)
            {
                work.Dispose();
                throw new Exception("未在图片中检测到有效实体轮廓，请尝试勾选【反相（黑底白图）】或更换清晰的 2D 轮廓图。");
            }

            Rectangle mainBox = fgBoxes[bestFg];
            var rawOuter = TraceContour(fgLabels, w, h, bestFg);
            double epsOuter = Math.Max(1.5, Math.Max(mainBox.Width, mainBox.Height) * 0.012);
            var simpOuter = SimplifyClosedPolygon(rawOuter, epsOuter);
            if (simpOuter.Count < 3)
            {
                work.Dispose();
                throw new Exception("提取到的外轮廓顶点数不足 3 个，请使用更清晰的平面轮廓图。");
            }

            // Detect inner holes: background components completely enclosed inside mainBox & NOT touching image border!
            bool[,] bgMask = new bool[w, h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    bgMask[x, y] = (fgLabels[x, y] != bestFg);

            List<int> bgAreas; List<Rectangle> bgBoxes; List<PointF> bgCentroids;
            int[,] bgLabels = LabelConnectedComponents(bgMask, w, h, out bgAreas, out bgBoxes, out bgCentroids);

            // Identify exterior background labels (any label touching image border)
            var borderLabels = new HashSet<int>();
            for (int x = 0; x < w; x++) { borderLabels.Add(bgLabels[x, 0]); borderLabels.Add(bgLabels[x, h - 1]); }
            for (int y = 0; y < h; y++) { borderLabels.Add(bgLabels[0, y]); borderLabels.Add(bgLabels[w - 1, y]); }

            // Scale pixels -> mm using targetLengthMm for the main bounding box width
            double mmPerPx = targetLengthMm / Math.Max(1.0, mainBox.Width);
            double centerPxX = mainBox.X + mainBox.Width / 2.0;
            double centerPxY = mainBox.Y + mainBox.Height / 2.0;
            double partW = mainBox.Width * mmPerPx;
            double partH = mainBox.Height * mmPerPx;

            var spec = new PartProjectSpec
            {
                part_name = "ImgPart_" + Path.GetFileNameWithoutExtension(imagePath).Replace(" ", "_"),
                description = string.Format(Inv, "本地离线图像轮廓自动提取：{0:0.#}x{1:0.#}x{2:0.#}mm", partW, partH, thicknessMm),
                machine_type = "mill_3axis",
                material = "6061 Aluminum",
                stock = new StockSpec
                {
                    shape = "box",
                    length = Math.Round(partW, 2),
                    width = Math.Round(partH, 2),
                    height = thicknessMm,
                    z_top = thicknessMm,
                    z_safe = thicknessMm + 30.0
                }
            };

            // Check if outer contour is nearly a pure circle
            double outerPerim = ContourPerimeter(rawOuter);
            double outerCirc = (outerPerim > 1) ? (4.0 * Math.PI * bestArea / (outerPerim * outerPerim)) : 0;
            double outerAspect = (double)mainBox.Width / Math.Max(1.0, mainBox.Height);

            if (outerCirc > 0.86 && outerAspect > 0.90 && outerAspect < 1.10)
            {
                double outerD = Math.Round((partW + partH) / 2.0, 2);
                spec.stock.shape = "cylinder";
                spec.stock.diameter = outerD;
                spec.features.Add(new CadFeatureSpec
                {
                    type = "pad_circle", name = "Img_Outer_Circle", cx = 0, cy = 0,
                    diameter = outerD, z_start = 0, height = thicknessMm
                });
            }
            else
            {
                var outerPtsMm = new List<List<double>>();
                foreach (var pt in simpOuter)
                {
                    double mx = Math.Round((pt.X - centerPxX) * mmPerPx, 2);
                    double my = Math.Round((centerPxY - pt.Y) * mmPerPx, 2); // flip Y for CAD!
                    outerPtsMm.Add(new List<double> { mx, my });
                }
                spec.features.Add(new CadFeatureSpec
                {
                    type = "pad_polygon", name = "Img_Outer_Contour",
                    points = outerPtsMm, z_start = 0, height = thicknessMm
                });
            }

            // Prepare annotated overlay preview image!
            Bitmap overlay = new Bitmap(work);
            int circleHoles = 0, polyPockets = 0;

            using (var g = Graphics.FromImage(overlay))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var penOuter = new Pen(Color.LimeGreen, 2.2f))
                {
                    if (simpOuter.Count >= 3) g.DrawPolygon(penOuter, simpOuter.ToArray());
                }

                int minHoleArea = Math.Max(18, (int)(bestArea * 0.002));
                var drillPts = new List<List<double>>();
                double firstHoleD = 8.0;

                for (int lbl = 1; lbl < bgAreas.Count; lbl++)
                {
                    if (borderLabels.Contains(lbl)) continue;
                    int area = bgAreas[lbl];
                    if (area < minHoleArea) continue;

                    var hb = bgBoxes[lbl];
                    var hc = bgCentroids[lbl];
                    var hContour = TraceContour(bgLabels, w, h, lbl);
                    double hPerim = ContourPerimeter(hContour);
                    double circ = (hPerim > 1) ? (4.0 * Math.PI * area / (hPerim * hPerim)) : 0;
                    double aspect = (double)hb.Width / Math.Max(1.0, hb.Height);

                    if (circ > 0.78 && aspect > 0.80 && aspect < 1.25)
                    {
                        // Recognized as a true circular hole!
                        circleHoles++;
                        double hx = Math.Round((hc.X - centerPxX) * mmPerPx, 2);
                        double hy = Math.Round((centerPxY - hc.Y) * mmPerPx, 2);
                        double hd = Math.Round(Math.Sqrt(4.0 * area / Math.PI) * mmPerPx, 2);
                        if (circleHoles == 1) firstHoleD = hd;

                        spec.features.Add(new CadFeatureSpec
                        {
                            type = "hole", name = "Img_Hole_" + circleHoles,
                            x = hx, y = hy, z_top = thicknessMm, diameter = hd, depth = thicknessMm, through = true, hole_type = "simple"
                        });
                        drillPts.Add(new List<double> { hx, hy });

                        using (var penH = new Pen(Color.Red, 2.0f))
                        {
                            float rPx = (float)Math.Sqrt(area / Math.PI);
                            g.DrawEllipse(penH, hc.X - rPx, hc.Y - rPx, rPx * 2, rPx * 2);
                        }
                    }
                    else
                    {
                        // Non-circular inner cutout -> pocket_polygon!
                        var simpH = SimplifyClosedPolygon(hContour, Math.Max(1.5, Math.Max(hb.Width, hb.Height) * 0.02));
                        if (simpH.Count >= 3)
                        {
                            polyPockets++;
                            var pPts = new List<List<double>>();
                            foreach (var pt in simpH)
                            {
                                double mx = Math.Round((pt.X - centerPxX) * mmPerPx, 2);
                                double my = Math.Round((centerPxY - pt.Y) * mmPerPx, 2);
                                pPts.Add(new List<double> { mx, my });
                            }
                            spec.features.Add(new CadFeatureSpec
                            {
                                type = "pocket_polygon", name = "Img_Cutout_" + polyPockets,
                                points = pPts, z_top = thicknessMm, depth = thicknessMm
                            });
                            using (var penP = new Pen(Color.Orange, 2.0f))
                                g.DrawPolygon(penP, simpH.ToArray());
                        }
                    }
                }

                // Add optional contour + drill CAM operations if user wants machining
                if (spec.features[0].type == "pad_polygon")
                {
                    spec.machining.Add(new CamOperationSpec
                    {
                        type = "contour_polygon", name = "OP10_Outer_Contour", tool_number = 1, tool_type = "endmill",
                        tool_diameter = 8.0, z_top = thicknessMm, z_bottom = 0, stepdown = Math.Min(3.0, thicknessMm),
                        spindle_rpm = 3000, feed_cut = 350, feed_plunge = 150, points = spec.features[0].points
                    });
                }
                if (drillPts.Count > 0)
                {
                    var hNames = new List<string>();
                    for (int k = 1; k <= circleHoles; k++) hNames.Add("Img_Hole_" + k);
                    spec.machining.Add(new CamOperationSpec
                    {
                        type = "drill", name = "OP20_Drill_Holes", tool_number = 2, tool_type = "drill",
                        tool_diameter = firstHoleD, z_top = thicknessMm, depth = thicknessMm, through = true,
                        peck_depth = 4.0, spindle_rpm = 1500, feed_cut = 120, hole_feature_names = hNames
                    });
                }
            }

            work.Dispose();

            string sum = string.Format(Inv,
                "离线图片提取完成（阈值={0}）：外轮廓 {1:0.#}×{2:0.#}mm（{3} 顶点）| 自动识别圆孔 {4} 个 | 异形内孔 {5} 个 | 拉伸厚度 {6:0.#}mm。",
                thresh, partW, partH, simpOuter.Count, circleHoles, polyPockets, thicknessMm);

            return new ImageExtractResult
            {
                Spec = spec,
                PreviewOverlay = overlay,
                Summary = sum,
                OuterVertices = simpOuter.Count,
                DetectedCircleHoles = circleHoles,
                DetectedPolyPockets = polyPockets
            };
        }

        // === ASCII DXF 1:1 2D Drawing Importer (LINE / LWPOLYLINE / CIRCLE) ===
        public static PartProjectSpec ImportDxfToPart(string dxfPath, double thicknessMm, out string summary)
        {
            if (string.IsNullOrWhiteSpace(dxfPath) || !File.Exists(dxfPath))
                throw new Exception("DXF 文件不存在！");

            FeatureRules.Positive(thicknessMm, "拉伸厚度");
            string[] lines = File.ReadAllLines(dxfPath);
            var loops = new List<List<double[]>>();
            var circles = new List<double[]>(); // [cx, cy, r]
            var looseSegs = new List<double[]>(); // [x1, y1, x2, y2]

            int i = 0;
            bool inEntities = false;
            while (i + 1 < lines.Length)
            {
                string code = lines[i].Trim();
                string val = lines[i + 1].Trim();
                i += 2;

                if (code == "2" && val.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase)) { inEntities = true; continue; }
                if (inEntities && code == "0" && val.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase)) break;
                if (!inEntities) continue;

                if (code == "0" && val.Equals("CIRCLE", StringComparison.OrdinalIgnoreCase))
                {
                    double cx = 0, cy = 0, r = 0;
                    while (i + 1 < lines.Length && lines[i].Trim() != "0")
                    {
                        string c2 = lines[i].Trim(); string v2 = lines[i + 1].Trim(); i += 2;
                        if (c2 == "10") double.TryParse(v2, NumberStyles.Float, Inv, out cx);
                        else if (c2 == "20") double.TryParse(v2, NumberStyles.Float, Inv, out cy);
                        else if (c2 == "40") double.TryParse(v2, NumberStyles.Float, Inv, out r);
                    }
                    if (r > 0.05) circles.Add(new double[] { cx, cy, r });
                }
                else if (code == "0" && val.Equals("LINE", StringComparison.OrdinalIgnoreCase))
                {
                    double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
                    while (i + 1 < lines.Length && lines[i].Trim() != "0")
                    {
                        string c2 = lines[i].Trim(); string v2 = lines[i + 1].Trim(); i += 2;
                        if (c2 == "10") double.TryParse(v2, NumberStyles.Float, Inv, out x1);
                        else if (c2 == "20") double.TryParse(v2, NumberStyles.Float, Inv, out y1);
                        else if (c2 == "11") double.TryParse(v2, NumberStyles.Float, Inv, out x2);
                        else if (c2 == "21") double.TryParse(v2, NumberStyles.Float, Inv, out y2);
                    }
                    looseSegs.Add(new double[] { x1, y1, x2, y2 });
                }
                else if (code == "0" && val.Equals("LWPOLYLINE", StringComparison.OrdinalIgnoreCase))
                {
                    var pts = new List<double[]>();
                    double px = 0; bool hasX = false;
                    while (i + 1 < lines.Length && lines[i].Trim() != "0")
                    {
                        string c2 = lines[i].Trim(); string v2 = lines[i + 1].Trim(); i += 2;
                        if (c2 == "10") { double.TryParse(v2, NumberStyles.Float, Inv, out px); hasX = true; }
                        else if (c2 == "20" && hasX)
                        {
                            double py = 0; double.TryParse(v2, NumberStyles.Float, Inv, out py);
                            pts.Add(new double[] { px, py });
                            hasX = false;
                        }
                    }
                    if (pts.Count >= 3) loops.Add(pts);
                }
            }

            // Chain loose LINE segments into closed loops
            var used = new bool[looseSegs.Count];
            for (int s = 0; s < looseSegs.Count; s++)
            {
                if (used[s]) continue;
                used[s] = true;
                var chain = new List<double[]> { new double[] { looseSegs[s][0], looseSegs[s][1] }, new double[] { looseSegs[s][2], looseSegs[s][3] } };
                bool grew = true;
                while (grew)
                {
                    grew = false;
                    var tail = chain[chain.Count - 1];
                    for (int k = 0; k < looseSegs.Count; k++)
                    {
                        if (used[k]) continue;
                        var seg = looseSegs[k];
                        if (Math.Abs(seg[0] - tail[0]) < 0.05 && Math.Abs(seg[1] - tail[1]) < 0.05)
                        {
                            used[k] = true; chain.Add(new double[] { seg[2], seg[3] }); grew = true; break;
                        }
                        if (Math.Abs(seg[2] - tail[0]) < 0.05 && Math.Abs(seg[3] - tail[1]) < 0.05)
                        {
                            used[k] = true; chain.Add(new double[] { seg[0], seg[1] }); grew = true; break;
                        }
                    }
                }
                if (chain.Count >= 3) loops.Add(chain);
            }

            if (loops.Count == 0 && circles.Count == 0)
                throw new Exception("DXF 文件中未检测到 LWPOLYLINE / LINE / CIRCLE 图元（请确认为标准 ASCII DXF 格式）。");

            // Compute global bounding box & center at (0,0)
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            foreach (var lp in loops) foreach (var p in lp) { minX = Math.Min(minX, p[0]); maxX = Math.Max(maxX, p[0]); minY = Math.Min(minY, p[1]); maxY = Math.Max(maxY, p[1]); }
            foreach (var c in circles) { minX = Math.Min(minX, c[0] - c[2]); maxX = Math.Max(maxX, c[0] + c[2]); minY = Math.Min(minY, c[1] - c[2]); maxY = Math.Max(maxY, c[1] + c[2]); }
            double offX = (minX + maxX) / 2.0, offY = (minY + maxY) / 2.0;

            var spec = new PartProjectSpec
            {
                part_name = "DXF_" + Path.GetFileNameWithoutExtension(dxfPath).Replace(" ", "_"),
                description = string.Format(Inv, "DXF 1:1 导入零件 ({0:0.#}×{1:0.#}×{2:0.#}mm)", maxX - minX, maxY - minY, thicknessMm),
                machine_type = "mill_3axis",
                stock = new StockSpec
                {
                    shape = "box",
                    length = Math.Round(maxX - minX, 2),
                    width = Math.Round(maxY - minY, 2),
                    height = thicknessMm,
                    z_top = thicknessMm,
                    z_safe = thicknessMm + 30.0
                }
            };

            // Determine outer loop (largest area among polygons & circles)
            int largestPolyIdx = -1; double largestPolyArea = -1;
            for (int li = 0; li < loops.Count; li++)
            {
                double a = PolygonArea(loops[li]);
                if (a > largestPolyArea) { largestPolyArea = a; largestPolyIdx = li; }
            }
            int largestCircIdx = -1; double largestCircArea = -1;
            for (int ci = 0; ci < circles.Count; ci++)
            {
                double a = Math.PI * circles[ci][2] * circles[ci][2];
                if (a > largestCircArea) { largestCircArea = a; largestCircIdx = ci; }
            }

            if (largestPolyArea >= largestCircArea && largestPolyIdx >= 0)
            {
                spec.features.Add(new CadFeatureSpec
                {
                    type = "pad_polygon", name = "DXF_Outer_Contour",
                    points = ShiftPoly(loops[largestPolyIdx], offX, offY), z_start = 0, height = thicknessMm
                });
                for (int li = 0; li < loops.Count; li++)
                {
                    if (li == largestPolyIdx) continue;
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "pocket_polygon", name = "DXF_Inner_Cutout_" + (li + 1),
                        points = ShiftPoly(loops[li], offX, offY), z_top = thicknessMm, depth = thicknessMm
                    });
                }
                for (int ci = 0; ci < circles.Count; ci++)
                {
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "hole", name = "DXF_Hole_" + (ci + 1),
                        x = Math.Round(circles[ci][0] - offX, 3), y = Math.Round(circles[ci][1] - offY, 3),
                        z_top = thicknessMm, diameter = Math.Round(circles[ci][2] * 2.0, 3),
                        depth = thicknessMm, through = true, hole_type = "simple"
                    });
                }
            }
            else if (largestCircIdx >= 0)
            {
                var oc = circles[largestCircIdx];
                spec.stock.shape = "cylinder";
                spec.stock.diameter = Math.Round(oc[2] * 2.0, 3);
                spec.features.Add(new CadFeatureSpec
                {
                    type = "pad_circle", name = "DXF_Outer_Circle",
                    cx = Math.Round(oc[0] - offX, 3), cy = Math.Round(oc[1] - offY, 3),
                    diameter = Math.Round(oc[2] * 2.0, 3), z_start = 0, height = thicknessMm
                });
                for (int li = 0; li < loops.Count; li++)
                {
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "pocket_polygon", name = "DXF_Inner_Cutout_" + (li + 1),
                        points = ShiftPoly(loops[li], offX, offY), z_top = thicknessMm, depth = thicknessMm
                    });
                }
                for (int ci = 0; ci < circles.Count; ci++)
                {
                    if (ci == largestCircIdx) continue;
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "hole", name = "DXF_Hole_" + (ci + 1),
                        x = Math.Round(circles[ci][0] - offX, 3), y = Math.Round(circles[ci][1] - offY, 3),
                        z_top = thicknessMm, diameter = Math.Round(circles[ci][2] * 2.0, 3),
                        depth = thicknessMm, through = true, hole_type = "simple"
                    });
                }
            }

            summary = string.Format(Inv, "DXF 1:1 导入成功：尺寸 {0:0.##}×{1:0.##}×{2:0.##}mm | 多边形轮廓 {3} 个 | 圆孔/圆 {4} 个。",
                maxX - minX, maxY - minY, thicknessMm, loops.Count, circles.Count);
            return spec;
        }

        private static double PolygonArea(List<double[]> pts)
        {
            double s = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % pts.Count];
                s += a[0] * b[1] - b[0] * a[1];
            }
            return Math.Abs(s) * 0.5;
        }

        private static List<List<double>> ShiftPoly(List<double[]> pts, double offX, double offY)
        {
            var res = new List<List<double>>();
            foreach (var p in pts)
                res.Add(new List<double> { Math.Round(p[0] - offX, 3), Math.Round(p[1] - offY, 3) });
            return res;
        }
    }
}
