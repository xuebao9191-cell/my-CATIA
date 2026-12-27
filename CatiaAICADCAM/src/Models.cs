using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CatiaAICADCAM
{
    public class AppConfig
    {
        public string ProviderPreset = "DeepSeek";
        public string ApiBaseUrl = "https://api.deepseek.com/v1";
        public string ApiKey = "";
        public string TextModel = "deepseek-chat";
        public string VisionBaseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1";
        public string VisionApiKey = "";
        public string VisionModel = "qwen-vl-max";
        public string Controller = "FANUC_MILL"; // FANUC_MILL, GSK_MILL, FANUC_LATHE, GSK_LATHE
        public string ZZeroMode = "top";         // top | bottom
        public string OutputDir = "";
        public string ProgramNumber = "O0001";
        public bool GenerateCatiaProcess = true;
        public bool ExportCatScript = true;

        public static string GetConfigPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            cfg.OutputDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output");
            try
            {
                string path = GetConfigPath();
                if (File.Exists(path))
                {
                    var js = new JavaScriptSerializer();
                    var loaded = js.Deserialize<AppConfig>(File.ReadAllText(path, Encoding.UTF8));
                    if (loaded != null) cfg = loaded;
                    if (string.IsNullOrWhiteSpace(cfg.OutputDir))
                        cfg.OutputDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output");
                }
            }
            catch { }
            return cfg;
        }

        public void Save()
        {
            try
            {
                var js = new JavaScriptSerializer();
                string json = JsonFormatter.Format(js.Serialize(this));
                File.WriteAllText(GetConfigPath(), json, Encoding.UTF8);
            }
            catch { }
        }
    }

    public class PartProjectSpec
    {
        public string part_name = "Part1";
        public string description = "";
        public string machine_type = "mill_3axis"; // mill_3axis | lathe_2axis
        public string material = "6061 Aluminum";
        public StockSpec stock = new StockSpec();
        public List<CadFeatureSpec> features = new List<CadFeatureSpec>();
        public List<CamOperationSpec> machining = new List<CamOperationSpec>();
        public WingSurfaceSpec wing_surface;
        public SurfaceWorkflowSpec surface_workflow;
    }

    public class SurfaceWorkflowSpec
    {
        public string template_label;
        public Dictionary<string, ParameterInfoSpec> parameter_info;
        public Dictionary<string, double> parameters_mm = new Dictionary<string, double>();
        public List<SurfaceStepSpec> steps = new List<SurfaceStepSpec>();
        public List<string> results = new List<string>();
    }

    public class ParameterInfoSpec
    {
        public string label;
        public bool positive;
        public string greater_than;
    }

    public class SurfaceStepSpec
    {
        public string id;
        public string type;
        public string name;
        public List<string> inputs;
        public List<string> guides;
        public List<string> closing_points;
        public List<List<object>> points;
        public List<double> direction;
        public List<int> color;
        public object distance_mm;
        public object other_mm;
        public double angle_deg;
        public double base_mm = 1000.0;
        public double tolerance_mm = 0.1;
        public int side = 1;
        public bool closed;
    }

    public class WingSurfaceSpec
    {
        public string airfoil = "NACA4412";
        public double root_x_mm;
        public double root_y_mm;
        public double root_z_mm;
        public double root_chord_mm;
        public double tip_chord_mm;
        public double half_span_mm;
        public double sweep_deg;
        public double dihedral_deg;
        public double root_incidence_deg;
        public double tip_incidence_deg;
        public List<WingStationSpec> stations;
    }

    public class WingStationSpec
    {
        public double span_mm;
        public double chord_mm;
        public double incidence_deg;
        // Angles for the segment from the previous station to this station.
        public double sweep_deg;
        public double dihedral_deg;
    }

    public class StockSpec
    {
        public string shape = "box"; // box | cylinder
        public double length = 100.0;
        public double width = 80.0;
        public double height = 20.0;
        public double diameter = 50.0;
        public double z_top = 20.0;
        public double z_safe = 50.0;
    }

    public class CadFeatureSpec
    {
        public string type = ""; // pad_rect, pad_circle, pad_polygon, pocket_rect, pocket_circle, pocket_slot, pocket_polygon, hole, hole_pattern_circular, hole_pattern_rect, shaft_revolve, groove_revolve
        public string name = "";
        public double cx = 0.0;
        public double cy = 0.0;
        public double x = 0.0;
        public double y = 0.0;
        public double x1 = 0.0;
        public double y1 = 0.0;
        public double x2 = 0.0;
        public double y2 = 0.0;
        public double length = 0.0;
        public double width = 0.0;
        public double height = 0.0;
        public double depth = 0.0;
        public double diameter = 0.0;
        public double corner_radius = 0.0;
        public double z_start = 0.0;
        public double z_top = 20.0;
        public bool through = false;
        public string hole_type = "simple"; // simple | counterbored | countersunk | tapped
        public double cb_diameter = 0.0;
        public double cb_depth = 0.0;
        public double thread_pitch = 0.0;
        // Patterns
        public double pcd = 0.0;
        public int count = 0;
        public double start_angle_deg = 0.0;
        public double x0 = 0.0;
        public double y0 = 0.0;
        public int nx = 1;
        public int ny = 1;
        public double dx = 0.0;
        public double dy = 0.0;
        // Polygons or Revolve profiles: [[x,y], ...] or [[z, radius], ...]
        public List<List<double>> points = new List<List<double>>();
        public List<List<double>> profile = new List<List<double>>();
    }

    public class CamOperationSpec
    {
        public string type = ""; // facing, pocket_rect, pocket_circle, contour_rect, contour_circle, contour_polygon, slot, drill, tap, turn_face, turn_od, turn_groove, turn_drill, turn_thread
        public string name = "";
        public int tool_number = 1;
        public string tool_type = "endmill"; // endmill, drill, tap, facemill, turn_od, turn_groove, turn_thread
        public double tool_diameter = 8.0;
        public double tool_width = 3.0;
        public double spindle_rpm = 3000.0;
        public double feed_cut = 400.0;
        public double feed_plunge = 150.0;
        public double stepdown = 2.0;
        public double stepover = 5.0;
        public double finish_allowance = 0.0;
        public double peck_depth = 4.0;
        public double thread_pitch = 1.5;
        public int thread_passes = 6;
        public string side = "outside"; // outside | inside

        // Geometry parameters
        public double cx = 0.0;
        public double cy = 0.0;
        public double x_min = -50.0;
        public double x_max = 50.0;
        public double y_min = -40.0;
        public double y_max = 40.0;
        public double x1 = 0.0;
        public double y1 = 0.0;
        public double x2 = 0.0;
        public double y2 = 0.0;
        public double length = 0.0;
        public double width = 0.0;
        public double diameter = 0.0;
        public double outer_diam = 0.0;
        public double inner_diam = 0.0;
        public double groove_diam = 0.0;
        public double corner_radius = 0.0;
        public double z_top = 20.0;
        public double z_bottom = 12.0;
        public double z_start = 0.0;
        public double z_end = -50.0;
        public double z_pos = -20.0;
        public double depth = 20.0;
        public bool through = false;
        public List<string> hole_feature_names = new List<string>();
        public List<List<double>> points = new List<List<double>>();
        public List<List<double>> profile = new List<List<double>>(); // for lathe [[z, diam], ...]
    }

    public class ExecutionResult
    {
        public bool Success;
        public string ErrorMessage = "";
        public string PartPath = "";
        public string ProcessPath = "";
        public string AptPath = "";
        public string GCodePath = "";
        public string CatScriptPath = "";
        public string GCodeContent = "";
        public string CatScriptContent = "";
        public double MeasuredVolumeMm3 = 0.0;
        public double? SurfaceAreaM2;
        public int CreatedFeatureCount = 0;
        public int CreatedOperationCount = 0;
    }

    public static class JsonFormatter
    {
        public static string Format(string json)
        {
            if (string.IsNullOrEmpty(json)) return "";
            var sb = new StringBuilder();
            bool inQuotes = false;
            int indent = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '"' && (i == 0 || json[i - 1] != '\\'))
                {
                    inQuotes = !inQuotes;
                    sb.Append(ch);
                }
                else if (!inQuotes)
                {
                    if (ch == '{' || ch == '[')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        indent++;
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(new string(' ', indent * 2));
                        sb.Append(ch);
                    }
                    else if (ch == ',')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        public static string ExtractJsonBlock(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return "";
            string s = rawText.Trim();
            // Strip markdown code fence if present
            int fenceStart = s.IndexOf("```json", StringComparison.OrdinalIgnoreCase);
            if (fenceStart < 0) fenceStart = s.IndexOf("```", StringComparison.Ordinal);
            if (fenceStart >= 0)
            {
                int lineEnd = s.IndexOf('\n', fenceStart);
                if (lineEnd > 0)
                {
                    int fenceEnd = s.LastIndexOf("```", StringComparison.Ordinal);
                    if (fenceEnd > lineEnd)
                        s = s.Substring(lineEnd + 1, fenceEnd - lineEnd - 1).Trim();
                }
            }
            int firstBrace = s.IndexOf('{');
            int lastBrace = s.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
                return s.Substring(firstBrace, lastBrace - firstBrace + 1);
            return s;
        }

        public static PartProjectSpec DeserializeProject(string rawText)
        {
            string json = ExtractJsonBlock(rawText);
            if (string.IsNullOrWhiteSpace(json))
                throw new Exception("未在文本中找到有效的 JSON 对象（需要以 { 开头、以 } 结尾）。");
            var js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            var spec = js.Deserialize<PartProjectSpec>(json);
            if (spec == null)
                throw new Exception("JSON 反序列化结果为空。");
            if (spec.stock == null) spec.stock = new StockSpec();
            if (spec.features == null) spec.features = new List<CadFeatureSpec>();
            if (spec.machining == null) spec.machining = new List<CamOperationSpec>();
            return spec;
        }
    }
}
