// 【模块】Yuandl.Services/Remote/SshSessionService.cs
// 【前端入口】经宿主桥接 NativeBridge.Ssh 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Yuandl.Services.Remote;

/// <summary>
/// SSH / SFTP 会话服务。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：SSH 是裸 TCP + 加密握手，浏览器无法发起；xterm.js 只负责渲染，
/// 真正的字节流必须由宿主维持。
/// </para>
/// <para>
/// <b>会话模型</b>：一个会话 = 一条 <see cref="SshClient"/> 连接。
/// 终端复用它的 <see cref="ShellStream"/>；SFTP 另开一条 <see cref="SftpClient"/>（复用同一套凭据）。
/// 两者分开是因为 SSH.NET 的 sftp 子系统与 shell 通道不能共用一个 client 实例上的流。
/// </para>
/// <para>
/// <b>主机指纹</b>：首次连接记录 SHA-256 指纹到本地 known_hosts 文件；
/// 之后若指纹变化则拒绝连接（防中间人）。用户可显式"信任新指纹"覆盖。
/// </para>
/// <para>
/// <b>密码存储</b>：默认不保存密码，只保存主机/端口/用户名与认证方式。
/// 勾选"记住密码"时用 DPAPI（<see cref="System.Security.Cryptography.ProtectedData"/>）
/// 以当前用户身份加密后落盘 —— 换用户或换机器都解不开。
/// </para>
/// </remarks>
public sealed class SshSessionService : IDisposable
{
    /// <summary>
    /// known_hosts 文件（Base64 指纹，每行 <c>host:port sha256</c>）
    /// </summary>
    private static readonly string KnownHostsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools",
        "ssh_known_hosts.txt");

    /// <summary>
    /// 活动会话表（sessionId → 会话）
    /// </summary>
    private readonly ConcurrentDictionary<string, Session> _sessions = new();

    /// <summary>
    /// 连接参数
    /// </summary>
    public sealed record ConnectOptions(
        string Host,
        int Port,
        string User,
        string Password,
        string PrivateKeyPath,
        string Passphrase,
        bool TrustNewHost);

    /// <summary>
    /// SSH 操作失败：**稳定标识** + 可选底层原文。
    /// </summary>
    /// <remarks>
    /// 🔴 失败文案 100% 归前端词条（`pages.ssh.errors.*`），宿主只说"发生了什么"；
    /// <paramref name="Detail"/> 只在底层抛异常时带原文，属数据、原样透出。
    /// </remarks>
    /// <param name="Code">稳定标识（桥接层拼成错误码与词条键）。</param>
    /// <param name="Detail">底层异常原文（可为空）。</param>
    public sealed record SshIssue(string Code, string Detail = "");

    /// <summary>
    /// 连接结果
    /// </summary>
    public sealed record ConnectResult(
        string SessionId,
        string Host,
        int Port,
        string User,
        string ServerVersion,
        string Fingerprint,
        bool HostKnown,
        SshIssue? Issue = null);

    /// <summary>
    /// 一个远端目录项
    /// </summary>
    public sealed record RemoteEntry(
        string Name,
        string FullPath,
        bool IsDirectory,
        bool IsSymlink,
        long Size,
        string SizeText,
        string Modified,
        string Permissions);

    /// <summary>
    /// 目录列表结果
    /// </summary>
    /// <param name="Path">目录路径；成功时为解析后的绝对路径，失败时为请求原值。</param>
    /// <param name="Entries">目录项清单（目录在前、同类按名称升序）；失败时为空列表。</param>
    /// <param name="Issue">失败明细；成功时为 <see langword="null"/>。</param>
    public sealed record ListResult(string Path, List<RemoteEntry> Entries, SshIssue? Issue = null);

    /// <summary>
    /// 传输结果
    /// </summary>
    public sealed record TransferResult(
        string LocalPath,
        string RemotePath,
        long Bytes,
        bool Upload,
        long ElapsedMs,
        SshIssue? Issue = null);

    /// <summary>
    /// 单个会话
    /// </summary>
    private sealed class Session : IDisposable
    {
        /// <summary>
        /// 底层 SSH 客户端连接。
        /// </summary>
        public SshClient Client { get; init; } = null!;

        /// <summary>
        /// 交互式 shell 通道；未打开时为 <c>null</c>。
        /// </summary>
        public ShellStream? Shell { get; set; }

        /// <summary>
        /// SFTP 通道；未按需打开时为 <c>null</c>。
        /// </summary>
        public SftpClient? Sftp { get; set; }

        /// <summary>
        /// 远端主机名或 IP。
        /// </summary>
        public string Host { get; init; } = "";

        /// <summary>
        /// 远端 SSH 端口，默认 22。
        /// </summary>
        public int Port { get; init; }

        /// <summary>
        /// 登录用户名。
        /// </summary>
        public string User { get; init; } = "";

        /// <summary>
        /// 已读输出的回滚缓冲，用于会话内回看。
        /// </summary>
        public StringBuilder Scrollback { get; } = new();

        /// <summary>
        /// 串行化 shell 写入的锁对象，避免并发写导致字节交错。
        /// </summary>
        public object WriteLock { get; } = new();

        /// <summary>
        /// 最近一次读取输出的序号，供前端判断是否有新数据。
        /// </summary>
        public long LastSeq { get; set; }

        /// <summary>
        /// 依次释放 shell、SFTP 与 SSH 连接，关闭期异常被吞掉。
        /// </summary>
        public void Dispose()
        {
            try { Shell?.Dispose(); } catch { /* 关闭期异常无需上报 */ }
            try { Sftp?.Dispose(); } catch { /* 同上 */ }
            try { Client.Dispose(); } catch { /* 同上 */ }
        }
    }

    /// <summary>
    /// 活动会话数（供页面判断是否需要清理）。
    /// </summary>
    public int ActiveCount => _sessions.Count;

    /// <summary>
    /// 建立连接。
    /// </summary>
    /// <param name="options">连接参数（私有密钥优先于密码）</param>
    /// <param name="forceTrust">true 时忽略指纹变化（用户在弹窗里点了"仍然连接"）</param>
    /// <returns>连接结果；失败时 <c>SessionId</c> 为空字符串且 <c>Issue</c> 非空。</returns>
    public ConnectResult Connect(ConnectOptions options, bool forceTrust)
    {
        ConnectResult fail = new("", options.Host, options.Port, options.User, "", "", false);
        if (string.IsNullOrWhiteSpace(options.Host))
        {
            return fail with { Issue = new SshIssue("HostRequired") };
        }
        if (string.IsNullOrWhiteSpace(options.User))
        {
            return fail with { Issue = new SshIssue("UserRequired") };
        }

        List<AuthenticationMethod> methods = new();
        if (!string.IsNullOrWhiteSpace(options.PrivateKeyPath))
        {
            try
            {
                PrivateKeyFile key = string.IsNullOrEmpty(options.Passphrase)
                    ? new PrivateKeyFile(options.PrivateKeyPath)
                    : new PrivateKeyFile(options.PrivateKeyPath, options.Passphrase);
                methods.Add(new PrivateKeyAuthenticationMethod(options.User, key));
            }
            catch (Exception ex)
            {
                return fail with { Issue = new SshIssue("KeyReadFailed", ex.Message) };
            }
        }
        if (!string.IsNullOrEmpty(options.Password))
        {
            methods.Add(new PasswordAuthenticationMethod(options.User, options.Password));
        }
        if (methods.Count == 0)
        {
            return fail with { Issue = new SshIssue("CredentialRequired") };
        }

        ConnectionInfo info = new(
            options.Host,
            options.Port <= 0 ? 22 : options.Port,
            options.User,
            methods.ToArray())
        {
            Timeout = TimeSpan.FromSeconds(15),
        };

        SshClient client = new(info);
        string fingerprint = "";
        bool hostKnown = false;
        HostVerdict verdictAtFailure = HostVerdict.Match;
        try
        {
            // 指纹校验必须在连接前挂上：HostKeyReceived 在握手阶段触发
            client.HostKeyReceived += (_, e) =>
            {
                fingerprint = "SHA256:" + Convert.ToBase64String(
                    System.Security.Cryptography.SHA256.HashData(e.HostKey)).TrimEnd('=');
                HostVerdict verdict = CheckKnownHost(options.Host, options.Port, fingerprint);
                verdictAtFailure = verdict;
                hostKnown = verdict == HostVerdict.Match;
                if (verdict == HostVerdict.Unknown && !options.TrustNewHost)
                {
                    // 首次连接且用户没点"信任"：拒绝，让前端弹确认框
                    e.CanTrust = false;
                    return;
                }
                if (verdict == HostVerdict.Changed && !forceTrust)
                {
                    e.CanTrust = false;
                    return;
                }
                e.CanTrust = true;
                if (verdict != HostVerdict.Match)
                {
                    RememberHost(options.Host, options.Port, fingerprint);
                }
            };

            client.Connect();
        }
        catch (SshException) when (verdictAtFailure == HostVerdict.Changed)
        {
            client.Dispose();
            return fail with
            {
                Fingerprint = fingerprint,
                HostKnown = hostKnown,
                Issue = new SshIssue("HostKeyChanged"),
            };
        }
        catch (SshException) when (verdictAtFailure == HostVerdict.Unknown)
        {
            client.Dispose();
            return fail with
            {
                Fingerprint = fingerprint,
                HostKnown = false,
                Issue = new SshIssue("HostKeyUnknown"),
            };
        }
        catch (SshAuthenticationException ex)
        {
            client.Dispose();
            return fail with { Fingerprint = fingerprint, Issue = new SshIssue("AuthFailed", ex.Message) };
        }
        catch (SshConnectionException ex)
        {
            client.Dispose();
            return fail with { Issue = new SshIssue("ConnectFailed", ex.Message) };
        }
        catch (Exception ex)
        {
            client.Dispose();
            return fail with { Issue = new SshIssue("ConnectFailed", ex.Message) };
        }

        string sessionId = Guid.NewGuid().ToString("N")[..12];
        Session session = new()
        {
            Client = client,
            Host = options.Host,
            Port = options.Port,
            User = options.User,
        };
        _sessions[sessionId] = session;

        return new ConnectResult(
            sessionId,
            options.Host,
            options.Port,
            options.User,
            client.ConnectionInfo.ServerVersion,
            fingerprint,
            hostKnown);
    }

    /// <summary>
    /// 打开交互式 shell（PTY）。
    /// </summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="columns">PTY 列数，最小按 20 处理。</param>
    /// <param name="rows">PTY 行数，最小按 5 处理。</param>
    /// <param name="terminalType">终端类型串；为空时用 <c>xterm-256color</c>。</param>
    /// <returns>成功返回 <c>null</c>，失败返回带稳定标识的错误。</returns>
    public SshIssue? OpenShell(string sessionId, int columns, int rows, string terminalType)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session))
        {
            return new SshIssue("SessionGone");
        }
        if (session.Shell is not null)
        {
            return null;
        }
        try
        {
            session.Shell = session.Client.CreateShellStream(
                string.IsNullOrEmpty(terminalType) ? "xterm-256color" : terminalType,
                (uint)Math.Max(20, columns),
                (uint)Math.Max(5, rows),
                0,
                0,
                64 * 1024);
            return null;
        }
        catch (Exception ex)
        {
            return new SshIssue("ShellOpenFailed", ex.Message);
        }
    }

    /// <summary>
    /// 读取 shell 新输出（前端定时轮询）。
    /// </summary>
    /// <remarks>
    /// 用轮询而不是事件推送：xterm 渲染本身是逐帧的，500ms 一次批量拉取比
    /// 每字节推一条 web message 少几十倍开销；且前端断线重连后不会丢中间数据。
    /// </remarks>
    /// <param name="sessionId">会话标识。</param>
    /// <returns>新输出文本与读取序号；会话不存在或读取失败时返回 <c>("", 0)</c>，单次最多 64KB。</returns>
    public (string data, long seq) ReadShell(string sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session) || session.Shell is null)
        {
            return ("", 0);
        }
        try
        {
            ShellStream shell = session.Shell;
            StringBuilder buffer = new();
            // 一次最多读 64KB，避免刷屏时把渲染进程压死
            byte[] chunk = new byte[8192];
            int total = 0;
            while (total < 64 * 1024 && shell.DataAvailable)
            {
                int read = shell.Read(chunk, 0, chunk.Length);
                if (read <= 0)
                {
                    break;
                }
                buffer.Append(Encoding.UTF8.GetString(chunk, 0, read));
                total += read;
            }
            return (buffer.ToString(), DateTime.UtcNow.Ticks);
        }
        catch (Exception)
        {
            return ("", 0);
        }
    }

    /// <summary>
    /// 向 shell 写入按键数据（原样字节，由前端把 xterm 输入转成字符串）。
    /// </summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="data">要写入的按键字符串，按 UTF-8 编码发送。</param>
    /// <returns>成功返回 <c>null</c>，失败返回带稳定标识的错误。</returns>
    public SshIssue? WriteShell(string sessionId, string data)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session) || session.Shell is null)
        {
            return new SshIssue("ShellNotOpen");
        }
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(data);
            session.Shell.Write(bytes, 0, bytes.Length);
            session.Shell.Flush();
            return null;
        }
        catch (Exception ex)
        {
            return new SshIssue("WriteFailed", ex.Message);
        }
    }

    /// <summary>
    /// 调整终端尺寸。
    /// </summary>
    /// <remarks>
    /// SSH.NET 2024.2 的 <c>ShellStream</c> 没有公开的 window-change 方法
    /// （旧版的 <c>ChangeWindowSize</c> 已移除），因此无法在会话中途改 PTY 尺寸。
    /// 这里返回提示而不是假装成功 —— 老实用「重开终端」的方式让前端换尺寸重连，
    /// 比默默忽略用户的 resize 更好。
    /// </remarks>
    /// <param name="sessionId">会话标识（当前实现未使用）。</param>
    /// <param name="columns">目标列数（当前实现未使用）。</param>
    /// <param name="rows">目标行数（当前实现未使用）。</param>
    /// <returns>恒返回 <c>ResizeUnsupported</c>，提示前端重开终端。</returns>
    public SshIssue? ResizeShell(string sessionId, int columns, int rows)
    {
        _ = sessionId;
        _ = columns;
        _ = rows;
        return new SshIssue("ResizeUnsupported");
    }

    /// <summary>
    /// 确保 SFTP 通道已打开（懒加载，避免只用终端时多占一条连接）。
    /// </summary>
    /// <param name="session">目标会话。</param>
    /// <returns>成功或通道已就绪返回 <c>null</c>，连接失败返回 <c>SftpUnavailable</c>。</returns>
    private static SshIssue? EnsureSftp(Session session)
    {
        if (session.Sftp is not null)
        {
            return null;
        }
        try
        {
            ConnectionInfo info = session.Client.ConnectionInfo;
            SftpClient sftp = new(info);
            sftp.Connect();
            session.Sftp = sftp;
            return null;
        }
        catch (Exception ex)
        {
            return new SshIssue("SftpUnavailable", ex.Message);
        }
    }

    /// <summary>
    /// 列目录。
    /// </summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="path">远端目录路径；为空时按当前目录 <c>.</c> 处理。</param>
    /// <returns>目录项列表（目录在前、同类按名称升序）；失败时列表为空且 <c>Issue</c> 非空。</returns>
    public ListResult List(string sessionId, string path)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session))
        {
            return new ListResult(path, new List<RemoteEntry>(), new SshIssue("SessionGone"));
        }
        SshIssue? issue = EnsureSftp(session);
        if (issue is not null)
        {
            return new ListResult(path, new List<RemoteEntry>(), issue);
        }
        try
        {
            string target = string.IsNullOrWhiteSpace(path) ? "." : path;
            List<RemoteEntry> entries = new();
            foreach (ISftpFile file in session.Sftp!.ListDirectory(target))
            {
                // . 与 .. 不展示（前端用"上级目录"按钮返回）
                if (file.Name is "." or "..")
                {
                    continue;
                }
                entries.Add(new RemoteEntry(
                    file.Name,
                    string.IsNullOrEmpty(file.FullName) ? CombineUnix(target, file.Name) : file.FullName,
                    file.IsDirectory,
                    file.IsSymbolicLink,
                    (long)file.Attributes.Size,
                    FormatSize((long)file.Attributes.Size),
                    file.Attributes.LastWriteTimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    FormatPermissions(file.Attributes)));
            }
            // 目录在前，同类按名称
            entries.Sort((a, b) =>
            {
                if (a.IsDirectory != b.IsDirectory)
                {
                    return a.IsDirectory ? -1 : 1;
                }
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return new ListResult(target, entries);
        }
        catch (Exception ex)
        {
            return new ListResult(path, new List<RemoteEntry>(), new SshIssue("ListFailed", ex.Message));
        }
    }

    /// <summary>
    /// 把远端文件下载到本地路径。
    /// </summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="remotePath">远端源文件路径。</param>
    /// <param name="localPath">本地目标文件绝对路径，父目录不存在时自动创建。</param>
    /// <returns>传输结果；失败时 <c>Bytes</c> 为 0 且 <c>Issue</c> 非空。</returns>
    public TransferResult Download(string sessionId, string remotePath, string localPath)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session))
        {
            return new TransferResult(localPath, remotePath, 0, false, 0, new SshIssue("SessionGone"));
        }
        SshIssue? issue = EnsureSftp(session);
        if (issue is not null)
        {
            return new TransferResult(localPath, remotePath, 0, false, 0, issue);
        }
        long started = Environment.TickCount64;
        try
        {
            string? dir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            using FileStream output = File.Create(localPath);
            session.Sftp!.DownloadFile(remotePath, output);
            return new TransferResult(
                localPath, remotePath, output.Length, false, Environment.TickCount64 - started);
        }
        catch (Exception ex)
        {
            return new TransferResult(localPath, remotePath, 0, false, Environment.TickCount64 - started, new SshIssue("DownloadFailed", ex.Message));
        }
    }

    /// <summary>
    /// 把本地文件上传到远端路径。
    /// </summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="localPath">本地源文件绝对路径。</param>
    /// <param name="remotePath">远端目标文件路径，已存在时覆盖。</param>
    /// <returns>传输结果；失败时 <c>Bytes</c> 为 0 且 <c>Issue</c> 非空。</returns>
    public TransferResult Upload(string sessionId, string localPath, string remotePath)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session))
        {
            return new TransferResult(localPath, remotePath, 0, true, 0, new SshIssue("SessionGone"));
        }
        SshIssue? issue = EnsureSftp(session);
        if (issue is not null)
        {
            return new TransferResult(localPath, remotePath, 0, true, 0, issue);
        }
        long started = Environment.TickCount64;
        try
        {
            using FileStream input = File.OpenRead(localPath);
            session.Sftp!.UploadFile(input, remotePath, canOverride: true);
            return new TransferResult(localPath, remotePath, input.Length, true, Environment.TickCount64 - started);
        }
        catch (Exception ex)
        {
            return new TransferResult(localPath, remotePath, 0, true, Environment.TickCount64 - started, new SshIssue("UploadFailed", ex.Message));
        }
    }

    /// <summary>
    /// 删除远端文件或空目录（拒绝递归删目录，避免误操作）。
    /// </summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="remotePath">远端目标路径。</param>
    /// <param name="isDirectory">true 按目录删除（非空则拒绝），false 按文件删除。</param>
    /// <returns>成功返回 <c>null</c>，失败返回带稳定标识的错误。</returns>
    public SshIssue? Delete(string sessionId, string remotePath, bool isDirectory)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session))
        {
            return new SshIssue("SessionGone");
        }
        SshIssue? issue = EnsureSftp(session);
        if (issue is not null)
        {
            return issue;
        }
        try
        {
            if (isDirectory)
            {
                // 只删空目录：有内容的目录请用户自己到终端里 rm -rf，风险自负
                if (session.Sftp!.ListDirectory(remotePath).Any(f => f.Name is not ("." or "..")))
                {
                    return new SshIssue("DeleteDirNotEmpty");
                }
                session.Sftp.DeleteDirectory(remotePath);
            }
            else
            {
                session.Sftp!.DeleteFile(remotePath);
            }
            return null;
        }
        catch (Exception ex)
        {
            return new SshIssue("DeleteFailed", ex.Message);
        }
    }

    /// <summary>
    /// 新建远端目录。
    /// </summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="remotePath">远端目录路径；已存在时直接视为成功。</param>
    /// <returns>成功返回 <c>null</c>，失败返回带稳定标识的错误。</returns>
    public SshIssue? CreateDirectory(string sessionId, string remotePath)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session))
        {
            return new SshIssue("SessionGone");
        }
        SshIssue? issue = EnsureSftp(session);
        if (issue is not null)
        {
            return issue;
        }
        try
        {
            if (!session.Sftp!.Exists(remotePath))
            {
                session.Sftp.CreateDirectory(remotePath);
            }
            return null;
        }
        catch (Exception ex)
        {
            return new SshIssue("MkdirFailed", ex.Message);
        }
    }

    /// <summary>
    /// 关闭会话。
    /// </summary>
    /// <param name="sessionId">要关闭的会话标识；不存在时静默忽略。</param>
    /// <returns>恒返回空字符串，保留返回值供桥接层统一透出。</returns>
    public string Disconnect(string sessionId)
    {
        if (_sessions.TryRemove(sessionId, out Session? session))
        {
            session.Dispose();
        }
        return "";
    }

    /// <summary>
    /// 关闭全部会话（应用退出 / 页面卸载时调用）。
    /// </summary>
    public void DisconnectAll()
    {
        foreach (string key in _sessions.Keys)
        {
            if (_sessions.TryRemove(key, out Session? session))
            {
                session.Dispose();
            }
        }
    }

    /// <summary>
    /// 会话摘要（供 UI 显示当前连接）。
    /// </summary>
    /// <returns>每个会话一条匿名对象，含 sessionId、host、port、user 与通道打开状态。</returns>
    public List<object> Describe()
    {
        return _sessions.Select(pair => (object)new
        {
            sessionId = pair.Key,
            host = pair.Value.Host,
            port = pair.Value.Port,
            user = pair.Value.User,
            shellOpen = pair.Value.Shell is not null,
            sftpOpen = pair.Value.Sftp is not null,
        }).ToList();
    }

    /// <summary>
    /// 释放全部会话，等价于 <see cref="DisconnectAll"/>。
    /// </summary>
    public void Dispose() => DisconnectAll();

    /* 指纹与工具方法 */

    /// <summary>
    /// 主机指纹校验结论。
    /// </summary>
    private enum HostVerdict
    {
        Unknown,
        Match,
        Changed,
    }

    /// <summary>
    /// 查 known_hosts 判断主机指纹状态。
    /// </summary>
    /// <param name="host">远端主机名或 IP。</param>
    /// <param name="port">远端 SSH 端口。</param>
    /// <param name="fingerprint">本次握手得到的 <c>SHA256:</c> 前缀指纹。</param>
    /// <returns>未记录为 <c>Unknown</c>，一致为 <c>Match</c>，不一致为 <c>Changed</c>。</returns>
    private static HostVerdict CheckKnownHost(string host, int port, string fingerprint)
    {
        string key = $"{host}:{port}";
        try
        {
            if (!File.Exists(KnownHostsPath))
            {
                return HostVerdict.Unknown;
            }
            foreach (string line in File.ReadAllLines(KnownHostsPath))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                {
                    continue;
                }
                int space = trimmed.IndexOf(' ');
                if (space <= 0)
                {
                    continue;
                }
                string recordedKey = trimmed[..space];
                string recordedFp = trimmed[(space + 1)..].Trim();
                if (!string.Equals(recordedKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                return string.Equals(recordedFp, fingerprint, StringComparison.Ordinal)
                    ? HostVerdict.Match
                    : HostVerdict.Changed;
            }
            return HostVerdict.Unknown;
        }
        catch
        {
            return HostVerdict.Unknown;
        }
    }

    /// <summary>
    /// 把主机指纹写入 known_hosts，覆盖同 key 的旧记录；写盘失败不影响连接。
    /// </summary>
    /// <param name="host">远端主机名或 IP。</param>
    /// <param name="port">远端 SSH 端口。</param>
    /// <param name="fingerprint">要记住的 <c>SHA256:</c> 前缀指纹。</param>
    private static void RememberHost(string host, int port, string fingerprint)
    {
        string key = $"{host}:{port}";
        try
        {
            string? dir = Path.GetDirectoryName(KnownHostsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            List<string> lines = File.Exists(KnownHostsPath)
                ? File.ReadAllLines(KnownHostsPath).Where(l =>
                    !l.TrimStart().StartsWith(key + " ", StringComparison.OrdinalIgnoreCase)).ToList()
                : new List<string>();
            lines.Add($"{key} {fingerprint}");
            File.WriteAllLines(KnownHostsPath, lines);
        }
        catch
        {
            // 记录失败不影响连接，只是下次仍会提示"未知主机"
        }
    }

    /// <summary>
    /// 以 POSIX 分隔符拼接目录与文件名。
    /// </summary>
    /// <param name="dir">目录路径，可带或不带结尾斜杠。</param>
    /// <param name="name">文件或子目录名。</param>
    /// <returns>拼接后的完整 POSIX 路径。</returns>
    private static string CombineUnix(string dir, string name) =>
        dir.EndsWith('/') ? dir + name : dir + "/" + name;

    /// <summary>
    /// 把 SFTP 属性转成 <c>rwxr-xr-x</c> 形式的权限串。
    /// </summary>
    /// <param name="attributes">SFTP 文件属性。</param>
    /// <returns>固定 9 位的 Unix 权限字符串。</returns>
    private static string FormatPermissions(SftpFileAttributes attributes)
    {
        StringBuilder sb = new(10);
        sb.Append(attributes.OwnerCanRead ? 'r' : '-');
        sb.Append(attributes.OwnerCanWrite ? 'w' : '-');
        sb.Append(attributes.OwnerCanExecute ? 'x' : '-');
        sb.Append(attributes.GroupCanRead ? 'r' : '-');
        sb.Append(attributes.GroupCanWrite ? 'w' : '-');
        sb.Append(attributes.GroupCanExecute ? 'x' : '-');
        sb.Append(attributes.OthersCanRead ? 'r' : '-');
        sb.Append(attributes.OthersCanWrite ? 'w' : '-');
        sb.Append(attributes.OthersCanExecute ? 'x' : '-');
        return sb.ToString();
    }

    /// <summary>
    /// 把字节数格式化为 B/KB/MB/GB/TB 的可读文本。
    /// </summary>
    /// <param name="bytes">字节数，负数按原值参与换算。</param>
    /// <returns>如 <c>1.5 MB</c> 的展示串，单位最大到 TB。</returns>
    private static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        int index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }
        return index == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{value:0} B")
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {units[index]}");
    }
}
