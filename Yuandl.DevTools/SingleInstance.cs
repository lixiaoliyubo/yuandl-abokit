// 【模块】Yuandl.DevTools/SingleInstance.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Threading;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools;

/// <summary>
/// 单实例守卫：保证同一时刻只有一个 <c>Yuandl.DevTools.exe</c> 进程。
/// </summary>
/// <remarks>
/// <para>
/// 工作方式（进程级互斥 + 跨进程唤醒）：
/// <list type="number">
/// <item>第一个实例用命名 <see cref="Mutex"/>（<see cref="MutexName"/>，Global 域，
///   跨会话/RDP 也生效）持有互斥体，进程存活期间不释放；</item>
/// <item>第二个实例拿不到互斥体 → 命名 <see cref="EventWaitHandle"/>
///   （<see cref="ActivateEventName"/>）置位「请激活已存在的实例」→ 直接退出，
///   用户不会看到两个窗口/两个托盘图标；</item>
/// <item>第一个实例常驻一个后台线程等这个事件，收到即回 UI 线程把窗口唤到前台
///   （行为对齐「再点一次图标 = 唤出已有窗口」的桌面惯例）。</item>
/// </list>
/// </para>
/// <para>
/// 🔴 为什么不用窗口查找（FindWindow / 枚举窗口）：主窗口标题由前端动态推送、
/// 且关闭后可能隐藏到托盘（窗口句柄仍在但不可见），标题匹配既脆弱又绕；
/// 命名内核对象与窗口状态完全解耦。
/// </para>
/// <para>
/// 🔴 为什么 mutex 放 Global 域：Local 域只隔离「本登录会话」，同一用户开两个
/// RDP 会话（或快速用户切换）会各跑一份，共享同一份 SQLite/配置文件 —— 数据损坏
/// 风险远大于误拦成本。Global 域对所有会话生效，语义才是「这台机器上只跑一份」。
/// </para>
/// <para>
/// 例外：`--selftest`（桥接自检，要求能和运行中的实例并存）与
/// `--multi-instance`（开发调试用，例如隔离 user-data 起第二个验证实例）
/// 会跳过守卫，见 <see cref="IsBypassRequested"/>。
/// </para>
/// </remarks>
internal sealed class SingleInstance : IDisposable
{
    /// <summary>
    /// 互斥体名（Global 域，跨会话唯一）。
    /// </summary>
    private const string MutexName = @"Global\Yuandl.DevTools.SingleInstance";

    /// <summary>
    /// 「请激活已存在的实例」事件名（Global 域）。
    /// </summary>
    private const string ActivateEventName = @"Global\Yuandl.DevTools.Activate";

    /// <summary>
    /// 本实例持有的互斥体（未获得时为 null）。
    /// </summary>
    private Mutex? _mutex;

    /// <summary>
    /// 监听「激活请求」的后台等待线程。
    /// </summary>
    private Thread? _listener;

    /// <summary>
    /// 等待线程的退出信号（Dispose 时置位）。
    /// </summary>
    private CancellationTokenSource? _listenerCts;

    /// <summary>
    /// 是否成功获得单实例权（true = 本实例是"第一个"）。
    /// </summary>
    public bool Acquired { get; private set; }

    /// <summary>
    /// 尝试成为唯一实例。
    /// </summary>
    /// <param name="onActivateRequested">收到其它实例的「激活请求」时回调（已在 <see cref="SingleInstance"/> 内部切回调用方指定的调度上下文之前触发 —— 回调里自行切 UI 线程）。</param>
    /// <returns>true = 获得单实例权，可继续启动；false = 已有实例在跑，本进程应退出。</returns>
    public bool TryAcquire(Action onActivateRequested)
    {
        bool createdNew;
        _mutex = new Mutex(initiallyOwned: true, MutexName, out createdNew);

        if (createdNew)
        {
            // createdNew=true 时 TryAcquire 不会失败（同一对象构造即持有），只防防御性断言
            Acquired = _mutex.WaitOne(TimeSpan.Zero);
            if (!Acquired)
            {
                return false;
            }

            StartActivateListener(onActivateRequested);
            return true;
        }

        // 互斥体已存在（另一实例持有）→ 通知它激活，本进程退出
        Acquired = false;
        try
        {
            using EventWaitHandle? activate =
                EventWaitHandle.OpenExisting(ActivateEventName);
            activate.Set();
        }
        catch (Exception ex)
        {
            // 事件没开出来（旧实例版本早于单实例功能 / 权限异常）：
            // 打开失败不影响"第二实例退出"这个主语义，只是已有窗口无法自动唤起
            StartupDiagnostics.Write($"[单实例] 通知已有实例激活失败：{ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// 启动后台等待线程：监听「激活请求」事件并回调。
    /// </summary>
    /// <param name="onActivateRequested">激活回调。</param>
    private void StartActivateListener(Action onActivateRequested)
    {
        try
        {
            _listenerCts = new CancellationTokenSource();
            EventWaitHandle activate = EventWaitHandleAclHelper.OpenOrCreate(ActivateEventName);
            CancellationToken token = _listenerCts.Token;

            _listener = new Thread(() =>
            {
                try
                {
                    // WaitHandle.WaitAny 轮换等两个句柄：事件触发 → 回调；取消 → 退出
                    WaitHandle[] handles = [activate, token.WaitHandle];
                    while (WaitHandle.WaitAny(handles) == 0)
                    {
                        onActivateRequested();
                    }
                }
                catch (ObjectDisposedException)
                {
                    // 正常关闭路径：句柄已释放，线程退出
                }
                catch (Exception ex)
                {
                    // 监听线程死了不能拖垮应用，只是"再点图标唤不醒"这一个功能退化
                    StartupDiagnostics.Write($"[单实例] 激活监听线程退出：{ex.Message}");
                }
            })
            {
                IsBackground = true,
                Name = "SingleInstanceActivateListener",
            };
            _listener.Start();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[单实例] 激活监听初始化失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 是否请求绕过单实例守卫。
    /// </summary>
    /// <param name="args">启动参数。</param>
    /// <remarks>
    /// `--selftest`（桥接自检）与 `--multi-instance`（开发期隔离调试）均跳过守卫。
    /// </remarks>
    /// <returns>true = 跳过守卫。</returns>
    public static bool IsBypassRequested(string[] args) =>
        args.Contains("--selftest", StringComparer.OrdinalIgnoreCase) ||
        args.Contains("--multi-instance", StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public void Dispose()
    {
        _listenerCts?.Cancel();

        // 🔴 只有"持有者"才该释放互斥体；未持有（第二实例）也要释放自己 new 出来的对象
        if (_mutex is not null)
        {
            try
            {
                if (Acquired)
                {
                    _mutex.ReleaseMutex();
                }
            }
            catch (ApplicationException)
            {
                // 当前线程未持有（不应发生，防御）
            }

            _mutex.Dispose();
            _mutex = null;
        }

        _listenerCts?.Dispose();
        _listenerCts = null;
        _listener = null;
    }
}

/// <summary>
/// 命名 <see cref="EventWaitHandle"/> 的打开/创建助手。
/// </summary>
internal static class EventWaitHandleAclHelper
{
    /// <summary>
    /// 打开已存在的命名事件；不存在则创建（首发实例先启动、监听先于第二实例通知）。
    /// </summary>
    /// <param name="name">事件名（Global 域）。</param>
    /// <returns>事件句柄（调用方不释放 —— 进程退出即回收，避免监听线程竞态）。</returns>
    public static EventWaitHandle OpenOrCreate(string name)
    {
        try
        {
            return EventWaitHandle.OpenExisting(name);
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return new EventWaitHandle(initialState: false, EventResetMode.AutoReset, name);
        }
    }
}
