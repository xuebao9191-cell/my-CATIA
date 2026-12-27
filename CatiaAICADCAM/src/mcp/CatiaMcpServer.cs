using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

#if PARAMETRIC_MCP
using Tools = CatiaAICADCAM.Mcp.ParametricTools;
#else
using Tools = CatiaAICADCAM.Mcp.CatiaMcpTools;
#endif

namespace CatiaAICADCAM.Mcp
{
    internal sealed class McpAnswer
    {
        internal string Text;
        internal byte[] Png { get; set; }
        public static implicit operator McpAnswer(string json) { return new McpAnswer { Text = json }; }
    }

    /// <summary>
    /// Dedicated STA dispatcher thread for all CATIA V5 COM calls (safe for both stdio and multi-threaded HTTP requests).
    /// </summary>
    public class StaDispatcher
    {
        private class WorkItem
        {
            public Func<string> Action;
            public ManualResetEventSlim Done = new ManualResetEventSlim(false);
            public string Result;
            public Exception Error;
        }

        private readonly BlockingCollection<WorkItem> _queue = new BlockingCollection<WorkItem>();
        private readonly Thread _thread;

        public StaDispatcher()
        {
            _thread = new Thread(RunLoop);
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.IsBackground = true;
            _thread.Start();
        }

        private void RunLoop()
        {
            foreach (var item in _queue.GetConsumingEnumerable())
            {
                try { item.Result = item.Action(); }
                catch (Exception ex) { item.Error = ex; }
                finally { item.Done.Set(); }
            }
        }

        public string Invoke(Func<string> func)
        {
            var wi = new WorkItem { Action = func };
            _queue.Add(wi);
            wi.Done.Wait();
            if (wi.Error != null) throw wi.Error;
            return wi.Result;
        }
    }

    public static class McpServerMain
    {
        private static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength = 4194304 }; } }
        private static readonly StaDispatcher Sta = new StaDispatcher();
        private static bool ReadOnlyMode;
        private static readonly List<object> Published = new List<object>();
        private static readonly HashSet<string> Enabled = new HashSet<string>(StringComparer.Ordinal);

        private static void RegisterTools()
        {
            foreach (Dictionary<string, object> tool in Tools.GetToolDefinitions())
            {
                var hints = (Dictionary<string, object>)tool["annotations"];
                if (ReadOnlyMode && !object.Equals(hints["readOnlyHint"], true)) continue;
                string name = (string)tool["name"];
                if (!Enabled.Add(name)) throw new InvalidOperationException("工具名称重复 " + name);
                Published.Add(tool);
            }
        }
#if PARAMETRIC_MCP
        private const string ServerName = "catia-parametric";
        private const string Version = "1.1.0";
        private const int DefaultPort = 8766;
        private const string Instructions = "CATIA 参数化工作台。先查模板、校验尺寸、预览轮廓，按需建模或对已保存的工作台零件改参另存。用 inspect、compare 和 view 核对尺寸与真实视图。长度单位为 mm。";
#else
        private const string ServerName = "catia-v5-mcp";
        private const string Version = "2.1.0-local.1";
        private const int DefaultPort = 8765;
        private const string Instructions = "使用本机 CATIA V5。可查询模板、生成零件、测量、导出以及按需生成加工文件。";
#endif

        private static void LogErr(string msg)
        {
            try { Console.Error.WriteLine("[" + ServerName + "] " + msg); } catch { }
        }

        private static string InvokeTool(object id, string toolName, Dictionary<string, object> args)
        {
            McpAnswer answer = Tools.ExecuteTool(toolName, args);
            var content = new List<object> { new { type = "text", text = answer.Text } };
            if (answer.Png != null)
                content.Add(new { type = "image", mimeType = "image/png", data = Convert.ToBase64String(answer.Png) });
            var result = new Dictionary<string, object> { { "content", content }, { "isError", false } };
            if (answer.Text.TrimStart().StartsWith("{", StringComparison.Ordinal))
            {
                try { result["structuredContent"] = Json.Deserialize<Dictionary<string,object>>(answer.Text); }
                catch (ArgumentException) { }  // Legacy tools may return plain text.
            }
            return MakeResult(id, result);
        }

        private static string HandleJsonRpcLine(string rawJson, out bool isNotification)
        {
            isNotification = false;
            object id = null;
            try
            {
                Dictionary<string, object> req;
                try { req = Json.Deserialize<Dictionary<string, object>>(rawJson); }
                catch { return MakeError(null, -32700, "Invalid JSON"); }
                if (req == null || !req.ContainsKey("jsonrpc") || Convert.ToString(req["jsonrpc"]) != "2.0" ||
                    !req.ContainsKey("method") || !(req["method"] is string))
                    return MakeError(null, -32600, "Invalid request");

                bool hasId = req.ContainsKey("id") && req["id"] != null;
                if (hasId) id = req["id"];
                string method = req.ContainsKey("method") ? Convert.ToString(req["method"]) : "";

                if (!hasId)
                {
                    isNotification = true;
                    return null;
                }

                if (method == "initialize")
                {
                    string clientVer = "2025-06-18";
                    if (req.ContainsKey("params") && req["params"] is Dictionary<string, object>)
                    {
                        var p = (Dictionary<string, object>)req["params"];
                        if (p.ContainsKey("protocolVersion") && p["protocolVersion"] != null)
                        {
                            string cv = Convert.ToString(p["protocolVersion"]);
                            if (cv == "2024-11-05" || cv == "2025-03-26" || cv == "2025-06-18")
                                clientVer = cv;
                        }
                    }
                    var result = new Dictionary<string, object>
                    {
                        { "protocolVersion", clientVer },
                        { "capabilities", new Dictionary<string, object> { { "tools", new Dictionary<string, object> { { "listChanged", false } } } } },
                        { "serverInfo", new Dictionary<string, object> { { "name", ServerName }, { "version", Version } } },
                        { "instructions", ReadOnlyMode ? "只读会话。仅可查询、预览或测量，不能生成或修改零件文件。" : Instructions }
                    };
                    return MakeResult(id, result);
                }

                if (method == "ping")
                    return MakeResult(id, new Dictionary<string, object>());

                if (method == "tools/list")
                {
                    return MakeResult(id, new Dictionary<string, object>
                    {
                        { "tools", Published }
                    });
                }

                if (method == "resources/list")
                    return MakeResult(id, new Dictionary<string, object> { { "resources", new object[0] } });

                if (method == "prompts/list")
                    return MakeResult(id, new Dictionary<string, object> { { "prompts", new object[0] } });

                if (method == "tools/call")
                {
                    var p = req.ContainsKey("params") ? req["params"] as Dictionary<string, object> : null;
                    if (p == null || !p.ContainsKey("name"))
                        return MakeError(id, -32602, "Missing tool name");

                    string toolName = Convert.ToString(p["name"]);
                    var toolArgs = p.ContainsKey("arguments") ? p["arguments"] as Dictionary<string, object> : new Dictionary<string, object>();
                    if (toolArgs == null) return MakeError(id, -32602, "arguments must be an object");

                    try
                    {
                        if (!Enabled.Contains(toolName)) throw new ArgumentException("当前模式未提供该工具。");
                        LogErr("Calling tool: " + toolName);
                        bool offline = toolName == "catia_param_templates" || toolName == "catia_param_validate"
                            || toolName == "catia_list_templates" || (toolName == "catia_build_from_template"
                            && toolArgs.ContainsKey("check_only") && object.Equals(toolArgs["check_only"], true));
                        if (offline) return InvokeTool(id, toolName, toolArgs);
                        if (toolName == "catia_param_preview") return Sta.Invoke(() => InvokeTool(id, toolName, toolArgs));
                        return Sta.Invoke(() => CatiaOperation.Run(() => InvokeTool(id, toolName, toolArgs)));
                    }
                    catch (Exception ex)
                    {
                        string errMsg = ex.Message;
                        if (ex.InnerException != null) errMsg += " | " + ex.InnerException.Message;
                        LogErr("Tool error (" + toolName + "): " + errMsg);
                        return MakeResult(id, new Dictionary<string, object>
                        {
                            { "content", new object[] { new Dictionary<string, object> { { "type", "text" }, { "text", "执行失败 (" + toolName + "): " + errMsg } } } },
                            { "isError", true }
                        });
                    }
                }

                return MakeError(id, -32601, "Method not found: " + method);
            }
            catch (Exception ex)
            {
                return MakeError(id, -32603, "Internal error: " + ex.Message);
            }
        }

        private static string MakeResult(object id, object result)
        {
            return Json.Serialize(new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "result", result }
            });
        }

        private static string MakeError(object id, int code, string message)
        {
            return Json.Serialize(new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "error", new Dictionary<string, object> { { "code", code }, { "message", message } } }
            });
        }

        private static void RunStdioLoop()
        {
            Console.InputEncoding = new UTF8Encoding(false);
            Console.OutputEncoding = new UTF8Encoding(false);
            LogErr("Started in MCP stdio mode (UTF-8, STA COM). Waiting for JSON-RPC messages...");

            string line;
            while ((line = Console.In.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                bool isNotif;
                string resp = HandleJsonRpcLine(trimmed, out isNotif);
                if (!isNotif && resp != null)
                {
                    Console.Out.WriteLine(resp);
                    Console.Out.Flush();
                }
            }
        }

        private static void RunHttpServer(int port)
        {
            string prefix = "http://127.0.0.1:" + port + "/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            listener.Start();
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.WriteLine("======================================================");
            Console.WriteLine("  " + ServerName + "  " + Version + "  /  Streamable HTTP");
            Console.WriteLine("  MCP Endpoint : http://127.0.0.1:" + port + "/mcp");
            Console.WriteLine("  Health Check : http://127.0.0.1:" + port + "/health");
            Console.WriteLine("  仅供本机桌面客户端使用");
            Console.WriteLine("  按 Ctrl+C 停止服务");
            Console.WriteLine("======================================================");

            while (true)
            {
                HttpListenerContext ctx = listener.GetContext();
                ThreadPool.QueueUserWorkItem(_ => HandleHttpContext(ctx));
            }
        }

        private static void WriteHttpJson(HttpListenerResponse resp, int statusCode, string body)
        {
            resp.StatusCode = statusCode;
            resp.ContentType = "application/json; charset=utf-8";
            byte[] buf = Encoding.UTF8.GetBytes(body ?? "");
            resp.ContentLength64 = buf.Length;
            resp.OutputStream.Write(buf, 0, buf.Length);
            resp.OutputStream.Close();
        }

        private static void HandleHttpContext(HttpListenerContext ctx)
        {
            try
            {
                var req = ctx.Request;
                var resp = ctx.Response;
                string path = (req.Url.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();

                // Only local desktop clients. No cross-origin requests from browser pages.
                if (req.Headers["Origin"] != null || !req.IsLocal || req.Url.Host != "127.0.0.1")
                {
                    WriteHttpJson(resp, 403, MakeError(null, -32600, "Local desktop clients only"));
                    return;
                }
                if (req.HttpMethod == "OPTIONS")
                {
                    WriteHttpJson(resp, 204, "");
                    return;
                }

                if (req.HttpMethod == "GET" && (path == "" || path == "/health"))
                {
                    var info = new Dictionary<string, object>
                    {
                        { "status", "ok" },
                        { "server", ServerName },
                        { "version", Version },
                        { "mcp_endpoint", "/mcp" },
                        { "transport", "Streamable HTTP & stdio" },
                        { "read_only", ReadOnlyMode },
                        { "tools_count", Published.Count }
                    };
                    WriteHttpJson(resp, 200, JsonFormatter.Format(Json.Serialize(info)));
                    return;
                }

                if ((req.HttpMethod == "GET" || req.HttpMethod == "DELETE") && path == "/mcp")
                {
                    resp.Headers["Allow"] = "POST";
                    WriteHttpJson(resp, 405, "{\"error\":\"Use POST /mcp\"}");
                    return;
                }

                if (req.HttpMethod == "POST" && (path == "/mcp" || path == "" || path == "/message"))
                {
                    if (!string.Equals((req.ContentType ?? "").Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
                    {
                        WriteHttpJson(resp, 415, MakeError(null, -32600, "Use application/json"));
                        return;
                    }
                    if (req.ContentLength64 > 4194304)
                    {
                        WriteHttpJson(resp, 413, MakeError(null, -32600, "Request too large"));
                        return;
                    }
                    string body;
                    using (var sr = new StreamReader(req.InputStream, Encoding.UTF8))
                    {
                        char[] buffer = new char[8192];
                        var input = new StringBuilder();
                        int n;
                        while ((n = sr.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            if (input.Length + n > 4194304)
                            {
                                WriteHttpJson(resp, 413, MakeError(null, -32600, "Request too large"));
                                return;
                            }
                            input.Append(buffer, 0, n);
                        }
                        body = input.ToString().Trim();
                    }

                    if (string.IsNullOrEmpty(body))
                    {
                        WriteHttpJson(resp, 400, MakeError(null, -32700, "Empty body"));
                        return;
                    }

                    bool isNotif;
                    string rpcResp = HandleJsonRpcLine(body, out isNotif);
                    if (isNotif || rpcResp == null)
                    {
                        resp.StatusCode = 202;
                        resp.OutputStream.Close();
                        return;
                    }

                    WriteHttpJson(resp, 200, rpcResp);
                    return;
                }

                WriteHttpJson(resp, 404, "{\"error\":\"Use POST /mcp or GET /health\"}");
            }
            catch (Exception ex)
            {
                LogErr("HTTP error: " + ex.Message);
                try { WriteHttpJson(ctx.Response, 500, MakeError(null, -32603, ex.Message)); } catch { }
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            bool httpMode = false;
            bool allowScripts = false;
            string printConfig = null;
            int port = DefaultPort;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--http", StringComparison.OrdinalIgnoreCase)) httpMode = true;
                else if (args[i].Equals("--stdio", StringComparison.OrdinalIgnoreCase)) httpMode = false;
                else if (args[i].Equals("--read-only", StringComparison.OrdinalIgnoreCase)) ReadOnlyMode = true;
                else if (args[i].Equals("--print-config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    printConfig = args[++i].ToLowerInvariant();
                else if (args[i].Equals("--allow-scripts", StringComparison.OrdinalIgnoreCase)) allowScripts = true;
                else if (args[i].Equals("--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    int.TryParse(args[++i], out port);
                else if (args[i].Equals("--help", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine(ServerName + " " + Version + " [--stdio | --http --port " + DefaultPort + "] [--read-only] [--print-config codex|json]");
                    return 0;
                }
                else { LogErr("Unknown option. Use --help."); return 2; }
            }

            if (((httpMode || ReadOnlyMode) && allowScripts) || (httpMode && (port < 1 || port > 65535)))
            {
                LogErr("HTTP 模式须使用有效端口，HTTP 和只读模式都不能启用自定义脚本。");
                return 2;
            }
#if PARAMETRIC_MCP
            if (allowScripts) { LogErr("参数化服务不提供自定义脚本。"); return 2; }
#else
            CatiaMcpTools.AllowScripts = allowScripts;
#endif
            try
            {
                if (printConfig != null)
                {
                    Console.OutputEncoding = new UTF8Encoding(false);
                    bool specific = ServerName == "catia-parametric";
                    Console.WriteLine(ClientConfig.Format(specific, !specific, ReadOnlyMode, printConfig));
                    return 0;
                }
                RegisterTools();
                if (httpMode) RunHttpServer(port);
                else RunStdioLoop();
                return 0;
            }
            catch (Exception ex) { LogErr(ex.Message); return 1; }
        }
    }
}
