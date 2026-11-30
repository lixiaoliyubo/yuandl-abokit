// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.Iis.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using Yuandl.Services.SystemTools;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— IIS 站点 / 应用池管理（Iis 页，B-10）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：走 <c>Microsoft.Web.Administration</c> 读本机
/// <c>applicationHost.config</c> 并控制站点/应用池，浏览器侧无法触碰。
/// </para>
/// <para>
/// <b>IIS 未安装</b>：服务层以 applicationHost.config 存在性为准，缺失抛 <c>IisNotInstalled</c>；
/// 前端据 messageKey 整页降级为「IIS 未安装」引导。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private static readonly IisService IisServiceInstance = new();

    /// <summary>
    /// 读 IIS 总览（站点 + 应用池）。IIS 未安装时报 <c>IisNotInstalled</c>。
    /// </summary>
    /// <returns>统一桥接结果 JSON，<c>data</c> 为 <see cref="IisService.IisOverview"/>。</returns>
    public Task<string> IisGetOverview() => Task.Run(() =>
    {
        try
        {
            return BridgeResult.OkJson(IisServiceInstance.GetOverview());
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("IisGetOverviewFailed", ex);
        }
    });

    /// <summary>
    /// 启动 / 停止站点（需要管理员）。
    /// </summary>
    /// <param name="siteName">站点名。</param>
    /// <param name="start">"true" = 启动，其余 = 停止（桥接参数约定为字符串）。</param>
    /// <returns>统一桥接结果 JSON，<c>data.state</c> 为操作后状态。</returns>
    public Task<string> IisSetSiteState(string siteName, string start) => Task.Run(() =>
    {
        try
        {
            string state = IisServiceInstance.SetSiteState(siteName, ParseEnabled(start));
            return BridgeResult.OkJson(new { state });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("IisSetSiteStateFailed", ex);
        }
    });

    /// <summary>
    /// 应用池操作：start / stop / recycle（需要管理员）。
    /// </summary>
    /// <param name="poolName">应用池名。</param>
    /// <param name="action">操作名。</param>
    /// <returns>统一桥接结果 JSON，<c>data.state</c> 为操作后状态。</returns>
    public Task<string> IisSetAppPoolState(string poolName, string action) => Task.Run(() =>
    {
        try
        {
            string state = IisServiceInstance.SetAppPoolState(poolName, action);
            return BridgeResult.OkJson(new { state });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("IisSetAppPoolStateFailed", ex);
        }
    });

    /// <summary>
    /// IIS 链路自检：安装检测 + 总览读取。本机 IIS 未安装是合法结果（明确标注），不执行任何写操作。
    /// </summary>
    /// <returns>多行自检报告。</returns>
    internal static string SelfTestIis()
    {
        System.Text.StringBuilder sb = new();
        string stamp = DateTime.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
        sb.AppendLine($"[iis] === IIS 链路自检 {stamp} ===");
        sb.AppendLine($"[iis/config] applicationHost 存在={File.Exists(
            Path.Combine(Environment.SystemDirectory, "inetsrv", "config", "applicationHost.config"))}");

        try
        {
            IisService.IisOverview overview = IisServiceInstance.GetOverview();
            sb.AppendLine($"[iis/overview] 版本={overview.Version} 站点={overview.Sites.Count} 应用池={overview.AppPools.Count}");
            foreach (IisService.IisSiteInfo site in overview.Sites.Take(3))
            {
                sb.AppendLine($"[iis/site] #{site.Id} {site.Name} 状态={site.State} 池={site.AppPoolName} 绑定={site.Bindings.Count}");
            }

            foreach (IisService.IisAppPoolInfo pool in overview.AppPools.Take(3))
            {
                sb.AppendLine($"[iis/pool] {pool.Name} 状态={pool.State} 运行时={pool.RuntimeVersion} 管线={pool.PipelineMode}");
            }
        }
        catch (HostMessageException ex)
        {
            // IisNotInstalled 是合法降级路径：本机没装 IIS 时自检到此为止
            sb.AppendLine($"[iis/overview] 未就绪：{ex.MessageKey}");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"[iis/overview] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        return sb.ToString().TrimEnd();
    }
}
