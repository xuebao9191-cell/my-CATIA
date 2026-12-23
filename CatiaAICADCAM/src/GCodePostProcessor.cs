using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CatiaAICADCAM
{
    public static class GCodePostProcessor
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string GenerateGCode(PartProjectSpec spec, string aptPath, string controller, string zZeroMode, string progNumber)
        {
            bool isLathe = (spec.machine_type ?? "").Equals("lathe_2axis", StringComparison.OrdinalIgnoreCase)
                           || (controller ?? "").IndexOf("LATHE", StringComparison.OrdinalIgnoreCase) >= 0;
            if (isLathe)
                return GenerateLatheGCode(spec, controller, progNumber);

            if (!string.IsNullOrEmpty(aptPath) && File.Exists(aptPath))
                return PostProcessMillApt(spec, aptPath, controller, zZeroMode, progNumber);

            return GenerateDirectMillGCode(spec, controller, zZeroMode, progNumber);
        }

        private static bool IsPointStepName(string opName)
        {
            if (string.IsNullOrEmpty(opName) || opName.Length <= 4) return false;
            int n = opName.Length;
            return opName[n - 4] == '_' && char.IsDigit(opName[n - 1]) && char.IsDigit(opName[n - 2]) && char.IsDigit(opName[n - 3]);
        }

        public static string PostProcessMillApt(PartProjectSpec spec, string aptFile, string controller, string zZeroMode, string progNumber)
        {
            var sb = new StringBuilder();
            bool isGsk = (controller ?? "").IndexOf("GSK", StringComparison.OrdinalIgnoreCase) >= 0;
            bool zZeroTop = (zZeroMode ?? "top").Equals("top", StringComparison.OrdinalIgnoreCase);
            double zShift = zZeroTop ? (spec.stock.z_top > 0 ? spec.stock.z_top : spec.stock.height) : 0.0;
            double zSafeOut = (spec.stock.z_safe > 10 ? spec.stock.z_safe : (spec.stock.height + 30.0)) - zShift;
            if (zSafeOut < 20.0) zSafeOut = 30.0;

            string pNum = string.IsNullOrWhiteSpace(progNumber) ? "O0001" : progNumber.Trim().ToUpperInvariant();
            if (!pNum.StartsWith("O")) pNum = "O" + pNum;

            sb.AppendLine("%");
            sb.AppendLine(string.Format(Inv, "{0} ({1} - {2})", pNum, (spec.part_name ?? "PART").ToUpperInvariant(), isGsk ? "GSK/KND 3-AXIS MILL" : "FANUC 3-AXIS MILL"));
            sb.AppendLine("(GENERATED FROM CATIA V5R20 APT SOURCE BY CatiaAICADCAM)");
            sb.AppendLine(zZeroTop
                ? string.Format(Inv, "(DATUM: Z0 = TOP FACE [SHIFT -{0:0.###}MM], SAFE Z = {1:0.###})", zShift, zSafeOut)
                : string.Format(Inv, "(DATUM: Z0 = BOTTOM FACE, SAFE Z = {0:0.###})", zSafeOut));
            sb.AppendLine("G90 G17 G40 G49 G80 G21");
            sb.AppendLine(isGsk ? "G54" : "G54 G00");

            string[] rawLines = File.ReadAllLines(aptFile, Encoding.Default);
            var lines = new List<string>();
            string acc = "";
            foreach (string raw in rawLines)
            {
                string t = raw.Trim();
                if (t.StartsWith("$$") || string.IsNullOrEmpty(t)) continue;
                if (t.EndsWith("$"))
                    acc += t.Substring(0, t.Length - 1);
                else
                {
                    lines.Add(acc + t);
                    acc = "";
                }
            }
            if (!string.IsNullOrEmpty(acc)) lines.Add(acc);

            bool nextRapid = false;
            bool inCycle = false;
            string cycleType = "DRILL";
            double cycleDepth = 20.0, cycleFeed = 120.0, cycleRapto = 2.0, cyclePeck = 4.0, cyclePitch = 1.25;
            bool cycleThrough = true;
            double currentFeed = 400.0;
            int currentTool = 0;
            double currentSpindle = 0.0;
            bool spindleStarted = false;
            double curX = double.NaN, curY = double.NaN, curZ = double.NaN;
            int lineNum = 10;

            Action<string> emit = (code) =>
            {
                sb.AppendLine(string.Format(Inv, "N{0:0000} {1}", lineNum, code));
                lineNum += 10;
            };

            foreach (string line in lines)
            {
                if (line.StartsWith("PPRINT/"))
                {
                    string cmt = line.Substring(7).Trim();
                    if (!cmt.StartsWith("PP WORD TABLE", StringComparison.OrdinalIgnoreCase))
                        sb.AppendLine("(" + cmt + ")");
                }
                else if (line.StartsWith("OP_NAME/"))
                {
                    string opName = line.Substring(8).Trim();
                    if (!IsPointStepName(opName))
                        sb.AppendLine("(" + opName + ")");
                }
                else if (line.StartsWith("LOADTL/"))
                {
                    string[] parts = line.Substring(7).Split(',');
                    int toolNo = 1;
                    int.TryParse(parts[0].Trim(), out toolNo);
                    if (toolNo == currentTool) continue;

                    double rpm = 1500.0;
                    for (int i = 0; i < parts.Length - 1; i++)
                    {
                        if (parts[i].Trim().Equals("SPINDL", StringComparison.OrdinalIgnoreCase))
                            double.TryParse(parts[i + 1].Trim(), NumberStyles.Float, Inv, out rpm);
                    }

                    if (currentTool != 0)
                    {
                        emit(string.Format(Inv, "G00 Z{0:0.000}", zSafeOut));
                        emit("M09");
                        emit("M05");
                        emit("G91 G28 Z0.");
                        emit("G90");
                    }
                    currentTool = toolNo;
                    currentSpindle = rpm;
                    spindleStarted = false;
                    sb.AppendLine("(TOOL CHANGE: T" + toolNo.ToString("00") + ")");
                    emit(string.Format(Inv, "T{0:00} M06", toolNo));
                    emit("G90 G54 G00 X0.000 Y0.000");
                    emit(string.Format(Inv, "G43 H{0:00} Z{1:0.000}", toolNo, zSafeOut));
                    emit(string.Format(Inv, "S{0:0} M03", rpm));
                    emit("M08");
                    spindleStarted = true;
                    curX = 0.0; curY = 0.0; curZ = zSafeOut;
                }
                else if (line.StartsWith("SPINDL/"))
                {
                    string body = line.Substring(7).Trim();
                    if (body.StartsWith("OFF", StringComparison.OrdinalIgnoreCase))
                    {
                        emit("M05");
                        spindleStarted = false;
                    }
                    else
                    {
                        string[] parts = body.Split(',');
                        double rpm;
                        if (double.TryParse(parts[0].Trim(), NumberStyles.Float, Inv, out rpm) && rpm > 10)
                        {
                            if (!spindleStarted || Math.Abs(rpm - currentSpindle) > 1.0)
                            {
                                currentSpindle = rpm;
                                emit(string.Format(Inv, "S{0:0} M03", rpm));
                                spindleStarted = true;
                            }
                        }
                    }
                }
                else if (line.StartsWith("FEDRAT/"))
                {
                    string[] parts = line.Substring(7).Split(',');
                    double f;
                    if (double.TryParse(parts[0].Trim(), NumberStyles.Float, Inv, out f) && f > 0.1)
                    {
                        if (f >= 5999.0)
                            nextRapid = true;
                        else
                        {
                            currentFeed = f;
                            nextRapid = false;
                        }
                    }
                }
                else if (line.Equals("RAPID", StringComparison.OrdinalIgnoreCase))
                {
                    nextRapid = true;
                }
                else if (line.StartsWith("CYCLE/"))
                {
                    string body = line.Substring(6).Trim();
                    if (body.StartsWith("OFF", StringComparison.OrdinalIgnoreCase))
                    {
                        if (inCycle)
                        {
                            emit("G80");
                            inCycle = false;
                        }
                    }
                    else
                    {
                        string[] parts = body.Split(',');
                        cycleType = parts[0].Trim().ToUpperInvariant();
                        cyclePeck = 4.0;
                        cycleThrough = true;
                        if (parts.Length >= 2) double.TryParse(parts[1].Trim(), NumberStyles.Float, Inv, out cycleDepth);
                        for (int i = 0; i < parts.Length - 1; i++)
                        {
                            string tok = parts[i].Trim().ToUpperInvariant();
                            if (tok == "MMPM") double.TryParse(parts[i + 1].Trim(), NumberStyles.Float, Inv, out cycleFeed);
                            if (tok == "RAPTO") double.TryParse(parts[i + 1].Trim(), NumberStyles.Float, Inv, out cycleRapto);
                            if (tok == "PECK") double.TryParse(parts[i + 1].Trim(), NumberStyles.Float, Inv, out cyclePeck);
                            if (tok == "PITCH") double.TryParse(parts[i + 1].Trim(), NumberStyles.Float, Inv, out cyclePitch);
                            if (tok == "THROUGH") cycleThrough = parts[i + 1].Trim() == "1";
                        }
                        inCycle = true;
                    }
                }
                else if (line.StartsWith("GOTO"))
                {
                    int slash = line.IndexOf('/');
                    if (slash < 0) continue;
                    string[] coords = line.Substring(slash + 1).Split(',');
                    if (coords.Length < 3) continue;
                    double x, y, zRaw;
                    if (!double.TryParse(coords[0].Trim(), NumberStyles.Float, Inv, out x)) continue;
                    if (!double.TryParse(coords[1].Trim(), NumberStyles.Float, Inv, out y)) continue;
                    if (!double.TryParse(coords[2].Trim(), NumberStyles.Float, Inv, out zRaw)) continue;
                    double z = zRaw - zShift;

                    if (inCycle)
                    {
                        double rPlane = z + cycleRapto;
                        if (cycleType == "TAP")
                        {
                            double zBot = z - cycleDepth;
                            double tapFeed = currentSpindle > 10 ? (currentSpindle * cyclePitch) : cycleFeed;
                            emit("M29 S" + currentSpindle.ToString("0", Inv));
                            emit(string.Format(Inv, "G98 G84 X{0:0.000} Y{1:0.000} Z{2:0.000} R{3:0.000} F{4:0.0}", x, y, zBot, rPlane, tapFeed));
                        }
                        else
                        {
                            double extra = cycleThrough ? 2.5 : 0.0;
                            double zBot = z - cycleDepth - extra;
                            if (cycleDepth > 6.0 && cyclePeck > 0.5)
                                emit(string.Format(Inv, "G98 G83 X{0:0.000} Y{1:0.000} Z{2:0.000} R{3:0.000} Q{4:0.000} F{5:0.0}", x, y, zBot, rPlane, cyclePeck, cycleFeed));
                            else
                                emit(string.Format(Inv, "G98 G81 X{0:0.000} Y{1:0.000} Z{2:0.000} R{3:0.000} F{4:0.0}", x, y, zBot, rPlane, cycleFeed));
                        }
                        curX = x; curY = y; curZ = rPlane;
                    }
                    else
                    {
                        bool samePos = !double.IsNaN(curX) && Math.Abs(x - curX) < 0.0005 && Math.Abs(y - curY) < 0.0005 && Math.Abs(z - curZ) < 0.0005;
                        if (!samePos)
                        {
                            if (nextRapid)
                            {
                                bool xyChanged = double.IsNaN(curX) || Math.Abs(x - curX) >= 0.0005 || Math.Abs(y - curY) >= 0.0005;
                                bool zChanged = double.IsNaN(curZ) || Math.Abs(z - curZ) >= 0.0005;
                                if (xyChanged && zChanged && !double.IsNaN(curZ))
                                {
                                    if (z > curZ)
                                    {
                                        emit(string.Format(Inv, "G00 Z{0:0.000}", z));
                                        emit(string.Format(Inv, "G00 X{0:0.000} Y{1:0.000}", x, y));
                                    }
                                    else
                                    {
                                        emit(string.Format(Inv, "G00 X{0:0.000} Y{1:0.000}", x, y));
                                        emit(string.Format(Inv, "G00 Z{0:0.000}", z));
                                    }
                                }
                                else if (xyChanged && !zChanged)
                                    emit(string.Format(Inv, "G00 X{0:0.000} Y{1:0.000}", x, y));
                                else if (!xyChanged && zChanged)
                                    emit(string.Format(Inv, "G00 Z{0:0.000}", z));
                                else
                                    emit(string.Format(Inv, "G00 X{0:0.000} Y{1:0.000} Z{2:0.000}", x, y, z));
                            }
                            else
                            {
                                emit(string.Format(Inv, "G01 X{0:0.000} Y{1:0.000} Z{2:0.000} F{3:0.0}", x, y, z, currentFeed));
                            }
                            curX = x; curY = y; curZ = z;
                        }
                        nextRapid = false;
                    }
                }
            }

            if (inCycle) emit("G80");
            emit(string.Format(Inv, "G00 Z{0:0.000}", zSafeOut));
            emit("M09");
            emit("M05");
            emit("G91 G28 Z0.");
            emit("G28 X0. Y0.");
            emit("G90");
            emit("M30");
            sb.AppendLine("%");
            return sb.ToString();
        }

        private static string GenerateDirectMillGCode(PartProjectSpec spec, string controller, string zZeroMode, string progNumber)
        {
            // Fallback direct G-code generator when GenerateCatiaProcess is disabled
            var sb = new StringBuilder();
            bool isGsk = (controller ?? "").IndexOf("GSK", StringComparison.OrdinalIgnoreCase) >= 0;
            bool zZeroTop = (zZeroMode ?? "top").Equals("top", StringComparison.OrdinalIgnoreCase);
            double zShift = zZeroTop ? (spec.stock.z_top > 0 ? spec.stock.z_top : spec.stock.height) : 0.0;
            double zSafe = spec.stock.z_safe > 10 ? spec.stock.z_safe : (spec.stock.height + 30.0);
            double zSafeOut = Math.Max(20.0, zSafe - zShift);

            string pNum = string.IsNullOrWhiteSpace(progNumber) ? "O0001" : progNumber.Trim().ToUpperInvariant();
            if (!pNum.StartsWith("O")) pNum = "O" + pNum;

            sb.AppendLine("%");
            sb.AppendLine(string.Format(Inv, "{0} ({1} - {2} DIRECT)", pNum, (spec.part_name ?? "PART").ToUpperInvariant(), isGsk ? "GSK/KND MILL" : "FANUC MILL"));
            sb.AppendLine("G90 G17 G40 G49 G80 G21");
            sb.AppendLine("G54");

            int lineNum = 10;
            Action<string> emit = (c) => { sb.AppendLine(string.Format(Inv, "N{0:0000} {1}", lineNum, c)); lineNum += 10; };

            int curTool = 0;
            foreach (var op in spec.machining)
            {
                int tNo = op.tool_number > 0 ? op.tool_number : 1;
                if (tNo != curTool)
                {
                    if (curTool != 0) { emit("M09"); emit("M05"); emit("G91 G28 Z0."); emit("G90"); }
                    curTool = tNo;
                    emit(string.Format(Inv, "T{0:00} M06", tNo));
                    emit("G90 G54 G00 X0.000 Y0.000");
                    emit(string.Format(Inv, "G43 H{0:00} Z{1:0.000}", tNo, zSafeOut));
                    emit(string.Format(Inv, "S{0:0} M03", op.spindle_rpm > 10 ? op.spindle_rpm : 2500));
                    emit("M08");
                }
                sb.AppendLine("(" + (op.name ?? op.type) + ")");
                string t = (op.type ?? "").ToLowerInvariant();
                List<ToolMove> moves = null;
                if (t == "facing") moves = CamToolpathEngine.GenerateFacing(op, zSafe);
                else if (t == "pocket_rect") moves = CamToolpathEngine.GeneratePocketRect(op, zSafe);
                else if (t == "pocket_circle") moves = CamToolpathEngine.GeneratePocketCircle(op, zSafe);
                else if (t == "contour_rect") moves = CamToolpathEngine.GenerateContourRect(op, zSafe);
                else if (t == "contour_circle") moves = CamToolpathEngine.GenerateContourCircle(op, zSafe);
                else if (t == "contour_polygon") moves = CamToolpathEngine.GenerateContourPolygon(op, zSafe);
                else if (t == "slot") moves = CamToolpathEngine.GenerateSlot(op, zSafe);

                if (moves != null)
                {
                    foreach (var m in moves)
                    {
                        double z = m.Z - zShift;
                        if (m.IsRapid) emit(string.Format(Inv, "G00 X{0:0.000} Y{1:0.000} Z{2:0.000}", m.X, m.Y, z));
                        else emit(string.Format(Inv, "G01 X{0:0.000} Y{1:0.000} Z{2:0.000} F{3:0.0}", m.X, m.Y, z, m.Feed));
                    }
                }
                else if ((t == "drill" || t == "tap") && op.points != null)
                {
                    foreach (var pt in op.points)
                    {
                        if (pt == null || pt.Count < 2) continue;
                        double zTop = op.z_top - zShift;
                        double zBot = zTop - op.depth - (op.through ? 2.5 : 0.0);
                        emit(string.Format(Inv, "G00 X{0:0.000} Y{1:0.000}", pt[0], pt[1]));
                        emit(string.Format(Inv, "G98 G83 X{0:0.000} Y{1:0.000} Z{2:0.000} R{3:0.000} Q{4:0.000} F{5:0.0}", pt[0], pt[1], zBot, zTop + 2.0, op.peck_depth > 0.5 ? op.peck_depth : 4.0, op.feed_cut > 1 ? op.feed_cut : 120.0));
                        emit("G80");
                    }
                }
            }
            emit(string.Format(Inv, "G00 Z{0:0.000}", zSafeOut));
            emit("M09"); emit("M05"); emit("G91 G28 Z0."); emit("G28 X0. Y0."); emit("G90"); emit("M30");
            sb.AppendLine("%");
            return sb.ToString();
        }

        public static string GenerateLatheGCode(PartProjectSpec spec, string controller, string progNumber)
        {
            var sb = new StringBuilder();
            bool isGsk = (controller ?? "").IndexOf("GSK", StringComparison.OrdinalIgnoreCase) >= 0;
            string pNum = string.IsNullOrWhiteSpace(progNumber) ? "O0001" : progNumber.Trim().ToUpperInvariant();
            if (!pNum.StartsWith("O")) pNum = "O" + pNum;

            double stockD = spec.stock.diameter > 1 ? spec.stock.diameter : 60.0;
            double safeX = Math.Ceiling((stockD + 40.0) / 10.0) * 10.0;
            double safeZ = 100.0;

            sb.AppendLine("%");
            sb.AppendLine(string.Format(Inv, "{0} ({1} - {2})", pNum, (spec.part_name ?? "LATHE_PART").ToUpperInvariant(), isGsk ? "GSK-980TD / KND LATHE" : "FANUC 0i-T LATHE"));
            sb.AppendLine("(DIAMETER PROGRAMMING X, Z0 = RIGHT END FACE, -Z TOWARD CHUCK)");
            sb.AppendLine("G99 G21 G40 G97");

            int lineNum = 10;
            Action<string> emit = (c) => { sb.AppendLine(string.Format(Inv, "N{0:0000} {1}", lineNum, c)); lineNum += 10; };

            foreach (var op in spec.machining)
            {
                int tNo = op.tool_number > 0 ? op.tool_number : 1;
                double rpm = op.spindle_rpm > 50 ? op.spindle_rpm : 800.0;
                double feed = op.feed_cut > 0.005 ? op.feed_cut : 0.15;
                string opType = (op.type ?? "").Trim().ToLowerInvariant();
                string opName = string.IsNullOrWhiteSpace(op.name) ? opType : op.name;

                sb.AppendLine("(" + opName + ")");
                emit(string.Format(Inv, "T{0:00}{0:00}", tNo));
                emit(string.Format(Inv, "G97 S{0:0} M03", rpm));
                emit("M08");

                if (opType == "turn_face")
                {
                    double od = op.outer_diam > 1 ? op.outer_diam : stockD;
                    double id = Math.Max(-1.0, op.inner_diam);
                    double sd = op.stepdown > 0.1 ? op.stepdown : 0.5;
                    double zCur = op.z_start;
                    emit(string.Format(Inv, "G00 X{0:0.000} Z{1:0.000}", od + 2.0, op.z_start + 2.0));
                    int guard = 0;
                    while (zCur > op.z_end + 0.001 && guard++ < 50)
                    {
                        zCur = Math.Max(op.z_end, zCur - sd);
                        emit(string.Format(Inv, "G00 Z{0:0.000}", zCur));
                        emit(string.Format(Inv, "G01 X{0:0.000} F{1:0.###}", id - 0.5, feed));
                        emit(string.Format(Inv, "G00 Z{0:0.000}", zCur + 1.0));
                        emit(string.Format(Inv, "G00 X{0:0.000}", od + 2.0));
                    }
                    if (Math.Abs(op.z_start - op.z_end) < 0.01)
                    {
                        emit(string.Format(Inv, "G00 Z{0:0.000}", op.z_end));
                        emit(string.Format(Inv, "G01 X{0:0.000} F{1:0.###}", id - 0.5, feed));
                        emit(string.Format(Inv, "G00 Z{0:0.000}", op.z_end + 2.0));
                    }
                }
                else if (opType == "turn_od" && op.profile != null && op.profile.Count >= 2)
                {
                    double od = op.outer_diam > 1 ? op.outer_diam : stockD;
                    double doc = op.stepdown > 0.2 ? op.stepdown : 1.5; // radial depth -> 2*doc on diameter
                    double allow = op.finish_allowance >= 0 ? op.finish_allowance : 0.3;

                    // Multi-pass cylindrical roughing for each stepped segment
                    double minDiam = od;
                    foreach (var p in op.profile) if (p != null && p.Count >= 2) minDiam = Math.Min(minDiam, p[1]);

                    emit(string.Format(Inv, "G00 X{0:0.000} Z2.000", od + 2.0));
                    double curD = od;
                    int guard = 0;
                    while (curD > minDiam + allow * 2.0 + 0.05 && guard++ < 80)
                    {
                        double nextD = Math.Max(minDiam + allow * 2.0, curD - doc * 2.0);
                        // Find deepest Z where profile diameter <= nextD
                        double cutToZ = 0.0;
                        for (int k = 0; k < op.profile.Count; k++)
                        {
                            double pz = op.profile[k][0];
                            double pd = op.profile[k][1] + allow * 2.0;
                            if (pd <= nextD + 0.01) cutToZ = Math.Min(cutToZ, pz);
                            else break;
                        }
                        if (cutToZ < -0.05)
                        {
                            emit(string.Format(Inv, "G00 X{0:0.000} Z2.000", nextD));
                            emit(string.Format(Inv, "G01 Z{0:0.000} F{1:0.###}", cutToZ, feed));
                            emit(string.Format(Inv, "G01 X{0:0.000} Z{1:0.000}", curD + 1.0, cutToZ + 0.5));
                            emit("G00 Z2.000");
                        }
                        curD = nextD;
                    }

                    // Final continuous finish contour pass along profile
                    sb.AppendLine("(FINISH CONTOUR PASS)");
                    double finFeed = Math.Max(0.05, feed * 0.6);
                    emit(string.Format(Inv, "G00 X{0:0.000} Z2.000", op.profile[0][1]));
                    for (int k = 0; k < op.profile.Count; k++)
                    {
                        emit(string.Format(Inv, "G01 X{0:0.000} Z{1:0.000} F{2:0.###}", op.profile[k][1], op.profile[k][0], finFeed));
                    }
                    emit(string.Format(Inv, "G00 X{0:0.000}", od + 2.0));
                }
                else if (opType == "turn_groove")
                {
                    double od = op.outer_diam > 1 ? op.outer_diam : stockD;
                    double gd = op.groove_diam > 1 ? op.groove_diam : (od - 6.0);
                    double tw = op.tool_width > 0.5 ? op.tool_width : 3.0;
                    double gw = op.width > tw ? op.width : tw;
                    double zLeft = op.z_pos; // left edge of groove (more negative)
                    double zRight = zLeft + gw;

                    emit(string.Format(Inv, "G00 X{0:0.000} Z{1:0.000}", od + 2.0, zRight - tw));
                    double curZ = zRight - tw;
                    int gGuard = 0;
                    while (gGuard++ < 30)
                    {
                        emit(string.Format(Inv, "G00 Z{0:0.000}", curZ));
                        emit(string.Format(Inv, "G01 X{0:0.000} F{1:0.###}", gd, feed));
                        emit("G04 P300");
                        emit(string.Format(Inv, "G00 X{0:0.000}", od + 2.0));
                        if (curZ <= zLeft + 0.01) break;
                        curZ = Math.Max(zLeft, curZ - tw * 0.85);
                    }
                }
                else if (opType == "turn_drill")
                {
                    double depth = op.depth > 1 ? op.depth : 20.0;
                    double peck = op.peck_depth > 1 ? op.peck_depth : 4.0;
                    emit("G00 X0.000 Z3.000");
                    double zCur = 0.0;
                    int dGuard = 0;
                    while (zCur > -depth + 0.01 && dGuard++ < 50)
                    {
                        zCur = Math.Max(-depth, zCur - peck);
                        emit(string.Format(Inv, "G01 Z{0:0.000} F{1:0.###}", zCur, feed));
                        emit("G00 Z2.000");
                    }
                }
                else if (opType == "turn_thread")
                {
                    double majorD = op.outer_diam > 1 ? op.outer_diam : 20.0;
                    double pitch = op.thread_pitch > 0.2 ? op.thread_pitch : 1.5;
                    double totalDepth = 0.65 * pitch; // radial depth
                    int passes = Math.Max(4, op.thread_passes);
                    emit(string.Format(Inv, "G00 X{0:0.000} Z{1:0.000}", majorD + 4.0, op.z_start + 3.0));
                    for (int p = 1; p <= passes; p++)
                    {
                        double frac = Math.Sqrt((double)p / passes);
                        double passD = majorD - 2.0 * totalDepth * frac;
                        emit(string.Format(Inv, "G92 X{0:0.000} Z{1:0.000} F{2:0.###}", passD, op.z_end, pitch));
                    }
                    // Spring pass
                    emit(string.Format(Inv, "G92 X{0:0.000} Z{1:0.000} F{2:0.###}", majorD - 2.0 * totalDepth, op.z_end, pitch));
                }

                emit(string.Format(Inv, "G00 X{0:0.000} Z{1:0.000}", safeX, safeZ));
                emit("M09");
                emit("M05");
            }

            emit("M30");
            sb.AppendLine("%");
            return sb.ToString();
        }
    }
}
