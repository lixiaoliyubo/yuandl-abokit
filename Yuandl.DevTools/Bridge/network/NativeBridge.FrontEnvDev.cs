using Yuandl.DevTools.Services.FrontEnvDev;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 一键前端开发环境部署（FrontEnvDev 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在宿主</b>：起 <c>cmd.exe</c> 装 pnpm、写 <c>HKLM</c> 机器级环境变量、
/// 改系统 <c>Path</c>、枚举固定盘 —— 全是系统边界操作，WebView2 沙箱做不到也不该做。
/// </para>
/// <para>
/// <b>交互形态：一次发起 + 消息回推</b>。<see cref="FrontEnvDevStart"/> 立刻返回，
/// 日志走 <see cref="HostMessageNames.FrontEnvDevLog"/>、进度走
/// <see cref="HostMessageNames.FrontEnvDevProgress"/>、终态走 <see cref="HostMessageNames.FrontEnvDevDone"/>。
/// </para>
/// <para>
/// 🔴 <b>权限</b>：写系统环境变量/Path 需要管理员。页面在发起前用
/// <see cref="FrontEnvDevState"/> 拿 <c>isAdmin</c> 做提示，由<b>前端</b>弹确认（宿主不再弹
/// WPF 对话框，保持"外壳原生、内容 Vue"的分工）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private FrontEnvDevSession? _frontEnvDevSession;

    private readonly object _frontEnvDevGate = new();

    private FrontEnvDevSession GetFrontEnvDevSession()
    {
        lock (_frontEnvDevGate)
        {
            return _frontEnvDevSession ??= new FrontEnvDevSession(_eventHub);
        }
    }

    /// <summary>
    /// 取页面初始状态：可用固定盘、默认根目录、是否管理员、步骤列表。
    /// </summary>
    public Task<string> FrontEnvDevState()
    {
        try
        {
            List<string> drives = FrontEnvDevSession.ListFixedDrives();
            return Task.FromResult(BridgeResult.OkJson(new
            {
                drives,
                defaultRootDir = drives.Count > 0 ? drives[0] : "D:\\",
                // 默认根目录兜底为 "D:\\"（无盘时兜底）
                fallbackRootDir = "D:\\",
                isAdmin = FrontEnvDevSession.IsRunAsAdmin(),
                steps = FrontEnvDevSession.ListSteps(),
                registry = FrontEnvDevSession.NpmRegistry,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("FrontEnvDevStateFailed", ex));
        }
    }

    /// <summary>
    /// 探测当前是否管理员（页面在发起前/挂载时刷新用）。
    /// </summary>
    public Task<string> FrontEnvDevIsAdmin() =>
        Task.FromResult(BridgeResult.OkJson(new { isAdmin = FrontEnvDevSession.IsRunAsAdmin() }));

    /// <summary>
    /// 启动一次部署。
    /// </summary>
    /// <param name="inputJson">
    /// 入参 JSON：<c>{ rootDir, steps:[stepId…] }</c>。
    /// </param>
    public Task<string> FrontEnvDevStart(string inputJson)
    {
        try
        {
            StartInput? input = BridgeJson.Deserialize<StartInput>(inputJson);
            if (input is null || string.IsNullOrWhiteSpace(input.RootDir))
            {
                return Task.FromResult(BridgeResult.FailJson("FrontEnvDevInvalid", string.Empty, "pages.host.errors.FrontEnvDevInvalid"));
            }

            var stepIds = input.Steps ?? new List<string>();
            if (stepIds.Count == 0)
            {
                return Task.FromResult(BridgeResult.FailJson("FrontEnvDevNoSteps", string.Empty, "pages.host.errors.FrontEnvDevNoSteps"));
            }

            FrontEnvDevSession session = GetFrontEnvDevSession();
            if (session.IsRunning)
            {
                return Task.FromResult(BridgeResult.FailJson("FrontEnvDevBusy", string.Empty, "pages.host.errors.FrontEnvDevBusy"));
            }

            session.Start(input.RootDir, stepIds);
            return Task.FromResult(BridgeResult.OkJson(new { started = true }));
        }
        catch (InvalidOperationException ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("FrontEnvDevBusy", ex));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("FrontEnvDevStartFailed", ex));
        }
    }

    /// <summary>
    /// 取消进行中的部署（「取消」按钮）。
    /// </summary>
    public Task<string> FrontEnvDevCancel()
    {
        try
        {
            bool canceled = GetFrontEnvDevSession().Cancel();
            return Task.FromResult(BridgeResult.OkJson(new { canceled }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("FrontEnvDevCancelFailed", ex));
        }
    }

    /// <summary>
    /// 页面卸载时释放（等同取消）。
    /// </summary>
    public Task<string> FrontEnvDevReset()
    {
        try
        {
            bool canceled = GetFrontEnvDevSession().Reset();
            return Task.FromResult(BridgeResult.OkJson(new { canceled }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("FrontEnvDevResetFailed", ex));
        }
    }

    /// <summary>
    /// <c>FrontEnvDevStart</c> 的入参。
    /// </summary>
    private sealed class StartInput
    {
        public string? RootDir { get; set; }
        public List<string>? Steps { get; set; }
    }
}
