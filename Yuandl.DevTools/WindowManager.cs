using Yuandl.DevTools.Web;

namespace Yuandl.DevTools;

/// <summary>
/// 应用级窗口管理。
/// </summary>
/// <remarks>
/// <para>
/// 多窗口下，**应用级资源**（全局热键、托盘、WebView2 环境）与**窗口级资源**
/// （WebView2 控件、宿主对象、消息通道、导航状态）必须分清。
/// 本类只负责后者中的"窗口集合"这一层，前者由 <see cref="App"/> 持有。
/// </para>
/// <para>
/// 默认关闭行为是"最小化到托盘"而非退出，因此窗口可以被隐藏后再次唤出 ——
/// <see cref="EnsureVisible"/> 就是为热键 / 托盘点击准备的入口。
/// </para>
/// </remarks>
internal sealed class WindowManager : IDisposable
{
    private readonly List<MainWindow> _windows = [];

    /// <summary>
    /// 最后一个窗口被关闭（不是隐藏到托盘）后触发。
    /// </summary>
    /// <remarks>
    /// 🔴 必须存在：<see cref="App.ShutdownMode"/> 是
    /// <c>OnExplicitShutdown</c>（常驻型应用），**窗口全关也不会退出进程**。
    ///    所以「关闭即退出」不能只靠窗口自己关掉，还得有人在这里补一次退出。
    /// </remarks>
    public event Action? AllClosed;

    /// <summary>
    /// 某窗口首次隐藏到托盘时调用（由 App 弹气泡提示 —— 托盘是应用级资源）。
    /// </summary>
    private readonly Action _onWindowHiddenToTray;

    public WindowManager(Action onWindowHiddenToTray) => _onWindowHiddenToTray = onWindowHiddenToTray;

    /// <summary>
    /// 当前打开的窗口（含已隐藏到托盘的）。
    /// </summary>
    public IReadOnlyList<MainWindow> Windows => _windows;

    /// <summary>
    /// 打开一个新窗口，可指定初始路由。
    /// </summary>
    /// <param name="route">初始路由；<see langword="null"/> 表示用默认路由。</param>
    /// <param name="offscreen">
    /// 是否先显示在屏幕外。仅**首个窗口**在启动加载动画期间为 true
    /// （见 <see cref="MainWindow.MoveOffscreenForStartup"/>）：
    /// WebView2 需要"可见的窗口"才会正常初始化与渲染，挪出屏幕是唯一既不闪白屏、
    /// 又不影响加载的做法。
    /// </param>
    public MainWindow Open(string? route = null, bool offscreen = false)
    {
        MainWindow window = new(route);

        window.Closed += OnWindowClosed;
        window.HiddenToTray += (_, _) => _onWindowHiddenToTray();

        _windows.Add(window);

        // 🔴 必须在 Show 之前：WindowStartupLocation 只在首次显示时生效
        if (offscreen)
        {
            window.MoveOffscreenForStartup();
        }

        window.Show();

        StartupDiagnostics.Write(
            $"[窗口] 新建，现有 {_windows.Count} 个；route = {route ?? "(默认)"}"
            + (offscreen ? "（启动期间置于屏幕外）" : string.Empty));

        return window;
    }

    /// <summary>
    /// 取一个"应当被唤出"的窗口：优先已可见的，其次最近一个，都没有则新建。
    /// </summary>
    /// <remarks>
    /// 用于全局热键与托盘点击 —— 语义是"把工具集带到用户面前"，
    /// 而不是"新建一个窗口"，所以已可见时不重复创建。
    /// </remarks>
    public MainWindow EnsureVisible()
    {
        MainWindow? target = _windows.LastOrDefault(window => window.IsVisible) ?? _windows.LastOrDefault();

        if (target is null)
        {
            return Open();
        }

        target.RestoreFromTray();
        return target;
    }

    /// <summary>
    /// 把所有窗口隐藏到托盘。
    /// </summary>
    public void HideAll()
    {
        foreach (MainWindow window in _windows)
        {
            window.HideToTray();
        }
    }

    /// <summary>
    /// 向所有窗口的前端广播事件（宿主侧事件对所有窗口都有效）。
    /// </summary>
    public void PublishToAll(string name, object? payload)
    {
        foreach (MainWindow window in _windows)
        {
            window.PublishEvent(name, payload);
        }
    }

    public void Dispose()
    {
        // 先拷贝：Close 会同步触发 Closed，从而修改 _windows
        foreach (MainWindow window in _windows.ToList())
        {
            window.CloseForExit();
        }

        _windows.Clear();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not MainWindow window)
        {
            return;
        }

        window.Closed -= OnWindowClosed;
        _windows.Remove(window);

        StartupDiagnostics.Write($"[窗口] 关闭，剩余 {_windows.Count} 个");

        // 退出流程自己关的窗口也会走到这里（Dispose → CloseForExit），
        // 是否真的退出由 App 判定（它有 _exiting 守卫）。
        if (_windows.Count == 0)
        {
            AllClosed?.Invoke();
        }
    }
}
