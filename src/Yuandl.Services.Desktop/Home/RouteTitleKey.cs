// 【模块】src/Yuandl.Services.Desktop/Home/RouteTitleKey.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
namespace Yuandl.Services.Desktop.Home;

/// <summary>
/// 路由 → 标题词条 key 的推导：<c>/encoding/base64</c> → <c>pages.routeTitles.encodingBase64</c>。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：<c>NavigationCard.Title</c> 现在只存**词条 key**
/// （界面文案 100% 归前端），而收藏写库发生在宿主 —— 宿主拿到的是路由，
/// 必须能算出一致的 key。
/// </para>
/// <para>
/// 🔴 <b>规则必须与前端一致</b>：前端词条键由路由 <c>name</c> 派生
/// （<c>check-route-titles.cjs</c> 校验 <c>titleKey === camelCase(name)</c>），
/// 而 <c>name</c> 与路由 <c>path</c> 同构。这里的推导与 <c>routeTitles.ts</c>
/// 的实际键集由 <c>check-menu-consistency.cjs</c> 交叉校验 —— 两边改一边就会报错。
/// </para>
/// <para>
/// 特例：概览页的路由是 <c>/</c>，其 key 固定为 <c>home</c>（不是空串）。
/// </para>
/// </remarks>
internal static class RouteTitleKey
{
    /// <summary>
    /// 词条命名空间前缀。
    /// </summary>
    public const string Prefix = "pages.routeTitles.";

    /// <summary>
    /// 路由 → 完整词条 key（含 <see cref="Prefix"/>）。
    /// </summary>
    /// <param name="route">前端路由 path，可带 <c>#</c> 前缀、查询串或末尾斜杠。</param>
    /// <returns>无法推导时返回 <see langword="null"/>。</returns>
    public static string? TryFromRoute(string? route)
    {
        string? name = TryDeriveName(route);
        return name is null ? null : Prefix + name;
    }

    /// <summary>
    /// 路由 → 词条键名（不含前缀），即前端路由表的 <c>name</c>。
    /// </summary>
    /// <param name="route">前端路由 path。</param>
    /// <returns>无法推导时返回 <see langword="null"/>。</returns>
    public static string? TryDeriveName(string? route)
    {
        string normalized = NormalizeRoute(route);
        if (normalized.Length == 0)
        {
            return null;
        }

        // 概览页：`/` 固定映射到 `home`
        if (normalized == "/")
        {
            return "home";
        }

        string[] segments = normalized.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        // 首段原样（全小写），后续段转 PascalCase（`css-vars` → `CssVars`）
        var builder = new System.Text.StringBuilder(segments[0]);
        for (int i = 1; i < segments.Length; i++)
        {
            builder.Append(ToPascal(segments[i]));
        }

        return builder.ToString();
    }

    /// <summary>
    /// 把一段路由片段转成 PascalCase（`base64` → `Base64`，`css-vars` → `CssVars`）。
    /// </summary>
    /// <param name="segment">单段路由片段，不含 <c>/</c>；其中的 <c>-</c>、<c>_</c>、<c>.</c> 作为分段边界。</param>
    /// <returns>首字母大写的片段，分隔符被丢弃（如 <c>css-vars</c> → <c>CssVars</c>）。</returns>
    private static string ToPascal(string segment)
    {
        var builder = new System.Text.StringBuilder(segment.Length);
        bool upperNext = true;

        foreach (char ch in segment)
        {
            if (ch is '-' or '_' or '.')
            {
                upperNext = true;
                continue;
            }

            builder.Append(upperNext ? char.ToUpperInvariant(ch) : ch);
            upperNext = false;
        }

        return builder.ToString();
    }

    /// <summary>
    /// 与前端路由同口径的归一（去 <c>#</c>、去查询串、去末尾斜杠）。
    /// </summary>
    /// <param name="route">原始路由串，可为 <see langword="null"/>、带 <c>#</c> 前缀或带查询串。</param>
    /// <returns>归一后的路由串；入参为 <see langword="null"/> 或空白时返回空串。</returns>
    private static string NormalizeRoute(string? route)
    {
        string r = (route ?? string.Empty).Trim();
        if (r.StartsWith('#'))
        {
            r = r[1..];
        }

        int cut = r.IndexOfAny(['?', '#']);
        if (cut >= 0)
        {
            r = r[..cut];
        }

        if (r.Length > 1 && r.EndsWith('/'))
        {
            r = r.TrimEnd('/');
        }

        return r;
    }
}
