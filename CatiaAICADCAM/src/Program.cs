using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CatiaAICADCAM
{
    public static class PipelineRunner
    {
        public static ExecutionResult ExecuteProject(PartProjectSpec spec, AppConfig cfg, string outDir, Action<string> log)
        {
            var res = new ExecutionResult();
            Directory.CreateDirectory(outDir);

            log("==========================================");
            log("开始执行工程方案: " + spec.part_name + " (" + spec.machine_type + ")");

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
            // CLI batch verification mode: --run-json <file> [--controller FANUC_MILL] [--zzero top] [--outdir <dir>]
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--run-json", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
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
                string jsonPath = "";
                var cfg = AppConfig.Load();
                string outDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output");

                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i].Equals("--run-json", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) jsonPath = args[++i];
                    else if (args[i].Equals("--controller", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) cfg.Controller = args[++i];
                    else if (args[i].Equals("--zzero", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) cfg.ZZeroMode = args[++i];
                    else if (args[i].Equals("--outdir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) outDir = args[++i];
                }

                Directory.CreateDirectory(outDir);
                string logPath = Path.Combine(outDir, "cli_run.log");
                var logSb = new StringBuilder();
                Action<string> cliLog = msg => { Console.WriteLine(msg); logSb.AppendLine(msg); };
                string raw = File.ReadAllText(jsonPath, Encoding.UTF8);
                var spec = JsonFormatter.DeserializeProject(raw);
                var res = PipelineRunner.ExecuteProject(spec, cfg, outDir, cliLog);
                cliLog("CLI_RESULT_OK | Part=" + res.PartPath + " | Volume=" + res.MeasuredVolumeMm3.ToString("0.00") + " | GCode=" + res.GCodePath);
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
