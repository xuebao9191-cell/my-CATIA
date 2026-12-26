using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CatiaAICADCAM
{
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
