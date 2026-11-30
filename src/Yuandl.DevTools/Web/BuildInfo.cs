// 【模块】src/Yuandl.DevTools/Web/BuildInfo.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Reflection;

namespace Yuandl.DevTools.Web;

/// <summary>
/// 构建期写入的程序集元数据（由 <c>Yuandl.DevTools.csproj</c> 的 <c>AssemblyMetadata</c> 项生成）。
/// </summary>
internal static class BuildInfo
{
    /// <summary>
    /// 开发期使用的 Vite dev server 地址。
    /// 由 <c>dotnet build -p:SpaDevServerUrl=http://localhost:8868</c> 注入；未设置时为 <see langword="null"/>。
    /// </summary>
    public static string? SpaDevServerUrl { get; } = ReadMetadata("SpaDevServerUrl");

    /// <summary>
    /// 从程序集元数据中读取指定键的值。
    /// </summary>
    /// <param name="key"><c>AssemblyMetadata</c> 的键名，区分大小写。</param>
    /// <returns>元数据值；键不存在或值为空白时返回 <c>null</c>。</returns>
    private static string? ReadMetadata(string key)
    {
        string? value = typeof(BuildInfo).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => string.Equals(attribute.Key, key, StringComparison.Ordinal))
            ?.Value;

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
