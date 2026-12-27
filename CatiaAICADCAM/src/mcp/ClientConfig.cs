using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CatiaAICADCAM.Mcp
{
    // No settings files are read or changed. The caller chooses where to use the printed fragment.
    internal static class ClientConfig
    {
        internal static string Format(bool parametric, bool general, bool readOnly, string format)
        {
            if (format != "codex" && format != "json") throw new ArgumentException("Use --print-config codex or --print-config json");
            var json = new JavaScriptSerializer();
            var toml = new StringBuilder();
            var servers = new Dictionary<string, object>();
            string[] args = readOnly ? new[] { "--read-only" } : new string[0];
            foreach (bool special in new[] { true, false })
            {
                if (special ? !parametric : !general) continue;
                string name = special ? "catia-parametric" : "catia-v5";
                string file = special ? "CatiaParametricMcp.exe" : "CatiaMcpServer.exe";
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, file);
                if (!File.Exists(path)) throw new FileNotFoundException("没有找到 " + file + "，请先运行 build.bat。");
                servers.Add(name, new { command = path, args = args });
                if (toml.Length > 0) toml.AppendLine();
                toml.AppendLine("[mcp_servers." + name + "]");
                toml.AppendLine("command = " + json.Serialize(path));
                toml.AppendLine("args = " + json.Serialize(args));
                toml.AppendLine("startup_timeout_sec = 30");
                toml.AppendLine("tool_timeout_sec = 600");
            }
            return format == "codex" ? toml.ToString() : JsonFormatter.Format(json.Serialize(new { mcpServers = servers }));
        }
    }
}
