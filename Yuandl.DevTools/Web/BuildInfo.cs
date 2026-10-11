using System.Reflection;

namespace Yuandl.DevTools.Web;

/// <summary>
/// 构建期写入的程序集元数据（由 <c>Yuandl.DevTools.csproj</c> 的 <c>AssemblyMetadata</c> 项生成）。
/// </summary>
internal static class BuildInfo
{
    /// <summary>
    /// 开发期使用的 Vite dev server 地址。
    /// 由 <c>dotnet build -p:SpaDevServerUrl=http://localhost:5173</c> 注入；未设置时为 <see langword="null"/>。
    /// </summary>
    public static string? SpaDevServerUrl { get; } = ReadMetadata("SpaDevServerUrl");

    private static string? ReadMetadata(string key)
    {
        string? value = typeof(BuildInfo).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => string.Equals(attribute.Key, key, StringComparison.Ordinal))
            ?.Value;

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
