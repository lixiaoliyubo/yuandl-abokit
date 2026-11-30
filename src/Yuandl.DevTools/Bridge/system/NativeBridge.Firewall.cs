// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.Firewall.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services;
using Yuandl.Services.SystemTools;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— Windows 防火墙规则管理（Firewall 页，B-14）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：防火墙走 <c>HNetCfg.FwPolicy2</c> COM（系统对象），
/// WebView2 沙箱里的网页既没有权限也没有通道。
/// </para>
/// <para>
/// <b>权限边界</b>：读状态 / 列规则普通用户可用；启停 / 删除 / 新建需要管理员，
/// 拒绝访问由服务层统一翻译成 <c>FirewallAdminRequired</c> 词条。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private static readonly FirewallService FirewallServiceInstance = new();

    /// <summary>
    /// 当前进程是否管理员（决定前端是否放开写操作入口）。
    /// </summary>
    /// <returns>统一桥接结果 JSON，<c>data.isAdmin</c>。</returns>
    public Task<string> FwIsAdmin() => Task.Run(() => BridgeResult.OkJson(new { isAdmin = FirewallService.IsAdmin() }));

    /// <summary>
    /// 读防火墙总览：三个配置文件状态 + 当前生效掩码 + 规则总数。不需要管理员。
    /// </summary>
    /// <returns>统一桥接结果 JSON，<c>data</c> 为 <see cref="FirewallService.FirewallStatus"/>。</returns>
    public Task<string> FwGetStatus() => Task.Run(() =>
    {
        try
        {
            return BridgeResult.OkJson(FirewallServiceInstance.GetStatus());
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("FwGetStatusFailed", ex);
        }
    });

    /// <summary>
    /// 按条件列出防火墙规则（服务端过滤，默认上限 500 条）。
    /// </summary>
    /// <param name="json">入参 JSON：<c>{ keyword, direction, action, protocol, enabledOnly, maxCount }</c>，全部可选。</param>
    /// <returns>统一桥接结果 JSON，<c>data</c> 为 <c>{ items, total, truncated }</c>。</returns>
    public Task<string> FwListRules(string? json) => Task.Run(() =>
    {
        try
        {
            FirewallService.FirewallRuleFilter filter = BridgeJson.Deserialize<FirewallService.FirewallRuleFilter>(json ?? string.Empty)
                ?? new FirewallService.FirewallRuleFilter();
            (System.Collections.Generic.IReadOnlyList<FirewallService.FirewallRuleInfo> items, int total, bool truncated) =
                FirewallServiceInstance.ListRules(filter);
            return BridgeResult.OkJson(new { items, total, truncated });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("FwListRulesFailed", ex);
        }
    });

    /// <summary>
    /// 启用 / 停用一条规则（需要管理员）。
    /// </summary>
    /// <param name="key">列表返回的规则身份键。</param>
    /// <param name="enabled">"true" / "false"（桥接参数约定为字符串）。</param>
    /// <returns>统一桥接结果 JSON，<c>data.touched</c> 为受影响规则数。</returns>
    public Task<string> FwSetRuleEnabled(string key, string enabled) => Task.Run(() =>
    {
        try
        {
            int touched = FirewallServiceInstance.SetRuleEnabled(key, ParseEnabled(enabled));
            return BridgeResult.OkJson(new { touched });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("FwSetRuleEnabledFailed", ex);
        }
    });

    /// <summary>
    /// 删除规则（需要管理员）。按名字移除，同名规则会一并删除。
    /// </summary>
    /// <param name="key">列表返回的规则身份键。</param>
    /// <returns>统一桥接结果 JSON，<c>data.removed</c> 为实际删除数。</returns>
    public Task<string> FwDeleteRule(string key) => Task.Run(() =>
    {
        try
        {
            int removed = FirewallServiceInstance.DeleteRule(key);
            return BridgeResult.OkJson(new { removed });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("FwDeleteRuleFailed", ex);
        }
    });

    /// <summary>
    /// 新建端口规则（需要管理员）。同名规则已存在时拒绝。
    /// </summary>
    /// <param name="json">入参 JSON：<c>{ name, description, protocol, localPorts, direction, action, profiles }</c>。</param>
    /// <returns>统一桥接结果 JSON，<c>data.key</c> 为新规则身份键。</returns>
    public Task<string> FwCreatePortRule(string? json) => Task.Run(() =>
    {
        try
        {
            FirewallService.FirewallCreateRequest request = BridgeJson.Deserialize<FirewallService.FirewallCreateRequest>(json ?? string.Empty)
                ?? new FirewallService.FirewallCreateRequest(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
            string key = FirewallServiceInstance.CreatePortRule(request);
            return BridgeResult.OkJson(new { key });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("FwCreatePortRuleFailed", ex);
        }
    });

    /// <summary>
    /// 防火墙链路自检：读总览 → 建临时规则（独占高端口）→ 列表核对 → 启停 → 删除 → 复核清空。
    /// </summary>
    /// <remarks>
    /// 写操作需要管理员；非管理员时只做读验证并标注跳过，不算失败。
    /// </remarks>
    /// <returns>多行自检报告。</returns>
    internal static string SelfTestFirewall()
    {
        System.Text.StringBuilder sb = new();
        string stamp = DateTime.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
        sb.AppendLine($"[fw] === 防火墙链路自检 {stamp} ===");
        bool admin = FirewallService.IsAdmin();
        sb.AppendLine($"[fw/admin] isAdmin={admin}");

        try
        {
            FirewallService.FirewallStatus status = FirewallServiceInstance.GetStatus();
            sb.AppendLine(
                $"[fw/status] 域={status.Domain.Enabled} 专用={status.Private.Enabled} 公用={status.Public.Enabled} " +
                $"活动掩码={status.ActiveProfiles} 规则数={status.RuleCount}");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"[fw/status] 读取失败：{ex.GetType().Name}: {ex.Message}");
            return sb.ToString().TrimEnd();
        }

        string ruleName = $"Yuandl-Selftest-{Guid.NewGuid():N}".Substring(0, 40);
        try
        {
            // 先清前次运行残留（上次建完还没走到删除就崩时，防火墙里会留下 Yuandl-Selftest-*）
            (System.Collections.Generic.IReadOnlyList<FirewallService.FirewallRuleInfo> stale, _, _) =
                FirewallServiceInstance.ListRules(new FirewallService.FirewallRuleFilter { Keyword = "Yuandl-Selftest-" });
            foreach (FirewallService.FirewallRuleInfo rule in stale)
            {
                try
                {
                    FirewallServiceInstance.DeleteRule(rule.Key);
                }
                catch
                {
                    // 清理尽力而为：删不掉不影响后续断言
                }
            }

            string key = FirewallServiceInstance.CreatePortRule(new FirewallService.FirewallCreateRequest(
                ruleName,
                "宿主自检临时规则",
                "tcp",
                "64119",
                "out",
                "block"));
            sb.AppendLine($"[fw/create] ok key长度={key.Length}");

            (System.Collections.Generic.IReadOnlyList<FirewallService.FirewallRuleInfo> found, _, _) =
                FirewallServiceInstance.ListRules(new FirewallService.FirewallRuleFilter { Keyword = ruleName });
            sb.AppendLine($"[fw/list] 命中={found.Count} 启用={found.FirstOrDefault()?.Enabled}");

            int touched = FirewallServiceInstance.SetRuleEnabled(key, false);
            sb.AppendLine($"[fw/toggle] touched={touched}");

            int removed = FirewallServiceInstance.DeleteRule(key);
            (_, int after, _) = FirewallServiceInstance.ListRules(new FirewallService.FirewallRuleFilter { Keyword = ruleName });
            sb.AppendLine($"[fw/cleanup] removed={removed} 残留={after}");
        }
        catch (HostMessageException ex)
        {
            sb.AppendLine($"[fw/write] 跳过或失败：{ex.MessageKey}");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"[fw/write] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        return sb.ToString().TrimEnd();
    }
}
