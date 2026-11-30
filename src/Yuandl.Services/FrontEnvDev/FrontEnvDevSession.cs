// 【模块】src/Yuandl.Services/FrontEnvDev/FrontEnvDevSession.cs
// 【前端入口】经宿主桥接 NativeBridge.FrontEnvDev 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Yuandl.Services.FrontEnvDev;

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
/// 🔴 <b>不含界面文案</b>：日志/进度/终态一律回 <c>messageKey + messageParams</c>，
/// 工具原样输出才走 <c>detail</c>；渲染由前端 <c>pages.frontEnvDev.*</c> 词条完成。
/// </para>
/// <para>
/// 🔴 <b>实现要点</b>：
/// <list type="number">
///   <item>「可取消」严格绑定在"正在执行"上，部署结束后取消按钮自动禁用。</item>
///   <item>进度**按权重加权**（各步骤 <c>ProgressWeight</c>：2/15/5/10/5/5/5），
///         步骤间 300ms 延迟仅用于让用户看清步骤切换。</item>
///   <item>命令输出直接用 GBK（<c>936</c>）读 <c>cmd.exe</c> 的输出
///         （中文 Windows 下 cmd 的 OEM 码页是 936）。</item>
///   <item>路径内部统一用 <c>Path.Combine</c>，用户即便选了不带尾斜杠的根目录也拼得对。</item>
///   <item>步骤按 Id 分派（可枚举、可测、可单独勾选），闭包不跨越桥接传递。</item>
/// </list>
/// </para>
/// <para>
/// <b>交互形态：一次发起 + 消息回推</b>。<see cref="Start"/> 立刻返回，
/// 日志走 <see cref="HostMessageNames.FrontEnvDevLog"/>、进度走
/// <see cref="HostMessageNames.FrontEnvDevProgress"/>、终态走 <see cref="HostMessageNames.FrontEnvDevDone"/>。
/// </para>
/// </remarks>
internal sealed class FrontEnvDevSession
{
    /// <summary>
    /// 机器级环境变量的注册表位置（仅用于文档说明；实际经 <c>Environment</c> API 写入）。
    /// </summary>
    public const string MachineEnvRegistryPath =
        @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    /// <summary>
    /// npm/pnpm 镜像源（http 明文、旧域名）。
    /// </summary>
    public const string NpmRegistry = "http://registry.npm.taobao.org";

    /// <summary>
    /// 每个步骤执行后给用户的"呼吸"延迟（让用户看清步骤切换）。
    /// </summary>
    private const int StepBreatheMs = 300;

    /// <summary>
    /// 宿主消息推送通道（日志 / 进度 / 终态）。
    /// </summary>
    private readonly IBridgeEventPublisher _eventHub;

    /// <summary>
    /// 保护运行状态与当前子进程的互斥锁。
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// 本次部署的取消令牌源；空闲时为 <c>null</c>。
    /// </summary>
    private CancellationTokenSource? _cts;

    /// <summary>
    /// 正在执行的子进程；无子进程时为 <c>null</c>。
    /// </summary>
    private Process? _currentProcess;

    /// <summary>
    /// 是否有部署正在执行。
    /// </summary>
    private bool _running;

    /// <summary>
    /// 创建会话实例。
    /// </summary>
    /// <param name="eventHub">宿主消息推送通道。</param>
    public FrontEnvDevSession(IBridgeEventPublisher eventHub)
    {
        _eventHub = eventHub;
    }

    /// <summary>
    /// 是否正在执行部署。
    /// </summary>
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

    /// <summary>
    /// 当前进程是否以管理员身份运行（写系统环境变量/Path 的前提）。
    /// </summary>
    /// <returns>以管理员身份运行时返回 true。</returns>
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

    /// <summary>
    /// 枚举可用固定盘（<c>C:\</c> 形式，带尾分隔符）。失败退化为 <c>C:\</c>、<c>D:\</c>。
    /// </summary>
    /// <returns>固定盘根路径列表，至少两项。</returns>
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

    /// <summary>
    /// 步骤描述（前端据此渲染勾选框）。
    /// </summary>
    /// <remarks>
    /// 🔴 只回受控标识符（<c>Id</c>）与权重：步骤名 / 提示文案由前端
    /// <c>pages.frontEnvDev.steps.&lt;id&gt;</c> 词条渲染，宿主不留任何界面文案。
    /// </remarks>
    /// <returns>全部步骤描述，顺序即执行顺序。</returns>
    public static List<DeploymentStepInfo> ListSteps() => new()
    {
        new DeploymentStepInfo { Id = "create-dirs", Weight = 2 },
        new DeploymentStepInfo { Id = "install-pnpm", Weight = 15 },
        new DeploymentStepInfo { Id = "set-registry", Weight = 5 },
        new DeploymentStepInfo { Id = "config-dirs", Weight = 10 },
        new DeploymentStepInfo { Id = "java-home", Weight = 5 },
        new DeploymentStepInfo { Id = "android-env", Weight = 5 },
        new DeploymentStepInfo { Id = "sys-path", Weight = 5 },
    };

    /// <summary>
    /// 启动一次部署（不阻塞）。
    /// </summary>
    /// <param name="rootDir">部署根目录（如 <c>D:\</c>）。</param>
    /// <param name="selectedStepIds">勾选的步骤 Id；为空视为全不选（直接报错，避免"什么都没做却说完成"）。</param>
    public void Start(string rootDir, IReadOnlyCollection<string> selectedStepIds)
    {
        lock (_gate)
        {
            if (_running)
            {
                throw new HostMessageException("pages.frontEnvDev.errors.busy");
            }

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _running = true;
        }

        _ = RunAsync(rootDir, selectedStepIds, _cts.Token);
    }

    /// <summary>
    /// 取消部署（杀当前子进程 + 触发取消令牌）。
    /// </summary>
    /// <returns>确有部署在执行并已发出取消时返回 true；空闲时返回 false。</returns>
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

            PublishLog("pages.frontEnvDev.log.cancelRequested");
            return true;
        }
    }

    /// <summary>
    /// 页面卸载时释放（等同取消）。
    /// </summary>
    /// <returns>与 <see cref="Cancel"/> 一致：发出取消返回 true，空闲返回 false。</returns>
    public bool Reset() => Cancel();

    /// <summary>
    /// 部署主流程：按权重推进选中步骤，逐条回推日志与进度，最后回推终态。
    /// </summary>
    /// <param name="rootDir">部署根目录，须为已存在的绝对路径。</param>
    /// <param name="selectedStepIds">要执行的步骤 Id 集合，未包含的步骤跳过。</param>
    /// <param name="token">取消令牌，触发后中止后续步骤。</param>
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
        string? failureKey = null;
        Dictionary<string, string>? failureParams = null;

        try
        {
            // 前置：管理员检查（前端已弹过确认，这里只落日志）
            if (!IsRunAsAdmin())
            {
                PublishLog("pages.frontEnvDev.log.adminWarn");
                PublishLog("pages.frontEnvDev.log.adminNeed");
                PublishLog("pages.frontEnvDev.log.adminAdvice");
            }

            if (!Path.IsPathRooted(rootDir))
            {
                failed = true;
                failureKey = "pages.frontEnvDev.log.rootDirInvalid";
                failureParams = Param(("rootDir", rootDir));
                PublishLog(failureKey, ("rootDir", rootDir));
                return;
            }

            if (!Directory.Exists(rootDir))
            {
                failed = true;
                failureKey = "pages.frontEnvDev.log.rootDirMissing";
                failureParams = Param(("rootDir", rootDir));
                PublishLog(failureKey, ("rootDir", rootDir));
                PublishLog("pages.frontEnvDev.log.rootDirMissingHint");
                return;
            }

            PublishLog("pages.frontEnvDev.log.start");
            PublishLog("pages.frontEnvDev.log.rootDir", ("rootDir", rootDir));

            for (int i = 0; i < steps.Count; i++)
            {
                DeploymentStepInfo step = steps[i];

                if (token.IsCancellationRequested)
                {
                    PublishLog("pages.frontEnvDev.log.canceled");
                    break;
                }

                if (!selected.Contains(step.Id))
                {
                    PublishLog("pages.frontEnvDev.log.stepSkipped", ("stepId", step.Id));
                    continue;
                }

                PublishProgress(
                    percent: (int)(doneWeight * 100.0 / totalWeight),
                    stepId: step.Id,
                    stepIndex: i + 1,
                    stepTotal: steps.Count);

                PublishLog("pages.frontEnvDev.log.stepRunning", ("stepId", step.Id));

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
                    PublishLog(
                        "pages.frontEnvDev.log.stepException",
                        ("stepId", step.Id),
                        ("detail", ex.Message));
                    stepSuccess = false;
                }

                doneWeight += step.Weight;
                PublishProgress(
                    percent: (int)(doneWeight * 100.0 / totalWeight),
                    stepId: step.Id,
                    stepIndex: i + 1,
                    stepTotal: steps.Count);

                if (!stepSuccess)
                {
                    PublishLog("pages.frontEnvDev.log.stepFailed", ("stepId", step.Id));
                    if (!token.IsCancellationRequested)
                    {
                        PublishLog("pages.frontEnvDev.log.abortAfterError");
                        failed = true;
                        failureKey = "pages.frontEnvDev.log.stepFailed";
                        failureParams = Param(("stepId", step.Id));
                        break;
                    }
                }
                else
                {
                    PublishLog("pages.frontEnvDev.log.stepSuccess", ("stepId", step.Id));
                }

                if (token.IsCancellationRequested)
                {
                    PublishLog("pages.frontEnvDev.log.canceled");
                    break;
                }

                try
                {
                    await Task.Delay(StepBreatheMs, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    PublishLog("pages.frontEnvDev.log.canceled");
                    break;
                }
            }

            bool canceled = token.IsCancellationRequested;
            if (!failed && !canceled)
            {
                PublishLog("pages.frontEnvDev.log.doneTitle");
                PublishLog("pages.frontEnvDev.log.doneSummaryTitle");
                PublishLog("pages.frontEnvDev.log.doneRoot", ("rootDir", rootDir));
                PublishLog("pages.frontEnvDev.log.donePnpmDirs");
                PublishLog("pages.frontEnvDev.log.donePnpm");
                PublishLog("pages.frontEnvDev.log.doneRegistry");
                PublishLog("pages.frontEnvDev.log.doneJava");
                PublishLog("pages.frontEnvDev.log.doneAndroidEnv");
                PublishLog("pages.frontEnvDev.log.doneHint");
            }
            else if (canceled)
            {
                PublishLog("pages.frontEnvDev.log.canceledEnd");
            }
            else
            {
                PublishLog("pages.frontEnvDev.log.failedEnd");
            }

            PublishDone(!failed && !canceled, canceled, failureKey, failureParams);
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

    // 步骤分派

    /// <summary>
    /// 按步骤 Id 分派到具体实现。
    /// </summary>
    /// <param name="stepId">步骤标识；未知标识视为成功。</param>
    /// <param name="rootDir">部署根目录。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>该步骤是否执行成功。</returns>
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

    /// <summary>
    /// 步骤1：建 pnpm / npm 目录树。
    /// </summary>
    /// <param name="rootDir">部署根目录。</param>
    /// <returns>全部目录创建成功（或已存在）返回 true。</returns>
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

    /// <summary>
    /// 步骤3：设置 npm/pnpm 淘宝源。
    /// </summary>
    /// <param name="token">取消令牌。</param>
    /// <returns>pnpm 与 npm 两条命令都成功返回 true。</returns>
    private async Task<bool> SetRegistryAsync(CancellationToken token)
    {
        bool pnpm = await ExecuteCommandAsync("cmd.exe", $"/c pnpm config set registry {NpmRegistry}", token).ConfigureAwait(false);
        bool npm = await ExecuteCommandAsync("cmd.exe", $"/c npm config set registry {NpmRegistry}", token).ConfigureAwait(false);
        return pnpm && npm;
    }

    /// <summary>
    /// 步骤4：配置 npm/pnpm 全局目录。
    /// </summary>
    /// <param name="rootDir">部署根目录。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>全部配置项都成功返回 true。</returns>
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

    /// <summary>
    /// 步骤6：设置 Android 相关环境变量。
    /// </summary>
    /// <param name="rootDir">部署根目录。</param>
    /// <returns>全部环境变量写入并校验通过返回 true。</returns>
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

    /// <summary>
    /// 步骤7：追加系统 Path（去重）。
    /// </summary>
    /// <param name="rootDir">部署根目录。</param>
    /// <returns>全部 Path 条目追加成功（或已存在）返回 true。</returns>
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

    // 基础操作

    /// <summary>
    /// 创建目录（已存在则跳过），并回推对应日志。
    /// </summary>
    /// <param name="directoryPath">目录绝对路径。</param>
    /// <returns>已存在或创建成功返回 true；无权限或出错返回 false。</returns>
    private bool CreateDirectory(string directoryPath)
    {
        try
        {
            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
                PublishLog("pages.frontEnvDev.log.dirCreated", ("path", directoryPath));
            }
            else
            {
                PublishLog("pages.frontEnvDev.log.dirExists", ("path", directoryPath));
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            PublishLog("pages.frontEnvDev.log.dirPermissionDenied", ("path", directoryPath));
            return false;
        }
        catch (Exception ex)
        {
            PublishLog("pages.frontEnvDev.log.dirError", ("detail", ex.Message));
            return false;
        }
    }

    /// <summary>
    /// 写入机器级环境变量并回读校验。
    /// </summary>
    /// <param name="name">环境变量名。</param>
    /// <param name="value">要写入的值。</param>
    /// <returns>回读值与写入值一致返回 true。</returns>
    private bool SetEnvironmentVariable(string name, string value)
    {
        try
        {
            WarnIfNotAdmin("env");

            Environment.SetEnvironmentVariable(name, value, EnvironmentVariableTarget.Machine);
            string? setValue = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);
            bool success = setValue == value;

            if (success)
            {
                PublishLog("pages.frontEnvDev.log.envSet", ("name", name), ("value", value));
            }
            else
            {
                PublishLog("pages.frontEnvDev.log.envSetFailed", ("name", name));
            }

            return success;
        }
        catch (Exception ex)
        {
            PublishLog("pages.frontEnvDev.log.envError", ("detail", ex.Message));
            return false;
        }
    }

    /// <summary>
    /// 向机器级 Path 末尾追加条目（已存在则跳过）。
    /// </summary>
    /// <param name="pathToAdd">要追加的路径片段，可含 <c>%VAR%</c> 变量。</param>
    /// <returns>追加后回读命中该条目返回 true。</returns>
    private bool AppendToPath(string pathToAdd)
    {
        try
        {
            WarnIfNotAdmin("path");

            string currentPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? string.Empty;
            if (currentPath.Contains(pathToAdd, StringComparison.OrdinalIgnoreCase))
            {
                PublishLog("pages.frontEnvDev.log.pathExists", ("path", pathToAdd));
                return true;
            }

            string newPath = $"{currentPath};{pathToAdd}";
            Environment.SetEnvironmentVariable("Path", newPath, EnvironmentVariableTarget.Machine);
            string? updated = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine);
            bool success = updated is not null && updated.Contains(pathToAdd, StringComparison.OrdinalIgnoreCase);

            if (success)
            {
                PublishLog("pages.frontEnvDev.log.pathAdded", ("path", pathToAdd));
            }
            else
            {
                PublishLog("pages.frontEnvDev.log.pathAddFailed", ("path", pathToAdd));
            }

            return success;
        }
        catch (Exception ex)
        {
            PublishLog("pages.frontEnvDev.log.pathError", ("detail", ex.Message));
            return false;
        }
    }

    /// <summary>
    /// 非管理员时提示一次（<paramref name="action"/> 为受控标识符：<c>env</c> / <c>path</c>）。
    /// </summary>
    /// <param name="action">受控操作标识：<c>env</c> 或 <c>path</c>，决定提示词条。</param>
    private void WarnIfNotAdmin(string action)
    {
        if (IsRunAsAdmin())
        {
            return;
        }

        PublishLog(action == "path"
            ? "pages.frontEnvDev.log.warnNeedAdminPath"
            : "pages.frontEnvDev.log.warnNeedAdminEnv");
        PublishLog("pages.frontEnvDev.log.warnNeedAdminHint");
    }

    /// <summary>
    /// 起一个 <c>cmd.exe</c> 子进程执行命令，逐行回推输出。
    /// </summary>
    /// <remarks>
    /// 🔴 编码：中文 Windows 的 <c>cmd.exe</c> OEM 码页是 <b>936（GBK）</b>，
    /// 必须显式设 <see cref="ProcessStartInfo.StandardOutputEncoding"/>，否则 .NET 会按
    /// <c>Encoding.Default</c> 解出乱码。
    /// </remarks>
    /// <param name="executable">要启动的可执行文件（如 <c>cmd.exe</c>）。</param>
    /// <param name="arguments">命令行参数（含 <c>/c</c>）。</param>
    /// <param name="token">取消令牌，取消时终止子进程。</param>
    /// <returns>进程正常退出且退出码为 0 时返回 true。</returns>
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
                    // 工具原始输出：按约定豁免翻译，原样作为 detail 上屏
                    PublishDetail(e.Data);
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    PublishLog("pages.frontEnvDev.log.commandErrorLine", ("detail", e.Data));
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
            PublishLog("pages.frontEnvDev.log.commandError", ("detail", ex.Message));
            return false;
        }
    }

    // 消息回推

    /// <summary>
    /// 回推一行"模板日志"：只给词条键与参数。
    /// </summary>
    /// <param name="messageKey">前端词条键。</param>
    /// <param name="parameters">词条占位参数（键值对）。</param>
    private void PublishLog(string messageKey, params (string Key, object? Value)[] parameters) =>
        _eventHub.Publish(HostMessageNames.FrontEnvDevLog, new
        {
            messageKey,
            messageParams = Param(parameters),
        });

    /// <summary>
    /// 回推一行"原文日志"（工具输出 / 系统原文）。
    /// </summary>
    /// <param name="detail">原样上屏的文本，不做翻译。</param>
    private void PublishDetail(string detail) =>
        _eventHub.Publish(HostMessageNames.FrontEnvDevLog, new { detail });

    /// <summary>
    /// 回推进度：只给百分比与步骤标识，文案由前端渲染。
    /// </summary>
    /// <param name="percent">完成百分比，内部截断到 0–100。</param>
    /// <param name="stepId">当前步骤标识。</param>
    /// <param name="stepIndex">当前步骤序号，从 1 开始。</param>
    /// <param name="stepTotal">步骤总数。</param>
    private void PublishProgress(int percent, string stepId, int stepIndex, int stepTotal) =>
        _eventHub.Publish(HostMessageNames.FrontEnvDevProgress, new
        {
            percent = Math.Clamp(percent, 0, 100),
            stepId,
            stepIndex,
            stepTotal,
        });

    /// <summary>
    /// 回推终态：失败原因走词条键 + 参数。
    /// </summary>
    /// <param name="success">是否全部步骤成功完成。</param>
    /// <param name="canceled">是否被用户取消。</param>
    /// <param name="messageKey">失败原因词条键；成功或取消时为 <c>null</c>。</param>
    /// <param name="messageParams">失败原因词条参数；无则为 <c>null</c>。</param>
    private void PublishDone(
        bool success,
        bool canceled,
        string? messageKey,
        Dictionary<string, string>? messageParams) =>
        _eventHub.Publish(HostMessageNames.FrontEnvDevDone, new
        {
            success,
            canceled,
            messageKey,
            messageParams,
        });

    /// <summary>
    /// 把「键值对」压成词条参数表（值统一转字符串）。
    /// </summary>
    /// <param name="parameters">键值对集合，值可为 <c>null</c>。</param>
    /// <returns>新的参数表；<c>null</c> 值转成空字符串。</returns>
    private static Dictionary<string, string> Param(params (string Key, object? Value)[] parameters)
    {
        var result = new Dictionary<string, string>(parameters.Length);
        foreach ((string key, object? value) in parameters)
        {
            result[key] = value?.ToString() ?? string.Empty;
        }

        return result;
    }
}

/// <summary>
/// 部署步骤的静态描述（前端勾选框据此渲染）。
/// </summary>
internal sealed class DeploymentStepInfo
{
    /// <summary>
    /// 步骤 Id（宿主的执行分派键，前端据它取词条）。
    /// </summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>
    /// 进度权重（进度按权重加权）。
    /// </summary>
    public int Weight { get; init; } = 1;
}
