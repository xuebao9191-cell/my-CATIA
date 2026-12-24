using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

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

            // Step 1: Build Parametric 3D Part in CATIA V5R20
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
                log("开始构建 CATIA V5R20 加工工艺与 APT 刀位源...");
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

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--run-json", StringComparison.OrdinalIgnoreCase)
                    || args[i].Equals("--run-text", StringComparison.OrdinalIgnoreCase)
                    || args[i].Equals("--run-image", StringComparison.OrdinalIgnoreCase)
                    || args[i].Equals("--run-dxf", StringComparison.OrdinalIgnoreCase))
                {
                    return RunCliMode(args);
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        static int RunCliMode(string[] args)
        {
            try
            {
                string jsonPath = "", rawText = "", imgPath = "", dxfPath = "";
                bool partOnly = false;
                double imgLen = 120, thick = 15;
                var cfg = AppConfig.Load();
                string outDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output");

                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i].Equals("--run-json", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) jsonPath = args[++i];
                    else if (args[i].Equals("--run-text", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) rawText = args[++i];
                    else if (args[i].Equals("--run-image", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) imgPath = args[++i];
                    else if (args[i].Equals("--run-dxf", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) dxfPath = args[++i];
                    else if (args[i].Equals("--part-only", StringComparison.OrdinalIgnoreCase)) partOnly = true;
                    else if (args[i].Equals("--len", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) double.TryParse(args[++i], out imgLen);
                    else if (args[i].Equals("--thick", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) double.TryParse(args[++i], out thick);
                    else if (args[i].Equals("--controller", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) cfg.Controller = args[++i];
                    else if (args[i].Equals("--zzero", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) cfg.ZZeroMode = args[++i];
                    else if (args[i].Equals("--outdir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) outDir = args[++i];
                }

                Directory.CreateDirectory(outDir);
                string logPath = Path.Combine(outDir, "cli_run.log");
                var logSb = new StringBuilder();
                Action<string> cliLog = msg => { Console.WriteLine(msg); logSb.AppendLine(msg); };

                PartProjectSpec spec;
                string sum;
                if (!string.IsNullOrEmpty(rawText))
                {
                    spec = LocalTextParser.ParseChineseDescription(rawText, out sum);
                    cliLog(sum);
                }
                else if (!string.IsNullOrEmpty(imgPath))
                {
                    var imgRes = LocalImageAndDxfEngine.ExtractPartFromImage(imgPath, imgLen, thick, false, 0);
                    spec = imgRes.Spec;
                    cliLog(imgRes.Summary);
                    if (imgRes.PreviewOverlay != null)
                    {
                        imgRes.PreviewOverlay.Save(Path.Combine(outDir, "img_overlay.png"));
                        imgRes.PreviewOverlay.Dispose();
                    }
                }
                else if (!string.IsNullOrEmpty(dxfPath))
                {
                    spec = LocalImageAndDxfEngine.ImportDxfToPart(dxfPath, thick, out sum);
                    cliLog(sum);
                }
                else
                {
                    spec = JsonFormatter.DeserializeProject(File.ReadAllText(jsonPath, Encoding.UTF8));
                }

                var res = PipelineRunner.ExecuteProject(spec, cfg, outDir, partOnly, cliLog);
                cliLog("CLI_RESULT_OK | Part=" + res.PartPath + " | Volume=" + res.MeasuredVolumeMm3.ToString("0.00") + " | PartOnly=" + partOnly);
                File.WriteAllText(logPath, logSb.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cli_err.log"), ex.ToString(), Encoding.UTF8); } catch { }
                Console.WriteLine("CLI_RESULT_ERR: " + ex.ToString());
                return 1;
            }
        }
    }
}
