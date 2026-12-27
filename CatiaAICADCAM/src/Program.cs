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
                if (args[i].Equals("--run-csv", StringComparison.OrdinalIgnoreCase)
                    || args[i].Equals("--run-json", StringComparison.OrdinalIgnoreCase)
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
            string outDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output");
            var logs = new StringBuilder();
            Action<string> log = msg => { Console.WriteLine(msg); logs.AppendLine(msg); };
            try
            {
                var cfg = AppConfig.Load();
                string mode = null, input = null;
                bool partOnly = false, check = false, invert = false;
                // Locate the log directory even if a preceding dimension fails to parse.
                for (int k = 0; k + 1 < args.Length; k++)
                    if (args[k].Equals("--outdir", StringComparison.OrdinalIgnoreCase)) outDir = Path.GetFullPath(args[k + 1]);
                double length = 120, thickness = 15;
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i].ToLowerInvariant();
                    if (arg == "--part-only") { partOnly = true; continue; }
                    if (arg == "--check") { check = true; continue; }
                    if (arg == "--invert") { invert = true; continue; }
                    if (++i >= args.Length) throw new ArgumentException(arg + " 后缺少参数。");
                    string val = args[i];
                    switch (arg)
                    {
                        case "--run-json": case "--run-text": case "--run-image": case "--run-dxf": case "--run-csv":
                            if (mode != null) throw new ArgumentException("一次只能指定一种输入。");
                            mode = arg; input = val;
                            break;
                        case "--len": length = ParseDimension(val); break;
                        case "--thick": thickness = ParseDimension(val); break;
                        case "--controller": cfg.Controller = val; break;
                        case "--zzero": cfg.ZZeroMode = val; break;
                        case "--outdir": outDir = Path.GetFullPath(val); break;
                        default: throw new ArgumentException("未知选项 " + arg);
                    }
                }
                Directory.CreateDirectory(outDir);
                if (mode == "--run-csv")
                {
                    var table = ParameterTable.FromCsv(input);
                    log("参数表 " + table.Template + " · 共 " + table.Rows.Count + " 组。");
                    if (!check) table.BuildAll(outDir, cfg, log);
                    log((check ? "CLI_CHECK_OK" : "CLI_RESULT_OK") + " | Rows=" + table.Rows.Count);
                    return 0;
                }

                PartProjectSpec spec;
                string summary;
                switch (mode)
                {
                    case "--run-text":
                        spec = LocalTextParser.ParseChineseDescription(input, out summary);
                        log(summary);
                        break;
                    case "--run-image":
                        var image = LocalImageAndDxfEngine.ExtractPartFromImage(input, length, thickness, invert, 0);
                        spec = image.Spec;
                        log(image.Summary);
                        using (var overlay = image.PreviewOverlay)
                            if (!check && overlay != null)
                                using (var file = new FileStream(Path.Combine(outDir, "img_overlay.png"), FileMode.CreateNew))
                                    overlay.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                        break;
                    case "--run-dxf":
                        spec = LocalImageAndDxfEngine.ImportDxfToPart(input, thickness, out summary);
                        log(summary);
                        break;
                    default:
                        spec = JsonFormatter.DeserializeProject(File.ReadAllText(input, Encoding.UTF8));
                        break;
                }
                if (check)
                {
                    if (spec.surface_workflow != null) SurfaceWorkflowPlan.Validate(spec);
                    else if (spec.wing_surface != null) WingSurfaceEngine.GetValidatedStations(spec, spec.wing_surface);
                    else FeatureRules.Validate(spec.features);
                    log("CLI_CHECK_OK | Part=" + spec.part_name);
                    return 0;
                }
                partOnly = partOnly || !PipelineRunner.CanMachine(spec);
                var res = PipelineRunner.ExecuteProject(spec, cfg, outDir, partOnly, log);
                log("CLI_RESULT_OK | Part=" + res.PartPath + PipelineRunner.MeasurementText(res) +
                    " | PartOnly=" + partOnly + " | GCode=" + res.GCodePath);
                return 0;
            }
            catch (Exception ex)
            {
                log("CLI_RESULT_ERR: " + ex.ToString());
                return 1;
            }
            finally
            {
                try
                {
                    Directory.CreateDirectory(outDir);
                    File.WriteAllText(Path.Combine(outDir, "cli_run.log"), logs.ToString(), Encoding.UTF8);
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
            }
        }

        private static double ParseDimension(string text)
        {
            double value = double.Parse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
            FeatureRules.Positive(value, "尺寸");
            return value;
        }
    }
}
