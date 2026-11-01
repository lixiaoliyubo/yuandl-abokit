// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Ssh.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services.Remote;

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
/// 由 <see cref="ParseBool(string, bool)"/> 解析（与 Hosts/Service 各域一致）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// SSH 会话服务（进程级单例，应用退出时统一关闭）
    /// </summary>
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
    /// <returns>成功时返回会话 ID 与指纹的 JSON；握手或认证失败返回 <c>Ssh&lt;Code&gt;</c> 失败信封。</returns>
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
            return result.Issue is null
                ? BridgeResult.OkJson(result)
                : FailSsh(result.Issue, result.Fingerprint);
        }
        catch (Exception ex)
        {
            return FailSsh(new SshSessionService.SshIssue("ConnectFailed", ex.Message));
        }
    }

    /// <summary>
    /// 打开交互式终端（PTY）。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <param name="columns">终端列数，非数字按 0 处理。</param>
    /// <param name="rows">终端行数，非数字按 0 处理。</param>
    /// <param name="terminalType">终端类型标识（如 <c>xterm-256color</c>）。</param>
    /// <returns>成功返回 <c>ok=true</c>；创建 PTY 失败返回 <c>Ssh&lt;Code&gt;</c> 失败信封。</returns>
    public string SshOpenShell(string sessionId, string columns, string rows, string terminalType)
    {
        _ = int.TryParse(columns, out int cols);
        _ = int.TryParse(rows, out int rowCount);
        SshSessionService.SshIssue? issue = SshServiceInstance.OpenShell(sessionId ?? "", cols, rowCount, terminalType ?? "");
        return issue is null
            ? BridgeResult.OkJson(new { ok = true })
            : FailSsh(issue);
    }

    /// <summary>
    /// 读取终端新输出（前端定时轮询）。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <returns>含新增输出 <c>data</c>（单次最多 64KB）与序号 <c>seq</c> 的 JSON。</returns>
    public string SshReadShell(string sessionId)
    {
        (string data, long seq) = SshServiceInstance.ReadShell(sessionId ?? "");
        return BridgeResult.OkJson(new { data, seq });
    }

    /// <summary>
    /// 向终端写入按键。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <param name="data">要写入终端的原始字符（含控制字符）。</param>
    /// <returns>成功返回 <c>ok=true</c>；会话不存在或写入失败返回失败信封。</returns>
    public string SshWriteShell(string sessionId, string data)
    {
        SshSessionService.SshIssue? issue = SshServiceInstance.WriteShell(sessionId ?? "", data ?? "");
        return issue is null
            ? BridgeResult.OkJson(new { ok = true })
            : FailSsh(issue);
    }

    /// <summary>
    /// 调整终端尺寸。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <param name="columns">终端列数，非数字按 0 处理。</param>
    /// <param name="rows">终端行数，非数字按 0 处理。</param>
    /// <returns>成功返回 <c>ok=true</c>；会话不存在或调整失败返回失败信封。</returns>
    public string SshResizeShell(string sessionId, string columns, string rows)
    {
        _ = int.TryParse(columns, out int cols);
        _ = int.TryParse(rows, out int rowsCount);
        SshSessionService.SshIssue? issue = SshServiceInstance.ResizeShell(sessionId ?? "", cols, rowsCount);
        return issue is null
            ? BridgeResult.OkJson(new { ok = true })
            : FailSsh(issue);
    }

    /// <summary>
    /// 列远端目录。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <param name="path">远端目录路径；空串表示会话默认目录。</param>
    /// <returns>含条目列表的 JSON；会话不存在或读取失败返回失败信封。</returns>
    public string SshList(string sessionId, string path)
    {
        SshSessionService.ListResult result = SshServiceInstance.List(sessionId ?? "", path ?? "");
        return result.Issue is null
            ? BridgeResult.OkJson(result)
            : FailSsh(result.Issue);
    }

    /// <summary>
    /// 下载远端文件到本地。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <param name="remotePath">远端文件路径。</param>
    /// <param name="localPath">本地保存路径（含文件名）。</param>
    /// <returns>含传输字节数与耗时的 JSON；传输失败返回失败信封。</returns>
    public string SshDownload(string sessionId, string remotePath, string localPath)
    {
        SshSessionService.TransferResult result =
            SshServiceInstance.Download(sessionId ?? "", remotePath ?? "", localPath ?? "");
        return result.Issue is null
            ? BridgeResult.OkJson(result)
            : FailSsh(result.Issue);
    }

    /// <summary>
    /// 上传本地文件到远端。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <param name="localPath">本地文件路径。</param>
    /// <param name="remotePath">远端目标路径（含文件名）。</param>
    /// <returns>含传输字节数与耗时的 JSON；传输失败返回失败信封。</returns>
    public string SshUpload(string sessionId, string localPath, string remotePath)
    {
        SshSessionService.TransferResult result =
            SshServiceInstance.Upload(sessionId ?? "", localPath ?? "", remotePath ?? "");
        return result.Issue is null
            ? BridgeResult.OkJson(result)
            : FailSsh(result.Issue);
    }

    /// <summary>
    /// 删除远端文件 / 空目录。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <param name="remotePath">远端目标路径。</param>
    /// <param name="isDirectory"><c>"true"</c> 表示按目录删除，否则按文件删除。</param>
    /// <returns>成功返回 <c>ok=true</c>；删除失败返回失败信封。</returns>
    public string SshDelete(string sessionId, string remotePath, string isDirectory)
    {
        SshSessionService.SshIssue? issue = SshServiceInstance.Delete(sessionId ?? "", remotePath ?? "", ParseBool(isDirectory));
        return issue is null
            ? BridgeResult.OkJson(new { ok = true })
            : FailSsh(issue);
    }

    /// <summary>
    /// 新建远端目录。
    /// </summary>
    /// <param name="sessionId">已连接会话的 ID。</param>
    /// <param name="remotePath">要创建的远端目录路径。</param>
    /// <returns>成功返回 <c>ok=true</c>；创建失败返回失败信封。</returns>
    public string SshMkdir(string sessionId, string remotePath)
    {
        SshSessionService.SshIssue? issue = SshServiceInstance.CreateDirectory(sessionId ?? "", remotePath ?? "");
        return issue is null
            ? BridgeResult.OkJson(new { ok = true })
            : FailSsh(issue);
    }

    /// <summary>
    /// 关闭单个会话。
    /// </summary>
    /// <param name="sessionId">要关闭的会话 ID；不存在时静默忽略。</param>
    /// <returns>固定返回 <c>ok=true</c> 的 JSON。</returns>
    public string SshDisconnect(string sessionId)
    {
        SshServiceInstance.Disconnect(sessionId ?? "");
        return BridgeResult.OkJson(new { ok = true });
    }

    /// <summary>
    /// 关闭全部会话（页面卸载时调用，避免连接泄漏）。
    /// </summary>
    /// <returns>固定返回 <c>ok=true</c> 的 JSON。</returns>
    public string SshDisconnectAll()
    {
        SshServiceInstance.DisconnectAll();
        return BridgeResult.OkJson(new { ok = true });
    }

    /// <summary>
    /// 当前所有活动会话摘要。
    /// </summary>
    /// <returns>含 <c>sessions</c> 数组的 JSON（每项为会话 ID、主机与状态）。</returns>
    public string SshSessions()
    {
        return BridgeResult.OkJson(new { sessions = SshServiceInstance.Describe() });
    }

    /// <summary>
    /// 把服务层失败转成桥接失败信封。
    /// </summary>
    /// <remarks>
    /// 宿主只回**稳定标识**（错误码 `Ssh&lt;Code&gt;` + 词条键 `pages.ssh.errors.&lt;camelCode&gt;`），
    /// 界面文案 100% 由前端词条渲染；<c>detail</c> 是底层异常原文（属数据，原样作参数透出）。
    /// 指纹相关失败额外带 <c>fingerprint</c>，供前端弹确认框（不再靠消息里埋标记）。
    /// </remarks>
    /// <param name="issue">服务层失败描述。</param>
    /// <param name="fingerprint">主机指纹（仅连接握手阶段有值）。</param>
    /// <returns>错误码为 <c>Ssh&lt;Code&gt;</c>、参数含 <c>msg</c> 与 <c>fingerprint</c> 的失败 JSON。</returns>
    private static string FailSsh(SshSessionService.SshIssue issue, string fingerprint = "")
    {
        string camel = $"{char.ToLowerInvariant(issue.Code[0])}{issue.Code[1..]}";
        return BridgeResult.FailJson(
            $"Ssh{issue.Code}",
            issue.Detail,
            $"pages.ssh.errors.{camel}",
            new { msg = issue.Detail, fingerprint });
    }
}
