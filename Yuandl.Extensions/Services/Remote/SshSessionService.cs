using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Yuandl.Extensions.Services.Remote;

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
    /// <param name="Code">
    /// 稳定标识（桥接层拼成错误码与词条键）。
    /// </param>
    /// <param name="Detail">
    /// 底层异常原文（可为空）。
    /// </param>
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
        public SshClient Client { get; init; } = null!;
        public ShellStream? Shell { get; set; }
        public SftpClient? Sftp { get; set; }
        public string Host { get; init; } = "";
        public int Port { get; init; }
        public string User { get; init; } = "";
        public StringBuilder Scrollback { get; } = new();
        public object WriteLock { get; } = new();
        public long LastSeq { get; set; }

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
    /// <param name="options">
    /// 连接参数（私有密钥优先于密码）
    /// </param>
    /// <param name="forceTrust">
    /// true 时忽略指纹变化（用户在弹窗里点了"仍然连接"）
    /// </param>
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

    public void Dispose() => DisconnectAll();

    /* ---------------- 指纹与工具方法 ---------------- */

    private enum HostVerdict
    {
        Unknown,
        Match,
        Changed,
    }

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

    private static string CombineUnix(string dir, string name) =>
        dir.EndsWith('/') ? dir + name : dir + "/" + name;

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
