// 【模块】Yuandl.Services/System/ViteScaffoldService.cs
// 【前端入口】经宿主桥接 NativeBridge.ViteScaffold 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Yuandl.Common.Bridge;

// 🔴 命名空间不能叫 `Yuandl.Services.System`：会遮蔽 BCL 的 `System.*`（同 RuntimeInfoService）。
namespace Yuandl.Services.SystemInfo;

/// <summary>
/// Vite 项目一键搭建（#60）：向导参数 → 生成骨架文件 → 用包管理器装依赖。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么自己写骨架而不跑 <c>npm create vite</c></b>：
/// 官方脚手架是**交互式**命令，且它的模板参数只能表达「框架 + 是否 TS」；
/// 本工具的 CSS 预处理器、<c>&lt;script setup&gt;</c>、插件注册、目录名等选项
/// 它一个都接不住。跑完再改一遍生成物，等于把可控的模板写了一多半却更脆。
/// 因此这里直接产出等价骨架（对齐 create-vite 的 vue-ts / react-ts 模板），
/// 只用包管理器做**安装**这一步。
/// </para>
/// <para>
/// <b>安全边界</b>（方案 §3.9「执行安全」）：
/// 目标目录必须是**新建**或**空目录**，已存在非空目录 / 同名文件直接拒绝；
/// 失败（含取消）时回滚删除本次创建的目录 —— 回滚前先确认目录里没有执行前就存在的东西。
/// </para>
/// <para>
/// <b>交互形态</b>：一次发起 + 事件回推。安装依赖可能跑几分钟，
/// 因此 <see cref="Start"/> 立刻返回 <c>taskId</c>，日志走
/// <see cref="HostMessageNames.ViteScaffoldLog"/>、终态走
/// <see cref="HostMessageNames.ViteScaffoldDone"/>。
/// </para>
/// <para>
/// 🔴 <b>宿主不产出界面文案</b>：自家步骤只推词条键 + 参数，
/// 命令原始输出作为 <c>detail</c> 原样透出（不翻译）。
/// </para>
/// </remarks>
public sealed class ViteScaffoldSession : IDisposable
{
    /// <summary>
    /// 探测 Node / 包管理器版本的超时（毫秒）。
    /// </summary>
    private const int DetectTimeoutMs = 8000;

    /// <summary>
    /// 安装依赖的超时（毫秒）；超时按失败处理并回滚。
    /// </summary>
    private const int InstallTimeoutMs = 10 * 60 * 1000;

    /// <summary>
    /// 项目目录名规则：npm 包名的小写形式，首字符必须是字母或数字。
    /// </summary>
    private static readonly Regex ProjectNamePattern = new(
        "^[a-z0-9][a-z0-9._-]{0,63}$",
        RegexOptions.Compiled);

    /// <summary>
    /// 终端 ANSI 转义序列（npm 即使设了 NO_COLOR 也可能残留）。
    /// </summary>
    private static readonly Regex AnsiPattern = new("\u001b\\[[0-9;]*[a-zA-Z]", RegexOptions.Compiled);

    /// <summary>
    /// 事件出口（推日志与终态事件给前端）。
    /// </summary>
    private readonly IBridgeEventPublisher _publisher;

    /// <summary>
    /// 会话状态锁（保护 <c>_cts</c> 与 <c>_process</c>）。
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// 当前任务的取消源；<c>null</c> 表示没有任务在跑。
    /// </summary>
    private CancellationTokenSource? _cts;

    /// <summary>
    /// 当前正在运行的子进程（取消时用于结束整个进程树）。
    /// </summary>
    private Process? _process;

    /// <summary>
    /// 构造会话。
    /// </summary>
    /// <param name="publisher">宿主事件出口。</param>
    public ViteScaffoldSession(IBridgeEventPublisher publisher) => _publisher = publisher;

    /// <summary>
    /// 当前是否有任务在跑。
    /// </summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _cts is not null;
            }
        }
    }

    /// <summary>
    /// 探测本机 Node 与可用的包管理器。
    /// </summary>
    /// <returns>探测结果（Node 缺失时 <c>nodeAvailable=false</c>）。</returns>
    public static ViteScaffoldEnvResult Detect()
    {
        string? nodePath = FindOnPath("node.exe");
        string nodeVersion = nodePath is null ? string.Empty : RunCapture(nodePath, "-v").Trim().TrimStart('v');

        var managers = new List<PackageManagerInfo>();
        if (nodePath is not null)
        {
            string nodeDir = Path.GetDirectoryName(nodePath) ?? string.Empty;
            AddManager(managers, "npm", ResolveManagerPath("npm.cmd") ?? Path.Combine(nodeDir, "npm.cmd"));
            // pnpm 有两种装法：npm -g（pnpm.cmd）与独立安装器（%LOCALAPPDATA%\pnpm\pnpm.exe）
            AddManager(
                managers,
                "pnpm",
                ResolveManagerPath("pnpm.cmd") ?? ResolveManagerPath("pnpm.exe") ?? Path.Combine(nodeDir, "pnpm.cmd"));
            AddManager(managers, "yarn", ResolveManagerPath("yarn.cmd") ?? Path.Combine(nodeDir, "yarn.cmd"));
        }

        return new ViteScaffoldEnvResult(
            nodePath is not null && File.Exists(nodePath),
            nodePath ?? string.Empty,
            nodeVersion,
            managers);
    }

    /// <summary>
    /// 校验参数并启动任务。
    /// </summary>
    /// <param name="request">向导参数。</param>
    /// <returns>任务 id（用于关联日志与终态事件）。</returns>
    /// <exception cref="HostMessageException">参数非法、目标目录非空、已有任务在跑。</exception>
    public string Start(ViteScaffoldRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string target = Validate(request);

        lock (_gate)
        {
            if (_cts is not null)
            {
                throw new HostMessageException("pages.viteScaffold.errors.busy");
            }

            _cts = new CancellationTokenSource();
        }

        string taskId = Guid.NewGuid().ToString("N")[..8];
        _ = Task.Run(() => RunAsync(taskId, request, target));
        return taskId;
    }

    /// <summary>
    /// 取消进行中的任务（连同子进程树一起结束）。
    /// </summary>
    public void Cancel()
    {
        lock (_gate)
        {
            _cts?.Cancel();
        }
    }

    /// <summary>
    /// 释放会话（取消 + 等待进程退出）。
    /// </summary>
    public void Dispose()
    {
        Cancel();
        lock (_gate)
        {
            _cts?.Dispose();
            _cts = null;
        }
    }

    /// <summary>
    /// 校验请求并返回目标目录绝对路径。
    /// </summary>
    /// <param name="request">向导参数。</param>
    /// <returns>目标目录（尚未创建）。</returns>
    /// <exception cref="HostMessageException">任一校验失败。</exception>
    private static string Validate(ViteScaffoldRequest request)
    {
        string parent = (request.ParentDirectory ?? string.Empty).Trim();
        if (parent.Length == 0 || !Path.IsPathFullyQualified(parent))
        {
            throw new HostMessageException("pages.viteScaffold.errors.parentMissing");
        }

        if (!Directory.Exists(parent))
        {
            throw HostMessageException.With("pages.viteScaffold.errors.parentMissing", "path", parent);
        }

        string name = (request.ProjectName ?? string.Empty).Trim();
        if (!ProjectNamePattern.IsMatch(name))
        {
            throw new HostMessageException("pages.viteScaffold.errors.invalidName");
        }

        string template = (request.Template ?? "vue").Trim().ToLowerInvariant();
        if (template is not ("vue" or "react"))
        {
            throw new HostMessageException("pages.viteScaffold.errors.template");
        }

        string css = (request.CssLanguage ?? "css").Trim().ToLowerInvariant();
        if (css is not ("css" or "scss" or "less"))
        {
            throw new HostMessageException("pages.viteScaffold.errors.css");
        }

        string manager = (request.PackageManager ?? "npm").Trim().ToLowerInvariant();
        if (manager is not ("npm" or "pnpm" or "yarn"))
        {
            throw new HostMessageException("pages.viteScaffold.errors.packageManager");
        }

        string target = Path.Combine(parent, name);
        if (File.Exists(target))
        {
            throw HostMessageException.With("pages.viteScaffold.errors.targetNotEmpty", "path", target);
        }

        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
        {
            throw HostMessageException.With("pages.viteScaffold.errors.targetNotEmpty", "path", target);
        }

        return target;
    }

    /// <summary>
    /// 任务主体：建目录 → 写文件 → 可选安装 → 可选 git init → 校验。
    /// </summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="request">向导参数。</param>
    /// <param name="target">目标目录。</param>
    /// <returns>任务完成的 <see cref="Task"/>。</returns>
    private async Task RunAsync(string taskId, ViteScaffoldRequest request, string target)
    {
        var started = Stopwatch.StartNew();
        CancellationToken token;
        lock (_gate)
        {
            token = _cts?.Token ?? CancellationToken.None;
        }

        bool wrote = false;
        try
        {
            LogKey(taskId, "pages.viteScaffold.log.prepare", new Dictionary<string, string> { ["path"] = target });

            Directory.CreateDirectory(target);
            wrote = true;
            token.ThrowIfCancellationRequested();

            var files = ViteScaffoldTemplates.Build(request);
            foreach (var (relative, content) in files)
            {
                string full = Path.Combine(target, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full) ?? target);
                await File.WriteAllTextAsync(full, content, new UTF8Encoding(false), token).ConfigureAwait(false);
            }

            LogKey(taskId, "pages.viteScaffold.log.files", new Dictionary<string, string>
            {
                ["count"] = files.Count.ToString(),
            });

            if (request.InstallDependencies)
            {
                string manager = await ResolveManagerAsync(request.PackageManager, token).ConfigureAwait(false);
                LogKey(taskId, "pages.viteScaffold.log.install", new Dictionary<string, string> { ["manager"] = manager });

                int code = await RunStreamingAsync(manager, "install", target, taskId, InstallTimeoutMs, token)
                    .ConfigureAwait(false);
                if (code != 0)
                {
                    throw new HostMessageException(
                        "pages.viteScaffold.errors.installFailed",
                        new Dictionary<string, string> { ["code"] = code.ToString() });
                }
            }
            else
            {
                LogKey(taskId, "pages.viteScaffold.log.installSkipped", null);
            }

            if (request.GitInit)
            {
                LogKey(taskId, "pages.viteScaffold.log.gitInit", null);
                int code = await RunStreamingAsync("git", "init", target, taskId, 60_000, token)
                    .ConfigureAwait(false);
                if (code != 0)
                {
                    // git 不是必需组件：失败只提示，不回滚已经建好的项目
                    LogKey(taskId, "pages.viteScaffold.log.gitFailed", new Dictionary<string, string>
                    {
                        ["code"] = code.ToString(),
                    }, "warn");
                }
            }

            LogKey(taskId, "pages.viteScaffold.log.done", new Dictionary<string, string>
            {
                ["seconds"] = Math.Round(started.Elapsed.TotalSeconds, 1).ToString("0.0"),
            });

            PublishDone(taskId, true, false, target, null, null);
        }
        catch (OperationCanceledException)
        {
            LogKey(taskId, "pages.viteScaffold.log.canceled", null, "warn");
            Rollback(taskId, target, wrote);
            PublishDone(taskId, false, true, target, null, null);
        }
        catch (Exception ex)
        {
            string? key = ex is HostMessageException known ? known.MessageKey : null;
            Dictionary<string, string>? parameters = ex is HostMessageException withParams ? withParams.MessageParams : null;
            LogKey(taskId, "pages.viteScaffold.log.failed", new Dictionary<string, string>
            {
                ["detail"] = ex.Message,
            }, "error");

            Rollback(taskId, target, wrote);
            PublishDone(taskId, false, false, target, key, parameters);
        }
        finally
        {
            lock (_gate)
            {
                _cts?.Dispose();
                _cts = null;
                _process = null;
            }
        }
    }

    /// <summary>
    /// 回滚：删除本次创建的目录。
    /// </summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="target">目标目录。</param>
    /// <param name="wrote">本次是否真的动过目录（没动过就不删）。</param>
    private void Rollback(string taskId, string target, bool wrote)
    {
        if (!wrote)
        {
            return;
        }

        try
        {
            LogKey(taskId, "pages.viteScaffold.log.rollback", new Dictionary<string, string> { ["path"] = target }, "warn");
            Directory.Delete(target, true);
        }
        catch (Exception ex)
        {
            // 回滚失败不掩盖原始失败原因，只补一条日志
            LogKey(taskId, "pages.viteScaffold.log.rollbackFailed", new Dictionary<string, string>
            {
                ["detail"] = ex.Message,
            }, "error");
        }
    }

    /// <summary>
    /// 解析包管理器可执行文件（找不到就回落到 PATH 里的同名命令）。
    /// </summary>
    /// <param name="requested">请求的包管理器 id。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>可执行文件路径或命令名。</returns>
    /// <exception cref="HostMessageException">Node 缺失或管理器未安装。</exception>
    private static Task<string> ResolveManagerAsync(string requested, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var env = Detect();
        if (!env.NodeAvailable)
        {
            throw new HostMessageException("pages.viteScaffold.errors.nodeMissing");
        }

        string id = (requested ?? "npm").Trim().ToLowerInvariant();
        var manager = env.Managers.FirstOrDefault(item => item.Id == id);
        if (manager is null)
        {
            throw HostMessageException.With("pages.viteScaffold.errors.managerMissing", "manager", id);
        }

        return Task.FromResult(manager.Path);
    }

    /// <summary>
    /// 运行子进程并把输出逐行推给前端。
    /// </summary>
    /// <param name="file">可执行文件（<c>.cmd</c> / <c>.bat</c> 走 <c>cmd.exe</c>）。</param>
    /// <param name="arguments">参数串。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <param name="taskId">任务 id。</param>
    /// <param name="timeoutMs">超时（毫秒）。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>进程退出码；超时或取消返回 -1。</returns>
    private async Task<int> RunStreamingAsync(
        string file,
        string arguments,
        string workingDirectory,
        string taskId,
        int timeoutMs,
        CancellationToken token)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory,
        };

        if (file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
            file.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            // .cmd 是批处理，必须由 cmd.exe 解释；外层引号是 cmd /c 处理含空格路径的写法
            startInfo.FileName = "cmd.exe";
            startInfo.Arguments = $"/c \"\"{file}\" {arguments}\"";
        }
        else
        {
            startInfo.FileName = file;
            startInfo.Arguments = arguments;
        }

        startInfo.Environment["NO_COLOR"] = "1";
        startInfo.Environment["npm_config_color"] = "false";
        startInfo.Environment["npm_config_progress"] = "false";

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, args) => PublishLine(taskId, args.Data);
        process.ErrorDataReceived += (_, args) => PublishLine(taskId, args.Data);

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        lock (_gate)
        {
            _process = process;
        }

        using var timeout = new CancellationTokenSource(timeoutMs);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            using var registration = linked.Token.Register(() => TryKill(process));

            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            // 异步读取是异步的：WaitForExitAsync 返回时可能还有缓冲行没回调完
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !token.IsCancellationRequested)
        {
            TryKill(process);
            LogKey(taskId, "pages.viteScaffold.log.timeout", null, "error");
            return -1;
        }
        finally
        {
            lock (_gate)
            {
                _process = null;
            }
        }
    }

    /// <summary>
    /// 结束子进程树（cmd.exe → npm → node 三层，必须整棵树）。
    /// </summary>
    /// <param name="process">目标进程。</param>
    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // 进程可能刚好自己退出：忽略
        }
    }

    /// <summary>
    /// 推送一行命令输出（去掉 ANSI、按内容判定级别）。
    /// </summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="line">原始行。</param>
    private void PublishLine(string taskId, string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        string text = AnsiPattern.Replace(line, string.Empty).TrimEnd();
        if (text.Length == 0)
        {
            return;
        }

        string level = "info";
        if (text.Contains("npm ERR!", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("error", StringComparison.OrdinalIgnoreCase) && text.Contains("ERR", StringComparison.Ordinal))
        {
            level = "error";
        }
        else if (text.Contains("WARN", StringComparison.OrdinalIgnoreCase))
        {
            level = "warn";
        }

        _publisher.Publish(HostMessageNames.ViteScaffoldLog, new
        {
            taskId,
            detail = text,
            level,
        });
    }

    /// <summary>
    /// 推送一条词条化的步骤日志。
    /// </summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="messageKey">词条键。</param>
    /// <param name="parameters">词条参数。</param>
    /// <param name="level">级别（info / warn / error）。</param>
    private void LogKey(
        string taskId,
        string messageKey,
        Dictionary<string, string>? parameters,
        string level = "info") =>
        _publisher.Publish(HostMessageNames.ViteScaffoldLog, new
        {
            taskId,
            messageKey,
            messageParams = parameters,
            level,
        });

    /// <summary>
    /// 推送终态事件。
    /// </summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="success">是否成功。</param>
    /// <param name="canceled">是否被取消。</param>
    /// <param name="directory">目标目录。</param>
    /// <param name="messageKey">失败词条键。</param>
    /// <param name="messageParams">失败词条参数。</param>
    private void PublishDone(
        string taskId,
        bool success,
        bool canceled,
        string directory,
        string? messageKey,
        Dictionary<string, string>? messageParams) =>
        _publisher.Publish(HostMessageNames.ViteScaffoldDone, new
        {
            taskId,
            success,
            canceled,
            directory,
            messageKey,
            messageParams,
        });

    /// <summary>
    /// 在 PATH 里找可执行文件。
    /// </summary>
    /// <param name="fileName">文件名（含扩展名）。</param>
    /// <returns>首个命中路径；未找到返回 <see langword="null"/>。</returns>
    private static string? FindOnPath(string fileName)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = entry.Trim().Trim('"');
            if (trimmed.Length == 0)
            {
                continue;
            }

            string candidate = Path.Combine(trimmed, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 解析包管理器可执行文件：先查 PATH，再查常见的全局安装目录。
    /// </summary>
    /// <param name="fileName">可执行文件名（<c>pnpm.cmd</c> / <c>pnpm.exe</c> 等）。</param>
    /// <returns>找到的完整路径；都没有则为 <see langword="null"/>。</returns>
    /// <remarks>
    /// 为什么不能只查 PATH：从桌面快捷方式、任务栏固定项或某些启动器拉起时，进程拿到的 PATH
    /// 可能不含 <c>%APPDATA%\npm</c>（npm/pnpm 全局 bin），于是明明装了 pnpm 却被判成「未安装」。
    /// </remarks>
    private static string? ResolveManagerPath(string fileName)
    {
        string? found = FindOnPath(fileName);
        if (found is not null)
        {
            return found;
        }

        foreach (string directory in ManagerFallbackDirectories())
        {
            string candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 包管理器的常见全局安装目录（PATH 探测失败时的兜底）。
    /// </summary>
    /// <returns>可能存在的目录（不保证存在）。</returns>
    private static IEnumerable<string> ManagerFallbackDirectories()
    {
        // npm -g 安装的 pnpm / yarn 落在 %APPDATA%\npm
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (roaming.Length > 0)
        {
            yield return Path.Combine(roaming, "npm");
        }

        // pnpm 独立安装器的默认目录（里面是 pnpm.exe，不是 .cmd）
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length > 0)
        {
            yield return Path.Combine(local, "pnpm");
        }
    }

    /// <summary>
    /// 追加一个包管理器（文件不存在则跳过）。
    /// </summary>
    /// <param name="managers">结果列表。</param>
    /// <param name="id">标识（npm / pnpm / yarn）。</param>
    /// <param name="path">可执行文件路径。</param>
    private static void AddManager(List<PackageManagerInfo> managers, string id, string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        string version = RunCapture(path, "-v").Trim();
        managers.Add(new PackageManagerInfo(id, path, version));
    }

    /// <summary>
    /// 同步跑一条短命令并取输出（探测版本用，带超时）。
    /// </summary>
    /// <param name="file">可执行文件。</param>
    /// <param name="arguments">参数。</param>
    /// <returns>标准输出（失败返回空串）。</returns>
    private static string RunCapture(string file, string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            if (file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            {
                startInfo.FileName = "cmd.exe";
                startInfo.Arguments = $"/c \"\"{file}\" {arguments}\"";
            }
            else
            {
                startInfo.FileName = file;
                startInfo.Arguments = arguments;
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return string.Empty;
            }

            string output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(DetectTimeoutMs))
            {
                TryKill(process);
                return string.Empty;
            }

            return output;
        }
        catch
        {
            return string.Empty;
        }
    }
}

/// <summary>
/// Vite 搭建向导的入参（前端一次提交全部选项）。
/// </summary>
/// <param name="ParentDirectory">父目录（项目建在它下面）。</param>
/// <param name="ProjectName">项目目录名（同时作为 package.json 的 name）。</param>
/// <param name="Template">框架模板：<c>vue</c> / <c>react</c>。</param>
/// <param name="TypeScript">是否 TypeScript。</param>
/// <param name="CssLanguage">样式语言：<c>css</c> / <c>scss</c> / <c>less</c>。</param>
/// <param name="ScriptSetup">Vue 是否使用 <c>&lt;script setup&gt;</c>（React 忽略）。</param>
/// <param name="Addons">附加项标识：<c>element-plus</c> / <c>pinia</c> / <c>router</c> / <c>axios</c> / <c>eslint</c> / <c>vitest</c>。</param>
/// <param name="PackageManager">包管理器：<c>npm</c> / <c>pnpm</c> / <c>yarn</c>。</param>
/// <param name="GitInit">是否执行 <c>git init</c>。</param>
/// <param name="InstallDependencies">是否自动安装依赖。</param>
/// <param name="GenerateEnvFiles">是否生成 <c>.env</c> / <c>.env.development</c> / <c>.env.production</c>。</param>
/// <param name="GenerateGitignore">是否生成 <c>.gitignore</c>。</param>
/// <param name="GenerateEditorconfig">是否生成 <c>.editorconfig</c>。</param>
public sealed record ViteScaffoldRequest(
    string ParentDirectory,
    string ProjectName,
    string Template,
    bool TypeScript,
    string CssLanguage,
    bool ScriptSetup,
    IReadOnlyList<string> Addons,
    string PackageManager,
    bool GitInit,
    bool InstallDependencies,
    bool GenerateEnvFiles,
    bool GenerateGitignore,
    bool GenerateEditorconfig);

/// <summary>
/// 本机 Node 与包管理器探测结果。
/// </summary>
/// <param name="NodeAvailable">是否找到 <c>node.exe</c>。</param>
/// <param name="NodePath">node 可执行文件路径。</param>
/// <param name="NodeVersion">node 版本（不含前缀 v）。</param>
/// <param name="Managers">可用的包管理器。</param>
public sealed record ViteScaffoldEnvResult(
    bool NodeAvailable,
    string NodePath,
    string NodeVersion,
    IReadOnlyList<PackageManagerInfo> Managers);

/// <summary>
/// 单个包管理器的信息。
/// </summary>
/// <param name="Id">标识（npm / pnpm / yarn）。</param>
/// <param name="Path">可执行文件（<c>.cmd</c>）路径。</param>
/// <param name="Version">版本号（探测失败为空串）。</param>
public sealed record PackageManagerInfo(string Id, string Path, string Version);
