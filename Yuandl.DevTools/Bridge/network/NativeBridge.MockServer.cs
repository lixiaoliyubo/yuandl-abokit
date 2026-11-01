// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.MockServer.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——HTTP Mock Server（本机回环假接口）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用 HttpListener</b>：它绑任何前缀都要 <c>netsh http add urlacl</c>
/// 授权（非管理员直接 AccessDenied），用户体验差。改用
/// <see cref="TcpListener"/> 只绑 <c>127.0.0.1</c> 回环——普通用户可绑，
/// 手工解析请求行 + 头，按规则回一个最小 HTTP/1.1 响应，Mock 场景完全够用。
/// </para>
/// <para>
/// <b>匹配规则</b>：方法相同且路径前缀匹配（最长前缀优先），未命中回 404。
/// 支持 <c>{delayMs}</c> 延迟、自定义响应头、状态码与任意文本响应体。
/// </para>
/// <para>
/// <b>日志</b>：宿主内环形缓冲最近 200 条，前端轮询 <see cref="MockServerLogs"/> 拉取。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 保护 <c>_mock</c> 的启停与读取的锁对象。
    /// </summary>
    private static readonly object MockGate = new();

    /// <summary>
    /// 当前运行的 Mock 实例；null 表示未启动。
    /// </summary>
    private static MockState? _mock;

    /// <summary>
    /// 一次 Mock 运行期内的全部状态（监听器、规则、日志）。
    /// </summary>
    private sealed class MockState
    {
        /// <summary>
        /// 实际绑定的回环端口（取 0 启动时为系统分配的端口）。
        /// </summary>
        public required int Port { get; init; }

        /// <summary>
        /// 启动时下发的匹配规则集。
        /// </summary>
        public required MockRule[] Rules { get; init; }

        /// <summary>
        /// 已启动的 TCP 监听器。
        /// </summary>
        public required TcpListener Listener { get; init; }

        /// <summary>
        /// 用于停止接收循环的取消源。
        /// </summary>
        public CancellationTokenSource Cts { get; } = new();

        /// <summary>
        /// 最近的请求日志（环形保留 200 条，索引 0 为最新）。
        /// </summary>
        public required List<string> Logs { get; init; }
    }

    /// <summary>
    /// 单条 Mock 匹配规则。
    /// </summary>
    private sealed class MockRule
    {
        /// <summary>
        /// HTTP 方法，大小写不敏感。
        /// </summary>
        public string Method { get; init; } = "GET";

        /// <summary>
        /// 路径前缀（最长前缀优先匹配）。
        /// </summary>
        public string Path { get; init; } = "/";

        /// <summary>
        /// 命中后返回的 HTTP 状态码。
        /// </summary>
        public int StatusCode { get; init; } = 200;

        /// <summary>
        /// 响应前的人为延迟，单位毫秒（上层钳制在 60000 以内）。
        /// </summary>
        public int DelayMs { get; init; }

        /// <summary>
        /// 响应体文本，按 UTF-8 原样回写。
        /// </summary>
        public string Body { get; init; } = "{}";

        /// <summary>
        /// 额外响应头，键为头名。
        /// </summary>
        public Dictionary<string, string> Headers { get; init; } = new();
    }

    /// <summary>
    /// 启动 Mock 服务（已在运行则先停旧的，单实例替换语义）。
    /// </summary>
    /// <param name="rulesJson">[{ method, path, statusCode, delayMs, body, headers:{} }]</param>
    /// <returns>桥接 JSON：成功为 <c>{ running, port, ruleCount }</c>，解析失败为 <c>InvalidParams</c>，端口占用为 <c>PortInUse</c>。</returns>
    public Task<string> MockServerStart(string rulesJson)
    {
        MockRule[] rules;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rulesJson);
            var list = new List<MockRule>();
            foreach (JsonElement el in doc.RootElement.EnumerateArray())
            {
                var headers = new Dictionary<string, string>();
                if (el.TryGetProperty("headers", out JsonElement h) && h.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty hp in h.EnumerateObject())
                    {
                        headers[hp.Name] = hp.Value.GetString() ?? "";
                    }
                }
                list.Add(new MockRule
                {
                    Method = (el.TryGetProperty("method", out JsonElement m) ? m.GetString() : "GET") ?? "GET",
                    Path = (el.TryGetProperty("path", out JsonElement p) ? p.GetString() : "/") ?? "/",
                    StatusCode = el.TryGetProperty("statusCode", out JsonElement sc) && sc.TryGetInt32(out int code) ? code : 200,
                    DelayMs = el.TryGetProperty("delayMs", out JsonElement d) && d.TryGetInt32(out int delay) ? delay : 0,
                    Body = (el.TryGetProperty("body", out JsonElement b) ? b.GetString() : "{}") ?? "{}",
                    Headers = headers,
                });
            }
            rules = list.ToArray();
        }
        catch (Exception)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        lock (MockGate)
        {
            StopLocked();
            // 端口取 0 = 随机可用端口；此处取规则里没有的固定值由前端传 port 参数
            int port = rules.Length > 0 ? 0 : 0;
            if (!int.TryParse(_mockPortHint, out port) || port is < 1 or > 65535)
            {
                port = 0;
            }
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Start();
            }
            catch (Exception)
            {
                return Task.FromResult(BridgeResult.FailJson("PortInUse", string.Empty, "pages.host.errors.PortInUse"));
            }

            int bound = ((IPEndPoint)listener.LocalEndpoint).Port;
            var state = new MockState
            {
                Port = bound,
                Rules = rules,
                Listener = listener,
                Logs = new List<string>(),
            };
            _mock = state;
            _ = Task.Run(() => AcceptLoop(state));
            return Task.FromResult(BridgeResult.OkJson(new { running = true, port = bound, ruleCount = rules.Length }));
        }
    }

    /// <summary>
    /// 前端传入的期望端口（Start 前设置；0 = 随机）。
    /// </summary>
    private string _mockPortHint = "0";

    /// <summary>
    /// 带端口号的启动（供前端指定固定端口）。
    /// </summary>
    /// <param name="rulesJson">规则数组 JSON，格式同 <see cref="MockServerStart"/>。</param>
    /// <param name="port">期望端口（字符串），1~65535；非法或为 <c>0</c> 时随机分配。</param>
    /// <returns>同 <see cref="MockServerStart"/> 的桥接 JSON。</returns>
    public Task<string> MockServerStart2(string rulesJson, string port)
    {
        _mockPortHint = port ?? "0";
        return MockServerStart(rulesJson);
    }

    /// <summary>
    /// 停止 Mock 服务。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ running: false, wasRunning }</c>，<c>wasRunning</c> 表示停止前是否在运行。</returns>
    public Task<string> MockServerStop()
    {
        lock (MockGate)
        {
            bool was = _mock is not null;
            StopLocked();
            return Task.FromResult(BridgeResult.OkJson(new { running = false, wasRunning = was }));
        }
    }

    /// <summary>
    /// 在已持有 <see cref="MockGate"/> 的前提下停止监听并清空当前实例。
    /// </summary>
    private static void StopLocked()
    {
        if (_mock is null) return;
        try
        {
            _mock.Cts.Cancel();
            _mock.Listener.Stop();
        }
        catch
        {
            /* 已停止 */
        }
        _mock = null;
    }

    /// <summary>
    /// 查询状态（前端进入页面时恢复用）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ running, port, ruleCount }</c>；未运行时 <c>port</c> 为 0。</returns>
    public Task<string> MockServerStatus()
    {
        lock (MockGate)
        {
            return Task.FromResult(BridgeResult.OkJson(new
            {
                running = _mock is not null,
                port = _mock?.Port ?? 0,
                ruleCount = _mock?.Rules.Length ?? 0,
            }));
        }
    }

    /// <summary>
    /// 拉取最近日志（前端轮询）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ logs }</c>，最多 200 条、索引 0 为最新。</returns>
    public Task<string> MockServerLogs()
    {
        lock (MockGate)
        {
            if (_mock is null)
            {
                return Task.FromResult(BridgeResult.OkJson(new { logs = Array.Empty<string>() }));
            }
            var logs = _mock.Logs.ToArray();
            return Task.FromResult(BridgeResult.OkJson(new { logs }));
        }
    }

    /// <summary>
    /// 接收循环：每来一个连接就丢给 <see cref="HandleClient"/> 并发处理，直到监听器被停。
    /// </summary>
    /// <param name="state">本次运行的 Mock 状态。</param>
    private static async Task AcceptLoop(MockState state)
    {
        while (!state.Cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await state.Listener.AcceptTcpClientAsync(state.Cts.Token);
            }
            catch
            {
                return; // Listener 已停
            }
            _ = Task.Run(() => HandleClient(state, client));
        }
    }

    /// <summary>
    /// 处理单个连接：读请求行，按规则匹配后回写响应（不消费请求体）。
    /// </summary>
    /// <param name="state">本次运行的 Mock 状态。</param>
    /// <param name="client">已接受的客户端连接，方法结束时会释放。</param>
    private static async Task HandleClient(MockState state, TcpClient client)
    {
        try
        {
            using NetworkStream stream = client.GetStream();
            stream.ReadTimeout = 5000;

            // 读请求行与头（只支持标准小请求；Body 直接丢弃——Mock 不消费）
            var requestLine = await ReadLineAsync(stream);
            if (string.IsNullOrEmpty(requestLine))
            {
                return;
            }
            string[] parts = requestLine.Split(' ');
            string method = parts.Length > 0 ? parts[0] : "";
            string rawPath = parts.Length > 1 ? parts[1] : "/";
            // 丢弃剩余头
            while (true)
            {
                string line = await ReadLineAsync(stream);
                if (string.IsNullOrEmpty(line)) break;
            }

            string pathOnly = rawPath.Split('?')[0];
            MockRule? rule = state.Rules
                .Where(r => string.Equals(r.Method, method, StringComparison.OrdinalIgnoreCase) &&
                            (pathOnly == r.Path || pathOnly.StartsWith(r.Path)))
                .OrderByDescending(r => r.Path.Length)
                .FirstOrDefault();

            string log = $"{DateTime.Now:HH:mm:ss.fff} {method} {rawPath} → " +
                         (rule is null ? "404 (no match)" : $"{rule.StatusCode} ({rule.DelayMs}ms)");
            lock (state.Logs)
            {
                state.Logs.Insert(0, log);
                if (state.Logs.Count > 200) state.Logs.RemoveAt(state.Logs.Count);
            }

            if (rule is null)
            {
                await WriteResponse(stream, 404, "text/plain; charset=utf-8",
                    "Mock: no matching rule", new Dictionary<string, string>(), 0);
                return;
            }

            if (rule.DelayMs > 0)
            {
                await Task.Delay(Math.Min(rule.DelayMs, 60_000));
            }
            await WriteResponse(stream, rule.StatusCode, "application/json; charset=utf-8", rule.Body, rule.Headers, rule.DelayMs);
        }
        catch
        {
            // 客户端断开等IO异常一律吞掉
        }
        finally
        {
            client.Dispose();
        }
    }

    /// <summary>
    /// 按最小 HTTP/1.1 格式回写一个响应（<c>Connection: close</c>，写完即关闭）。
    /// </summary>
    /// <param name="stream">客户端网络流。</param>
    /// <param name="statusCode">HTTP 状态码。</param>
    /// <param name="contentType">Content-Type 头的值。</param>
    /// <param name="body">响应体文本，按 UTF-8 编码。</param>
    /// <param name="extraHeaders">额外响应头，键为头名。</param>
    /// <param name="delayMs">仅回写到 <c>X-Mock-Delay-Ms</c> 头用于诊断，不影响实际延迟。</param>
    private static async Task WriteResponse(
        NetworkStream stream, int statusCode, string contentType, string body,
        Dictionary<string, string> extraHeaders, int delayMs)
    {
        string statusText = statusCode switch
        {
            200 => "OK", 201 => "Created", 204 => "No Content", 400 => "Bad Request",
            401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 429 => "Too Many Requests",
            500 => "Internal Server Error", 502 => "Bad Gateway", 503 => "Service Unavailable",
            _ => "Status",
        };
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(statusCode).Append(' ').Append(statusText).Append("\r\n");
        sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
        sb.Append("Content-Length: ").Append(bodyBytes.Length).Append("\r\n");
        sb.Append("Connection: close\r\n");
        sb.Append("X-Mock-Delay-Ms: ").Append(delayMs).Append("\r\n");
        foreach ((string key, string value) in extraHeaders)
        {
            sb.Append(key).Append(": ").Append(value).Append("\r\n");
        }
        sb.Append("\r\n");
        byte[] head = Encoding.UTF8.GetBytes(sb.ToString());
        await stream.WriteAsync(head);
        await stream.WriteAsync(bodyBytes);
        await stream.FlushAsync();
    }

    /// <summary>
    /// 逐字节读到换行为止，得到一行请求行或头文本。
    /// </summary>
    /// <param name="stream">客户端网络流。</param>
    /// <returns>去掉首尾 <c>\r\n</c> 的一行文本；空行或超 8192 字符时返回已读内容。</returns>
    private static async Task<string> ReadLineAsync(NetworkStream stream)
    {
        var sb = new StringBuilder();
        var buf = new byte[1];
        while (sb.Length < 8192)
        {
            int n = await stream.ReadAsync(buf.AsMemory(0, 1));
            if (n == 0) return sb.Length > 0 ? sb.ToString() : "";
            char c = (char)buf[0];
            if (c == '\n') break;
            if (c != '\r') sb.Append(c);
        }
        return sb.ToString();
    }
}
