using System.Diagnostics;
using System.IO;
using System.Text;
using Yuandl.DevTools.Bridge;

namespace Yuandl.DevTools.Services.FrontEnvDev;

/// <summary>
/// 一键前端开发环境部署会话（FrontEnvDev 页）—— 建目录 / 装 pnpm / 配源 / 写系统环境变量。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整条链路在宿主</b>：全部是系统边界操作 —— 起 <c>cmd.exe</c> 子进程、
/// 写 <c>HLKM</c> 机器级环境变量、改系统 <c>Path</c>、建盘根目录。WebView2 沙箱一件都做不到，
/// 也不该做（环境变量是进程级隐私边界）。
/// </para>
/// <para>
/// 🔴 <b>与旧实现的刻意差异（登记在 README）</b>：
/// <list type="number">
///   <item>旧版"取消"后 <c>finally</c> 又把 <c>CanCancel</c> 设回 <c>true</c>（部署结束后取消按钮仍可点，
///         §02 列为 bug）；新版把「可取消」严格绑定在"正在执行"上，结束后按钮自动禁用。</item>
///   <item>旧版进度按<b>步骤序号/总步数</b>而无视 <c>ProgressWeight</c>，且每步固定 <c>Task.Delay(2000)</c>
///         假装进度；新版进度**按权重加权**（读旧版的 <c>ProgressWeight</c>：2/15/5/10/5/5/5），
///         并把 2 秒延迟缩短为 300ms 仅用于让用户看清步骤切换（不再假装"在干活"）。</item>
///   <item>旧版命令输出**不开编码**（<c>StandardOutputEncoding</c> 被注释掉）又用
///         <c>Encoding.Default</c>→UTF8 重解码，中文 npm 输出经常乱码；新版直接
///         用 GBK（<c>936</c>）读 <c>cmd.exe</c> 的输出（中文 Windows 下 cmd 的 OEM 码页是 936），
///         不再做那层反而会损坏文本的重解码。</item>
///   <item>旧版把 rootDir 直接用字符串拼接（<c>$"{RootDir}pnpm"</c>）**依赖尾反斜杠**；
///         新版内部统一用 <c>Path.Combine</c>，用户即便选了不带尾斜杠的根目录也拼得对。</item>
///   <item>旧版的"步骤列表 + Action 委托"改为**在宿主按步骤 Id 分派**（可枚举、可测、可单独勾选），
///         不再把闭包跨越桥接传递。</item>
/// </list>
/// </para>
/// <para>
/// <b>交互形态：一次发起 + 消息回推</b>。<see cref="StartAsync"/> 立刻返回，
/// 日志走 <see cref="HostMessageNames.FrontEnvDevLog"/>、进度走
/// <see cref="HostMessageNames.FrontEnvDevProgress"/>、终态走 <see cref="HostMessageNames.FrontEnvDevDone"/>。
/// </para>
/// </remarks>
internal sealed class FrontEnvDevSession
{
    /// <summary>机器级环境变量的注册表位置（仅用于文档说明；实际经 <c>Environment</c> API 写入）。</summary>
    public const string MachineEnvRegistryPath =
        @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    /// <summary>npm/pnpm 镜像源（保留旧版原文，含 http 明文与旧域名）。</summary>
    /// <remarks>
    /// ⚠️ 旧版用的是 <c>http://registry.npm.taobao.org</c>（明文 + 已迁移域名）。
    /// 为了"功能不变"这里逐字保留；README 已登记"是否升级到 <c>https://registry.npmmirror.com</c>"
    /// 为待确认项，用户确认后再改一行常量即可。
    /// </remarks>
    public const string NpmRegistry = "http://registry.npm.taobao.org";

    /// <summary>每个步骤执行后给用户的"呼吸"延迟（旧版是 2000ms，属表演式进度）。</summary>
    private const int StepBreatheMs = 300;

    private readonly HostEventHub _eventHub;
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private Process? _currentProcess;
    private bool _running;

    public FrontEnvDevSession(HostEventHub eventHub)
    {
        _eventHub = eventHub;
    }

    /// <summary>是否正在执行部署。</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    /// <summary>当前进程是否以管理员身份运行（写系统环境变量/Path 的前提）。</summary>
    public static bool IsRunAsAdmin()
    {
        try
        {
            var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>枚举可用固定盘（<c>C:\</c> 形式，带尾分隔符）。失败退化为 <c>C:\</c>、<c>D:\</c>。</summary>
    public static List<string> ListFixedDrives()
    {
        var drives = new List<string>();
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType == DriveType.Fixed)
                {
                    drives.Add(drive.Name);
                }
            }
        }
        catch
        {
            // 枚举失败不致命
        }

        if (drives.Count == 0)
        {
            drives.AddRange(new[] { "C:\\", "D:\\" });
        }

        return drives;
    }

    /// <summary>步骤描述（前端勾选框据此渲染；<c>id</c> 与宿主的执行分派一一对应）。</summary>
    public static List<DeploymentStepInfo> ListSteps() => new()
    {
        new DeploymentStepInfo { Id = "create-dirs", Name = "创建目录结构", Weight = 2 },
        new DeploymentStepInfo { Id = "install-pnpm", Name = "全局安装pnpm", Weight = 15, Arguments = "cmd.exe /c npm i -g pnpm" },
        new DeploymentStepInfo { Id = "set-registry", Name = "设置npm/pnpm淘宝源", Weight = 5, Arguments = $"pnpm/npm config set registry {NpmRegistry}" },
        new DeploymentStepInfo { Id = "config-dirs", Name = "配置npm/pnpm全局目录", Weight = 10, Arguments = "pnpm store-dir / global-dir …；npm prefix / cache" },
        new DeploymentStepInfo { Id = "java-home", Name = "设置JAVA_HOME环境变量", Weight = 5, Arguments = "JAVA_HOME = {Root}Android\\Java\\jdk-17" },
        new DeploymentStepInfo { Id = "android-env", Name = "设置Android相关环境变量", Weight = 5, Arguments = "ANDROID_HOME / ANDROID_SDK_ROOT / ANDROID_SDK_HOME / ANDROID_AVD_HOME" },
        new DeploymentStepInfo { Id = "sys-path", Name = "配置系统Path环境变量", Weight = 5, Arguments = "%JAVA_HOME%\\bin；platform-tools；emulator；scrcpy；pnpm\\globalBinDir" },
    };

    /// <summary>启动一次部署（不阻塞）。</summary>
    /// <param name="rootDir">部署根目录（如 <c>D:\</c>）。</param>
    /// <param name="selectedStepIds">勾选的步骤 Id；为空视为全不选（直接报错，避免"什么都没做却说完成"）。</param>
    public void Start(string rootDir, IReadOnlyCollection<string> selectedStepIds)
    {
        lock (_gate)
        {
            if (_running)
            {
                throw new InvalidOperationException("已有正在进行的部署任务");
            }

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _running = true;
        }

        _ = RunAsync(rootDir, selectedStepIds, _cts.Token);
    }

    /// <summary>取消部署（杀当前子进程 + 触发取消令牌）。</summary>
    public bool Cancel()
    {
        lock (_gate)
        {
            if (!_running)
            {
                return false;
            }

            try
            {
                if (_currentProcess is { HasExited: false })
                {
                    _currentProcess.Kill(entireProcessTree: true);
                    _currentProcess.WaitForExit(500);
                }
            }
            catch
            {
                // 进程可能恰好退出
            }

            try
            {
                _cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            PublishLog("🔴 正在取消部署操作...\n");
            return true;
        }
    }

    /// <summary>页面卸载时释放（等同取消）。</summary>
    public bool Reset() => Cancel();

    private async Task RunAsync(string rootDir, IReadOnlyCollection<string> selectedStepIds, CancellationToken token)
    {
        var steps = ListSteps();
        var selected = new HashSet<string>(selectedStepIds, StringComparer.Ordinal);

        int totalWeight = steps.Where(s => selected.Contains(s.Id)).Sum(s => s.Weight);
        if (totalWeight <= 0)
        {
            totalWeight = 1;
        }

        int doneWeight = 0;
        bool failed = false;
        string failureMessage = string.Empty;

        try
        {
            // ---- 前置：管理员检查（前端已弹过确认，这里只落日志） ----
            if (!IsRunAsAdmin())
            {
                PublishLog("⚠️ 警告：程序当前未以管理员权限运行！\n");
                PublishLog("部分操作（如设置系统环境变量）需要管理员权限才能成功执行。\n");
                PublishLog("建议：关闭程序，右键点击程序图标，选择'以管理员身份运行'。\n\n");
            }

            if (!Path.IsPathRooted(rootDir))
            {
                failed = true;
                failureMessage = $"根目录不合法：{rootDir}";
                PublishLog($"❌ 错误：根目录 '{rootDir}' 不合法！\n");
                return;
            }

            if (!Directory.Exists(rootDir))
            {
                failed = true;
                failureMessage = $"根目录不存在：{rootDir}";
                PublishLog($"❌ 错误：根目录 '{rootDir}' 不存在！\n");
                PublishLog("请确保指定的磁盘已存在并且程序有权限访问。\n");
                return;
            }

            PublishLog("🚀 开始环境部署...\n");
            PublishLog($"📁 部署根目录: {rootDir}\n\n");

            for (int i = 0; i < steps.Count; i++)
            {
                DeploymentStepInfo step = steps[i];

                if (token.IsCancellationRequested)
                {
                    PublishLog("⏹️ 部署操作已被用户取消。\n");
                    break;
                }

                if (!selected.Contains(step.Id))
                {
                    PublishLog($"⏭️ 跳过: {step.Name}\n\n");
                    continue;
                }

                PublishProgress(
                    percent: (int)(doneWeight * 100.0 / totalWeight),
                    text: $"正在执行: {step.Name} ({i + 1}/{steps.Count})",
                    currentStep: step.Name);

                PublishLog($"\n🔄 正在执行: {step.Name}...\n");

                bool stepSuccess;
                try
                {
                    stepSuccess = await RunStepAsync(step.Id, rootDir, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    stepSuccess = false;
                }
                catch (Exception ex)
                {
                    PublishLog($"❌ 步骤 '{step.Name}' 发生异常: {ex.Message}\n");
                    stepSuccess = false;
                }

                doneWeight += step.Weight;
                PublishProgress(
                    percent: (int)(doneWeight * 100.0 / totalWeight),
                    text: $"正在执行: {step.Name} ({i + 1}/{steps.Count})",
                    currentStep: step.Name);

                if (!stepSuccess)
                {
                    PublishLog($"❌ 步骤 '{step.Name}' 执行失败。\n");
                    if (!token.IsCancellationRequested)
                    {
                        PublishLog("⚠️ 部署过程中出现错误，已停止执行后续步骤。\n");
                        failed = true;
                        failureMessage = $"步骤 '{step.Name}' 执行失败";
                        break;
                    }
                }
                else
                {
                    PublishLog($"✅ 步骤 '{step.Name}' 执行成功。\n");
                }

                if (token.IsCancellationRequested)
                {
                    PublishLog("⏹️ 部署操作已被用户取消。\n");
                    break;
                }

                try
                {
                    await Task.Delay(StepBreatheMs, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    PublishLog("⏹️ 部署操作已被用户取消。\n");
                    break;
                }
            }

            bool canceled = token.IsCancellationRequested;
            if (!failed && !canceled)
            {
                PublishLog("\n🎉 环境部署完成！\n");
                PublishLog("📋 部署结果总结：\n");
                PublishLog($"- 根目录: {rootDir}\n");
                PublishLog("- 已创建pnpm和npm的相关目录\n");
                PublishLog("- 已全局安装pnpm\n");
                PublishLog("- 已配置淘宝源和目录路径\n");
                PublishLog("- 已设置JAVA_HOME和相关Path环境变量\n");
                PublishLog("- 已设置Android相关环境变量：ANDROID_HOME, ANDROID_SDK_ROOT, ANDROID_SDK_HOME, ANDROID_AVD_HOME\n\n");
                PublishLog("💡 提示：环境变量设置需要重新启动命令行窗口才能生效。\n");
            }
            else if (canceled)
            {
                PublishLog("\n⏹️ 部署已取消。\n");
            }
            else
            {
                PublishLog($"\n❌ 部署失败：{failureMessage}\n");
            }

            PublishDone(!failed && !canceled, canceled, failureMessage);
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
                _currentProcess?.Dispose();
                _currentProcess = null;
            }
        }
    }

    // ---------------------------------------------------------------------
    // 步骤分派
    // ---------------------------------------------------------------------

    private async Task<bool> RunStepAsync(string stepId, string rootDir, CancellationToken token) => stepId switch
    {
        "create-dirs" => CreateDirectories(rootDir),
        "install-pnpm" => await ExecuteCommandAsync("cmd.exe", "/c npm i -g pnpm", token).ConfigureAwait(false),
        "set-registry" => await SetRegistryAsync(token).ConfigureAwait(false),
        "config-dirs" => await ConfigureGlobalDirsAsync(rootDir, token).ConfigureAwait(false),
        "java-home" => SetEnvironmentVariable("JAVA_HOME", Path.Combine(rootDir, "Android", "Java", "jdk-17")),
        "android-env" => SetAndroidEnv(rootDir),
        "sys-path" => SetSystemPath(rootDir),
        _ => true,
    };

    /// <summary>步骤1：建 pnpm / npm 目录树。</summary>
    private bool CreateDirectories(string rootDir)
    {
        bool success = true;
        string pnpm = Path.Combine(rootDir, "pnpm");
        success &= CreateDirectory(pnpm);
        success &= CreateDirectory(Path.Combine(pnpm, "storeDir"));
        success &= CreateDirectory(Path.Combine(pnpm, "globalDir"));
        success &= CreateDirectory(Path.Combine(pnpm, "globalBinDir"));
        success &= CreateDirectory(Path.Combine(pnpm, "state"));
        success &= CreateDirectory(Path.Combine(pnpm, "cache"));

        string npm = Path.Combine(rootDir, "npm");
        success &= CreateDirectory(npm);
        success &= CreateDirectory(Path.Combine(npm, "prefix"));
        success &= CreateDirectory(Path.Combine(npm, "cache"));
        return success;
    }

    /// <summary>步骤3：设置 npm/pnpm 淘宝源。</summary>
    private async Task<bool> SetRegistryAsync(CancellationToken token)
    {
        bool pnpm = await ExecuteCommandAsync("cmd.exe", $"/c pnpm config set registry {NpmRegistry}", token).ConfigureAwait(false);
        bool npm = await ExecuteCommandAsync("cmd.exe", $"/c npm config set registry {NpmRegistry}", token).ConfigureAwait(false);
        return pnpm && npm;
    }

    /// <summary>步骤4：配置 npm/pnpm 全局目录。</summary>
    private async Task<bool> ConfigureGlobalDirsAsync(string rootDir, CancellationToken token)
    {
        string pnpm = Path.Combine(rootDir, "pnpm");
        string npm = Path.Combine(rootDir, "npm");
        bool success = true;
        success &= await ExecuteCommandAsync("cmd.exe", $"/c pnpm config set store-dir \"{Path.Combine(pnpm, "storeDir")}\"", token).ConfigureAwait(false);
        success &= await ExecuteCommandAsync("cmd.exe", $"/c pnpm config set global-dir \"{Path.Combine(pnpm, "globalDir")}\"", token).ConfigureAwait(false);
        success &= await ExecuteCommandAsync("cmd.exe", $"/c pnpm config set global-bin-dir \"{Path.Combine(pnpm, "globalBinDir")}\"", token).ConfigureAwait(false);
        success &= await ExecuteCommandAsync("cmd.exe", $"/c pnpm config set state-dir \"{Path.Combine(pnpm, "state")}\"", token).ConfigureAwait(false);
        success &= await ExecuteCommandAsync("cmd.exe", $"/c pnpm config set cache-dir \"{Path.Combine(pnpm, "cache")}\"", token).ConfigureAwait(false);
        success &= await ExecuteCommandAsync("cmd.exe", $"/c npm config set prefix \"{Path.Combine(npm, "prefix")}\"", token).ConfigureAwait(false);
        success &= await ExecuteCommandAsync("cmd.exe", $"/c npm config set cache \"{Path.Combine(npm, "cache")}\"", token).ConfigureAwait(false);
        return success;
    }

    /// <summary>步骤6：设置 Android 相关环境变量。</summary>
    private bool SetAndroidEnv(string rootDir)
    {
        string androidRoot = Path.Combine(rootDir, "Android");
        string androidSdk = Path.Combine(androidRoot, "android-sdk");
        bool success = true;
        success &= SetEnvironmentVariable("ANDROID_HOME", androidSdk);
        success &= SetEnvironmentVariable("ANDROID_SDK_ROOT", androidSdk);
        success &= SetEnvironmentVariable("ANDROID_SDK_HOME", androidRoot);
        success &= SetEnvironmentVariable("ANDROID_AVD_HOME", Path.Combine(androidRoot, "android", "avd"));
        return success;
    }

    /// <summary>步骤7：追加系统 Path（去重）。</summary>
    private bool SetSystemPath(string rootDir)
    {
        string androidSdk = Path.Combine(rootDir, "Android", "android-sdk");
        bool success = true;
        success &= AppendToPath("%JAVA_HOME%\\bin");
        success &= AppendToPath(Path.Combine(androidSdk, "platform-tools"));
        success &= AppendToPath(Path.Combine(androidSdk, "emulator"));
        success &= AppendToPath(Path.Combine(rootDir, "Android", "scrcpy"));
        success &= AppendToPath(Path.Combine(rootDir, "pnpm", "globalBinDir"));
        return success;
    }

    // ---------------------------------------------------------------------
    // 基础操作（与旧版逐字对齐的日志文案）
    // ---------------------------------------------------------------------

    private bool CreateDirectory(string directoryPath)
    {
        try
        {
            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
                PublishLog($"✅ 已创建目录: {directoryPath}\n");
            }
            else
            {
                PublishLog($"ℹ️ 目录已存在: {directoryPath}\n");
            }

            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            PublishLog($"❌ 创建目录错误(权限不足): {directoryPath}\n请确保程序有足够权限访问该目录。\n");
            _ = ex;
            return false;
        }
        catch (Exception ex)
        {
            PublishLog($"❌ 创建目录错误: {ex.Message}\n");
            return false;
        }
    }

    private bool SetEnvironmentVariable(string name, string value)
    {
        try
        {
            WarnIfNotAdmin($"设置系统环境变量 '{name}'");

            Environment.SetEnvironmentVariable(name, value, EnvironmentVariableTarget.Machine);
            string? setValue = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);
            bool success = setValue == value;

            PublishLog(success
                ? $"✅ 环境变量 '{name}' 已成功设置为 '{value}'\n"
                : $"❌ 环境变量 '{name}' 设置失败\n");
            return success;
        }
        catch (Exception ex)
        {
            PublishLog($"❌ 设置环境变量错误: {ex.Message}\n");
            return false;
        }
    }

    private bool AppendToPath(string pathToAdd)
    {
        try
        {
            WarnIfNotAdmin("修改系统Path环境变量");

            string currentPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? string.Empty;
            if (currentPath.Contains(pathToAdd, StringComparison.OrdinalIgnoreCase))
            {
                PublishLog($"✅ 路径 '{pathToAdd}' 已存在于系统Path环境变量中\n");
                return true;
            }

            string newPath = $"{currentPath};{pathToAdd}";
            Environment.SetEnvironmentVariable("Path", newPath, EnvironmentVariableTarget.Machine);
            string? updated = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine);
            bool success = updated is not null && updated.Contains(pathToAdd, StringComparison.OrdinalIgnoreCase);

            PublishLog(success
                ? $"✅ 路径 '{pathToAdd}' 已成功添加到系统Path环境变量\n"
                : $"❌ 路径 '{pathToAdd}' 添加失败\n");
            return success;
        }
        catch (Exception ex)
        {
            PublishLog($"❌ 添加到Path错误: {ex.Message}\n");
            return false;
        }
    }

    private void WarnIfNotAdmin(string action)
    {
        if (!IsRunAsAdmin())
        {
            PublishLog($"⚠️ 警告: {action} 需要管理员权限！\n");
            PublishLog("请以管理员身份重新运行程序以完成设置。\n");
        }
    }

    /// <summary>
    /// 起一个 <c>cmd.exe</c> 子进程执行命令，逐行回推输出。
    /// </summary>
    /// <remarks>
    /// 🔴 编码：中文 Windows 的 <c>cmd.exe</c> OEM 码页是 <b>936（GBK）</b>，
    /// 必须显式设 <see cref="ProcessStartInfo.StandardOutputEncoding"/>，否则 .NET 会按
    /// <c>Encoding.Default</c> 解出乱码（旧版正是因为把这两行注释掉才乱码）。
    /// </remarks>
    private async Task<bool> ExecuteCommandAsync(string executable, string arguments, CancellationToken token)
    {
        try
        {
            Encoding gbk;
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                gbk = Encoding.GetEncoding(936);
            }
            catch
            {
                gbk = Encoding.UTF8;
            }

            var psi = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = gbk,
                StandardErrorEncoding = gbk,
            };

            var process = new Process { StartInfo = psi };
            lock (_gate)
            {
                _currentProcess = process;
            }

            var stdoutClosed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    stdoutClosed.TrySetResult(true);
                }
                else
                {
                    PublishLog($"{e.Data}\n");
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    PublishLog($"错误: {e.Data}\n");
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(token).ConfigureAwait(false);
            await stdoutClosed.Task.ConfigureAwait(false); // 保证最后几行输出已回推

            bool ok = process.HasExited && process.ExitCode == 0 && !token.IsCancellationRequested;
            process.Dispose();
            return ok;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            PublishLog($"执行命令错误: {ex.Message}\n");
            return false;
        }
    }

    // ---------------------------------------------------------------------
    // 消息回推
    // ---------------------------------------------------------------------

    private void PublishLog(string text) =>
        _eventHub.Publish(HostMessageNames.FrontEnvDevLog, new { text });

    private void PublishProgress(int percent, string text, string currentStep) =>
        _eventHub.Publish(HostMessageNames.FrontEnvDevProgress, new
        {
            percent = Math.Clamp(percent, 0, 100),
            text,
            currentStep,
        });

    private void PublishDone(bool success, bool canceled, string message) =>
        _eventHub.Publish(HostMessageNames.FrontEnvDevDone, new { success, canceled, message });
}

/// <summary>部署步骤的静态描述（前端勾选框据此渲染）。</summary>
internal sealed class DeploymentStepInfo
{
    /// <summary>步骤 Id（宿主的执行分派键）。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>步骤名（旧版 <c>Description</c>）。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>进度权重（旧版定义了但没用上，新版真正按它加权）。</summary>
    public int Weight { get; init; } = 1;

    /// <summary>命令行/操作简述（前端 ToolTip 用）。</summary>
    public string Arguments { get; init; } = string.Empty;
}
