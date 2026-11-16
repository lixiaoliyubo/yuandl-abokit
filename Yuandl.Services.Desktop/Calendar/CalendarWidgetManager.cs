// 【模块】Yuandl.Services.Desktop/Calendar/CalendarWidgetManager.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.calendarWidget.*（Yuandl.Web/src/api/host.ts）
// 【性质】桌面日历挂件的生命周期管理（单例）：显示 / 隐藏 / 尺寸档位 / 位置记忆
// 🔴 2026-11-14 起挂件不置顶（Topmost 恒为 false），相关内容已整体移除；
//    同日从 Yuandl.DevTools/Widgets 迁入桌面服务层（窗口 → Views，数据/管理 → Calendar）

using System.Windows;
using System.Windows.Threading;
using Yuandl.Services.Desktop.Views;

namespace Yuandl.Services.Desktop.Calendar;

/// <summary>
/// 桌面日历挂件的管理器。
/// </summary>
/// <remarks>
/// <para>
/// 挂件是**应用级单例**：整个进程只有一个挂件窗口，系统设置页的挂件卡、
/// 挂件自己的右键菜单、启动恢复三条路径都改同一份状态，所以状态必须收在一个地方，
/// 否则会出现"两个窗口各记一套、互相覆盖"的经典问题。
/// </para>
/// <para>
/// 🔴 隐藏用 <see cref="System.Windows.Window.Hide"/> 而不是关闭：隐藏保留窗口实例与已算好的黄历数据，
/// 再次"钉住"是一帧之内的事；关掉再开要重走 XAML 加载 + 农历换算（肉眼可见的闪一下）。
/// </para>
/// </remarks>
internal sealed class CalendarWidgetManager : IDisposable
{
    /// <summary>
    /// 启动恢复时延 —— 让主窗口先完成首屏渲染，挂件不与之争夺 GPU 与代码缓存。
    /// </summary>
    private static readonly TimeSpan StartupRestoreDelay = TimeSpan.FromMilliseconds(1200);

    /// <summary>
    /// 惰性单例（首次访问时读偏好文件）。
    /// </summary>
    private static readonly Lazy<CalendarWidgetManager> LazyInstance = new(() => new());

    /// <summary>
    /// 持久化偏好（挂件窗口与本管理器共享同一实例）。
    /// </summary>
    private readonly CalendarWidgetOptions _options = CalendarWidgetOptions.Load();

    /// <summary>
    /// 挂件窗口；未创建或已销毁时为 <see langword="null"/>。
    /// </summary>
    private CalendarWidgetWindow? _window;

    /// <summary>
    /// 是否已释放（退出流程之后不再响应任何显示请求）。
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// 获取全局唯一的挂件管理器。
    /// </summary>
    public static CalendarWidgetManager Current => LazyInstance.Value;

    /// <summary>
    /// 挂件当前是否可见。
    /// </summary>
    public bool IsVisible => !_disposed && _window?.IsVisible == true;

    /// <summary>
    /// 挂件当前尺寸档位（见 <see cref="CalendarWidgetPresets"/>）。
    /// </summary>
    public string Preset => _window?.CurrentPreset ?? _options.Preset;

    /// <summary>
    /// 是否随宿主启动自动显示挂件。
    /// </summary>
    public bool AutoShow => _options.AutoShow;

    /// <summary>
    /// 挂件是否显示天气条。
    /// </summary>
    public bool WeatherEnabled => _options.WeatherEnabled;

    /// <summary>
    /// 天气城市名（空串表示自动用默认城市）。
    /// </summary>
    public string WeatherCity => _options.WeatherCity;

    /// <summary>
    /// 用户在挂件右键菜单点了「回到日历页」。
    /// </summary>
    /// <remarks>
    /// 🔴 宿主（<c>App</c>）订阅它去唤出主窗口并推路由消息 —— 桌面服务层**不能**反向引用
    /// <c>Yuandl.DevTools</c> 的 <c>WindowManager</c>（会破坏单向依赖），所以用事件把
    /// "要跳转"这个意图抛给壳层，跳转细节由壳决定。
    /// </remarks>
    public event Action? OpenCalendarPageRequested;

    /// <summary>
    /// 显示挂件（已显示时只把它显示出来，不重建窗口）。
    /// </summary>
    /// <remarks>
    /// 🔴 刻意不调用 <see cref="System.Windows.Window.Activate"/>：挂件的定位是"瞥一眼"，
    /// 抢走焦点会把用户正在主程序里输入的光标打断。
    /// 🔴 也不再设置 <see cref="System.Windows.Window.Topmost"/>：用户 2026-11-14 明确要求挂件不置顶。
    /// </remarks>
    public void Show()
    {
        if (_disposed)
        {
            return;
        }

        CalendarWidgetWindow window = EnsureWindow();

        if (!window.IsVisible)
        {
            window.Show();
        }

        _options.Visible = true;
        _options.Save();

        AppLog.Info("[挂件] 已显示桌面日历");
    }

    /// <summary>
    /// 隐藏挂件（保留窗口实例，下次秒开）。
    /// </summary>
    public void Hide()
    {
        _window?.HideWidget();
        AppLog.Info("[挂件] 已隐藏桌面日历");
    }

    /// <summary>
    /// 切换显示状态。
    /// </summary>
    /// <returns>切换后是否可见。</returns>
    public bool Toggle()
    {
        if (IsVisible)
        {
            Hide();
            return false;
        }

        Show();
        return IsVisible;
    }

    /// <summary>
    /// 切换尺寸档位。
    /// </summary>
    /// <param name="preset">档位名（见 <see cref="CalendarWidgetPresets"/>）。</param>
    /// <returns>实际生效的档位名。</returns>
    public string SetPreset(string preset)
    {
        if (_window is null)
        {
            string normalized = CalendarWidgetPresets.Normalize(preset);
            _options.Preset = normalized;
            _options.Save();
            return normalized;
        }

        return _window.ApplyPreset(preset);
    }

    /// <summary>
    /// 设置是否随宿主启动自动显示挂件（设置页开关 / 挂件右键菜单共用）。
    /// </summary>
    /// <param name="autoShow"><see langword="true"/> 表示下次启动自动显示。</param>
    /// <returns>设置后的值。</returns>
    /// <remarks>
    /// 🔴 开启时同步把 <see cref="CalendarWidgetOptions.Visible"/> 置真：
    /// 用户在设置页开「启动时显示」表达的意图就是"以后启动要看到它"，
    /// 否则若此刻挂件是收起的，<see cref="RestoreOnStartup"/> 的双条件会把它拦住。
    /// </remarks>
    public bool SetAutoShow(bool autoShow)
    {
        _options.AutoShow = autoShow;

        if (autoShow)
        {
            _options.Visible = true;
        }

        _options.Save();
        return autoShow;
    }

    /// <summary>
    /// 设置挂件是否显示天气条（设置页开关与挂件右键菜单共用一个设置）。
    /// </summary>
    /// <param name="enabled"><see langword="true"/> 显示天气。</param>
    /// <returns>设置后的值。</returns>
    public bool SetWeatherEnabled(bool enabled)
    {
        _options.WeatherEnabled = enabled;
        _options.Save();

        if (_window is { } window)
        {
            _ = window.RefreshWeatherAsync(force: true);
        }

        return enabled;
    }

    /// <summary>
    /// 设置天气城市（设置页下拉选中后调用）。
    /// </summary>
    /// <param name="city">城市名；空串表示回到默认城市。</param>
    /// <param name="latitude">前端选点下发的纬度（可选）。</param>
    /// <param name="longitude">前端选点下发的经度（可选）。</param>
    /// <returns>实际生效的城市名。</returns>
    /// <remarks>
    /// <para>
    /// 🔴 前端选点带了坐标时直接存用（Open-Meteo 中文库里不少地级市搜不到，
    /// 同名村级点还会抢位 —— 2026-11-16 实测「东莞」解析成了湛江的村子）；
    /// 没带坐标才清掉缓存，让挂件按城市名自行解析。
    /// </para>
    /// <para>
    /// 🔴 改城市必须重置坐标（带新坐标或清空），否则会拿"新城市名 + 旧坐标"查天气，
    /// 挂着北京的皮显示上海的天气。
    /// </para>
    /// </remarks>
    public string SetWeatherCity(string? city, double? latitude = null, double? longitude = null)
    {
        string normalized = string.IsNullOrWhiteSpace(city)
            ? CalendarWidgetWeather.DefaultCity
            : city.Trim();

        _options.WeatherCity = normalized;
        if (latitude is { } lat && longitude is { } lon)
        {
            _options.WeatherLatitude = lat;
            _options.WeatherLongitude = lon;
        }
        else
        {
            _options.WeatherLatitude = null;
            _options.WeatherLongitude = null;
        }
        _options.Save();

        if (_window is { } window)
        {
            _ = window.RefreshWeatherAsync(force: true);
        }

        return normalized;
    }

    /// <summary>
    /// 按用户设置恢复挂件显示。
    /// </summary>
    /// <remarks>
    /// 🔴 双条件才恢复：<see cref="CalendarWidgetOptions.AutoShow"/>（用户在挂件右键菜单
    /// 显式开启，默认关）**且**上次退出时是显示状态 —— 用户 2026-11-14 明确要求
    /// "系统启动时不要默认启动钉日历"，此前只看 Visible 导致每次启动都弹出来。
    /// 🔴 延迟执行：启动期主窗口正在初始化，挂件不与之争夺渲染资源。
    /// </remarks>
    public void RestoreOnStartup()
    {
        if (_disposed || !_options.AutoShow || !_options.Visible)
        {
            return;
        }

        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        // 🔴 用一次性 DispatcherTimer 而不是 InvokeAsync(delay)：后者带 delay 的重载
        //    在部分目标框架组合上不可用，且计时器写法与宿主其它延迟动作保持一致。
        DispatcherTimer timer = new(
            StartupRestoreDelay,
            DispatcherPriority.ApplicationIdle,
            (sender, _) =>
            {
                ((DispatcherTimer)sender!).Stop();
                if (!_disposed)
                {
                    Show();
                }
            },
            dispatcher);

        timer.Start();
    }

    /// <summary>
    /// 销毁挂件窗口（退出流程调用）。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        CalendarWidgetWindow? window = _window;
        _window = null;

        // 🔴 先记住"当前是否显示"，再关窗：ForceClose 会触发 Closing，
        //    此时不能再走 HideWidget 的"写入不可见"分支，否则下次启动不会恢复。
        _options.Visible = window?.IsVisible == true;
        _options.Save();

        window?.ForceClose();
    }

    /// <summary>
    /// 取（必要时创建）挂件窗口。
    /// </summary>
    /// <returns>可用的挂件窗口实例。</returns>
    private CalendarWidgetWindow EnsureWindow()
    {
        if (_window is { } existing)
        {
            return existing;
        }

        CalendarWidgetWindow window = new(_options);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }
        };

        // 挂件右键菜单「回到日历页」：窗口只表达意图，跳转由壳层（App）订阅执行
        window.CalendarPageRequested += (_, _) => OpenCalendarPageRequested?.Invoke();

        _window = window;
        return window;
    }
}
