using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CatiaAICADCAM
{
    /// <summary>
    /// 100% 离线本地中文机械工程描述解析引擎（0 AI / 0 API Key / 毫秒级响应）
    /// 将常见中文机械零件描述直接解析为参数化 3D 特征与可选加工工艺。
    /// </summary>
    public static class LocalTextParser
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static double ParseNum(string s, double defVal)
        {
            double v;
            if (double.TryParse((s ?? "").Trim(), NumberStyles.Float, Inv, out v)) return v;
            return defVal;
        }

        private static double MatchFirstNumber(string text, string pattern, double defVal)
        {
            var m = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
            if (m.Success && m.Groups.Count > 1) return ParseNum(m.Groups[1].Value, defVal);
            return defVal;
        }

        public static PartProjectSpec ParseChineseDescription(string rawText, out string summary)
        {
            string text = (rawText ?? "").Trim();
            if (string.IsNullOrEmpty(text))
                throw new Exception("请输入零件描述，例如：做一个120x80x15的底板，中心铣一个50x36深6圆角R5的凹槽，四角打4个直径8通孔。");

            // Normalize full-width symbols
            string norm = text
                .Replace("×", "x").Replace("X", "x").Replace("*", "x").Replace("＊", "x")
                .Replace("，", ",").Replace("。", ",").Replace("；", ",").Replace("：", ":")
                .Replace("（", "(").Replace("）", ")").Replace("φ", "Ø").Replace("Φ", "Ø").Replace("∮", "Ø");

            var notes = new List<string>();
            bool isShaft = Regex.IsMatch(norm, @"阶梯轴|车削轴|传动轴|光轴|销轴|心轴|回转体|轴类|车床");

            if (isShaft)
                return ParseLatheShaft(norm, rawText, out summary);

            return ParsePrismaticOrFlange(norm, rawText, out summary);
        }

        private static PartProjectSpec ParseLatheShaft(string norm, string rawText, out string summary)
        {
            var spec = new PartProjectSpec
            {
                part_name = "Local_StepShaft",
                description = rawText,
                machine_type = "lathe_2axis",
                material = norm.Contains("铝") ? "6061 Aluminum" : "45# Steel"
            };

            // Extract segments: e.g. "直径30长25", "Ø30x25", "D44长30", "外径56长25"
            var segMatches = Regex.Matches(norm, @"(?:外径|直径|Ø|D)\s*(\d+(?:\.\d+)?)\s*(?:mm)?\s*(?:长|长度|x|×)\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            var segs = new List<double[]>(); // [diam, len]
            foreach (Match m in segMatches)
            {
                double d = ParseNum(m.Groups[1].Value, 30);
                double l = ParseNum(m.Groups[2].Value, 25);
                if (d > 1 && l > 1) segs.Add(new double[] { d, l });
            }

            if (segs.Count == 0)
            {
                // Fallback single cylinder shaft: "直径40 长80"
                double d = MatchFirstNumber(norm, @"(?:外径|直径|Ø|D)\s*(\d+(?:\.\d+)?)", 40);
                double l = MatchFirstNumber(norm, @"(?:总长|长度|长)\s*(\d+(?:\.\d+)?)", 80);
                segs.Add(new double[] { d, l });
            }

            double totalLen = 0, maxDiam = 0;
            foreach (var s in segs) { totalLen += s[1]; maxDiam = Math.Max(maxDiam, s[0]); }

            spec.stock.shape = "cylinder";
            spec.stock.diameter = Math.Ceiling((maxDiam + 4.0) / 2.0) * 2.0;
            spec.stock.length = totalLen + 5.0;
            spec.stock.height = totalLen + 5.0;
            spec.stock.z_top = 0;
            spec.stock.z_safe = 50;

            // Build revolve profile [[z, radius], ...]
            var revPts = new List<List<double>>();
            var odPts = new List<List<double>>();
            revPts.Add(new List<double> { 0.0, 0.0 });
            double curZ = 0.0;
            foreach (var s in segs)
            {
                double r = s[0] / 2.0;
                revPts.Add(new List<double> { curZ, r });
                odPts.Add(new List<double> { curZ, s[0] });
                curZ -= s[1];
                revPts.Add(new List<double> { curZ, r });
                odPts.Add(new List<double> { curZ, s[0] });
            }
            revPts.Add(new List<double> { curZ, 0.0 });

            spec.features.Add(new CadFeatureSpec
            {
                type = "shaft_revolve",
                name = "Main_StepShaft",
                profile = revPts
            });

            // Optional undercut groove: e.g. "退刀槽宽4深2.5" or "切槽宽4底径25"
            bool hasGroove = Regex.IsMatch(norm, @"退刀槽|切槽|环槽|卡簧槽");
            double gWidth = 4.0, gDiam = 0.0, gZPos = -segs[0][1];
            if (hasGroove)
            {
                gWidth = MatchFirstNumber(norm, @"(?:槽宽|宽)\s*(\d+(?:\.\d+)?)", 4.0);
                double gDepth = MatchFirstNumber(norm, @"(?:槽深|深)\s*(\d+(?:\.\d+)?)", 2.5);
                gDiam = MatchFirstNumber(norm, @"(?:底径|槽底径|槽底直径)\s*(\d+(?:\.\d+)?)", segs[0][0] - gDepth * 2.0);
                double rOuter = segs[0][0] / 2.0;
                double rInner = Math.Max(2.0, gDiam / 2.0);
                spec.features.Add(new CadFeatureSpec
                {
                    type = "groove_revolve",
                    name = "Undercut_Groove",
                    profile = new List<List<double>>
                    {
                        new List<double> { gZPos + gWidth, rOuter },
                        new List<double> { gZPos, rOuter },
                        new List<double> { gZPos, rInner },
                        new List<double> { gZPos + gWidth, rInner }
                    }
                });
            }

            // Optional center bore / drill
            double boreD = MatchFirstNumber(norm, @"(?:中心孔|内孔|通孔|钻孔)\s*(?:直径|Ø|D)?\s*(\d+(?:\.\d+)?)", 0);
            double boreDepth = MatchFirstNumber(norm, @"(?:中心孔|内孔|钻孔)[^,]*?(?:深|深度)\s*(\d+(?:\.\d+)?)", Math.Min(25.0, totalLen));
            if (boreD > 1.0)
            {
                spec.features.Add(new CadFeatureSpec
                {
                    type = "hole",
                    name = "Center_Drill",
                    x = 0, y = 0, z_top = 0,
                    diameter = boreD,
                    depth = boreDepth,
                    through = norm.Contains("通孔")
                });
            }

            // Auto-derive lathe CAM operations (only executed if user clicks CAM/G-code!)
            spec.machining.Add(new CamOperationSpec
            {
                type = "turn_face", name = "OP10_Turn_Face", tool_number = 1, tool_type = "turn_od",
                outer_diam = spec.stock.diameter, inner_diam = 0, z_start = 1.0, z_end = 0.0, stepdown = 0.5, spindle_rpm = 800, feed_cut = 0.15
            });
            spec.machining.Add(new CamOperationSpec
            {
                type = "turn_od", name = "OP20_Turn_OD", tool_number = 1, tool_type = "turn_od",
                outer_diam = spec.stock.diameter, stepdown = 1.5, finish_allowance = 0.3, spindle_rpm = 800, feed_cut = 0.2, profile = odPts
            });
            if (hasGroove)
            {
                spec.machining.Add(new CamOperationSpec
                {
                    type = "turn_groove", name = "OP30_Turn_Groove", tool_number = 2, tool_type = "turn_groove",
                    tool_width = Math.Min(3.0, gWidth), z_pos = gZPos, width = gWidth, outer_diam = segs[0][0], groove_diam = gDiam, spindle_rpm = 500, feed_cut = 0.08
                });
            }
            if (boreD > 1.0)
            {
                spec.machining.Add(new CamOperationSpec
                {
                    type = "turn_drill", name = "OP40_Center_Drill", tool_number = 3, tool_type = "drill",
                    tool_diameter = boreD, depth = boreDepth, peck_depth = 5.0, spindle_rpm = 600, feed_cut = 0.1
                });
            }

            summary = string.Format(Inv, "本地解析成功 [车削阶梯轴]: 共 {0} 级台阶，总长 {1:0.#}mm，最大外径 Ø{2:0.#}mm{3}。",
                segs.Count, totalLen, maxDiam, hasGroove ? " + 退刀槽" : "");
            return spec;
        }

        private static PartProjectSpec ParsePrismaticOrFlange(string norm, string rawText, out string summary)
        {
            var spec = new PartProjectSpec
            {
                part_name = "Local_Part",
                description = rawText,
                machine_type = "mill_3axis",
                material = norm.Contains("钢") ? "45# Steel" : "6061 Aluminum"
            };

            var info = new List<string>();
            bool isRoundBase = Regex.IsMatch(norm, @"法兰|圆盘|圆板|圆柱|套筒|衬套|垫圈|环") && !Regex.IsMatch(norm, @"底板|安装板|方形|矩形|长方");

            double baseL = 100, baseW = 80, baseH = 20, baseD = 100, baseR = 0;

            if (isRoundBase)
            {
                spec.part_name = "Local_Flange";
                baseD = MatchFirstNumber(norm, @"(?:外径|直径|Ø|D)\s*(\d+(?:\.\d+)?)", 100);
                baseH = MatchFirstNumber(norm, @"(?:厚|厚度|高|高度)\s*(\d+(?:\.\d+)?)", 20);
                spec.stock.shape = "cylinder";
                spec.stock.diameter = baseD;
                spec.stock.length = baseD;
                spec.stock.width = baseD;
                spec.stock.height = baseH;
                spec.stock.z_top = baseH;
                spec.stock.z_safe = baseH + 30;

                spec.features.Add(new CadFeatureSpec
                {
                    type = "pad_circle", name = "Base_Cylinder", cx = 0, cy = 0, diameter = baseD, z_start = 0, height = baseH
                });
                info.Add(string.Format(Inv, "圆柱基体 Ø{0:0.#}×H{1:0.#}", baseD, baseH));

                // Optional top boss: "凸台 直径56 高12"
                var bossM = Regex.Match(norm, @"(?:凸台|台肩)[^,]*?(?:外径|直径|Ø|D)\s*(\d+(?:\.\d+)?)[^,]*?(?:高|高度|厚)\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                if (bossM.Success)
                {
                    double bd = ParseNum(bossM.Groups[1].Value, 50);
                    double bh = ParseNum(bossM.Groups[2].Value, 10);
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "pad_circle", name = "Top_Boss", cx = 0, cy = 0, diameter = bd, z_start = baseH, height = bh
                    });
                    spec.stock.height = baseH + bh;
                    spec.stock.z_top = baseH + bh;
                    spec.stock.z_safe = baseH + bh + 30;
                    info.Add(string.Format(Inv, "顶凸台 Ø{0:0.#}×H{1:0.#}", bd, bh));
                }
            }
            else
            {
                spec.part_name = "Local_Plate";
                // Look for LxWxH pattern like "120x80x15"
                var m3 = Regex.Match(norm, @"(\d+(?:\.\d+)?)\s*x\s*(\d+(?:\.\d+)?)\s*x\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                if (m3.Success)
                {
                    baseL = ParseNum(m3.Groups[1].Value, 100);
                    baseW = ParseNum(m3.Groups[2].Value, 80);
                    baseH = ParseNum(m3.Groups[3].Value, 20);
                }
                else
                {
                    baseL = MatchFirstNumber(norm, @"(?:总长|长|长度)\s*(\d+(?:\.\d+)?)", 100);
                    baseW = MatchFirstNumber(norm, @"(?:总宽|宽|宽度)\s*(\d+(?:\.\d+)?)", 80);
                    baseH = MatchFirstNumber(norm, @"(?:厚|厚度|高|高度)\s*(\d+(?:\.\d+)?)", 20);
                }

                // Check outer corner radius if mentioned near base
                var mrBase = Regex.Match(norm, @"(?:底板|外形|外角|板)[^,]{0,18}R\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                if (mrBase.Success) baseR = ParseNum(mrBase.Groups[1].Value, 0);

                spec.stock.shape = "box";
                spec.stock.length = baseL;
                spec.stock.width = baseW;
                spec.stock.height = baseH;
                spec.stock.z_top = baseH;
                spec.stock.z_safe = baseH + 30;

                spec.features.Add(new CadFeatureSpec
                {
                    type = "pad_rect", name = "Base_Plate", cx = 0, cy = 0, length = baseL, width = baseW, corner_radius = baseR, z_start = 0, height = baseH
                });
                info.Add(string.Format(Inv, "底板 {0:0.#}×{1:0.#}×{2:0.#}", baseL, baseW, baseH));
            }

            // Split clauses and merge modifier-only clauses (e.g., "分度圆68", "孔距100x60", "边距12", "R5") into the preceding clause!
            string[] rawClauses = norm.Split(new char[] { ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var clauses = new List<string>();
            foreach (string rc in rawClauses)
            {
                string trimmed = rc.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                bool isModifierOnly = clauses.Count > 0 &&
                    Regex.IsMatch(trimmed, @"^(?:分度圆|PCD|节圆|分布圆|孔距|中心距|间距|边距|圆角|R|深|深度)\s*(?:直径|Ø|D)?\s*\d", RegexOptions.IgnoreCase) &&
                    !Regex.IsMatch(trimmed, @"型腔|凹槽|方槽|腰形槽|键槽|中心孔|通孔|盲孔|沉头孔|阵列|均布|等分|凸台");
                if (isModifierOnly)
                    clauses[clauses.Count - 1] = clauses[clauses.Count - 1] + " " + trimmed;
                else
                    clauses.Add(trimmed);
            }
            int pIdx = 1, hIdx = 1;

            foreach (string c in clauses)
            {
                // 1) Rectangular pocket: "凹槽/型腔/方槽 50x36 深8 R5"
                if (Regex.IsMatch(c, @"型腔|凹槽|方槽|内腔|沉槽") && !Regex.IsMatch(c, @"圆槽|圆形|腰形|键槽"))
                {
                    var m2 = Regex.Match(c, @"(\d+(?:\.\d+)?)\s*x\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                    double pl = m2.Success ? ParseNum(m2.Groups[1].Value, baseL * 0.5) : MatchFirstNumber(c, @"长\s*(\d+(?:\.\d+)?)", baseL * 0.5);
                    double pw = m2.Success ? ParseNum(m2.Groups[2].Value, baseW * 0.45) : MatchFirstNumber(c, @"宽\s*(\d+(?:\.\d+)?)", baseW * 0.45);
                    double pd = MatchFirstNumber(c, @"(?:深|深度)\s*(\d+(?:\.\d+)?)", Math.Min(8.0, baseH * 0.5));
                    double pr = MatchFirstNumber(c, @"(?:R|圆角)\s*(\d+(?:\.\d+)?)", 5.0);

                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "pocket_rect", name = "Pocket_Rect_" + pIdx, cx = 0, cy = 0,
                        length = pl, width = pw, corner_radius = pr, z_top = spec.stock.z_top, depth = pd
                    });
                    double td = Math.Min(10.0, Math.Max(4.0, pr > 1 ? Math.Floor(pr * 1.6) : 8.0));
                    spec.machining.Add(new CamOperationSpec
                    {
                        type = "pocket_rect", name = "OP_Pocket_" + pIdx, tool_number = 1, tool_type = "endmill",
                        tool_diameter = td, cx = 0, cy = 0, length = pl, width = pw, corner_radius = pr,
                        z_top = spec.stock.z_top, z_bottom = spec.stock.z_top - pd, stepdown = 2.0, stepover = td * 0.6,
                        spindle_rpm = 3000, feed_cut = 400, feed_plunge = 150
                    });
                    info.Add(string.Format(Inv, "矩形型腔 {0:0.#}×{1:0.#} 深{2:0.#} R{3:0.#}", pl, pw, pd, pr));
                    pIdx++;
                }
                // 2) Slot / Keyway: "腰形槽/键槽 长30 宽10 深6"
                else if (Regex.IsMatch(c, @"腰形槽|键槽|直槽|长圆槽"))
                {
                    double sl = MatchFirstNumber(c, @"(?:长|长度)\s*(\d+(?:\.\d+)?)", 30);
                    double sw = MatchFirstNumber(c, @"(?:宽|宽度)\s*(\d+(?:\.\d+)?)", 10);
                    double sd = MatchFirstNumber(c, @"(?:深|深度)\s*(\d+(?:\.\d+)?)", Math.Min(6.0, baseH * 0.5));
                    double halfSpan = Math.Max(2.0, (sl - sw) / 2.0);
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "pocket_slot", name = "Slot_" + pIdx,
                        x1 = -halfSpan, y1 = 0, x2 = halfSpan, y2 = 0, width = sw, z_top = spec.stock.z_top, depth = sd
                    });
                    spec.machining.Add(new CamOperationSpec
                    {
                        type = "slot", name = "OP_Slot_" + pIdx, tool_number = 1, tool_type = "endmill",
                        tool_diameter = Math.Min(sw * 0.8, 8.0), x1 = -halfSpan, y1 = 0, x2 = halfSpan, y2 = 0, width = sw,
                        z_top = spec.stock.z_top, z_bottom = spec.stock.z_top - sd, stepdown = 2.0,
                        spindle_rpm = 2800, feed_cut = 300, feed_plunge = 120
                    });
                    info.Add(string.Format(Inv, "腰形槽 L{0:0.#}×W{1:0.#} 深{2:0.#}", sl, sw, sd));
                    pIdx++;
                }
                // 3) Center bore / circular pocket: "中心孔 Ø28" / "圆槽 直径40 深8"
                else if (Regex.IsMatch(c, @"中心孔|中心通孔|中孔|圆槽|圆形凹槽|圆形型腔|内孔"))
                {
                    double cd = MatchFirstNumber(c, @"(?:直径|Ø|D|孔径)\s*(\d+(?:\.\d+)?)", 24);
                    bool isThru = c.Contains("通") || !Regex.IsMatch(c, @"深|深度");
                    double cdep = isThru ? spec.stock.z_top : MatchFirstNumber(c, @"(?:深|深度)\s*(\d+(?:\.\d+)?)", Math.Min(10.0, spec.stock.z_top));
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "pocket_circle", name = "Center_Bore_" + pIdx, cx = 0, cy = 0,
                        diameter = cd, z_top = spec.stock.z_top, depth = cdep
                    });
                    spec.machining.Add(new CamOperationSpec
                    {
                        type = "pocket_circle", name = "OP_Bore_" + pIdx, tool_number = 1, tool_type = "endmill",
                        tool_diameter = Math.Min(10.0, Math.Max(4.0, cd * 0.4)), cx = 0, cy = 0, diameter = cd,
                        z_top = spec.stock.z_top, z_bottom = spec.stock.z_top - cdep, stepdown = 3.0, stepover = 5.0,
                        spindle_rpm = 2800, feed_cut = 380, feed_plunge = 120
                    });
                    info.Add(string.Format(Inv, "中心圆孔 Ø{0:0.#} {1}", cd, isThru ? "通孔" : ("深" + cdep)));
                    pIdx++;
                }
                // 4) Circular bolt hole pattern: "圆周均布6个Ø8.5孔 分度圆78"
                else if (Regex.IsMatch(c, @"圆周|均布|等分|分度圆|PCD", RegexOptions.IgnoreCase))
                {
                    int cnt = (int)MatchFirstNumber(c, @"(\d+)\s*(?:个|等分|孔)", 6);
                    double hd = MatchFirstNumber(c, @"(?:直径|Ø|D|M)\s*(\d+(?:\.\d+)?)", 8.5);
                    double pcd = MatchFirstNumber(c, @"(?:分度圆|PCD|节圆|分布圆)\s*(?:直径|Ø|D)?\s*(\d+(?:\.\d+)?)", (isRoundBase ? baseD : Math.Min(baseL, baseW)) * 0.76);
                    bool thru = !Regex.IsMatch(c, @"盲孔") && (c.Contains("通") || !Regex.IsMatch(c, @"深\s*\d"));
                    double dep = thru ? baseH : MatchFirstNumber(c, @"(?:深|深度)\s*(\d+(?:\.\d+)?)", baseH);
                    string hBaseName = "BoltCircle_" + hIdx;
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "hole_pattern_circular", name = hBaseName, cx = 0, cy = 0, pcd = pcd, count = cnt,
                        start_angle_deg = 0, z_top = baseH, diameter = hd, depth = dep, through = thru, hole_type = "simple"
                    });
                    var hNames = new List<string>();
                    for (int k = 1; k <= cnt; k++) hNames.Add(hBaseName + "_" + k);
                    spec.machining.Add(new CamOperationSpec
                    {
                        type = "drill", name = "OP_Drill_Circle_" + hIdx, tool_number = 2, tool_type = "drill",
                        tool_diameter = hd, z_top = baseH, depth = dep, through = thru, peck_depth = 4.0,
                        spindle_rpm = 1500, feed_cut = 120, hole_feature_names = hNames
                    });
                    info.Add(string.Format(Inv, "圆周阵列 {0}×Ø{1:0.#} (PCD {2:0.#})", cnt, hd, pcd));
                    hIdx++;
                }
                // 5) Four-corner or rectangular hole array: "四角4个Ø8通孔 孔距76x56"
                else if (Regex.IsMatch(c, @"四角|阵列孔|安装孔|通孔|沉头孔|螺纹孔|M\d+", RegexOptions.IgnoreCase))
                {
                    double hd = MatchFirstNumber(c, @"(?:直径|Ø|D|M)\s*(\d+(?:\.\d+)?)", 8.0);
                    bool thru = !c.Contains("盲孔") && (c.Contains("通") || !Regex.IsMatch(c, @"(?:孔深|深)\s*\d"));
                    double dep = thru ? baseH : MatchFirstNumber(c, @"(?:孔深|深|深度)\s*(\d+(?:\.\d+)?)", baseH);

                    string hType = "simple";
                    double cbD = 0, cbDep = 0;
                    if (c.Contains("沉头") || c.Contains("锪孔"))
                    {
                        hType = "counterbored";
                        cbD = MatchFirstNumber(c, @"沉头\s*(?:直径|Ø|D)?\s*(\d+(?:\.\d+)?)", hd * 1.75);
                        cbDep = MatchFirstNumber(c, @"沉头[^,]*?深\s*(\d+(?:\.\d+)?)", hd * 0.7);
                    }

                    int nx = 2, ny = 2;
                    var mGrid = Regex.Match(c, @"(\d+)\s*x\s*(\d+)\s*(?:阵列|排|孔)", RegexOptions.IgnoreCase);
                    if (mGrid.Success)
                    {
                        nx = Math.Max(1, (int)ParseNum(mGrid.Groups[1].Value, 2));
                        ny = Math.Max(1, (int)ParseNum(mGrid.Groups[2].Value, 2));
                    }

                    double sx = Math.Max(10.0, baseL - 24.0);
                    double sy = Math.Max(10.0, baseW - 24.0);
                    var mPitch = Regex.Match(c, @"(?:孔距|中心距|间距)\s*(\d+(?:\.\d+)?)\s*x\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                    if (mPitch.Success)
                    {
                        sx = ParseNum(mPitch.Groups[1].Value, sx);
                        sy = ParseNum(mPitch.Groups[2].Value, sy);
                    }
                    else
                    {
                        double margin = MatchFirstNumber(c, @"边距\s*(\d+(?:\.\d+)?)", 0);
                        if (margin > 1)
                        {
                            sx = Math.Max(10.0, baseL - 2.0 * margin);
                            sy = Math.Max(10.0, baseW - 2.0 * margin);
                        }
                    }

                    double dx = nx > 1 ? sx / (nx - 1) : 0;
                    double dy = ny > 1 ? sy / (ny - 1) : 0;
                    string hBaseName = "MountHole_" + hIdx;
                    spec.features.Add(new CadFeatureSpec
                    {
                        type = "hole_pattern_rect", name = hBaseName,
                        x0 = -sx / 2.0, y0 = -sy / 2.0, nx = nx, ny = ny, dx = dx, dy = dy,
                        z_top = baseH, diameter = hd, depth = dep, through = thru,
                        hole_type = hType, cb_diameter = cbD, cb_depth = cbDep
                    });
                    var hNames = new List<string>();
                    for (int k = 1; k <= nx * ny; k++) hNames.Add(hBaseName + "_" + k);
                    spec.machining.Add(new CamOperationSpec
                    {
                        type = "drill", name = "OP_Drill_Mount_" + hIdx, tool_number = 2, tool_type = "drill",
                        tool_diameter = hd, z_top = baseH, depth = dep, through = thru, peck_depth = 4.0,
                        spindle_rpm = 1500, feed_cut = 120, hole_feature_names = hNames
                    });
                    info.Add(string.Format(Inv, "{0}×{1} 孔系 Ø{2:0.#} (距 {3:0.#}×{4:0.#})", nx, ny, hd, sx, sy));
                    hIdx++;
                }
            }

            // Ensure at least top facing if user asks for machining
            if (!isRoundBase && (spec.machining.Count == 0 || norm.Contains("面铣") || norm.Contains("顶面")))
            {
                spec.machining.Insert(0, new CamOperationSpec
                {
                    type = "facing", name = "OP10_Face_Top", tool_number = 1, tool_type = "endmill",
                    tool_diameter = 10, x_min = -baseL / 2.0, x_max = baseL / 2.0, y_min = -baseW / 2.0, y_max = baseW / 2.0,
                    z_top = baseH, z_bottom = baseH, stepdown = 1, stepover = 7, spindle_rpm = 3000, feed_cut = 500, feed_plunge = 180
                });
            }

            summary = "本地离线解析成功：" + string.Join(" + ", info.ToArray());
            return spec;
        }
    }
}
