using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace CatiaAICADCAM
{
    public static class PromptAndAiClient
    {
        static PromptAndAiClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static string GetSystemPrompt()
        {
            return @"你是一位精通 CATIA V5R20 参数化 3D 建模与 CNC 数控加工编程（Fanuc / 广数 GSK 铣床与车床）的高级工艺工程师。
请根据用户的文字描述（以及可能附带的工程图/草图/实物照片），输出一份严格合法的 JSON 工程方案，用于直接驱动 CATIA V5R20 生成带完整特征树的 3D 零件、加工工艺与 G 代码。

【硬性输出规则】
1. 只能输出一个纯 JSON 对象（可以用 ```json ... ``` 包裹），禁止夹杂解释废话。
2. 所有长度、坐标、直径单位均为毫米（mm），角度为度（deg），转速为 RPM，铣削进给为 mm/min，车削进给为 mm/rev（如 0.15）或 mm/min。
3. 铣削件（machine_type=""mill_3axis""）默认坐标系：零件底面在 Z=0，零件顶面在 Z=stock.height（XY 中心通常在 (0,0)）。
4. 车削回转体（machine_type=""lathe_2axis""）默认坐标系：旋转轴为 Z 轴，右端面在 Z=0，工件向 -Z 方向延伸（例如长 80mm 则 Z 从 0 到 -80）；profile 点格式：
   - 建模 shaft_revolve / groove_revolve 使用 [Z, 半径R] 闭合点列（起点终点闭合或自动闭合）；
   - 车削加工 turn_od 使用 [Z, 直径D] 轮廓点列（从右端面 Z=0 向 -Z 顺序排列）。
5. 加工刀具半径必须合理：铣型腔时刀具半径必须小于等于型腔圆角半径（推荐略小，如 R5 型腔用 Ø8 铣刀）；钻孔优先引用已建好的孔特征名称或直接给出 points [[x,y],...]。

【JSON 完整 Schema】
{
  ""part_name"": ""英文或拼音零件名"",
  ""description"": ""简短中文工艺说明"",
  ""machine_type"": ""mill_3axis 或 lathe_2axis"",
  ""material"": ""6061 Aluminum / 45# Steel"",
  ""stock"": {
    ""shape"": ""box 或 cylinder"",
    ""length"": 100, ""width"": 80, ""height"": 20,
    ""diameter"": 50, ""z_top"": 20, ""z_safe"": 50
  },
  ""features"": [
    // 1. 矩形/圆角矩形凸台:
    {""type"": ""pad_rect"", ""name"": ""Base"", ""cx"": 0, ""cy"": 0, ""length"": 100, ""width"": 80, ""corner_radius"": 0, ""z_start"": 0, ""height"": 20},
    // 2. 圆柱凸台:
    {""type"": ""pad_circle"", ""name"": ""Boss"", ""cx"": 0, ""cy"": 0, ""diameter"": 60, ""z_start"": 0, ""height"": 20},
    // 3. 任意多边形凸台:
    {""type"": ""pad_polygon"", ""name"": ""Bracket"", ""points"": [[-40,-30],[40,-30],[40,10],[10,30],[-40,30]], ""z_start"": 0, ""height"": 15},
    // 4. 矩形/圆角矩形型腔凹槽:
    {""type"": ""pocket_rect"", ""name"": ""Pocket1"", ""cx"": 0, ""cy"": 0, ""length"": 50, ""width"": 36, ""corner_radius"": 5, ""z_top"": 20, ""depth"": 8},
    // 5. 圆形型腔/中心孔:
    {""type"": ""pocket_circle"", ""name"": ""CenterBore"", ""cx"": 0, ""cy"": 0, ""diameter"": 24, ""z_top"": 20, ""depth"": 20},
    // 6. 腰形槽/键槽:
    {""type"": ""pocket_slot"", ""name"": ""Slot1"", ""x1"": -15, ""y1"": 0, ""x2"": 15, ""y2"": 0, ""width"": 10, ""z_top"": 20, ""depth"": 6},
    // 7. 任意多边形凹槽:
    {""type"": ""pocket_polygon"", ""name"": ""PolyPocket"", ""points"": [[...]], ""z_top"": 20, ""depth"": 6},
    // 8. 单孔（支持 simple / counterbored / countersunk / tapped）:
    {""type"": ""hole"", ""name"": ""Hole1"", ""x"": 38, ""y"": 28, ""z_top"": 20, ""diameter"": 8, ""depth"": 20, ""through"": true, ""hole_type"": ""simple""},
    // 9. 圆周阵列孔:
    {""type"": ""hole_pattern_circular"", ""name"": ""BoltCircle"", ""cx"": 0, ""cy"": 0, ""pcd"": 70, ""count"": 6, ""start_angle_deg"": 0, ""z_top"": 20, ""diameter"": 8.5, ""depth"": 20, ""through"": true},
    // 10. 矩形阵列孔:
    {""type"": ""hole_pattern_rect"", ""name"": ""MountHoles"", ""x0"": -38, ""y0"": -28, ""nx"": 2, ""ny"": 2, ""dx"": 76, ""dy"": 56, ""z_top"": 20, ""diameter"": 8, ""depth"": 20, ""through"": true},
    // 11. 车削回转体（[Z, 半径R]）:
    {""type"": ""shaft_revolve"", ""name"": ""StepShaft"", ""profile"": [[0,0],[0,15],[-25,15],[-25,22],[-55,22],[-55,28],[-80,28],[-80,0]]},
    // 12. 车削回转切槽（[Z, 半径R]）:
    {""type"": ""groove_revolve"", ""name"": ""Groove1"", ""profile"": [[-21,15],[-25,15],[-25,12.5],[-21,12.5]]}
  ],
  ""machining"": [
    // 铣削工序: facing | pocket_rect | pocket_circle | contour_rect | contour_circle | contour_polygon | slot | drill | tap
    {""type"": ""facing"", ""name"": ""OP10_FaceTop"", ""tool_number"": 1, ""tool_diameter"": 10, ""x_min"": -50, ""x_max"": 50, ""y_min"": -40, ""y_max"": 40, ""z_top"": 20, ""z_bottom"": 20, ""stepover"": 7, ""spindle_rpm"": 3000, ""feed_cut"": 500, ""feed_plunge"": 180},
    {""type"": ""pocket_rect"", ""name"": ""OP20_Pocket"", ""tool_number"": 1, ""tool_diameter"": 8, ""cx"": 0, ""cy"": 0, ""length"": 50, ""width"": 36, ""corner_radius"": 5, ""z_top"": 20, ""z_bottom"": 12, ""stepdown"": 2, ""stepover"": 5, ""spindle_rpm"": 3200, ""feed_cut"": 400, ""feed_plunge"": 150},
    {""type"": ""drill"", ""name"": ""OP30_Drill"", ""tool_number"": 2, ""tool_diameter"": 8, ""z_top"": 20, ""depth"": 20, ""through"": true, ""peck_depth"": 4, ""spindle_rpm"": 1500, ""feed_cut"": 120, ""points"": [[-38,-28],[38,-28],[38,28],[-38,28]]},
    // 车削工序: turn_face | turn_od | turn_groove | turn_drill | turn_thread
    {""type"": ""turn_face"", ""name"": ""OP10_Face"", ""tool_number"": 1, ""outer_diam"": 60, ""inner_diam"": 0, ""z_start"": 1, ""z_end"": 0, ""stepdown"": 0.5, ""spindle_rpm"": 800, ""feed_cut"": 0.15},
    {""type"": ""turn_od"", ""name"": ""OP20_TurnOD"", ""tool_number"": 1, ""outer_diam"": 60, ""stepdown"": 1.5, ""finish_allowance"": 0.3, ""spindle_rpm"": 800, ""feed_cut"": 0.2, ""profile"": [[0,30],[-25,30],[-25,44],[-55,44],[-55,56],[-80,56]]},
    {""type"": ""turn_groove"", ""name"": ""OP30_Groove"", ""tool_number"": 2, ""tool_width"": 3, ""z_pos"": -25, ""width"": 4, ""outer_diam"": 30, ""groove_diam"": 25, ""spindle_rpm"": 500, ""feed_cut"": 0.08}
  ]
}";
        }

        public static string BuildKeylessPrompt(string userDescription, string controller, string zZeroMode, bool hasImage)
        {
            var sb = new StringBuilder();
            sb.AppendLine(GetSystemPrompt());
            sb.AppendLine();
            sb.AppendLine("==========================================");
            sb.AppendLine("【用户零件与加工需求】");
            sb.AppendLine("目标数控系统：" + controller + " | 编程 Z0 基准：" + (zZeroMode == "top" ? "工件顶面 Z0" : "工件底面 Z0"));
            if (hasImage)
                sb.AppendLine("（我随本条消息上传了零件图纸/参考图片，请结合图片中的尺寸、孔位、型腔/阶梯结构精确提取所有参数；若图片有未标尺寸，请按合理机械工程比例补全。）");
            sb.AppendLine("需求描述：" + userDescription);
            sb.AppendLine("请直接输出完整、严谨、可直接加工的 JSON 方案：");
            return sb.ToString();
        }

        public static string BuildAutoRepairPrompt(string currentJson, string errorLog)
        {
            var sb = new StringBuilder();
            sb.AppendLine("刚才的 JSON 方案在 CATIA V5R20 执行时出现以下错误，请修正 JSON 并直接输出修复后的完整纯 JSON（不要输出解释）：");
            sb.AppendLine("【错误信息】");
            sb.AppendLine(errorLog);
            sb.AppendLine("【原 JSON】");
            sb.AppendLine(currentJson);
            return sb.ToString();
        }

        public static string CallChatCompletion(AppConfig cfg, string userPrompt, string imagePath, Action<string> log)
        {
            bool useImage = !string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath);
            string baseUrl = cfg.ApiBaseUrl;
            string apiKey = cfg.ApiKey;
            string model = cfg.TextModel;

            if (useImage)
            {
                // DeepSeek official text API does not accept image_url payloads directly; switch to Vision endpoint if configured
                bool isDeepSeekOfficial = baseUrl != null && baseUrl.IndexOf("api.deepseek.com", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isDeepSeekOfficial)
                {
                    if (!string.IsNullOrWhiteSpace(cfg.VisionApiKey) && !string.IsNullOrWhiteSpace(cfg.VisionBaseUrl))
                    {
                        log("检测到已附加图片，DeepSeek 官方文本接口不支持直接传图，已自动切换为视觉接口: " + cfg.VisionModel);
                        baseUrl = cfg.VisionBaseUrl;
                        apiKey = cfg.VisionApiKey;
                        model = cfg.VisionModel;
                    }
                    else
                    {
                        throw new Exception("DeepSeek 官方文本 API 暂不支持直接上传图片。\r\n解决方法二选一：\r\n1) 在上方【视觉识图 API】中配置支持图片的兼容接口（如通义千问 qwen-vl-max / 硅基流动 / OpenRouter / Gemini）；\r\n2) 点击【免 Key 模式：复制提示词】，把提示词+图片发给任意网页版 AI，再将回复的 JSON 粘回右侧执行。");
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(apiKey))
                throw new Exception("尚未填写 API Key。你可以填写 DeepSeek API Key，或者直接使用【免 Key 模式】！");

            string endpoint = baseUrl.TrimEnd('/') + "/chat/completions";
            log("正在请求 AI 接口: " + endpoint + " (模型: " + model + ")");

            var messages = new List<object>();
            messages.Add(new Dictionary<string, object>
            {
                { "role", "system" },
                { "content", GetSystemPrompt() }
            });

            if (useImage)
            {
                byte[] imgBytes = File.ReadAllBytes(imagePath);
                string ext = Path.GetExtension(imagePath).ToLowerInvariant();
                string mime = ext == ".png" ? "image/png" : (ext == ".webp" ? "image/webp" : "image/jpeg");
                string dataUrl = "data:" + mime + ";base64," + Convert.ToBase64String(imgBytes);
                var contentParts = new List<object>
                {
                    new Dictionary<string, object> { { "type", "text" }, { "text", userPrompt } },
                    new Dictionary<string, object>
                    {
                        { "type", "image_url" },
                        { "image_url", new Dictionary<string, object> { { "url", dataUrl } } }
                    }
                };
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "user" },
                    { "content", contentParts }
                });
            }
            else
            {
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "user" },
                    { "content", userPrompt }
                });
            }

            var payload = new Dictionary<string, object>
            {
                { "model", model },
                { "messages", messages },
                { "temperature", 0.2 }
            };

            var js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            string reqBody = js.Serialize(payload);
            byte[] reqBytes = Encoding.UTF8.GetBytes(reqBody);

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(endpoint);
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.Headers.Add("Authorization", "Bearer " + apiKey.Trim());
            req.Timeout = 120000;
            req.ReadWriteTimeout = 120000;

            using (var stream = req.GetRequestStream())
                stream.Write(reqBytes, 0, reqBytes.Length);

            string respBody;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    respBody = reader.ReadToEnd();
            }
            catch (WebException wex)
            {
                string errText = wex.Message;
                if (wex.Response != null)
                {
                    using (var reader = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                        errText += "\r\n" + reader.ReadToEnd();
                }
                throw new Exception("API 请求失败: " + errText);
            }

            var dict = js.Deserialize<Dictionary<string, object>>(respBody);
            if (dict != null && dict.ContainsKey("choices"))
            {
                var choices = dict["choices"] as System.Collections.ArrayList;
                if (choices != null && choices.Count > 0)
                {
                    var c0 = choices[0] as Dictionary<string, object>;
                    if (c0 != null && c0.ContainsKey("message"))
                    {
                        var msg = c0["message"] as Dictionary<string, object>;
                        if (msg != null && msg.ContainsKey("content"))
                            return Convert.ToString(msg["content"]);
                    }
                }
            }
            throw new Exception("未能解析 AI 接口返回内容: " + respBody);
        }
    }
}
