// 【宿主桥接】Yuandl.DevTools/Bridge/utility/NativeBridge.Island.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.dynamicIsland.*
// 【调用链】设置页/番茄页 .vue → hostApi.dynamicIsland.<方法> → invokeDomain("native", …) → 本文件 → DynamicIslandManager
// 【口径】与日历挂件同款：岛能力挂在 native 域下；所有方法切回 UI 线程
using System.Text.Json;
using Yuandl.Services.Desktop.DynamicIsland;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域的灵动岛能力（显示 / 隐藏 / 吸附位置 / 前端推送数据）。
/// </summary>
/// <remarks>
/// <para>
/// 与日历挂件同款分层：岛本体（窗口/场景状态机）在桌面服务层
/// <c>Yuandl.Services.Desktop/DynamicIsland</c>，本文件只做线程切换与 JSON 适配。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 显示灵动岛（需已启用）。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为最新岛状态。</returns>
    public Task<string> DynamicIslandShow()
    {
        try
        {
            _dispatcher.Invoke(() => DynamicIslandManager.Current.Show());
            return Task.FromResult(BuildDynamicIslandStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[灵动岛] 显示失败");
            return Task.FromResult(
                BridgeResult.FailJson("IslandShowFailed", ex.Message, "pages.host.detail.failed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 隐藏灵动岛（窗口保留）。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为最新岛状态。</returns>
    public Task<string> DynamicIslandHide()
    {
        try
        {
            _dispatcher.Invoke(() => DynamicIslandManager.Current.Hide());
            return Task.FromResult(BuildDynamicIslandStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[灵动岛] 隐藏失败");
            return Task.FromResult(
                BridgeResult.FailJson("IslandHideFailed", ex.Message, "pages.host.detail.failed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 切换显示状态。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为最新岛状态。</returns>
    public Task<string> DynamicIslandToggle()
    {
        try
        {
            _dispatcher.Invoke(() => DynamicIslandManager.Current.Toggle());
            return Task.FromResult(BuildDynamicIslandStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[灵动岛] 切换失败");
            return Task.FromResult(
                BridgeResult.FailJson("IslandToggleFailed", ex.Message, "pages.host.detail.failed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 读取灵动岛状态。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为 <c>{ available, enabled, visible, anchor }</c>。</returns>
    public Task<string> DynamicIslandState()
    {
        try
        {
            return Task.FromResult(BuildDynamicIslandStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[灵动岛] 读取状态失败");
            return Task.FromResult(
                BridgeResult.FailJson("IslandStateFailed", ex.Message, "pages.host.detail.readFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 设置是否启用灵动岛（设置页开关；开启立即显示）。
    /// </summary>
    /// <param name="enabled"><c>true</c> 启用；其它值视为关闭。</param>
    /// <returns>统一响应；<c>data</c> 为最新岛状态。</returns>
    public Task<string> DynamicIslandSetEnabled(string enabled)
    {
        try
        {
            bool value = string.Equals(enabled?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            _dispatcher.Invoke(() => DynamicIslandManager.Current.SetEnabled(value));
            return Task.FromResult(BuildDynamicIslandStateJson());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[灵动岛] 设置启用失败");
            return Task.FromResult(
                BridgeResult.FailJson("IslandEnableFailed", ex.Message, "pages.host.detail.writeFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 设置吸附位置（上/下/左/右；设置页与岛内设置场景共用一份偏好）。
    /// </summary>
    /// <param name="anchor"><c>top</c>/<c>bottom</c>/<c>left</c>/<c>right</c>；未知值按顶部处理。</param>
    /// <returns>统一响应；<c>data</c> 的 <c>anchor</c> 为归一化后的实际值。</returns>
    public Task<string> DynamicIslandSetAnchor(string anchor)
    {
        try
        {
            string normalized = _dispatcher.Invoke(() => DynamicIslandManager.Current.SetAnchor(anchor));
            return Task.FromResult(BuildDynamicIslandStateJson(normalized));
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[灵动岛] 设置吸附位置失败");
            return Task.FromResult(
                BridgeResult.FailJson("IslandAnchorFailed", ex.Message, "pages.host.detail.writeFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 前端推送番茄钟状态（前端全局番茄引擎 `stores/pomodoro.ts` 每秒推一次，与页面路由无关）。
    /// </summary>
    /// <param name="json"><c>{ active, running, phaseLabel, remainingText, progress, countText, nextLabel }</c>。</param>
    /// <returns>统一响应（空 data）。</returns>
    public Task<string> DynamicIslandSetPomodoro(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json ?? "null");
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                _dispatcher.Invoke(() => DynamicIslandManager.Current.UpdatePomodoro(null));
                return Task.FromResult(BridgeResult.OkJson(new { ok = true }));
            }

            JsonElement root = doc.RootElement;
            bool active = root.TryGetProperty("active", out JsonElement a) && a.ValueKind == JsonValueKind.True;
            bool running = root.TryGetProperty("running", out JsonElement r) && r.ValueKind == JsonValueKind.True;
            string phaseLabel = root.TryGetProperty("phaseLabel", out JsonElement ph) ? ph.GetString() ?? string.Empty : string.Empty;
            string remainingText = root.TryGetProperty("remainingText", out JsonElement rm) ? rm.GetString() ?? "00:00" : "00:00";
            double progress = root.TryGetProperty("progress", out JsonElement pg) && pg.ValueKind == JsonValueKind.Number ? pg.GetDouble() : 0;
            string countText = root.TryGetProperty("countText", out JsonElement ct) ? ct.GetString() ?? string.Empty : string.Empty;
            string nextLabel = root.TryGetProperty("nextLabel", out JsonElement nl) ? nl.GetString() ?? string.Empty : string.Empty;

            _dispatcher.Invoke(() => DynamicIslandManager.Current.UpdatePomodoro(
                active
                    ? new IslandPomodoroInfo(active, running, phaseLabel, remainingText, progress, countText, nextLabel)
                    : null));

            return Task.FromResult(BridgeResult.OkJson(new { ok = true }));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 番茄钟推送失败（已忽略）：{ex.Message}");
            return Task.FromResult(BridgeResult.OkJson(new { ok = false }));
        }
    }

    /// <summary>
    /// 前端推送工具索引（快速搜索数据源；菜单结构变化时全量覆盖）。
    /// </summary>
    /// <param name="json"><c>[{ "name": "JSON 格式化", "group": "数据格式", "route": "/dataformat/json" }, …]</c>。</param>
    /// <returns>统一响应（空 data）。</returns>
    public Task<string> DynamicIslandSetTools(string json)
    {
        try
        {
            List<IslandToolEntry> tools = new();
            using JsonDocument doc = JsonDocument.Parse(json ?? "[]");
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in doc.RootElement.EnumerateArray())
                {
                    string name = item.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? string.Empty : string.Empty;
                    string group = item.TryGetProperty("group", out JsonElement g) ? g.GetString() ?? string.Empty : string.Empty;
                    string route = item.TryGetProperty("route", out JsonElement rt) ? rt.GetString() ?? string.Empty : string.Empty;
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(route))
                    {
                        tools.Add(new IslandToolEntry(name, group, route));
                    }
                }
            }

            _dispatcher.Invoke(() => DynamicIslandManager.Current.SetTools(tools));
            return Task.FromResult(BridgeResult.OkJson(new { ok = true, count = tools.Count }));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 工具索引推送失败（已忽略）：{ex.Message}");
            return Task.FromResult(BridgeResult.OkJson(new { ok = false }));
        }
    }

    /// <summary>
    /// 组装岛状态的统一响应。
    /// </summary>
    /// <param name="anchorOverride">吸附位置覆盖值（设置锚点后用归一化结果，避免读旧偏好）。</param>
    /// <returns>序列化后的 <c>BridgeResult</c> 字符串。</returns>
    private static string BuildDynamicIslandStateJson(string? anchorOverride = null)
    {
        DynamicIslandManager manager = DynamicIslandManager.Current;

        return BridgeResult.OkJson(new
        {
            available = true,
            enabled = manager.Enabled,
            visible = manager.IsVisible,
            anchor = anchorOverride ?? manager.Anchor,
        });
    }
}
