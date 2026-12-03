// 【模块】src/Yuandl.AboKit/UpdateChecker.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Yuandl.AboKit;

/// <summary>
/// 应用内更新检查：抓取代码托管平台的「最新 Release」并与当前程序集版本比较。
/// </summary>
/// <remarks>
/// <para>
/// 数据源是 **Gitee / GitHub 的 Release API**（公开仓库，匿名可读），按顺序尝试：
/// Gitee 在前（国内直连、附件直链走它自己的 CDN），GitHub 在后（仓库公开后自动生效）。
/// 不再维护自建清单：清单要么寄存在明文 HTTP 上，与「不联网、包可自检」的对外口径自相矛盾，
/// 要么每次发版都要多传一个文件，两种都比不过「发版即生效」的平台接口。
/// </para>
/// <para>
/// 取三样东西：<c>tag_name</c> → 版本号；<c>assets</c> → 避开源码包、挑 <c>win-x64.zip</c>；
/// <c>body</c> → 更新说明与 <c>SHA-256</c>（发版脚本固定写这一行，安装前据此校验包完整性）。
/// 构建时经 <c>-p:Version</c> 注入程序集版本 —— 与 tag 是同一个数，直接比版本号即可。
/// </para>
/// <para>
/// 自动检查有 **24 小时节流**（<see cref="ShouldAutoCheck"/>）：
/// 缓存放 <c>%LOCALAPPDATA%\Yuandl.AboKit\update-check.json</c>。
/// 检查失败（离线/接口变更）也计入"已检查"，避免每次启动都对着超时干等 10 秒。
/// </para>
/// </remarks>
internal static class UpdateChecker
{
    /// <summary>
    /// 更新源，按顺序尝试，首个拿到合法响应的即采用。
    /// </summary>
    /// <remarks>
    /// GitHub 这一路当前会 404：仓库尚未公开，匿名访问 <c>releases/latest</c> 需要鉴权。
    /// 保留它是因为一旦公开就无需改代码；失败会被 Gitee 那一轮兜住，不影响检查结果。
    /// </remarks>
    private static readonly (string Name, string Url)[] Sources =
    {
        ("Gitee", "https://gitee.com/api/v5/repos/lixiaoliyubo/yuandl-abokit/releases/latest"),
        ("GitHub", "https://api.github.com/repos/lixiaoliyubo/yuandl-abokit/releases/latest"),
    };

    /// <summary>
    /// 兜底跳转页（没有可用附件时「前往下载」退回 Release 列表）。
    /// </summary>
    public const string ReleasesPageUrl =
        "https://gitee.com/lixiaoliyubo/yuandl-abokit/releases";

    /// <summary>
    /// 自动检查的最小间隔。
    /// </summary>
    private static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);

    /// <summary>
    /// 节流缓存文件路径。
    /// </summary>
    private static readonly string CacheFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.AboKit",
        "update-check.json");

    /// <summary>
    /// 更新说明在通知里展示的最大长度（Release 描述可能是整段提交摘要）。
    /// </summary>
    private const int MaxNotesLength = 300;

    /// <summary>
    /// 64 位十六进制哈希（Release 描述里的 SHA-256）。
    /// </summary>
    private static readonly Regex Sha256Pattern = new("[0-9a-fA-F]{64}", RegexOptions.Compiled);

    /// <summary>
    /// 一次更新检查的结果。
    /// </summary>
    /// <param name="HasUpdate">远端版本是否比当前新。</param>
    /// <param name="Info">新版本信息（<see cref="HasUpdate"/> 为 false 时为 null）。</param>
    /// <param name="Error">检查失败原因（成功为 null；失败时 <see cref="HasUpdate"/> 恒 false）。</param>
    /// <returns>一次更新检查的结论：有更新时 <c>Info</c> 非空；失败时 <c>Error</c> 非空且 <c>HasUpdate</c> 恒为 <see langword="false"/>。</returns>
    public sealed record CheckOutcome(bool HasUpdate, UpdateInfo? Info, string? Error)
    {
        /// <summary>
        /// 全部字段可用的空结果（检查失败用）。
        /// </summary>
        /// <param name="message">失败原因（直接展示给用户）。</param>
        /// <returns><c>HasUpdate=false</c> 且带 <paramref name="message"/> 的结果。</returns>
        public static CheckOutcome Failure(string message) => new(false, null, message);
    }

    /// <summary>
    /// 新版本信息。
    /// </summary>
    /// <param name="LatestVersion">远端最新版本号（不带 v 前缀，如 <c>0.1.37</c>）。</param>
    /// <param name="ReleaseUrl">Release 页地址。</param>
    /// <param name="Notes">Release 描述节选（已截断，纯文本）。</param>
    /// <param name="DownloadUrl">首选附件（zip 包）直链；没有附件时为 null。</param>
    /// <param name="Sha256">更新包的 SHA-256（小写十六进制）；描述里没写时为 null。</param>
    public sealed record UpdateInfo(
        string LatestVersion,
        string ReleaseUrl,
        string Notes,
        string? DownloadUrl,
        string? Sha256);

    /// <summary>
    /// 当前程序集版本（三段，如 <c>0.1.37</c>；流水线经 -p:Version 注入）。
    /// </summary>
    public static string CurrentVersionText =>
        (typeof(UpdateChecker).Assembly.GetName().Version is { } v ? v.ToString(3) : "0.0.0");

    /// <summary>
    /// 是否应该做本次自动检查（24 小时节流）。
    /// </summary>
    /// <remarks>
    /// 手动检查（设置页「检查更新」按钮）**不走**这个判断 —— 用户点了就必须真查。
    /// </remarks>
    /// <returns>true = 距上次检查已超过间隔（或缓存不可读），可以检查。</returns>
    public static bool ShouldAutoCheck()
    {
        try
        {
            if (!File.Exists(CacheFilePath))
            {
                return true;
            }

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(CacheFilePath));
            string last = doc.RootElement.GetProperty("lastCheck").GetString() ?? string.Empty;
            return !DateTime.TryParse(last, out DateTime time)
                || DateTime.UtcNow - time.ToUniversalTime() >= AutoCheckInterval;
        }
        catch (Exception)
        {
            // 缓存损坏 / 字段缺失 → 当作从未检查过
            return true;
        }
    }

    /// <summary>
    /// 记录"本次已检查"（无论成败）—— 节流的写入端。
    /// </summary>
    public static void MarkChecked()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFilePath)!);
            File.WriteAllText(
                CacheFilePath,
                JsonSerializer.Serialize(new { lastCheck = DateTime.UtcNow.ToString("O") }),
                System.Text.Encoding.UTF8);
        }
        catch (Exception)
        {
            // 写不了缓存只影响节流（多查一次），不影响功能
        }
    }

    /// <summary>
    /// 抓取各更新源的「最新 Release」并与当前版本比较。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>检查结果；全部源都失败、版本解析失败时 <c>HasUpdate</c> 为 <see langword="false"/> 且 <c>Error</c> 非空。</returns>
    public static async Task<CheckOutcome> CheckAsync(CancellationToken cancellationToken)
    {
        List<string> failures = new();

        foreach ((string name, string url) in Sources)
        {
            try
            {
                using HttpClient http = new();
                http.Timeout = TimeSpan.FromSeconds(10);
                // GitHub 强制要求 UA，Gitee 也接受；带上版本号方便对方日志区分客户端
                http.DefaultRequestHeaders.UserAgent.ParseAdd($"AboKit/{CurrentVersionText}");
                http.DefaultRequestHeaders.Accept.ParseAdd("application/json");

                string json = await http.GetStringAsync(url, cancellationToken);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;

                string tagText = root.TryGetProperty("tag_name", out JsonElement tagEl)
                    ? tagEl.GetString() ?? string.Empty
                    : string.Empty;
                if (ParseVersion(tagText) is not { } latest)
                {
                    failures.Add($"{name}：版本号无法解析（{tagText}）");
                    continue;
                }

                Version current = Version.Parse(CurrentVersionText);
                if (latest <= current)
                {
                    return new CheckOutcome(false, null, null);
                }

                string body = root.TryGetProperty("body", out JsonElement bodyEl)
                    ? bodyEl.GetString() ?? string.Empty
                    : string.Empty;

                return new CheckOutcome(true, new UpdateInfo(
                    LatestVersion: latest.ToString(3),
                    ReleaseUrl: ReleasesPageUrl,
                    Notes: NotesSummary(body),
                    DownloadUrl: PickInstallerAsset(root),
                    Sha256: ExtractSha256(body)), null);
            }
            catch (Exception ex)
            {
                // 网络层失败（超时 / DNS / 404）先记下，换下一个源；全部失败才算查不到
                failures.Add($"{name}：{ex.Message}");
            }
        }

        return CheckOutcome.Failure(string.Join("；", failures));
    }

    /// <summary>
    /// 从 Release 的 <c>assets</c> 里挑安装包直链。
    /// </summary>
    /// <remarks>
    /// 平台会把源码包（<c>v0.1.35.zip</c> / <c>.tar.gz</c>）也塞进 assets，
    /// 直接取第一个 zip 会下到源码；必须按 <c>win-x64</c> 区分，取不到才退回普通 zip。
    /// </remarks>
    /// <param name="root">Release JSON 根元素。</param>
    /// <returns>直链；没有可用附件时返回 null。</returns>
    private static string? PickInstallerAsset(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out JsonElement assets)
            || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? fallback = null;
        foreach (JsonElement asset in assets.EnumerateArray())
        {
            string name = asset.TryGetProperty("name", out JsonElement nameEl)
                ? nameEl.GetString() ?? string.Empty
                : string.Empty;
            string url = asset.TryGetProperty("browser_download_url", out JsonElement urlEl)
                ? urlEl.GetString() ?? string.Empty
                : string.Empty;
            if (url.Length == 0 || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
            {
                return url;
            }

            fallback ??= url;
        }

        return fallback;
    }

    /// <summary>
    /// 从 Release 描述里取 SHA-256（发版脚本固定写一行 <c>SHA-256：`hash`</c>）。
    /// </summary>
    /// <param name="body">Release 描述原文。</param>
    /// <returns>小写十六进制哈希；没写时返回 null。</returns>
    private static string? ExtractSha256(string body)
    {
        foreach (string line in body.Split('\n'))
        {
            if (!line.Contains("SHA-256", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Match match = Sha256Pattern.Match(line);
            if (match.Success)
            {
                return match.Value.ToLowerInvariant();
            }
        }

        return null;
    }

    /// <summary>
    /// 解析 Tag 为版本号（容忍 <c>v</c> / <c>V</c> 前缀与末尾多余字段）。
    /// </summary>
    /// <param name="tag">Tag 原文。</param>
    /// <returns>解析失败返回 null。</returns>
    private static Version? ParseVersion(string tag)
    {
        string text = tag.Trim().TrimStart('v', 'V');
        // 取开头的数字段：v0.1.37-beta 这类尾巴直接丢掉
        int end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.'))
        {
            end++;
        }

        return Version.TryParse(text[..end], out Version? v) ? v : null;
    }

    /// <summary>
    /// 把 Release 描述压成适合通知展示的单行摘要。
    /// </summary>
    /// <param name="body">Release 原文（Markdown）。</param>
    /// <returns>去标记后的单行摘要，最长 <see cref="MaxNotesLength"/> 字符（超出加省略号）；原文为空时为空串。</returns>
    private static string NotesSummary(string body)
    {
        // 去 Markdown 标记（标题#/列表-/粗体*）与空行，取前 N 个字符。
        // 哈希行与代码块是给下载页/命令行校验用的，塞进通知既占长度又没意义，一并滤掉。
        IEnumerable<string> lines = body.Split('\n')
            .Select(line => line
                .Replace("*", string.Empty)
                .Replace("#", string.Empty)
                .Trim())
            .Where(line => line.Length > 0
                && !line.Contains("SHA-256", StringComparison.OrdinalIgnoreCase)
                && !line.Contains("Get-FileHash", StringComparison.OrdinalIgnoreCase)
                && !line.StartsWith("```", StringComparison.Ordinal));
        string joined = string.Join("；", lines);
        return joined.Length <= MaxNotesLength ? joined : joined[..MaxNotesLength] + "…";
    }
}
