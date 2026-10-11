using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ChatOracle;

/// <summary>被桩服务捕获到的一次请求（含原始请求体字节）。</summary>
/// <param name="Method">HTTP 方法。</param>
/// <param name="Path">路径（含查询串，如 <c>/v1/chat/completions</c>）。</param>
/// <param name="ContentType"><c>Content-Type</c> 头（无则空串）。</param>
/// <param name="Authorization"><c>Authorization</c> 头（无则空串）。</param>
/// <param name="UserAgent"><c>User-Agent</c> 头（无则空串）。</param>
/// <param name="Body">请求体原始字节 —— 逐字节比对的就是它。</param>
internal sealed record CapturedRequest(
    string Method,
    string Path,
    string ContentType,
    string Authorization,
    string UserAgent,
    byte[] Body);

/// <summary>桩服务要回的一份响应。</summary>
internal sealed class StubResponse
{
    /// <summary>状态码。</summary>
    public int Status { get; init; } = 200;

    /// <summary>原因短语。</summary>
    public string Reason { get; init; } = "OK";

    /// <summary><c>Content-Type</c>。</summary>
    public string ContentType { get; init; } = "application/json";

    /// <summary>响应分片；非 SSE 时会被拼成完整正文。</summary>
    public IReadOnlyList<string> Chunks { get; init; } = [];

    /// <summary>是否按 <c>text/event-stream</c> 逐片下发（不定长，靠关连接表示结束）。</summary>
    public bool Sse { get; init; }

    /// <summary>每片之间的间隔（毫秒）—— 让客户端真的经历"分多次读到"，而不是一次收完。</summary>
    public int FrameDelayMs { get; init; }

    /// <summary>一份普通 JSON 响应。</summary>
    /// <param name="status">状态码。</param>
    /// <param name="reason">原因短语。</param>
    /// <param name="body">正文。</param>
    public static StubResponse Json(int status, string reason, string body) =>
        new() { Status = status, Reason = reason, Chunks = [body] };

    /// <summary>一份 SSE 响应；<paramref name="frames"/> 的每一项都按"内容 + 换行"写出（故数据帧自带一个空行结尾）。</summary>
    /// <param name="frameDelayMs">片间隔。</param>
    /// <param name="frames">数据帧。</param>
    public static StubResponse EventStream(int frameDelayMs, params string[] frames) =>
        new()
        {
            Sse = true,
            ContentType = "text/event-stream",
            FrameDelayMs = frameDelayMs,
            Chunks = frames,
        };
}

/// <summary>
/// 本地 HTTP 桩服务（裸 <see cref="TcpListener"/>，不走 HTTP.SYS）。
/// </summary>
/// <remarks>
/// <para>
/// 用裸 TCP 而不是 <c>HttpListener</c> 有两个具体原因：
/// <list type="number">
///   <item><c>HttpListener</c> 要占 URL ACL（非管理员时前缀受限），裸 TCP 绑 127.0.0.1 随机端口即可；</item>
///   <item>SSE 需要"写一片、立刻 flush、再隔一会儿写下一片"，自己写 socket 才能精确控制分片。</item>
/// </list>
/// </para>
/// <para>只支持 <c>Content-Length</c> 请求体（.NET 的 <c>HttpClient</c> 默认就这么发），够用。</para>
/// </remarks>
internal sealed class StubServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Func<CapturedRequest, StubResponse> _route;
    private readonly List<CapturedRequest> _requests = [];
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;

    public StubServer(Func<CapturedRequest, StubResponse> route)
    {
        _route = route;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>实际监听的端口（由系统分配）。</summary>
    public int Port { get; }

    /// <summary>供客户端使用的基地址（带 <c>/v1/</c>，与真实平台同形）。</summary>
    public string BaseUrl => $"http://127.0.0.1:{Port}/v1/";

    /// <summary>已捕获的请求（按到达顺序）。</summary>
    public IReadOnlyList<CapturedRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>丢弃已捕获的请求（逐场景复用同一个桩实例）。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _requests.Clear();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            _acceptLoop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // 收尾时中断等待，正常
        }

        _cts.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        try
        {
            using (client)
            using (NetworkStream stream = client.GetStream())
            {
                CapturedRequest? request = await ReadRequestAsync(stream);
                if (request is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _requests.Add(request);
                }

                await WriteResponseAsync(stream, _route(request));
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[stub] {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>读一条请求：逐字节读到空行结束，再按 <c>Content-Length</c> 读正文。</summary>
    private static async Task<CapturedRequest?> ReadRequestAsync(NetworkStream stream)
    {
        var head = new List<byte>(1024);
        byte[] one = new byte[1];
        int state = 0;
        while (state < 4)
        {
            int read = await stream.ReadAsync(one);
            if (read == 0)
            {
                return null;
            }

            byte value = one[0];
            state = (state, value) switch
            {
                (0 or 2, (byte)'\r') => state + 1,
                (1 or 3, (byte)'\n') => state + 1,
                _ => 0,
            };
            head.Add(value);

            if (head.Count > 64 * 1024)
            {
                return null;
            }
        }

        string[] lines = Encoding.ASCII.GetString([.. head]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        string[] requestLine = lines[0].Split(' ');
        string method = requestLine[0];
        string path = requestLine[1];

        string authorization = string.Empty;
        string userAgent = string.Empty;
        string contentType = string.Empty;
        int contentLength = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            string name = lines[i][..colon].Trim();
            string value = lines[i][(colon + 1)..].Trim();
            if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            {
                authorization = value;
            }
            else if (name.Equals("User-Agent", StringComparison.OrdinalIgnoreCase))
            {
                userAgent = value;
            }
            else if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                contentType = value;
            }
            else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                int.TryParse(value, out contentLength);
            }
        }

        byte[] body = [];
        if (contentLength > 0)
        {
            body = new byte[contentLength];
            int offset = 0;
            while (offset < contentLength)
            {
                int read = await stream.ReadAsync(body.AsMemory(offset, contentLength - offset));
                if (read == 0)
                {
                    break;
                }

                offset += read;
            }
        }

        return new CapturedRequest(method, path, contentType, authorization, userAgent, body);
    }

    private static async Task WriteResponseAsync(NetworkStream stream, StubResponse response)
    {
        var head = new StringBuilder();
        head.Append($"HTTP/1.1 {response.Status} {response.Reason}\r\n");
        head.Append($"Content-Type: {response.ContentType}\r\n");
        head.Append("Cache-Control: no-cache\r\n");

        if (!response.Sse)
        {
            // 普通响应：先算出长度，客户端读满即止
            byte[] payload = Encoding.UTF8.GetBytes(string.Concat(response.Chunks));
            head.Append($"Content-Length: {payload.Length}\r\n");
            head.Append("Connection: close\r\n\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
            await stream.WriteAsync(payload);
            await stream.FlushAsync();
            return;
        }

        // SSE：不写 Content-Length，靠"关连接"表示流结束（curl / HttpClient 都按这个来）
        head.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
        foreach (string chunk in response.Chunks)
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes(chunk + "\n"));
            await stream.FlushAsync();
            if (response.FrameDelayMs > 0)
            {
                await Task.Delay(response.FrameDelayMs);
            }
        }
    }
}
