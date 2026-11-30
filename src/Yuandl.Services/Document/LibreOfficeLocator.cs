// 【模块】src/Yuandl.Services/Document/LibreOfficeLocator.cs
// 【前端入口】经宿主桥接 NativeBridge.Document 暴露 —— 前端 hostApi.document.*（Yuandl.Web/src/api/host.ts）
using System.IO;

namespace Yuandl.Services.Document;

/// <summary>
/// 定位 LibreOffice 的 <c>soffice.com</c> / <c>soffice.exe</c> —— Word/PDF/图片互转页的 Word 渲染引擎。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：Word 文档在 .NET 里没有可靠的纯托管渲染方案，页面级保真必须靠
/// LibreOffice headless；而 LibreOffice 有三种存在形态（免安装解包到 <c>tools/libreoffice</c>、
/// 官方安装包装在 <c>%ProgramFiles%\LibreOffice</c>、以及商店/Portable 版本），
/// 定位逻辑集中在这里，桥接层与服务层共用。
/// </para>
/// <para>
/// <b>探测顺序</b>：环境变量 <c>YUANDL_LIBREOFFICE</c> → <c>appsettings.json</c> 的
/// <c>LibreOffice</c> 段 → exe 同级 <c>libreoffice/program</c>（发布形态）→ 逐级向上找
/// <c>tools/libreoffice/program</c>（开发期 <c>bin/x64/Debug/net8.0-windows</c> 上溯到仓库根）→
/// <c>%ProgramFiles%</c> / <c>%ProgramFiles(x86)%</c> 的官方安装 → PATH。
/// </para>
/// <para>
/// <b>为什么优先 <c>soffice.com</c></b>：<c>soffice.exe</c> 是 GUI 子系统程序，从无控制台的宿主
/// 拉起后立即返回、不等待转换完成；<c>soffice.com</c> 是同一目录下的控制台包装器，会阻塞到
/// 转换结束并透传 stdout/stderr —— 这正是我们判断成败与抠错误信息所需要的。
/// </para>
/// </remarks>
public static class LibreOfficeLocator
{
    /// <summary>
    /// 环境变量名（用户显式指定 soffice 路径时优先于配置）。
    /// </summary>
    private const string EnvVariable = "YUANDL_LIBREOFFICE";

    /// <summary>
    /// 从 <see cref="AppContext.BaseDirectory"/> 向上探测的最大层数（覆盖开发期 bin 目录深度）。
    /// </summary>
    private const int MaxParentProbeDepth = 6;

    /// <summary>
    /// 解析 soffice 可执行文件的绝对路径。
    /// </summary>
    /// <returns>可用的 soffice 路径（优先 <c>soffice.com</c>）；全部候选都不存在时为 <see langword="null"/>。</returns>
    public static string? Resolve()
    {
        string? fromEnv = Environment.GetEnvironmentVariable(EnvVariable);
        if (TryNormalize(fromEnv) is string fromEnvPath)
        {
            return fromEnvPath;
        }

        string? fromConfig = Config.AppSettingsFile.ReadPathValue("LibreOffice");
        if (TryNormalize(fromConfig) is string fromConfigPath)
        {
            return fromConfigPath;
        }

        // 发布形态：soffice 与宿主一起分发时放 exe 同级 libreoffice/program
        string beside = Path.Combine(AppContext.BaseDirectory, "libreoffice", "program");
        if (TryPick(beside) is string besidePath)
        {
            return besidePath;
        }

        // 开发期：bin\x64\Debug\net8.0-windows 上溯到仓库根，命中 tools\libreoffice\program
        for (int depth = 1; depth <= MaxParentProbeDepth; depth += 1)
        {
            DirectoryInfo? ancestor = Ancestor(AppContext.BaseDirectory, depth);
            if (ancestor is null)
            {
                break;
            }

            string candidate = Path.Combine(ancestor.FullName, "tools", "libreoffice", "program");
            if (TryPick(candidate) is string found)
            {
                return found;
            }
        }

        // 官方安装形态（64 位与 32 位安装目录不同）
        foreach (string variable in new[] { "%ProgramFiles%", "%ProgramFiles(x86)%" })
        {
            string root = Environment.ExpandEnvironmentVariables(variable);
            if (root.Length == 0)
            {
                continue;
            }

            if (TryPick(Path.Combine(root, "LibreOffice", "program")) is string installed)
            {
                return installed;
            }
        }

        // PATH 兜底
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryPick(entry.Trim('"')) is string onPath)
            {
                return onPath;
            }
        }

        return null;
    }

    /// <summary>
    /// 判断引擎是否可用（<see cref="Resolve"/> 的非空结果）。
    /// </summary>
    /// <returns>可用为 <see langword="true"/>。</returns>
    public static bool IsAvailable() => Resolve() is not null;

    /// <summary>
    /// 把用户配置的路径规范化：既接受 soffice 可执行文件本身，也接受 <c>program</c> 目录
    /// 或其上级目录（自动补 <c>program\soffice.com</c>）。
    /// </summary>
    /// <param name="raw">配置值（可空）。</param>
    /// <returns>可执行文件绝对路径；不可用时为 <see langword="null"/>。</returns>
    private static string? TryNormalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string value = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));

        // 直接写了可执行文件
        if (File.Exists(value) &&
            (value.EndsWith("soffice.com", StringComparison.OrdinalIgnoreCase) ||
             value.EndsWith("soffice.exe", StringComparison.OrdinalIgnoreCase)))
        {
            return Path.GetFullPath(value);
        }

        if (!Directory.Exists(value))
        {
            return null;
        }

        // 写了 program 目录，或其上级（LibreOffice 安装根）
        string[] candidates =
        [
            Path.Combine(value, "program"),
            value,
        ];
        foreach (string directory in candidates)
        {
            if (TryPick(directory) is string picked)
            {
                return picked;
            }
        }

        return null;
    }

    /// <summary>
    /// 在一个目录里按 <c>soffice.com</c> → <c>soffice.exe</c> 的顺序取可执行文件。
    /// </summary>
    /// <param name="directory">候选目录（可空）。</param>
    /// <returns>可执行文件绝对路径；都不存在为 <see langword="null"/>。</returns>
    private static string? TryPick(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return null;
        }

        foreach (string fileName in new[] { "soffice.com", "soffice.exe" })
        {
            string candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 取第 N 级父目录（1 = 直接父级）。
    /// </summary>
    /// <param name="startDirectory">起始目录。</param>
    /// <param name="depth">上溯层数。</param>
    /// <returns>父目录；越界返回 <see langword="null"/>。</returns>
    private static DirectoryInfo? Ancestor(string startDirectory, int depth)
    {
        try
        {
            DirectoryInfo? current = new DirectoryInfo(startDirectory);
            for (int index = 0; index < depth && current is not null; index += 1)
            {
                current = current.Parent;
            }

            return current;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            return null;
        }
    }
}
