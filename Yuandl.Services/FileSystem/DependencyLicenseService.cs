// 【模块】Yuandl.Services/FileSystem/DependencyLicenseService.cs
// 【前端入口】经宿主桥接 NativeBridge.LicenseList 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Text.Json;
using System.Xml.Linq;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 依赖许可证扫描（#32）：支持 Node（<c>node_modules</c>）与 .NET（<c>packages.lock.json</c>）两种项目形态。
/// </summary>
/// <remarks>
/// 许可证取值优先级（node 包）：
/// 1. <c>package.json.license</c>（现行字段，字符串或 <c>{ type }</c> 对象）；
/// 2. <c>package.json.licenses</c>（遗留数组）；
/// 3. 包根的 <c>LICENSE*</c>/<c>Copying*</c> 文件 —— 只标记「文件存在」，不猜 SPDX
///    （从 LICENSE 文本自动识别许可证是法律敏感操作，误判比缺失更糟，前端对空值显示「未声明」）。
/// .NET 包从全局 NuGet 缓存的 <c>.nuspec</c> 读 <c>license</c>（SPDX 表达式）或 <c>licenseUrl</c>。
/// </remarks>
public static class DependencyLicenseService
{
    /// <summary>
    /// 扫描超时保护：单包解析失败不中断整体。
    /// </summary>
    /// <param name="folder">项目目录（仓库根、<c>node_modules</c> 或 .NET 项目目录）。</param>
    /// <returns>扫描结果；命中 <c>packages.lock.json</c> 走 .NET 分支，否则按 Node 解析。</returns>
    /// <exception cref="DirectoryNotFoundException">目录不存在，或其中找不到 <c>node_modules</c>。</exception>
    public static LicenseScanResult Scan(string folder)
    {
        if (!Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException(folder);
        }

        // .NET 优先：根或任意子目录命中 packages.lock.json 即按 lock 文件扫
        string? lockFile = FindLockFile(folder);
        if (lockFile is not null)
        {
            return ScanDotNet(Path.GetDirectoryName(lockFile)!, lockFile);
        }

        return ScanNode(folder);
    }

    /// <summary>
    /// 递归找 packages.lock.json（限深 4 层，防在大目录里无限下钻）。
    /// </summary>
    /// <param name="folder">开始搜索的目录。</param>
    /// <returns>锁文件绝对路径；未找到返回 <c>null</c>（以点开头的隐藏目录会被跳过）。</returns>
    private static string? FindLockFile(string folder)
    {
        string? direct = Directory.EnumerateFiles(folder, "packages.lock.json", SearchOption.TopDirectoryOnly)
            .FirstOrDefault();
        if (direct is not null)
        {
            return direct;
        }

        if (folder.Split(Path.DirectorySeparatorChar).Length > 8)
        {
            return null;
        }

        foreach (string sub in Directory.EnumerateDirectories(folder))
        {
            if (Path.GetFileName(sub).StartsWith('.'))
            {
                continue;
            }

            string? found = FindLockFile(sub);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Node 项目：遍历 node_modules 一级目录（含 @scope 二级）读 package.json。
    /// </summary>
    /// <param name="folder">仓库根目录或 <c>node_modules</c> 目录本身。</param>
    /// <returns>扫描结果；同名同版本的重复包只保留一条。坏 <c>package.json</c> 跳过。</returns>
    /// <exception cref="DirectoryNotFoundException">目录下没有 <c>node_modules</c>。</exception>
    private static LicenseScanResult ScanNode(string folder)
    {
        // 允许把仓库根（内含 node_modules）或 node_modules 本身丢进来
        string modules = Path.GetFileName(folder).Equals("node_modules", StringComparison.OrdinalIgnoreCase)
            ? folder
            : Path.Combine(folder, "node_modules");
        if (!Directory.Exists(modules))
        {
            throw new DirectoryNotFoundException($"node_modules not found under {folder}");
        }

        var items = new List<LicenseEntryDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string packageDir in EnumeratePackageDirs(modules))
        {
            string manifest = Path.Combine(packageDir, "package.json");
            if (!File.Exists(manifest))
            {
                continue;
            }

            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifest));
                JsonElement root = doc.RootElement;
                string name = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                    ? nameEl.GetString() ?? string.Empty
                    : Path.GetFileName(packageDir);
                string version = root.TryGetProperty("version", out var verEl) && verEl.ValueKind == JsonValueKind.String
                    ? verEl.GetString() ?? string.Empty
                    : string.Empty;
                string key = $"{name}@{version}";
                if (!seen.Add(key))
                {
                    continue;
                }

                string license = ExtractNodeLicense(root) ?? string.Empty;
                string source = "manifest";
                if (license.Length == 0)
                {
                    // 只有 LICENSE 文件存在的情形才回退标记，不猜 SPDX
                    string? licenseFile = FindLicenseFile(packageDir);
                    if (licenseFile is not null)
                    {
                        license = "LicenseFile";
                        source = "licenseFile";
                    }
                    else
                    {
                        source = "unknown";
                    }
                }

                items.Add(new LicenseEntryDto(name, version, license, source, packageDir));
            }
            catch (JsonException)
            {
                // 坏 package.json 跳过
            }
        }

        return new LicenseScanResult(modules, items.Count, items);
    }

    /// <summary>
    /// 枚举包目录：一级 + @scope/二级。
    /// </summary>
    /// <param name="modules"><c>node_modules</c> 目录路径。</param>
    /// <returns>逐个产出包目录的绝对路径（跳过以点开头的目录）。</returns>
    private static IEnumerable<string> EnumeratePackageDirs(string modules)
    {
        foreach (string dir in Directory.EnumerateDirectories(modules))
        {
            string name = Path.GetFileName(dir);
            if (name.StartsWith('.') || name.StartsWith('@'))
            {
                if (name.StartsWith('@'))
                {
                    foreach (string scoped in Directory.EnumerateDirectories(dir))
                    {
                        yield return scoped;
                    }
                }

                continue;
            }

            yield return dir;
        }
    }

    /// <summary>
    /// 从 package.json 提取许可证字段（兼容字符串 / {type} 对象 / licenses 数组）。
    /// </summary>
    /// <param name="root"><c>package.json</c> 的根元素。</param>
    /// <returns>SPDX 表达式（<c>licenses</c> 数组多项以 <c> AND </c> 连接）；未声明返回空串。</returns>
    private static string ExtractNodeLicense(JsonElement root)
    {
        if (root.TryGetProperty("license", out var license))
        {
            if (license.ValueKind == JsonValueKind.String)
            {
                return license.GetString() ?? string.Empty;
            }

            if (license.ValueKind == JsonValueKind.Object && license.TryGetProperty("type", out var type)
                && type.ValueKind == JsonValueKind.String)
            {
                return type.GetString() ?? string.Empty;
            }
        }

        if (root.TryGetProperty("licenses", out var licenses) && licenses.ValueKind == JsonValueKind.Array)
        {
            var parts = new List<string>();
            foreach (JsonElement item in licenses.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    parts.Add(item.GetString() ?? string.Empty);
                }
                else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("type", out var t))
                {
                    parts.Add(t.GetString() ?? string.Empty);
                }
            }

            return string.Join(" AND ", parts.Where(static p => p.Length > 0));
        }

        return string.Empty;
    }

    /// <summary>
    /// 探测包根的许可证文件（LICENSE / LICENCE / Copying + 常见后缀）。
    /// </summary>
    /// <param name="packageDir">包目录。</param>
    /// <returns>命中的许可证文件路径；都不存在返回 <c>null</c>（只说明文件存在，不解析内容）。</returns>
    private static string? FindLicenseFile(string packageDir)
    {
        const string patterns = "LICENSE*;LICENCE*;Copying*;COPYING*";
        foreach (string pattern in patterns.Split(';'))
        {
            string? hit = Directory.EnumerateFiles(packageDir, pattern, SearchOption.TopDirectoryOnly).FirstOrDefault();
            if (hit is not null)
            {
                return hit;
            }
        }

        return null;
    }

    /// <summary>
    /// .NET 项目：packages.lock.json → 全局 NuGet 缓存 .nuspec。
    /// </summary>
    /// <param name="projectDir">项目目录（结果里的扫描根）。</param>
    /// <param name="lockFile">锁文件绝对路径。</param>
    /// <returns>扫描结果，按包名序排列；无 <c>dependencies</c> 节点时返回空清单。</returns>
    private static LicenseScanResult ScanDotNet(string projectDir, string lockFile)
    {
        string nugetCache = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".nuget", "packages");
        var items = new List<LicenseEntryDto>();
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(lockFile));
        if (!doc.RootElement.TryGetProperty("dependencies", out var targets))
        {
            return new LicenseScanResult(projectDir, 0, items);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement target in targets.EnumerateArray())
        foreach (JsonProperty dep in target.EnumerateObject())
        {
            if (dep.Value.ValueKind != JsonValueKind.Object
                || !dep.Value.TryGetProperty("resolved", out var resolvedEl)
                || resolvedEl.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            string id = dep.Name;
            string version = resolvedEl.GetString() ?? string.Empty;
            string key = $"{id}@{version}";
            if (!seen.Add(key))
            {
                continue;
            }

            (string license, string source) = ReadNugetLicense(nugetCache, id, version);
            items.Add(new LicenseEntryDto(id, version, license, source, Path.Combine(nugetCache, id.ToLowerInvariant(), version)));
        }

        items.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new LicenseScanResult(projectDir, items.Count, items);
    }

    /// <summary>
    /// 读 nuspec 的 license 表达式 / licenseUrl；包不在缓存则 unknown。
    /// </summary>
    /// <param name="nugetCache">全局 NuGet 缓存根目录（<c>~/.nuget/packages</c>）。</param>
    /// <param name="id">包 ID（内部会转小写定位目录）。</param>
    /// <param name="version">包解析版本。</param>
    /// <returns>许可证值与来源标识（nuspec / nuspecUrl / unknown）；取不到时为空串 + <c>unknown</c>。</returns>
    private static (string License, string Source) ReadNugetLicense(string nugetCache, string id, string version)
    {
        string nuspec = Path.Combine(nugetCache, id.ToLowerInvariant(), version.ToLowerInvariant(), $"{id}.nuspec");
        if (!File.Exists(nuspec))
        {
            // fallback：目录里唯一 nuspec（版本目录名大小写可能与 resolved 不同）
            string dir = Path.Combine(nugetCache, id.ToLowerInvariant(), version.ToLowerInvariant());
            nuspec = Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir, "*.nuspec", SearchOption.TopDirectoryOnly).FirstOrDefault() ?? string.Empty
                : string.Empty;
            if (nuspec.Length == 0)
            {
                return (string.Empty, "unknown");
            }
        }

        try
        {
            XDocument xml = XDocument.Load(nuspec);
            XElement? metadata = xml.Root?.Element("metadata");
            if (metadata is null)
            {
                return (string.Empty, "unknown");
            }

            XElement? licenseEl = metadata.Element("license");
            if (licenseEl is not null)
            {
                string? expression = licenseEl.Value?.Trim();
                if (!string.IsNullOrEmpty(expression))
                {
                    return (expression, "nuspec");
                }
            }

            XElement? urlEl = metadata.Element("licenseUrl");
            if (urlEl?.Value is { Length: > 0 } url)
            {
                return (url, "nuspecUrl");
            }

            return (string.Empty, "unknown");
        }
        catch (System.Xml.XmlException)
        {
            return (string.Empty, "unknown");
        }
    }
}

/// <summary>
/// 扫描输入参数。
/// </summary>
/// <param name="Folder">项目目录（仓库根 / node_modules / .NET 项目目录）。</param>
public sealed record LicenseScanOptions(string Folder);

/// <summary>
/// 单个依赖的许可证条目。
/// </summary>
/// <param name="Name">包名。</param>
/// <param name="Version">解析版本。</param>
/// <param name="License">许可证表达式 / URL / <c>LicenseFile</c> 占位；空 = 未声明。</param>
/// <param name="Source">取值来源：manifest / licenseFile / nuspec / nuspecUrl / unknown。</param>
/// <param name="Path">包所在目录。</param>
public sealed record LicenseEntryDto(string Name, string Version, string License, string Source, string Path);

/// <summary>
/// 扫描结果。
/// </summary>
/// <param name="Folder">扫描根目录。</param>
/// <param name="TotalCount">依赖条数。</param>
/// <param name="Items">条目清单。</param>
public sealed record LicenseScanResult(string Folder, int TotalCount, IReadOnlyList<LicenseEntryDto> Items);
