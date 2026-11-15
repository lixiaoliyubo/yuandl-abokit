// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.ScreenAdjust.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.screenAdjust.*
// 【调用链】页面 .vue → hostApi.screenAdjust.<方法> → invokeDomain → 本文件方法 → Yuandl.Services.System.ScreenGammaService
using System.Text.Json.Nodes;
using Yuandl.Services.Config;
using Yuandl.Services.ScreenAdjust;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 全屏明暗 / 色温 / 饱和度调节（GDI Gamma Ramp）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么放宿主</b>：<c>SetDeviceGammaRamp</c> 是进程级 GDI 调用，浏览器沙箱不可能触达；
/// 且调节作用于**整个屏幕**（含桌面与本应用），只有常驻的原生进程能保证参数存活。
/// </para>
/// <para>
/// <b>配置</b>：参数持久化在 appsettings 的 <c>ScreenAdjust</c> 段；
/// <c>RestoreOnStart</c> 为 <c>true</c> 时宿主启动阶段自动恢复上次调节
/// （见 <see cref="RestoreOnStartup"/>，由 <c>MainWindow</c> 初始化后调用）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 应用一组屏幕调节参数（全中性参数等于复位）。
    /// </summary>
    /// <param name="requestJson"><c>{ "brightness": 70, "contrast": 0, "gamma": 1, "kelvin": 4500, "saturation": 0, "red": 0, "green": 0, "blue": 0 }</c>。</param>
    /// <returns>返回 <c>{ ok, floor, error }</c>；JSON 非法回 <c>InvalidParams</c>，全部显示器失败回 <c>ScreenAdjustFailed</c>。</returns>
    public Task<string> ScreenAdjustApply(string requestJson)
    {
        ScreenAdjustParams? p;
        try
        {
            p = BridgeJson.Deserialize<ScreenAdjustParams>(requestJson ?? string.Empty);
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", ex.Message));
        }

        if (p is null)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        try
        {
            ScreenApplyResult result = ScreenGammaService.Apply(p);
            return Task.FromResult(result.Ok
                ? BridgeResult.OkJson(new { ok = true, floor = result.AppliedFloor, error = result.Error })
                : BridgeResult.FailJson("ScreenAdjustFailed", result.Error ?? "no monitor applied"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ScreenAdjustFailed", ex.Message));
        }
    }

    /// <summary>
    /// 复位全部显示器到原始曲线。
    /// </summary>
    /// <returns>返回 <c>{ ok, error }</c>；失败回 <c>ScreenAdjustFailed</c>。</returns>
    public Task<string> ScreenAdjustReset()
    {
        try
        {
            ScreenApplyResult result = ScreenGammaService.Reset();
            return Task.FromResult(result.Ok
                ? BridgeResult.OkJson(new { ok = true, floor = 0, error = result.Error })
                : BridgeResult.FailJson("ScreenAdjustFailed", result.Error ?? "no monitor applied"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ScreenAdjustFailed", ex.Message));
        }
    }

    /// <summary>
    /// 读取屏幕调节的持久化配置（appsettings <c>ScreenAdjust</c> 段原值）。
    /// </summary>
    /// <returns>返回 <c>{ config }</c>；读取异常回 <c>ScreenConfigReadFailed</c>。</returns>
    public Task<string> ScreenAdjustGetConfig()
    {
        try
        {
            JsonObject tree = AppSettingsStore.ReadTree();
            JsonObject config = tree["ScreenAdjust"] as JsonObject ?? [];
            return Task.FromResult(BridgeResult.OkJson(new { config }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ScreenConfigReadFailed", ex.Message, "pages.host.detail.readFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 保存屏幕调节配置（按键合并写回 appsettings）。
    /// </summary>
    /// <param name="json"><c>{ "brightness": 70, …, "RestoreOnStart": false }</c> 形状的子树。</param>
    /// <returns>返回 <c>{ saved, applied }</c>；JSON 非法回 <c>InvalidParams</c>，未落盘回 <c>ScreenConfigWriteFailed</c>。</returns>
    public Task<string> ScreenAdjustSaveConfig(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || JsonNode.Parse(json) is not JsonObject patch)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        try
        {
            string wrapper = new JsonObject { ["ScreenAdjust"] = patch.DeepClone() }.ToJsonString();
            IReadOnlyList<string> applied = AppSettingsStore.Merge(wrapper);
            if (!applied.Contains("ScreenAdjust", StringComparer.OrdinalIgnoreCase))
            {
                return Task.FromResult(BridgeResult.FailJson("ScreenConfigWriteFailed", string.Empty, "pages.host.errors.SettingsWriteRejected"));
            }

            return Task.FromResult(BridgeResult.OkJson(new { saved = true, applied }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ScreenConfigWriteFailed", ex.Message, "pages.host.detail.writeFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 灵动岛亮度滑杆：在保留其余调节参数的前提下只改亮度，应用并持久化。
    /// </summary>
    /// <param name="brightness">亮度 0~100。</param>
    /// <remarks>
    /// 🔴 必须复用 appsettings 里已存的对比度/伽马/色温等参数：岛只改亮度这一档，
    /// 直接用默认参数会把用户在「屏幕调整」工具里调好的其它滑杆一键抹平。
    /// </remarks>
    internal static void ApplyBrightnessFromIsland(double brightness)
    {
        try
        {
            JsonObject tree = AppSettingsStore.ReadTree();
            JsonObject cfg = tree["ScreenAdjust"] as JsonObject ?? [];

            var p = new ScreenAdjustParams(
                brightness,
                cfg["Contrast"]?.GetValue<double>() ?? 0,
                cfg["Gamma"]?.GetValue<double>() ?? 1,
                cfg["Kelvin"]?.GetValue<double>() ?? 6500,
                cfg["Saturation"]?.GetValue<double>() ?? 0,
                cfg["Red"]?.GetValue<double>() ?? 0,
                cfg["Green"]?.GetValue<double>() ?? 0,
                cfg["Blue"]?.GetValue<double>() ?? 0);

            _ = ScreenGammaService.Apply(p);

            // 同步写回 appsettings：屏幕调整页与下次启动恢复看到的都是新亮度
            string patch = new JsonObject { ["Brightness"] = brightness }.ToJsonString();
            string wrapper = new JsonObject { ["ScreenAdjust"] = JsonNode.Parse(patch)!.DeepClone() }.ToJsonString();
            _ = AppSettingsStore.Merge(wrapper);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 应用屏幕亮度失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 宿主启动时按配置恢复上次的屏幕调节（<c>RestoreOnStart</c> 为 <c>true</c> 才生效）。
    /// </summary>
    /// <remarks>
    /// 由 <c>MainWindow</c> 初始化完成后调用；失败静默（启动日志可查），
    /// 绝不能因为曲线被驱动拒绝而打断启动流程。
    /// </remarks>
    public static void RestoreOnStartup()
    {
        try
        {
            JsonObject tree = AppSettingsStore.ReadTree();
            if (tree["ScreenAdjust"] is not JsonObject cfg
                || (cfg["RestoreOnStart"]?.GetValue<bool>() ?? false) == false)
            {
                return;
            }

            var p = new ScreenAdjustParams(
                cfg["Brightness"]?.GetValue<double>() ?? 100,
                cfg["Contrast"]?.GetValue<double>() ?? 0,
                cfg["Gamma"]?.GetValue<double>() ?? 1,
                cfg["Kelvin"]?.GetValue<double>() ?? 6500,
                cfg["Saturation"]?.GetValue<double>() ?? 0,
                cfg["Red"]?.GetValue<double>() ?? 0,
                cfg["Green"]?.GetValue<double>() ?? 0,
                cfg["Blue"]?.GetValue<double>() ?? 0);
            _ = ScreenGammaService.Apply(p);
        }
        catch (Exception)
        {
            // 启动恢复是尽力而为：驱动拒绝 / 配置损坏都不打断启动
        }
    }
}
