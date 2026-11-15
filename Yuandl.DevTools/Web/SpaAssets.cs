// 【模块】Yuandl.DevTools/Web/SpaAssets.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Microsoft.Web.WebView2.Core;

namespace Yuandl.DevTools.Web;

/// <summary>
/// 前端静态资源的定位与挂载。
/// </summary>
/// <remarks>
/// 采用 WebView2 的「虚拟主机映射」而非嵌入式资源：
/// <list type="bullet">
///   <item>产物仍是磁盘上的普通文件，可用浏览器直接打开排查；</item>
///   <item>无需维护"嵌入资源名 → URL"的映射表；</item>
///   <item>与官方推荐做法一致（<c>SetVirtualHostNameToFolderMapping</c>）。</item>
/// </list>
/// 前端使用 **hash 路由**，因此不存在深层链接 404、也不需要 SPA 回退。
/// <para>
/// 开发期（Debug）构建会默认写入 <see cref="BuildInfo.SpaDevServerUrl"/>，指向 Vite dev server。
/// 本类会**先探测该地址是否可达**：可达则直连以获得热更新；不可达则回退到本地 <c>web\</c> 产物。
/// 这样既省去了每次手打参数，也不会因为忘记启动 dev server 而出现空白界面。
/// </para>
/// </remarks>
internal static class SpaAssets
{
    /// <summary>
    /// 虚拟主机名，对应 URL <c>https://app.yuandl/</c>
    /// </summary>
    public const string VirtualHost = "app.yuandl";

    /// <summary>
    /// 封面缓存的虚拟主机名，对应 URL <c>https://covers.yuandl/&lt;文件名&gt;</c>。
    /// </summary>
    /// <remarks>
    /// 封面图落在 <c>cache/covers</c>（宿主侧），WebView2 不能直接读 <c>file://</c>；
    /// 映射成虚拟主机后前端只需拼一个普通 https 地址，dev server 与产物模式都适用。
    /// </remarks>
    public const string CoverHost = "covers.yuandl";

    /// <summary>
    /// 把封面缓存目录映射成虚拟主机（播放页与灵动岛共用；目录不存在时先建）。
    /// </summary>
    /// <remarks>
    /// 🔴 必须在**导航之前**调用：等页面渲染时再映射，已加载的 <c>img</c> 不会重试。
    /// </remarks>
    /// <param name="core">已就绪的 <see cref="CoreWebView2"/>。</param>
    public static void MapCoverHost(CoreWebView2 core)
    {
        string coverDirectory = Path.Combine(AppContext.BaseDirectory, "cache", "covers");
        try
        {
            Directory.CreateDirectory(coverDirectory);
            core.SetVirtualHostNameToFolderMapping(
                CoverHost,
                coverDirectory,
                CoreWebView2HostResourceAccessKind.Allow);
        }
        catch (Exception ex)
        {
            // 映射失败只是没有封面（占位图上场），不能拖垮启动
            StartupDiagnostics.Write($"封面虚拟主机映射失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 产物在输出目录中的文件夹名（与 Yuandl.Web.targets 的 $(WebOutDir) 保持一致）
    /// </summary>
    private const string DistFolderName = "web";

    /// <summary>
    /// 入口文件名（SPA 的 <c>index.html</c>）。
    /// </summary>
    private const string EntryFileName = "index.html";

    /// <summary>
    /// dev server 探测超时。回环连接要么立即成功、要么立即被拒，正常应在 10 ms 内出结果；
    /// 这里的超时用于兜底 —— 实测某些受限环境下"连接被拒"不会立即返回 RST，
    /// 而是等满 TCP SYN 重传超时（约 2 秒）才报错，必须靠超时截断。
    /// </summary>
    private static readonly TimeSpan DevServerProbeTimeout = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// 计算入口 URL 并完成必要的宿主端配置。
    /// </summary>
    /// <param name="core">已就绪的 <see cref="CoreWebView2"/>。</param>
    /// <returns>应当导航到的入口地址。</returns>
    /// <exception cref="FileNotFoundException">dev server 不可达，且输出目录中也找不到前端产物。</exception>
    public static async Task<string> ResolveEntryUriAsync(CoreWebView2 core)
    {
        // 封面虚拟主机与入口形态无关（dev / 产物都要能显示封面）
        MapCoverHost(core);

        string distDirectory = Path.Combine(AppContext.BaseDirectory, DistFolderName);
        string entryPath = Path.Combine(distDirectory, EntryFileName);
        bool distAvailable = File.Exists(entryPath);

        // 1) 开发期：dev server 可达就直连（热更新）
        string? devServer = BuildInfo.SpaDevServerUrl;
        if (devServer is not null)
        {
            Stopwatch probe = Stopwatch.StartNew();
            bool reachable = await IsReachableAsync(devServer);
            probe.Stop();

            StartupDiagnostics.Write(
                $"dev server 探测 {devServer} → {(reachable ? "可达" : "不可达")}，耗时 {probe.ElapsedMilliseconds} ms");

            if (reachable)
            {
                return $"{devServer.TrimEnd('/')}/#/";
            }

            if (!distAvailable)
            {
                throw new FileNotFoundException(BuildDevServerUnreachableMessage(devServer, entryPath));
            }

            StartupDiagnostics.Write("已回退到本地 web\\ 产物");
        }

        // 2) 发布形态 / 回退：映射输出目录下的 web\ 到虚拟主机
        if (!distAvailable)
        {
            throw new FileNotFoundException(BuildDistMissingMessage(entryPath));
        }

        core.SetVirtualHostNameToFolderMapping(
            VirtualHost,
            distDirectory,
            CoreWebView2HostResourceAccessKind.Allow);

        return $"https://{VirtualHost}/{EntryFileName}#/";
    }

    /// <summary>
    /// 计算灵动岛页面（<c>island.html</c>，独立 WebView2 入口）的加载地址。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="ResolveEntryUriAsync"/> 同一套策略：dev server 可达优先（热更新），
    /// 否则虚拟主机映射产物目录。岛是独立入口（多页应用），不带 hash 路由。
    /// </remarks>
    /// <param name="core">灵动岛窗口的 <see cref="CoreWebView2"/>。</param>
    /// <returns>应当导航到的灵动岛页面地址。</returns>
    /// <exception cref="FileNotFoundException">dev server 不可达，且输出目录中没有 island.html。</exception>
    public static async Task<string> ResolveIslandUriAsync(CoreWebView2 core)
    {
        const string islandEntry = "island.html";
        // 灵动岛同样要显示封面（与主窗口各有一份 WebView2，映射要各建各的）
        MapCoverHost(core);

        string distDirectory = Path.Combine(AppContext.BaseDirectory, DistFolderName);
        string islandPath = Path.Combine(distDirectory, islandEntry);
        bool distAvailable = File.Exists(islandPath);

        // 1) 开发期：dev server 可达就直连（热更新）
        string? devServer = BuildInfo.SpaDevServerUrl;
        if (devServer is not null && await IsReachableAsync(devServer))
        {
            return $"{devServer.TrimEnd('/')}/{islandEntry}";
        }

        // 2) 发布形态 / 回退：映射输出目录下的 web\ 到虚拟主机
        if (!distAvailable)
        {
            throw new FileNotFoundException(
                $"未找到灵动岛页面产物：{islandPath}。请构建前端产物（dotnet build -p:WebBuildEnabled=true）或启动 dev server。");
        }

        core.SetVirtualHostNameToFolderMapping(
            VirtualHost,
            distDirectory,
            CoreWebView2HostResourceAccessKind.Allow);

        return $"https://{VirtualHost}/{islandEntry}";
    }

    /// <summary>
    /// 探测 dev server 是否已经起来。只看 TCP 能否建连 —— 足够判断"在不在"，
    /// 又不必等待完整的 HTTP 往返。
    /// </summary>
    /// <remarks>
    /// 刻意避开 <c>TcpClient.ConnectAsync(host, port)</c> 的主机名解析路径：
    /// 本机实测传 <c>localhost</c> 会让一次"连接被拒"退化成整整 1 秒超时，
    /// 而直接连 <c>::1</c> / <c>127.0.0.1</c> 只要 3~6 ms —— 前者会直接拖慢启动。
    /// 因此回环地址直接给出候选 IP，无需经过解析器。
    /// </remarks>
    /// <param name="devServer">dev server 的绝对 URL。</param>
    /// <returns>TCP 能建连返回 true；URL 非法或全部候选失败返回 false。</returns>
    private static async Task<bool> IsReachableAsync(string devServer)
    {
        if (!Uri.TryCreate(devServer, UriKind.Absolute, out Uri? uri) || uri.Port <= 0)
        {
            return false;
        }

        IPAddress[] candidates = await ResolveCandidatesAsync(uri.Host);

        // 并行发起、谁先成功用谁：
        //   · 串行等待会把最坏耗时叠加（实测 2 × 超时）；
        //   · Task.WhenAll 又要等最慢的那个 —— 即使它最终失败，也会白等一个超时
        //     （实测 ::1 秒连成功，却仍耗时 319 ms）。
        List<Task<bool>> pending = candidates
            .Select(address => TryConnectAsync(address, uri.Port))
            .ToList();

        while (pending.Count > 0)
        {
            Task<bool> finished = await Task.WhenAny(pending);
            pending.Remove(finished);

            if (await finished)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 把主机名换成待尝试的 IP 列表。回环地址短路，避免解析开销。
    /// </summary>
    /// <param name="host">主机名或 IP 字面量。</param>
    /// <returns>候选 IP 列表；<c>localhost</c> 返回 <c>::1</c> 与 <c>127.0.0.1</c>，解析失败返回空数组。</returns>
    private static async Task<IPAddress[]> ResolveCandidatesAsync(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            // Vite 默认监听 IPv6 回环，因此 ::1 排在前
            return [IPAddress.IPv6Loopback, IPAddress.Loopback];
        }

        if (IPAddress.TryParse(host, out IPAddress? literal))
        {
            return [literal];
        }

        try
        {
            return await Dns.GetHostAddressesAsync(host);
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>
    /// 在超时窗口内尝试与指定 IP、端口建立 TCP 连接。
    /// </summary>
    /// <param name="address">目标 IP。</param>
    /// <param name="port">目标端口。</param>
    /// <returns>建连成功返回 true；被拒或超时返回 false。</returns>
    private static async Task<bool> TryConnectAsync(IPAddress address, int port)
    {
        try
        {
            using TcpClient client = new(address.AddressFamily);
            await client.ConnectAsync(address, port).WaitAsync(DevServerProbeTimeout);
            return true;
        }
        catch (Exception)
        {
            // 连接被拒、超时等都视为"不可达"，由调用方决定回退
            return false;
        }
    }

    /// <summary>
    /// 生成"dev server 与产物都缺失"的启动异常文案。
    /// </summary>
    /// <param name="devServer">dev server 的绝对 URL。</param>
    /// <param name="entryPath">期望的前端入口文件路径。</param>
    /// <returns>含两种修复方案的多行提示文本。</returns>
    private static string BuildDevServerUnreachableMessage(string devServer, string entryPath)
        => $"""
           开发模式已启用，但 Vite dev server 不可达：{devServer}
           同时输出目录中也没有前端产物：{entryPath}

           请任选其一：
             1. 启动开发服务器：在 Yuandl.Web 目录运行 dev.cmd（热更新）；
             2. 改为使用构建产物：dotnet build -p:WebBuildEnabled=true
           """;

    /// <summary>
    /// 生成"找不到前端产物"的启动异常文案。
    /// </summary>
    /// <param name="entryPath">期望的前端入口文件路径。</param>
    /// <returns>含两种修复方案的多行提示文本。</returns>
    private static string BuildDistMissingMessage(string entryPath)
        => $"""
           未找到前端构建产物：{entryPath}

           请任选其一：
             1. 构建前端产物：dotnet build（会串联 npm install → npm run build）；
             2. 改用开发服务器：在 Yuandl.Web 目录运行 dev.cmd 后重新启动本程序。
           """;
}
