using System;
using System.IO;
using System.Text;
using System.Threading;

namespace CatiaAICADCAM
{
    // The desktop and both servers address the same CATIA active document.
    // A named mutex is reentrant on the owning STA, including nested batch calls.
    internal static class CatiaOperation
    {
        internal static T Run<T>(Func<T> action)
        {
            using (var gate = new Mutex(false, @"Local\CatiaAICADCAM.V5.Operation"))
            {
                bool held;
                try { held = gate.WaitOne(0); }
                catch (AbandonedMutexException) { held = true; }
                if (!held) throw new InvalidOperationException("工作台或另一套 MCP 正在使用 CATIA，请在当前任务结束后重试。");
                try { return action(); }
                finally { gate.ReleaseMutex(); }
            }
        }
    }

    public static class PipelineRunner
    {
        public static bool CanMachine(PartProjectSpec plan)
        {
            return plan != null && plan.surface_workflow == null && plan.wing_surface == null
                && !string.Equals(plan.machine_type, "cad_only", StringComparison.OrdinalIgnoreCase)
                && plan.machining != null && plan.machining.Count > 0;
        }

        public static ExecutionResult ExecuteProject(PartProjectSpec spec, AppConfig cfg, string outDir, Action<string> log)
        {
            return ExecuteProject(spec, cfg, outDir, !CanMachine(spec), log);
        }

        public static ExecutionResult ExecuteProject(PartProjectSpec spec, AppConfig cfg, string outDir, bool partOnly, Action<string> log)
        {
            return CatiaOperation.Run(() => ExecuteCore(spec, cfg, outDir, partOnly, log));
        }

        private static ExecutionResult ExecuteCore(PartProjectSpec spec, AppConfig cfg, string outDir, bool partOnly, Action<string> log)
        {
            if (spec == null) throw new ArgumentNullException("spec");
            outDir = Path.GetFullPath(outDir);
            if (spec.surface_workflow != null)
                return SurfaceWorkflowEngine.Execute(spec, outDir, log);
            if (spec.wing_surface != null)
                return WingSurfaceEngine.Execute(spec, outDir, log);

            partOnly = partOnly || !CanMachine(spec);
            FeatureRules.Validate(spec.features);
            string name = CatiaCadEngine.SafeName(spec.part_name, "AI_Part", 1);
            string target = Path.Combine(outDir, name);
            string controller = partOnly ? "" : ResolveController(spec, cfg.Controller);
            CheckNewFile(target + ".CATPart");
            if (cfg.ExportCatScript) CheckNewFile(target + ".CATScript");
            if (!partOnly)
            {
                CheckNewFile(target + "_" + controller + ".nc");
                if (cfg.GenerateCatiaProcess)
                {
                    CheckNewFile(target + ".CATProcess");
                    CheckNewFile(target + ".aptsource");
                }
            }
            var res = new ExecutionResult();
            Directory.CreateDirectory(outDir);

            log("==========================================");
            log((partOnly ? "[纯 3D 建模模式] " : "[完整 3D + 加工 + G代码模式] ") + "开始执行: " + spec.part_name);

            object catia = ComHelper.ConnectOrLaunchCatia(log);

            // Step 1: Build Parametric 3D Part in CATIA V5
            var cad = new CatiaCadEngine();
            string partPath;
            double volMm3;
            int featCount;
            object partDoc;
            object refresh = ComHelper.GetProp(catia, "RefreshDisplay");
            try
            {
                ComHelper.SetProp(catia, "RefreshDisplay", false);
                partDoc = cad.BuildPart(catia, spec, outDir, out partPath, out volMm3, out featCount, log, !partOnly);
            }
            finally { ComHelper.SetProp(catia, "RefreshDisplay", refresh); }
            try
            {
                ComHelper.Call(partDoc, "Activate");
                ComHelper.Call(ComHelper.GetProp(ComHelper.GetProp(catia, "ActiveWindow"), "ActiveViewer"), "Reframe");
            }
            catch (Exception ex) { log("已保存零件，视图未刷新：" + ex.Message); }

            res.PartPath = partPath;
            res.MeasuredVolumeMm3 = volMm3;
            res.CreatedFeatureCount = featCount;
            res.CatScriptContent = cad.GeneratedCatScript;

            if (cfg.ExportCatScript)
            {
                string scPath = Path.ChangeExtension(partPath, ".CATScript");
                WriteNewFile(scPath, cad.GeneratedCatScript, Encoding.Default);
                res.CatScriptPath = scPath;
                log("已导出离线 CATScript 宏: " + scPath);
            }

            if (partOnly)
            {
                res.Success = true;
                log("========== 纯 3D 零件生成完成（未生成刀路）！ ==========");
                return res;
            }

            // Step 2: Build CATIA Machining Process (.CATProcess) + Export APT
            string procPath = "";
            string aptPath = "";
            int opCount = 0;
            if (cfg.GenerateCatiaProcess && spec.machining != null && spec.machining.Count > 0)
            {
                log("开始构建 CATIA V5 加工工艺与 APT 刀位源...");
                var cam = new CatiaCamEngine();
                opCount = cam.BuildCatiaProcessAndApt(catia, partDoc, spec, cad.CreatedHoleNames, outDir, out procPath, out aptPath, log);
            }
            res.ProcessPath = procPath;
            res.AptPath = aptPath;
            res.CreatedOperationCount = opCount;

            // Step 3: Post-Process to Fanuc / GSK G-Code
            log("开始后处理生成 G 代码 [" + controller + " | Z0=" + cfg.ZZeroMode + "]...");
            string gcode = GCodePostProcessor.GenerateGCode(spec, aptPath, controller, cfg.ZZeroMode, cfg.ProgramNumber);
            string ncPath = target + "_" + controller + ".nc";
            WriteNewFile(ncPath, gcode, Encoding.ASCII);

            res.GCodePath = ncPath;
            res.GCodeContent = gcode;
            res.Success = true;

            int lineCount = gcode.Split('\n').Length;
            log("G 代码生成完成 (" + lineCount + " 行): " + ncPath);
            log("========== 全流程执行成功！ ==========");
            return res;
        }

        internal static string MeasurementText(ExecutionResult res)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return (res.SurfaceAreaM2.HasValue ? " | AreaM2=" + res.SurfaceAreaM2.Value.ToString("0.00000000", inv) : "")
                + (res.MeasuredVolumeMm3 > 0 ? " | Volume=" + res.MeasuredVolumeMm3.ToString("0.00", inv) : "");
        }

        internal static string ResolveController(PartProjectSpec spec, string controller)
        {
            bool lathe = string.Equals(spec.machine_type, "lathe_2axis", StringComparison.OrdinalIgnoreCase);
            return ((controller ?? "").StartsWith("GSK", StringComparison.OrdinalIgnoreCase) ? "GSK" : "FANUC")
                + (lathe ? "_LATHE" : "_MILL");
        }

        internal static void CheckNewFile(string path)
        {
            string parent = Path.GetDirectoryName(Path.GetFullPath(path));
            while (parent != null && !Directory.Exists(parent))
            {
                if (File.Exists(parent)) throw new IOException("输出目录中已有同名文件：" + parent);
                string next = Path.GetDirectoryName(parent);
                if (next == null) throw new IOException("找不到输出所在的磁盘：" + parent);
                parent = next;
            }
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException("输出已存在，请更换零件名或输出目录：" + path);
        }

        internal static void WriteNewFile(string path, string content, Encoding encoding)
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, encoding)) writer.Write(content);
        }
    }
}
