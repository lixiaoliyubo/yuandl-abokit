// 【模块】Yuandl.DevTools/UpdateChecker.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Net.Http;using System.Text.Json;

namespace Yuandl.DevTools;

/// <summary>
/// 应用内更新检查：抓取 Gitee 最新 Release 并与当前程序集版本比较。
/// </summary>
/// <remarks>
/// <para>
/// 数据源是流水线（<c>.workflow/master-pipeline.yml</c>）自动发布的 Gitee Release：
/// Tag 形如 <c>v0.1.37</c>，构建时经 <c>-p:Version</c> 注入程序集版本 ——
/// 两边是同一个数，直接比版本号即可，不需要额外的"最新版清单"文件。
/// </para>
/// <para>
/// 🔴 自动检查有 **24 小时节流**（<see cref="ShouldAutoCheck"/>）：
/// 缓存放 <c>%LOCALAPPDATA%\Yuandl.DevTools\update-check.json</c>。
/// 检查失败（离线/接口变更）也计入"已检查"，避免每次启动都对着超时干等 10 秒。
/// </para>
/// </remarks>
internal static class UpdateChecker
{
    /// <summary>
    /// Gitee 最新 Release 接口（公开仓库，免鉴权）。
    /// </summary>
    public const string ReleasesApiUrl =
        "https://gitee.com/api/v5/repos/lixiaoliyubo/yuandl-devtools/releases/latest";

    /// <summary>
    /// Release 列表页（前端「前往下载」跳这里）。
    /// </summary>
    public const string ReleasesPageUrl =
        "https://gitee.com/lixiaoliyubo/yuandl-devtools/releases";

    /// <summary>
    /// 自动检查的最小间隔。
    /// </summary>
    private static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);

    /// <summary>
    /// 节流缓存文件路径。
    /// </summary>
    private static readonly string CacheFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools",
        "update-check.json");

    /// <summary>
    /// Release 描述在通知里展示的最大长度（Gitee body 可能是整篇 CHANGELOG）。
    /// </summary>
    private const int MaxNotesLength = 300;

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
    public sealed record UpdateInfo(
        string LatestVersion,
        string ReleaseUrl,
        string Notes,
        string? DownloadUrl);

    /// <summary>
    /// 当前程序集版本（三段，如 <c>0.1.37</c>；流水线经 -p:Version 注入）。
    /// </summary>
    public static string CurrentVersionText =>
        (typeof(UpdateChecker).Assembly.GetName().Version is { } v ? v.ToString(3) : "0.0.0");

    /// <summary>
    /// 是否应该做本次自动检查（24 小时节流）。
    /// </summary>
    /// <remarks>
    /// 🔴 手动检查（设置页「检查更新」按钮）**不走**这个判断 —— 用户点了就必须真查。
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
    /// 抓取 Gitee 最新 Release 并与当前版本比较。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>检查结果；网络失败、Tag 解析失败时 <c>HasUpdate</c> 为 <see langword="false"/> 且 <c>Error</c> 非空。</returns>
    public static async Task<CheckOutcome> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            using HttpClient http = new();
            http.Timeout = TimeSpan.FromSeconds(10);
            // Gitee API 要求 UA；缺省 UA 会被直接 403
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Yuandl.DevTools-Updater");

            string json = await http.GetStringAsync(ReleasesApiUrl, cancellationToken);
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out JsonElement tagEl)
                ? tagEl.GetString() ?? string.Empty
                : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out JsonElement urlEl)
                ? urlEl.GetString() ?? ReleasesPageUrl
                : ReleasesPageUrl;
            string body = root.TryGetProperty("body", out JsonElement bodyEl)
                ? bodyEl.GetString() ?? string.Empty
                : string.Empty;

            // 首选 zip 附件（绿色包），没有就退回 Release 页
            string? downloadUrl = null;
            if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? string.Empty : string.Empty;
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                        asset.TryGetProperty("browser_download_url", out JsonElement dl))
                    {
                        downloadUrl = dl.GetString();
                        break;
                    }
                }
            }

            if (ParseVersion(tag) is not { } latest)
            {
                return CheckOutcome.Failure($"无法解析版本号：{tag}");
            }

            Version current = Version.Parse(CurrentVersionText);
            if (latest <= current)
            {
                return new CheckOutcome(false, null, null);
            }

            return new CheckOutcome(true, new UpdateInfo(
                LatestVersion: latest.ToString(3),
                ReleaseUrl: htmlUrl,
                Notes: NotesSummary(body),
                DownloadUrl: downloadUrl), null);
        }
        catch (Exception ex)
        {
            // 网络层失败（超时 / DNS / 403）不算功能故障，静默降级为"无更新"
            return CheckOutcome.Failure(ex.Message);
        }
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
        // 去 Markdown 标记（标题#/列表-/粗体*）与空行，取前 N 个字符
        IEnumerable<string> lines = body.Split('\n')
            .Select(line => line
                .Replace("*", string.Empty)
                .Replace("#", string.Empty)
                .Trim())
            .Where(line => line.Length > 0);
        string joined = string.Join("；", lines);
        return joined.Length <= MaxNotesLength ? joined : joined[..MaxNotesLength] + "…";
    }
}
