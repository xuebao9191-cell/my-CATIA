using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace CatiaAICADCAM
{
    [ComImport]
    [Guid("ec1ec544-7a38-11d2-b72e-006094b9a308")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IManufacturingAPTGenerator
    {
        void GenerateOutputCode(object iData);
        void InitFileGenerator(string iFormat, string iFileName, out object oData);
        void RunFileGenerator(object iData);
    }

    public class CatiaCamEngine
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private void EnsureToolChange(object prog, int toolNumber, string toolType, double toolDiam, ref int activeToolNum, Action<string> log)
        {
            if (toolNumber == activeToolNum) return;
            activeToolNum = toolNumber;

            string tt = (toolType ?? "endmill").ToLowerInvariant();
            string catToolName = "R216.23-08B-716-035";
            string catToolType = "MfgEndMillTool";
            string catCatalog = "ToolsSample02";

            if (tt == "drill")
            {
                catToolName = "BOH8";
                catToolType = "MfgDrillTool";
                catCatalog = "ToolsSample03";
            }
            else if (tt == "tap")
            {
                catToolName = "GEWFM8";
                catToolType = "MfgTapTool";
                catCatalog = "ToolsSample03";
            }

            object tc = ComHelper.Call(prog, "AddToolChange", catToolName, catToolType, catCatalog, 1);
            try
            {
                object tool = ComHelper.GetProp(tc, "Tool");
                if (tool != null)
                {
                    ComHelper.SetProp(ComHelper.Call(tool, "GetAttribute", "MFG_TOOL_NUMBER"), "Value", toolNumber);
                    if (toolDiam > 0.2)
                        ComHelper.SetProp(ComHelper.Call(tool, "GetAttribute", "MFG_NOMINAL_DIAM"), "Value", toolDiam);
                    if (catToolType == "MfgEndMillTool")
                        ComHelper.SetProp(ComHelper.Call(tool, "GetAttribute", "MFG_CORNER_RAD"), "Value", 0.0);
                }
            }
            catch { }

            log(string.Format(Inv, "  [换刀] T{0:00} ({1}, Ø{2:0.##}mm)", toolNumber, tt, toolDiam));
        }

        private void InjectMovesToProgram(object prog, string opName, double rpm, List<ToolMove> moves)
        {
            try { ComHelper.Call(prog, "AddPPInstruction", "PPRINT/" + opName); } catch { }
            int idx = 1;
            foreach (var m in moves)
            {
                if (m.IsRapid)
                {
                    try { ComHelper.Call(prog, "AddPPInstruction", "RAPID"); } catch { }
                }
                object mo = ComHelper.Call(prog, "AddGotoPointfromCoordinates", m.X, m.Y, m.Z);
                ComHelper.SetProp(mo, "Name", opName + "_" + idx.ToString("000"));
                try
                {
                    ComHelper.SetProp(ComHelper.Call(mo, "GetAttribute", "MFG_SPINDLE_MACH_VALUE"), "Value", rpm > 10 ? rpm : 2000.0);
                    ComHelper.SetProp(ComHelper.Call(mo, "GetAttribute", "MFG_FEED_MACH_VALUE"), "Value", m.IsRapid ? 6000.0 : (m.Feed > 0.1 ? m.Feed : 300.0));
                    ComHelper.SetProp(ComHelper.Call(mo, "GetAttribute", "MFG_FEED_APP_MODE"), "Value", m.IsRapid);
                }
                catch { }
                idx++;
            }
        }

        public int BuildCatiaProcessAndApt(object catia, object partDoc, PartProjectSpec spec, List<string> createdHoleNames, string outDir, out string procPath, out string aptPath, Action<string> log)
        {
            string safeName = string.IsNullOrWhiteSpace(spec.part_name) ? "AI_Part" : spec.part_name.Replace(" ", "_");
            procPath = Path.Combine(outDir, safeName + ".CATProcess");
            aptPath = Path.Combine(outDir, safeName + ".aptsource");

            object docs = ComHelper.GetProp(catia, "Documents");
            int dCount = Convert.ToInt32(ComHelper.GetProp(docs, "Count"));
            for (int i = dCount; i >= 1; i--)
            {
                try
                {
                    object d = ComHelper.Call(docs, "Item", i);
                    string dn = Convert.ToString(ComHelper.GetProp(d, "Name"));
                    if (dn.EndsWith(".CATProcess", StringComparison.OrdinalIgnoreCase))
                        ComHelper.Call(d, "Close");
                }
                catch { }
            }

            object part = ComHelper.GetProp(partDoc, "Part");
            object mainBody = ComHelper.GetProp(part, "MainBody");
            object shapes = ComHelper.GetProp(mainBody, "Shapes");
            object geoSet = null;
            object planeSafe = null;
            try
            {
                geoSet = ComHelper.Call(ComHelper.GetProp(part, "HybridBodies"), "Item", "Ref_Geometry");
                planeSafe = ComHelper.Call(ComHelper.GetProp(geoSet, "HybridShapes"), "Item", "Plane_Safety");
            }
            catch { }

            object procDoc = ComHelper.Call(docs, "Add", "Process");
            object pprDoc = ComHelper.GetProp(procDoc, "PPRDocument");
            object pprProds = ComHelper.GetProp(pprDoc, "Products");
            ComHelper.Call(pprProds, "Add", ComHelper.GetProp(partDoc, "Product"));
            object prodPart = ComHelper.Call(pprProds, "Item", 1);

            object actRoot = ComHelper.Call(procDoc, "GetItem", "Process");
            object childs = ComHelper.GetProp(actRoot, "ChildrenActivities");
            object setup1 = null;
            int cCount = Convert.ToInt32(ComHelper.GetProp(childs, "Count"));
            for (int i = 1; i <= cCount; i++)
            {
                object c = ComHelper.Call(childs, "Item", i);
                if (Convert.ToBoolean(ComHelper.Call(c, "IsSubTypeOf", "ManufacturingSetup")))
                {
                    setup1 = c;
                    break;
                }
            }
            if (setup1 == null) throw new Exception("无法在 CATProcess 中找到 Part Operation (ManufacturingSetup)。");

            ComHelper.SetProp(setup1, "Name", "Setup_" + safeName);
            ComHelper.SetProp(setup1, "Product", prodPart);
            if (planeSafe != null)
            {
                try { ComHelper.Call(setup1, "SetSafetyPlane", planeSafe, prodPart); } catch { }
            }
            double zSafe = spec.stock.z_safe > 10 ? spec.stock.z_safe : (spec.stock.height + 30.0);
            try { ComHelper.Call(setup1, "SetToolChangePoint", 0.0, 0.0, zSafe + 50.0); } catch { }

            object mach = null;
            try { mach = ComHelper.GetProp(setup1, "Machine"); } catch { }
            if (mach == null)
            {
                try { mach = ComHelper.Call(setup1, "CreateMachine", "Mfg3AxisMachine"); } catch { }
            }
            if (mach != null)
            {
                try { ComHelper.SetProp(mach, "PPTableName", "IMS.pptable"); } catch { }
            }

            object prog1 = ComHelper.Call(ComHelper.GetProp(setup1, "Programs"), "GetElement", 1);
            ComHelper.SetProp(prog1, "Name", "NC_" + safeName);

            int activeTool = -1;
            int opCount = 0;

            bool isLathe = (spec.machine_type ?? "").Equals("lathe_2axis", StringComparison.OrdinalIgnoreCase);

            for (int i = 0; i < spec.machining.Count; i++)
            {
                var op = spec.machining[i];
                string opType = (op.type ?? "").Trim().ToLowerInvariant();
                string opName = string.IsNullOrWhiteSpace(op.name) ? ("OP" + ((i + 1) * 10) + "_" + opType) : op.name.Replace(" ", "_");
                int tNo = op.tool_number > 0 ? op.tool_number : (i + 1);
                double rpm = op.spindle_rpm > 10 ? op.spindle_rpm : (isLathe ? 800.0 : 2500.0);

                if (isLathe || opType.StartsWith("turn_"))
                {
                    // Lathe operations: register PP instruction summary in CATProcess + generate authentic lathe G-code in PostProcessor
                    EnsureToolChange(prog1, tNo, "endmill", op.tool_diameter > 0 ? op.tool_diameter : 4.0, ref activeTool, log);
                    try { ComHelper.Call(prog1, "AddPPInstruction", "PPRINT/" + opName + " (LATHE)"); } catch { }
                    opCount++;
                    log(string.Format("  [车削工艺 {0}/{1}] {2} ({3}) 已写入 CATProcess", i + 1, spec.machining.Count, opName, opType));
                    continue;
                }

                if (opType == "drill" || opType == "tap")
                {
                    EnsureToolChange(prog1, tNo, opType, op.tool_diameter > 0 ? op.tool_diameter : 8.0, ref activeTool, log);

                    // Prefer linking native CATIA Hole features if matching names exist
                    var matchedHoles = new List<object>();
                    if (op.hole_feature_names != null && op.hole_feature_names.Count > 0)
                    {
                        foreach (string hn in op.hole_feature_names)
                        {
                            try { matchedHoles.Add(ComHelper.Call(shapes, "Item", hn)); } catch { }
                        }
                    }

                    if (matchedHoles.Count > 0)
                    {
                        int hIdx = 1;
                        foreach (object holeFeat in matchedHoles)
                        {
                            object opDrill = ComHelper.Call(prog1, "AppendOperation", opType == "tap" ? "Tapping" : "Drilling", 1);
                            ComHelper.SetProp(opDrill, "Name", opName + "_" + hIdx);
                            ComHelper.Call(opDrill, "SetFeature", holeFeat);
                            try { ComHelper.Call(opDrill, "SetTool", opType == "tap" ? "GEWFM8" : "BOH8"); } catch { }
                            try
                            {
                                ComHelper.SetProp(ComHelper.Call(opDrill, "GetAttribute", "MFG_SPINDLE_MACH_VALUE"), "Value", rpm);
                                ComHelper.SetProp(ComHelper.Call(opDrill, "GetAttribute", "MFG_FEED_MACH_VALUE"), "Value", op.feed_cut > 0.1 ? op.feed_cut : 120.0);
                                ComHelper.SetProp(ComHelper.Call(opDrill, "GetAttribute", "MFG_CLEAR_TIP"), "Value", 2.0);
                            }
                            catch { }
                            hIdx++;
                        }
                        opCount++;
                        log(string.Format("  [钻孔工艺 {0}/{1}] {2}: 已关联 {3} 个 CATIA 原生孔特征", i + 1, spec.machining.Count, opName, matchedHoles.Count));
                    }
                    else if (op.points != null && op.points.Count > 0)
                    {
                        // Coordinate-based canned cycle PP instructions + rapid positions in CATIA APT
                        try { ComHelper.Call(prog1, "AddPPInstruction", "PPRINT/" + opName); } catch { }
                        double depth = op.depth > 0.1 ? op.depth : spec.stock.height;
                        double feed = op.feed_cut > 0.1 ? op.feed_cut : 120.0;
                        double peck = op.peck_depth > 0.5 ? op.peck_depth : 4.0;
                        string cycWord = opType == "tap"
                            ? string.Format(Inv, "CYCLE/TAP,{0:0.###},MMPM,{1:0.###},RAPTO,2.000,PITCH,{2:0.###}", depth, feed, op.thread_pitch > 0.1 ? op.thread_pitch : 1.25)
                            : string.Format(Inv, "CYCLE/DRILL,{0:0.###},MMPM,{1:0.###},RAPTO,2.000,PECK,{2:0.###},THROUGH,{3}", depth, feed, peck, op.through ? 1 : 0);

                        int pIdx = 1;
                        foreach (var pt in op.points)
                        {
                            if (pt == null || pt.Count < 2) continue;
                            try { ComHelper.Call(prog1, "AddPPInstruction", "RAPID"); } catch { }
                            object moPre = ComHelper.Call(prog1, "AddGotoPointfromCoordinates", pt[0], pt[1], op.z_top + 2.0);
                            ComHelper.SetProp(moPre, "Name", opName + "_Pre_" + pIdx.ToString("000"));
                            try
                            {
                                ComHelper.SetProp(ComHelper.Call(moPre, "GetAttribute", "MFG_SPINDLE_MACH_VALUE"), "Value", rpm);
                                ComHelper.SetProp(ComHelper.Call(moPre, "GetAttribute", "MFG_FEED_MACH_VALUE"), "Value", 6000.0);
                            }
                            catch { }

                            try { ComHelper.Call(prog1, "AddPPInstruction", cycWord); } catch { }
                            object moHole = ComHelper.Call(prog1, "AddGotoPointfromCoordinates", pt[0], pt[1], op.z_top);
                            ComHelper.SetProp(moHole, "Name", opName + "_H_" + pIdx.ToString("000"));
                            try
                            {
                                ComHelper.SetProp(ComHelper.Call(moHole, "GetAttribute", "MFG_SPINDLE_MACH_VALUE"), "Value", rpm);
                                ComHelper.SetProp(ComHelper.Call(moHole, "GetAttribute", "MFG_FEED_MACH_VALUE"), "Value", feed);
                            }
                            catch { }
                            try { ComHelper.Call(prog1, "AddPPInstruction", "CYCLE/OFF"); } catch { }
                            pIdx++;
                        }
                        opCount++;
                        log(string.Format("  [钻/攻工艺 {0}/{1}] {2}: {3} 个坐标孔已注入 CATIA", i + 1, spec.machining.Count, opName, op.points.Count));
                    }
                }
                else
                {
                    EnsureToolChange(prog1, tNo, "endmill", op.tool_diameter > 0 ? op.tool_diameter : 8.0, ref activeTool, log);
                    List<ToolMove> moves = null;
                    if (opType == "facing") moves = CamToolpathEngine.GenerateFacing(op, zSafe);
                    else if (opType == "pocket_rect") moves = CamToolpathEngine.GeneratePocketRect(op, zSafe);
                    else if (opType == "pocket_circle") moves = CamToolpathEngine.GeneratePocketCircle(op, zSafe);
                    else if (opType == "contour_rect") moves = CamToolpathEngine.GenerateContourRect(op, zSafe);
                    else if (opType == "contour_circle") moves = CamToolpathEngine.GenerateContourCircle(op, zSafe);
                    else if (opType == "contour_polygon") moves = CamToolpathEngine.GenerateContourPolygon(op, zSafe);
                    else if (opType == "slot") moves = CamToolpathEngine.GenerateSlot(op, zSafe);

                    if (moves != null && moves.Count > 0)
                    {
                        InjectMovesToProgram(prog1, opName, rpm, moves);
                        opCount++;
                        log(string.Format("  [铣削工艺 {0}/{1}] {2} ({3}): {4} 个刀位点已注入 CATIA", i + 1, spec.machining.Count, opName, opType, moves.Count));
                    }
                }
            }

            // Export APT source natively from CATIA V5R20!
            if (File.Exists(aptPath)) File.Delete(aptPath);
            IManufacturingAPTGenerator aptGen = (IManufacturingAPTGenerator)prog1;
            object genData;
            aptGen.InitFileGenerator("APT", aptPath, out genData);
            aptGen.RunFileGenerator(genData);

            if (File.Exists(procPath)) File.Delete(procPath);
            ComHelper.Call(procDoc, "SaveAs", procPath);

            log("CATIA 加工工艺已保存: " + procPath);
            if (File.Exists(aptPath))
                log("CATIA 原生 APT 源已导出: " + aptPath + " (" + new FileInfo(aptPath).Length + " bytes)");
            return opCount;
        }
    }
}
