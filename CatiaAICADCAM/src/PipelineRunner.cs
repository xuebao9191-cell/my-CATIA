using System;
using System.IO;
using System.Text;

namespace CatiaAICADCAM
{
    public static class PipelineRunner
    {
        public static ExecutionResult ExecuteProject(PartProjectSpec spec, AppConfig cfg, string outDir, bool partOnly, Action<string> log)
        {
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
            object partDoc = cad.BuildPart(catia, spec, outDir, out partPath, out volMm3, out featCount, log);

            res.PartPath = partPath;
            res.MeasuredVolumeMm3 = volMm3;
            res.CreatedFeatureCount = featCount;
            res.CatScriptContent = cad.GeneratedCatScript;

            if (cfg.ExportCatScript)
            {
                string scPath = Path.ChangeExtension(partPath, ".CATScript");
                File.WriteAllText(scPath, cad.GeneratedCatScript, Encoding.Default);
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
            string controller = cfg.Controller;
            bool isLathe = (spec.machine_type ?? "").Equals("lathe_2axis", StringComparison.OrdinalIgnoreCase);
            if (isLathe && !controller.EndsWith("_LATHE", StringComparison.OrdinalIgnoreCase))
                controller = controller.StartsWith("GSK", StringComparison.OrdinalIgnoreCase) ? "GSK_LATHE" : "FANUC_LATHE";
            else if (!isLathe && controller.EndsWith("_LATHE", StringComparison.OrdinalIgnoreCase))
                controller = controller.StartsWith("GSK", StringComparison.OrdinalIgnoreCase) ? "GSK_MILL" : "FANUC_MILL";

            log("开始后处理生成 G 代码 [" + controller + " | Z0=" + cfg.ZZeroMode + "]...");
            string gcode = GCodePostProcessor.GenerateGCode(spec, aptPath, controller, cfg.ZZeroMode, cfg.ProgramNumber);
            string ncPath = Path.Combine(outDir, (spec.part_name ?? "Part").Replace(" ", "_") + "_" + controller + ".nc");
            File.WriteAllText(ncPath, gcode, Encoding.ASCII);

            res.GCodePath = ncPath;
            res.GCodeContent = gcode;
            res.Success = true;

            int lineCount = gcode.Split('\n').Length;
            log("G 代码生成完成 (" + lineCount + " 行): " + ncPath);
            log("========== 全流程执行成功！ ==========");
            return res;
        }
    }
}
