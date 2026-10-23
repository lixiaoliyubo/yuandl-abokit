using Yuandl.DevTools.Services.Remote;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— SSH / SFTP 客户端（SshView 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：SSH 是裸 TCP + 加密握手，浏览器无法直连；xterm.js 只做渲染，
/// 字节流必须由宿主维持（见 <see cref="SshSessionService"/>）。
/// </para>
/// <para>
/// <b>为什么终端用轮询而不是事件推送</b>：xterm 渲染是逐帧的，
/// 500ms 批量拉一次（最多 64KB）比每字节推一条 web message 少几十倍开销，
/// 且前端重连不丢中间数据。
/// </para>
/// <para>
/// <b>桥接参数一律字符串</b>：宿主对象只接受字符串数组，布尔量用 <c>"true"/"false"</c>，
/// 由 <see cref="ParseBool"/> 解析（与 Hosts/Service 各域一致）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>SSH 会话服务（进程级单例，应用退出时统一关闭）</summary>
    private static readonly SshSessionService SshServiceInstance = new();

    /// <summary>
    /// 建立 SSH 连接。
    /// </summary>
    /// <param name="host">主机名或 IP</param>
    /// <param name="port">端口（空或 0 用 22）</param>
    /// <param name="user">用户名</param>
    /// <param name="password">密码（与私钥二选一，都填则两种认证方式都尝试）</param>
    /// <param name="privateKeyPath">私钥文件绝对路径（空=不用）</param>
    /// <param name="passphrase">私钥口令（空=无口令）</param>
    /// <param name="trustNewHost">是否信任首次见到的主机指纹</param>
    /// <param name="forceTrust">是否覆盖已变化的指纹（用户在"仍然连接"里确认过）</param>
    public string SshConnect(
        string host,
        string port,
        string user,
        string password,
        string privateKeyPath,
        string passphrase,
        string trustNewHost,
        string forceTrust)
    {
        _ = int.TryParse(port, out int portNumber);
        if (portNumber <= 0)
        {
            portNumber = 22;
        }
        try
        {
            SshSessionService.ConnectOptions options = new(
                host ?? "",
                portNumber,
                user ?? "",
                password ?? "",
                privateKeyPath ?? "",
                passphrase ?? "",
                ParseBool(trustNewHost));
            SshSessionService.ConnectResult result = SshServiceInstance.Connect(options, ParseBool(forceTrust));
            return string.IsNullOrEmpty(result.Error)
                ? BridgeResult.OkJson(result)
                : BridgeResult.FailJson("SshConnectFailed", result.Error);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("SshConnectFailed", ex.Message);
        }
    }

    /// <summary>打开交互式终端（PTY）。空字符串表示成功。</summary>
    public string SshOpenShell(string sessionId, string columns, string rows, string terminalType)
    {
        _ = int.TryParse(columns, out int cols);
        _ = int.TryParse(rows, out int rowCount);
        string error = SshServiceInstance.OpenShell(sessionId ?? "", cols, rowCount, terminalType ?? "");
        return string.IsNullOrEmpty(error)
            ? BridgeResult.OkJson(new { ok = true, error = "" })
            : BridgeResult.FailJson("SshShellFailed", error);
    }

    /// <summary>读取终端新输出（前端定时轮询）。</summary>
    public string SshReadShell(string sessionId)
    {
        (string data, long seq) = SshServiceInstance.ReadShell(sessionId ?? "");
        return BridgeResult.OkJson(new { data, seq });
    }

    /// <summary>向终端写入按键。</summary>
    public string SshWriteShell(string sessionId, string data)
    {
        string error = SshServiceInstance.WriteShell(sessionId ?? "", data ?? "");
        return string.IsNullOrEmpty(error)
            ? BridgeResult.OkJson(new { ok = true })
            : BridgeResult.FailJson("SshWriteFailed", error);
    }

    /// <summary>调整终端尺寸。</summary>
    public string SshResizeShell(string sessionId, string columns, string rows)
    {
        _ = int.TryParse(columns, out int cols);
        _ = int.TryParse(rows, out int rowsCount);
        string error = SshServiceInstance.ResizeShell(sessionId ?? "", cols, rowsCount);
        return string.IsNullOrEmpty(error)
            ? BridgeResult.OkJson(new { ok = true })
            : BridgeResult.FailJson("SshResizeFailed", error);
    }

    /// <summary>列远端目录。</summary>
    public string SshList(string sessionId, string path)
    {
        SshSessionService.ListResult result = SshServiceInstance.List(sessionId ?? "", path ?? "");
        return string.IsNullOrEmpty(result.Error)
            ? BridgeResult.OkJson(result)
            : BridgeResult.FailJson("SshListFailed", result.Error);
    }

    /// <summary>下载远端文件到本地。</summary>
    public string SshDownload(string sessionId, string remotePath, string localPath)
    {
        SshSessionService.TransferResult result =
            SshServiceInstance.Download(sessionId ?? "", remotePath ?? "", localPath ?? "");
        return string.IsNullOrEmpty(result.Error)
            ? BridgeResult.OkJson(result)
            : BridgeResult.FailJson("SshDownloadFailed", result.Error);
    }

    /// <summary>上传本地文件到远端。</summary>
    public string SshUpload(string sessionId, string localPath, string remotePath)
    {
        SshSessionService.TransferResult result =
            SshServiceInstance.Upload(sessionId ?? "", localPath ?? "", remotePath ?? "");
        return string.IsNullOrEmpty(result.Error)
            ? BridgeResult.OkJson(result)
            : BridgeResult.FailJson("SshUploadFailed", result.Error);
    }

    /// <summary>删除远端文件 / 空目录。</summary>
    public string SshDelete(string sessionId, string remotePath, string isDirectory)
    {
        string error = SshServiceInstance.Delete(sessionId ?? "", remotePath ?? "", ParseBool(isDirectory));
        return string.IsNullOrEmpty(error)
            ? BridgeResult.OkJson(new { ok = true })
            : BridgeResult.FailJson("SshDeleteFailed", error);
    }

    /// <summary>新建远端目录。</summary>
    public string SshMkdir(string sessionId, string remotePath)
    {
        string error = SshServiceInstance.CreateDirectory(sessionId ?? "", remotePath ?? "");
        return string.IsNullOrEmpty(error)
            ? BridgeResult.OkJson(new { ok = true })
            : BridgeResult.FailJson("SshMkdirFailed", error);
    }

    /// <summary>关闭单个会话。</summary>
    public string SshDisconnect(string sessionId)
    {
        SshServiceInstance.Disconnect(sessionId ?? "");
        return BridgeResult.OkJson(new { ok = true });
    }

    /// <summary>关闭全部会话（页面卸载时调用，避免连接泄漏）。</summary>
    public string SshDisconnectAll()
    {
        SshServiceInstance.DisconnectAll();
        return BridgeResult.OkJson(new { ok = true });
    }

    /// <summary>当前所有活动会话摘要。</summary>
    public string SshSessions()
    {
        return BridgeResult.OkJson(new { sessions = SshServiceInstance.Describe() });
    }
}
