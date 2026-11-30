// 【模块】src/Yuandl.Services/System/IisService.cs
// 【前端入口】经宿主桥接 NativeBridge.Iis 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using Microsoft.Web.Administration;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.SystemTools;

/// <summary>
/// IIS 站点 / 应用池管理（B-10）：走官方 <c>Microsoft.Web.Administration</c>（netstandard1.5，本地 libs 直引）。
/// </summary>
/// <remarks>
/// <para>
/// <b>依赖来源</b>：本机 NuGet restore 恒失败，不能走 <c>PackageReference</c>；
/// 从官方 nupkg 解出 dll 放进 <c>Yuandl.Services/libs/</c>，用 <c>HintPath</c> 直接引用。
/// </para>
/// <para>
/// <b>IIS 未安装</b>：dll 本身可用，但 <c>ServerManager</c> 需要读
/// <c>%SystemRoot%\System32\inetsrv\config\applicationHost.config</c>；
/// 文件不存在即视为未安装，抛 <see cref="HostMessageException"/>（键 <c>IisNotInstalled</c>），前端整页降级为引导文案。
/// </para>
/// <para>
/// <b>权限</b>：读站点/应用池状态普通用户可读（配置文件 ACL 允许）；启停 / 回收需要管理员，失败按拒绝访问归一。
/// </para>
/// </remarks>
public sealed class IisService
{
    /// <summary>
    /// applicationHost.config 的固定位置（IIS 安装检测依据）。
    /// </summary>
    private static readonly string ApplicationHostConfig = Path.Combine(
        Environment.SystemDirectory,
        "inetsrv",
        "config",
        "applicationHost.config");

    /// <summary>
    /// 单条站点信息。
    /// </summary>
    /// <param name="Id">站点 ID。</param>
    /// <param name="Name">站点名。</param>
    /// <param name="State">状态（started/stopped）。</param>
    /// <param name="AppPoolName">应用池名。</param>
    /// <param name="PhysicalPath">根应用物理路径。</param>
    /// <param name="Bindings">绑定列表（http://host:port 形式）。</param>
    public sealed record IisSiteInfo(
        long Id,
        string Name,
        string State,
        string AppPoolName,
        string PhysicalPath,
        IReadOnlyList<string> Bindings);

    /// <summary>
    /// 单条应用池信息。
    /// </summary>
    /// <param name="Name">应用池名。</param>
    /// <param name="State">状态（started/stopped）。</param>
    /// <param name="RuntimeVersion">托管运行时版本（v4.0 / ""=无托管代码）。</param>
    /// <param name="PipelineMode">管线模式（integrated/classic）。</param>
    /// <param name="StartMode">启动模式（OnDemand/AlwaysRunning）。</param>
    /// <param name="WorkerProcesses">工作进程数。</param>
    public sealed record IisAppPoolInfo(
        string Name,
        string State,
        string RuntimeVersion,
        string PipelineMode,
        string StartMode,
        int WorkerProcesses);

    /// <summary>
    /// IIS 总览。
    /// </summary>
    /// <param name="Version">IIS 版本号（注册表读取，空 = 未知）。</param>
    /// <param name="Sites">站点列表。</param>
    /// <param name="AppPools">应用池列表。</param>
    public sealed record IisOverview(
        string Version,
        IReadOnlyList<IisSiteInfo> Sites,
        IReadOnlyList<IisAppPoolInfo> AppPools);

    /// <summary>
    /// 读取 IIS 总览（站点 + 应用池，只读）。
    /// </summary>
    /// <returns>总览数据。</returns>
    public IisOverview GetOverview()
    {
        using ServerManager manager = CreateManager();
        string version = ReadVersion();

        var sites = new List<IisSiteInfo>();
        foreach (Site site in manager.Sites)
        {
            Application rootApp = site.Applications.FirstOrDefault(a => a.Path == "/")!;
            string physicalPath = rootApp?.VirtualDirectories.Count > 0
                ? Environment.ExpandEnvironmentVariables(rootApp.VirtualDirectories[0].PhysicalPath)
                : string.Empty;

            var bindings = new List<string>();
            foreach (Binding binding in site.Bindings)
            {
                // BindingInformation 固定格式为 ip:port:host（如 "*:80:" 或 "*:443:www.x.com"）
                string[] parts = binding.BindingInformation.Split(':');
                string? host = parts.ElementAtOrDefault(2);
                string ip = parts.ElementAtOrDefault(0) ?? "*";
                string port = parts.ElementAtOrDefault(1) ?? "?";
                bindings.Add($"{binding.Protocol}://{(string.IsNullOrEmpty(host) ? ip : host)}:{port}");            }

            sites.Add(new IisSiteInfo(
                site.Id,
                site.Name,
                NormalizeState(site.State),
                rootApp?.ApplicationPoolName ?? string.Empty,
                physicalPath,
                bindings));
        }

        var pools = new List<IisAppPoolInfo>();
        foreach (ApplicationPool pool in manager.ApplicationPools)
        {
            pools.Add(new IisAppPoolInfo(
                pool.Name,
                NormalizeState(pool.State),
                pool.ManagedRuntimeVersion ?? string.Empty,
                pool.ManagedPipelineMode.ToString().ToLowerInvariant(),
                pool.StartMode.ToString(),
                pool.WorkerProcesses.Count));
        }

        return new IisOverview(version, sites, pools);
    }

    /// <summary>
    /// 启动 / 停止站点（需要管理员）。
    /// </summary>
    /// <param name="siteName">站点名。</param>
    /// <param name="start">true = 启动，false = 停止。</param>
    /// <returns>操作后的状态。</returns>
    public string SetSiteState(string siteName, bool start)
    {
        using ServerManager manager = CreateManager();
        Site site = manager.Sites[siteName]
            ?? throw new HostMessageException(
                "pages.host.errors.IisSiteNotFound",
                new Dictionary<string, string> { ["name"] = siteName });

        ObjectState state = start ? site.Start() : site.Stop();
        return NormalizeState(state);
    }

    /// <summary>
    /// 应用池操作：start / stop / recycle（需要管理员）。
    /// </summary>
    /// <param name="poolName">应用池名。</param>
    /// <param name="action">操作名。</param>
    /// <returns>操作后的状态。</returns>
    public string SetAppPoolState(string poolName, string action)
    {
        using ServerManager manager = CreateManager();
        ApplicationPool pool = manager.ApplicationPools[poolName]
            ?? throw new HostMessageException(
                "pages.host.errors.IisPoolNotFound",
                new Dictionary<string, string> { ["name"] = poolName });

        ObjectState state = action switch
        {
            "start" => pool.Start(),
            "stop" => pool.Stop(),
            "recycle" => pool.Recycle(),
            _ => throw new HostMessageException(
                "pages.host.errors.IisPoolActionUnsupported",
                new Dictionary<string, string> { ["action"] = action }),
        };
        return NormalizeState(state);
    }

    /// <summary>
    /// 创建 ServerManager；IIS 未安装时给出统一错误。
    /// </summary>
    /// <returns>管理器实例。</returns>
    private static ServerManager CreateManager()
    {
        if (!File.Exists(ApplicationHostConfig))
        {
            throw new HostMessageException("pages.host.errors.IisNotInstalled");
        }

        try
        {
            return new ServerManager();
        }
        catch (UnauthorizedAccessException)
        {
            throw new HostMessageException("pages.host.errors.IisAdminRequired");
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            if (ex.HResult == unchecked((int)0x80070005))
            {
                throw new HostMessageException("pages.host.errors.IisAdminRequired");
            }

            throw new HostMessageException(
                "pages.host.errors.IisOpenFailed",
                new Dictionary<string, string> { ["detail"] = ex.Message });
        }
    }

    /// <summary>
    /// 从注册表读 IIS 版本号（HKLM\SOFTWARE\Microsoft\InetStp\VersionString）。
    /// </summary>
    /// <returns>版本字符串，读不到返回空。</returns>
    private static string ReadVersion()
    {
        using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine
            .OpenSubKey(@"SOFTWARE\Microsoft\InetStp");
        return key?.GetValue("VersionString") as string ?? string.Empty;
    }

    /// <summary>
    /// 对象状态归一为小写字符串（started/stopped/starting/stopping/unknown）。
    /// </summary>
    /// <param name="state">对象状态。</param>
    /// <returns>状态名。</returns>
    private static string NormalizeState(ObjectState state)
    {
        return state.ToString().ToLowerInvariant();
    }
}
