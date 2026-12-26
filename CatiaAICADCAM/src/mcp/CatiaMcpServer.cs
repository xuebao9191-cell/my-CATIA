using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CatiaAICADCAM.Mcp
{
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
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private static readonly StaDispatcher Sta = new StaDispatcher();
        private static readonly string SessionId = Guid.NewGuid().ToString("N");

        private static void LogErr(string msg)
        {
            try { Console.Error.WriteLine("[catia-v5-mcp] " + msg); } catch { }
        }

        private static string HandleJsonRpcLine(string rawJson, out bool isNotification)
        {
            isNotification = false;
            object id = null;
            try
            {
                var req = Json.Deserialize<Dictionary<string, object>>(rawJson);
                if (req == null) return MakeError(null, -32700, "Invalid JSON");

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
                    string clientVer = "2025-03-26";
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
                        { "serverInfo", new Dictionary<string, object> { { "name", "catia-v5-mcp" }, { "version", "2.1.0" } } },
                        { "instructions", "用于直接操控本地 CATIA V5（V5R19~V5-6R2024）进行参数化 3D 建模、离线文字/图片/DXF 转 3D、体积测量、STEP/STL 导出，以及按需生成 .CATProcess 加工工艺与 Fanuc/广数 GSK G 代码。默认纯建模请优先使用 catia_build_part 或 catia_build_from_text（不生成刀路）。" }
                    };
                    return MakeResult(id, result);
                }

                if (method == "ping")
                    return MakeResult(id, new Dictionary<string, object>());

                if (method == "tools/list")
                {
                    return MakeResult(id, new Dictionary<string, object>
                    {
                        { "tools", CatiaMcpTools.GetToolDefinitions() }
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
                    if (toolArgs == null) toolArgs = new Dictionary<string, object>();

                    try
                    {
                        LogErr("Calling tool: " + toolName);
                        string outputText = Sta.Invoke(() => CatiaMcpTools.ExecuteTool(toolName, toolArgs));
                        return MakeResult(id, new Dictionary<string, object>
                        {
                            { "content", new object[] { new Dictionary<string, object> { { "type", "text" }, { "text", outputText } } } },
                            { "isError", false }
                        });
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
            Console.WriteLine("  CATIA V5 MCP Server (Streamable HTTP 2025-03-26)");
            Console.WriteLine("  MCP Endpoint : http://127.0.0.1:" + port + "/mcp");
            Console.WriteLine("  Health Check : http://127.0.0.1:" + port + "/health");
            Console.WriteLine("  支持客户端   : Antigravity / Cursor / Cherry Studio /");
            Console.WriteLine("                 Claude / Gemini / GPT / 豆包 / DeepSeek");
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
            resp.Headers["Access-Control-Allow-Origin"] = "*";
            resp.Headers["Access-Control-Allow-Headers"] = "Content-Type, Accept, Mcp-Session-Id, Authorization";
            resp.Headers["Access-Control-Allow-Methods"] = "GET, POST, DELETE, OPTIONS";
            resp.Headers["Mcp-Session-Id"] = SessionId;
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
                        { "server", "catia-v5-mcp" },
                        { "version", "2.1.0" },
                        { "mcp_endpoint", "/mcp" },
                        { "transport", "Streamable HTTP (MCP 2025-03-26) & stdio" },
                        { "tools_count", CatiaMcpTools.GetToolDefinitions().Count }
                    };
                    WriteHttpJson(resp, 200, JsonFormatter.Format(Json.Serialize(info)));
                    return;
                }

                if (req.HttpMethod == "DELETE" && path == "/mcp")
                {
                    WriteHttpJson(resp, 200, "{\"ok\":true}");
                    return;
                }

                if (req.HttpMethod == "POST" && (path == "/mcp" || path == "" || path == "/message"))
                {
                    string body;
                    using (var sr = new StreamReader(req.InputStream, Encoding.UTF8))
                        body = sr.ReadToEnd().Trim();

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
                        resp.Headers["Access-Control-Allow-Origin"] = "*";
                        resp.Headers["Mcp-Session-Id"] = SessionId;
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
            int port = 8765;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--http", StringComparison.OrdinalIgnoreCase)) httpMode = true;
                else if (args[i].Equals("--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    int.TryParse(args[++i], out port);
            }

            if (httpMode)
                RunHttpServer(port);
            else
                RunStdioLoop();
            return 0;
        }
    }
}
