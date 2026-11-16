// 【宿主桥接】Yuandl.DevTools/Bridge/utility/NativeBridge.Widget.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.calendarWidget.*
// 【调用链】设置页/挂件卡 .vue → hostApi.calendarWidget.<方法> → invokeDomain("native", …) → 本文件 → CalendarWidgetManager
// 【口径】2026-11-14 挂件改纯 XAML 渲染后，档位与"回到日历页"原本只在挂件右键菜单里；
//         同日追加 CalendarWidgetSetPreset / CalendarWidgetSetAutoShow，让设置页也能直接设置；
//         挂件本体（窗口/数据/管理器）已迁到 Yuandl.Services.Desktop（Views + Calendar）
using Yuandl.Services.Desktop.Calendar;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域的桌面挂件能力（日历挂件的显示 / 隐藏 / 状态）。
/// </summary>
/// <remarks>
/// <para>
/// 挂件能力刻意挂在 <c>native</c> 域下、而不是新开一个 <c>widget</c> 域：
/// 它本质是窗口级系统能力（和 <c>NewWindow</c> / <c>StartWindowDrag</c> 同级），
/// 新开域会让前端多一套"域是否可用"的探测分支，却没有对应的隔离收益。
/// </para>
/// <para>
/// 🔴 所有方法都必须切回 UI 线程：挂件是 WPF 窗口，窗口的 Show/Hide/Topmost
/// 都只能在创建它的线程上操作；桥接方法由 WebView2 的调用线程进入，
/// 不切线程会拿到 <c>InvalidOperationException</c>（调用线程无法访问此对象）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 显示桌面日历挂件（已在显示时只对齐置顶状态，不重建窗口）。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为最新挂件状态。</returns>
    public Task<string> CalendarWidgetShow()
    {
        try
        {
            _dispatcher.Invoke(() => CalendarWidgetManager.Current.Show());
            return Task.FromResult(BuildCalendarWidgetStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 显示日历挂件失败");
            return Task.FromResult(
                BridgeResult.FailJson("WidgetShowFailed", ex.Message, "pages.host.detail.failed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 隐藏桌面日历挂件（窗口保留，再次显示无需重建 WebView2）。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为最新挂件状态。</returns>
    public Task<string> CalendarWidgetHide()
    {
        try
        {
            _dispatcher.Invoke(() => CalendarWidgetManager.Current.Hide());
            return Task.FromResult(BuildCalendarWidgetStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 隐藏日历挂件失败");
            return Task.FromResult(
                BridgeResult.FailJson("WidgetHideFailed", ex.Message, "pages.host.detail.failed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 切换桌面日历挂件的显示状态（日历页「钉到桌面」按钮用）。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为切换后的挂件状态。</returns>
    public Task<string> CalendarWidgetToggle()
    {
        try
        {
            _dispatcher.Invoke(() => CalendarWidgetManager.Current.Toggle());
            return Task.FromResult(BuildCalendarWidgetStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 切换日历挂件失败");
            return Task.FromResult(
                BridgeResult.FailJson("WidgetToggleFailed", ex.Message, "pages.host.detail.failed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 读取桌面日历挂件的当前状态。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为 <c>{ available, visible, preset }</c>。</returns>
    /// <remarks>
    /// 🔴 <c>available</c> 恒为 <see langword="true"/>：挂件是宿主内建能力，
    /// 只有"宿主不可用"（浏览器直开）时前端才拿不到本方法 —— 那种情况下
    /// 调用本身就会抛 <c>HostUnavailableError</c>，不需要再用字段表达。
    /// </remarks>
    public Task<string> CalendarWidgetState()
    {
        try
        {
            return Task.FromResult(BuildCalendarWidgetStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 读取日历挂件状态失败");
            return Task.FromResult(
                BridgeResult.FailJson("WidgetStateFailed", ex.Message, "pages.host.detail.readFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 切换挂件尺寸档位（日历页与挂件右键菜单共用一个设置）。
    /// </summary>
    /// <param name="preset">档位名：<c>compact</c> / <c>standard</c> / <c>full</c>；未知值按标准档处理。</param>
    /// <returns>统一响应；<c>data</c> 为最新挂件状态（<c>preset</c> 为归一化后的实际档位）。</returns>
    /// <remarks>
    /// 档位是持久化偏好：挂件没显示时也能设，等下次显示时按该档位排版。
    /// </remarks>
    public Task<string> CalendarWidgetSetPreset(string preset)
    {
        try
        {
            _dispatcher.Invoke(() => CalendarWidgetManager.Current.SetPreset(preset));
            return Task.FromResult(BuildCalendarWidgetStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 设置尺寸档位失败");
            return Task.FromResult(
                BridgeResult.FailJson("WidgetPresetFailed", ex.Message, "pages.host.detail.writeFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 设置是否随宿主启动自动显示挂件（日历页开关，与挂件右键菜单同一份偏好）。
    /// </summary>
    /// <param name="enabled"><c>true</c> 开启；其它值视为关闭（桥接参数只支持字符串）。</param>
    /// <returns>统一响应；<c>data</c> 为最新挂件状态。</returns>
    public Task<string> CalendarWidgetSetAutoShow(string enabled)
    {
        try
        {
            bool value = string.Equals(enabled?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            _dispatcher.Invoke(() => CalendarWidgetManager.Current.SetAutoShow(value));
            return Task.FromResult(BuildCalendarWidgetStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 设置启动自动显示失败");
            return Task.FromResult(
                BridgeResult.FailJson("WidgetAutoShowFailed", ex.Message, "pages.host.detail.writeFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 设置挂件天气条开关（设置页与挂件右键菜单同一份偏好）。
    /// </summary>
    /// <param name="enabled"><c>true</c> 显示天气；其它值视为关闭（桥接参数只支持字符串）。</param>
    /// <returns>统一响应；<c>data</c> 为最新挂件状态。</returns>
    public Task<string> CalendarWidgetSetWeather(string enabled)
    {
        try
        {
            bool value = string.Equals(enabled?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            _dispatcher.Invoke(() => CalendarWidgetManager.Current.SetWeatherEnabled(value));
            return Task.FromResult(BuildCalendarWidgetStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 设置天气开关失败");
            return Task.FromResult(
                BridgeResult.FailJson("WidgetWeatherFailed", ex.Message, "pages.host.detail.writeFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 设置挂件天气城市（设置页下拉选中后调用）。
    /// </summary>
    /// <param name="optionsJson">
    /// 参数 JSON：<c>{ city, latitude?, longitude? }</c>；<c>city</c> 空串表示用默认城市。
    /// 带经纬度时宿主直接使用（前端搜索结果自带准确坐标），不带才按城市名自行解析。
    /// </param>
    /// <returns>统一响应；<c>data</c> 为最新挂件状态（<c>weatherCity</c> 为归一化后的城市名）。</returns>
    /// <remarks>
    /// 🔴 剩余的城市名解析（没带坐标时）放在挂件侧异步做（<c>CalendarWidgetWeather</c>）：
    /// 桥接方法要保持"调用即返回"，不能因为一次网络请求把设置页的保存按钮卡住。
    /// </remarks>
    public Task<string> CalendarWidgetSetWeatherCity(string optionsJson)
    {
        try
        {
            WidgetWeatherCityOptions? options = BridgeJson.Deserialize<WidgetWeatherCityOptions>(optionsJson);
            _dispatcher.Invoke(() => CalendarWidgetManager.Current.SetWeatherCity(
                options?.City,
                options?.Latitude,
                options?.Longitude));
            return Task.FromResult(BuildCalendarWidgetStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 设置天气城市失败");
            return Task.FromResult(
                BridgeResult.FailJson("WidgetWeatherCityFailed", ex.Message, "pages.host.detail.writeFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 组装挂件状态的统一响应。
    /// </summary>
    /// <returns>序列化后的 <c>BridgeResult</c> 字符串。</returns>
    private static string BuildCalendarWidgetStateJson()
    {
        CalendarWidgetManager manager = CalendarWidgetManager.Current;

        return BridgeResult.OkJson(new
        {
            available = true,
            visible = manager.IsVisible,
            preset = manager.Preset,
            autoShow = manager.AutoShow,
            weatherEnabled = manager.WeatherEnabled,
            weatherCity = manager.WeatherCity,
        });
    }
}

/// <summary>
/// <see cref="NativeBridge.CalendarWidgetSetWeatherCity"/> 的参数。
/// </summary>
internal sealed class WidgetWeatherCityOptions
{
    /// <summary>
    /// 城市名；空串/null 表示用默认城市。
    /// </summary>
    public string? City { get; set; }

    /// <summary>
    /// 纬度（可选）—— 前端搜索选点时下发，宿主直接使用，跳过城市名解析。
    /// </summary>
    public double? Latitude { get; set; }

    /// <summary>
    /// 经度（可选）—— 与 <see cref="Latitude"/> 成对出现才生效。
    /// </summary>
    public double? Longitude { get; set; }
}
