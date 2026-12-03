// 【模块】src/Yuandl.Services/Config/AppSettingsFile.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.IO;
using System.Text.Json;

namespace Yuandl.Services.Config;

/// <summary>
/// 应用配置文件（<c>appsettings.json</c>）的定位与读取 —— 进程内所有"读配置"的唯一入口。
/// </summary>
/// <remarks>
/// <para>
/// 抽这一层的理由很直接：数据库连接串（<see cref="Data.AppDatabase"/>）与 AI 平台密钥
/// （<see cref="Chat.ChatAiOptions"/>）都要读**同一个文件、同一批候选目录**。
/// 若各写一份，两处对"在哪找、找不到怎么办"的理解迟早分叉
/// （典型后果：一种配置在 exe 目录生效、另一种只在工作目录生效）。
/// </para>
/// <para>
/// <b>配置落点 = <c>Yuandl.AboKit</c> 项目根目录下的 <c>appsettings.json</c></b>：设置页读写同一份根目录配置。
/// 判定方式不是写死绝对路径，而是从 exe 目录向上找带
/// <c>Yuandl.AboKit.csproj</c> 标记的目录，使 <c>bin/Debug/…</c> 与
/// <c>bin/x64/Debug/…</c> 两个输出目录共用同一份配置。
/// </para>
/// <para>
/// 可写落点位于源码树内，<c>Clean</c>/<c>重新生成</c> 不会改写它；
/// exe 目录的副本由 MSBuild 按 <c>CopyToOutputDirectory="PreserveNewest"</c> 拷入，构建时会被覆盖。
/// </para>
/// <para>
/// <b>候选目录顺序</b>：可写落点（项目根 / exe 目录）→ exe 目录 → 当前工作目录（去重）。
/// <c>%APPDATA%</c> 不在候选目录内。
/// </para>
/// </remarks>
internal static class AppSettingsFile
{
    /// <summary>
    /// 配置文件名。
    /// </summary>
    public const string FileName = "appsettings.json";

    /// <summary>
    /// 当前运行环境名 —— 决定是否叠加 <see cref="EnvironmentFileName"/> 覆盖层。
    /// </summary>
    /// <remarks>
    /// 本工程用的是 <c>Microsoft.NET.Sdk</c> + WPF，**没有引入
    /// <c>Microsoft.Extensions.Configuration</c>**，所以不存在 ASP.NET Core 那套
    /// "按环境自动加载 appsettings.{Environment}.json" 的内建行为 —— 这里自己判定。
    /// <para>
    /// 判定顺序：<c>DOTNET_ENVIRONMENT</c> → <c>ASPNETCORE_ENVIRONMENT</c> → 编译配置
    /// （<c>DEBUG</c> 为 <c>Development</c>，否则 <c>Production</c>）。
    /// 用 <c>#if DEBUG</c> 兜底的理由：开发者按 F5 就该自动带上本机配置，
    /// 不该还记得去设一个环境变量；而 Release 产物落在用户机器上时必须是 <c>Production</c>，
    /// 即使包里误带了覆盖层也不会被读取。
    /// </para>
    /// </remarks>
    public static string EnvironmentName { get; } = ResolveEnvironmentName();

    /// <summary>
    /// 环境覆盖层文件名（<c>appsettings.Development.json</c>）。
    /// </summary>
    public static string EnvironmentFileName { get; } = $"appsettings.{EnvironmentName}.json";

    /// <summary>
    /// 是否启用环境覆盖层 —— 仅 <c>Development</c> 且**未启用隔离目录**时启用。
    /// </summary>
    /// <remarks>
    /// 🔴 不要改成"只要文件存在就叠加"：<c>Production</c> 下必须保持单文件行为，
    /// 否则发布包一旦混入覆盖层，用户机器上的配置来源就变成两份，排查会失去唯一答案。
    /// <para>
    /// 写成属性而不是字段：<see cref="OverrideDirectory"/> 声明在下方，
    /// 字段初始化器按文本顺序执行，此处若用字段会读到尚未赋值的 <see langword="null"/>。
    /// </para>
    /// </remarks>
    public static bool IsDevelopmentLayerEnabled =>
        OverrideDirectory is null
        && string.Equals(EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 解析当前运行环境名（见 <see cref="EnvironmentName"/>）。
    /// </summary>
    /// <returns>环境变量给出且非空时用它的去空白值；否则按编译配置回 <c>Development</c> / <c>Production</c>。</returns>
    private static string ResolveEnvironmentName()
    {
        string? configured =
            Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ??
            Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");

        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

#if DEBUG
        return "Development";
#else
        return "Production";
#endif
    }

    /// <summary>
    /// 项目标记文件 —— 用它认"这是 Yuandl.AboKit 的项目根目录"。
    /// </summary>
    private const string ProjectMarker = "Yuandl.AboKit.csproj";

    /// <summary>
    /// 向上查找项目根的最大层数（<c>bin/x64/Debug/net8.0-windows</c> 是 4 层，留足余量）。
    /// </summary>
    private const int MaxUpLevels = 8;

    /// <summary>
    /// 隔离覆盖目录：环境变量 <c>YUANDL_CONFIG_DIR</c> 指定时**完全接管**配置落点。
    /// </summary>
    /// <remarks>
    /// e2e 需要一份一次性配置，绝不能往真实配置里写（与 <c>YUANDL_DB_TYPE</c> /
    /// <c>YUANDL_DB_CONNECTION</c> 同一套路）。设置后直接用该目录，不探测项目根。
    /// </remarks>
    public static string? OverrideDirectory { get; } = ResolveOverrideDirectory();

    /// <summary>
    /// 读取环境变量 <c>YUANDL_CONFIG_DIR</c> 作为隔离覆盖目录。
    /// </summary>
    /// <returns>去掉首尾空白后的目录；未设置或空白时返回 <see langword="null"/>。</returns>
    private static string? ResolveOverrideDirectory()
    {
        string? overrideDir = Environment.GetEnvironmentVariable("YUANDL_CONFIG_DIR");
        return string.IsNullOrWhiteSpace(overrideDir) ? null : overrideDir.Trim();
    }

    /// <summary>
    /// 项目根目录（开发态）—— 从 exe 目录向上找到带 <see cref="ProjectMarker"/> 的那一层；
    /// 找不到（= 已发布/安装到别处）返回 <see langword="null"/>。
    /// </summary>
    public static string? ProjectDirectory { get; } = ResolveProjectDirectory();

    /// <summary>
    /// 从 exe 目录向上查找项目根目录（见 <see cref="ProjectDirectory"/>）。
    /// </summary>
    /// <returns>带项目标记文件的目录绝对路径；已启用隔离覆盖或找不到时返回 <see langword="null"/>。</returns>
    private static string? ResolveProjectDirectory()
    {
        if (OverrideDirectory is not null)
        {
            return null;
        }

        DirectoryInfo? dir;
        try
        {
            dir = new DirectoryInfo(AppContext.BaseDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            return null;
        }

        for (int level = 0; level < MaxUpLevels && dir is not null; level++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, ProjectMarker)))
            {
                return dir.FullName;
            }
        }

        return null;
    }

    /// <summary>
    /// 配置的**唯一可写落点**所在目录：隔离覆盖 &gt; 项目根 &gt; exe 目录。
    /// </summary>
    public static string LiveDirectory { get; } = ResolveLiveDirectory();

    /// <summary>
    /// 决定配置的唯一可写落点（见 <see cref="LiveDirectory"/>）。
    /// </summary>
    /// <returns>隔离覆盖目录 &gt; 项目根目录 &gt; exe 目录，按优先级取第一个可用值。</returns>
    private static string ResolveLiveDirectory()
    {
        if (OverrideDirectory is not null)
        {
            return OverrideDirectory;
        }

        return ProjectDirectory ?? AppContext.BaseDirectory;
    }

    /// <summary>
    /// 配置文件路径 —— <b>唯一的可写落点</b>（设置页读写的就是它）。
    /// </summary>
    public static string LiveFilePath { get; } = Path.Combine(LiveDirectory, FileName);

    /// <summary>
    /// 依次给出可能存放配置的目录（可写落点优先，exe 目录/工作目录兜底且去重）。
    /// </summary>
    /// <returns>按优先级排列的目录序列，已去重；通常为 1–3 项。</returns>
    public static IEnumerable<string> CandidateDirectories()
    {
        // 🔴 可写落点排第一：读写同源，读到它说明这就是用户正在改的那份
        if (!string.IsNullOrEmpty(LiveDirectory))
        {
            yield return LiveDirectory;
        }

        string baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(baseDir) &&
            !IsSameDirectory(baseDir, LiveDirectory))
        {
            yield return baseDir;
        }

        string current = Directory.GetCurrentDirectory();
        if (!string.IsNullOrEmpty(current) &&
            !IsSameDirectory(current, baseDir) &&
            !IsSameDirectory(current, LiveDirectory))
        {
            yield return current;
        }
    }

    /// <summary>
    /// 按**优先级从高到低**给出实际存在的配置文件路径 —— 读取一律走这里，不再自己拼文件名。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 顺序规则：同一目录内 <see cref="EnvironmentFileName"/> 先于 <see cref="FileName"/>；
    /// 目录之间沿用 <see cref="CandidateDirectories"/> 的先后。
    /// 因此"项目根有 appsettings.json，同目录又有 appsettings.Development.json"时，
    /// 覆盖层排在最前，键缺失才回落到默认配置。
    /// </para>
    /// <para>
    /// 🔴 <b>只列真实存在的文件</b>：调用方按"命中即取值、缺键继续下一个文件"处理，
    /// 不存在的文件不该占位 —— 否则"文件在但缺这个键"和"文件根本不存在"两种情形会被混为一谈。
    /// </para>
    /// </remarks>
    /// <returns>按优先级排列的配置绝对路径；一层都没有时为空序列。</returns>
    public static IEnumerable<string> LayerFilePaths()
    {
        foreach (string dir in CandidateDirectories())
        {
            // 覆盖层只认 Development（见 IsDevelopmentLayerEnabled 的说明）
            if (IsDevelopmentLayerEnabled)
            {
                string envFile = Path.Combine(dir, EnvironmentFileName);
                if (File.Exists(envFile))
                {
                    yield return envFile;
                }
            }

            string baseFile = Path.Combine(dir, FileName);
            if (File.Exists(baseFile))
            {
                yield return baseFile;
            }
        }
    }

    /// <summary>
    /// 判断两个目录是否为同一个目录（按规范化绝对路径、忽略大小写比较）。
    /// </summary>
    /// <param name="left">左侧目录。</param>
    /// <param name="right">右侧目录，可为 <see langword="null"/>。</param>
    /// <returns>指向同一目录返回 <c>true</c>；任一为空或路径非法返回 <c>false</c>。</returns>
    private static bool IsSameDirectory(string left, string? right)
    {
        if (string.IsNullOrEmpty(right))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// 可写落点之外、第一个已存在的配置文件 —— 即"随包分发的默认值/种子"。
    /// </summary>
    /// <returns>种子配置文件的绝对路径；全部候选目录都没有该文件时返回 <see langword="null"/>。</returns>
    public static string? FindSeedFile()
    {
        foreach (string dir in CandidateDirectories())
        {
            if (IsSameDirectory(dir, LiveDirectory))
            {
                continue;
            }

            string file = Path.Combine(dir, FileName);
            if (File.Exists(file))
            {
                return file;
            }
        }

        return null;
    }

    /// <summary>
    /// 读一个**路径型配置段** —— 同时接受两种写法：标准形态
    /// <c>{ "Ffmpeg": { "Path": "D:\\tools\\ffmpeg.exe" } }</c>，
    /// 与手写时最省事的简写形态 <c>{ "Ffmpeg": "D:\\tools\\ffmpeg.exe" }</c>。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么要认两种写法</b>：这段配置是**用户手改的 JSON**，
    /// 而"路径就是一个字符串"的直觉写法必然出现。若只
    /// <c>ReadString(section, "Path")</c> 一层，简写形态会读成 <see langword="null"/> ——
    /// 症状是**设置页工具路径显示为空、功能页却也不报错**，用户只看到"配置没生效"。
    /// <para>
    /// 简写形态**优先判标准形态**：对象段里真写了 <c>Path</c> 就照它走，避免"段是对象、
    /// 却另外挂了个同名标量"的怪配置被简写分支抢走。
    /// </para>
    /// </remarks>
    /// <param name="sectionName">根段名（如 <c>Ffmpeg</c> / <c>Adb</c>）。</param>
    /// <param name="key">对象形态里的属性名，默认 <c>Path</c>。</param>
    /// <returns>去掉首尾空白的路径；两种写法都没取到时返回 <see langword="null"/>。</returns>
    public static string? ReadPathValue(string sectionName, string key = "Path")
    {
        // ① 标准形态：{ "Ffmpeg": { "Path": "…" } }
        string? nested = ReadString(sectionName, key);
        if (!string.IsNullOrWhiteSpace(nested))
        {
            return nested.Trim();
        }

        // ② 简写形态：{ "Ffmpeg": "…" }（段值本身就是字符串）
        string? flat = ReadString(sectionName);
        return string.IsNullOrWhiteSpace(flat) ? null : flat.Trim();
    }

    /// <summary>
    /// 按 <paramref name="path"/> 给出的属性路径逐层下钻读取字符串值（如
    /// <c>ReadString("AiApiKeys", "GiteeAI")</c>）。
    /// </summary>
    /// <remarks>
    /// <b>逐层回落</b>（见 <see cref="LayerFilePaths"/>）：先在环境覆盖层里找，缺这个键才查
    /// 默认配置；两者都没有才算"未配置"。
    /// <para>
    /// 配置缺失**不是异常**：调用方据此降级（数据库回 <c>DbNotConfigured</c>，
    /// AI 平台回"未配置密钥"），应用照常启动。
    /// </para>
    /// </remarks>
    /// <param name="path">属性路径，至少一段。</param>
    /// <returns>读到的字符串值；所有层都缺失、值非字符串或全部解析失败均返回 <see langword="null"/>。</returns>
    public static string? ReadString(params string[] path)
    {
        if (path.Length == 0)
        {
            return null;
        }

        // 🔴 三态必须分清，混掉任意一种都会造成"配置不生效"却查不出原因：
        //   ① 命中且有值   → 返回；
        //   ② 命中但显式 null → 到此为止（覆盖层声明"本层就不要这个值"，不再回落默认配置）；
        //   ③ 未命中       → continue，交给下一层兜底。
        foreach (string file in LayerFilePaths())
        {
            try
            {
                using FileStream stream = File.OpenRead(file);
                using JsonDocument document = JsonDocument.Parse(stream);
                JsonElement current = document.RootElement;

                bool matched = true;
                foreach (string segment in path)
                {
                    if (current.ValueKind != JsonValueKind.Object ||
                        !current.TryGetProperty(segment, out JsonElement next))
                    {
                        matched = false;
                        break;
                    }

                    current = next;
                }

                if (!matched)
                {
                    continue;
                }

                // ② 显式 null = 本层明确"不配置"
                if (current.ValueKind == JsonValueKind.Null)
                {
                    return null;
                }

                return current.ValueKind == JsonValueKind.String ? current.GetString() : null;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // 单层读取失败不阻断启动，也不放弃其余层：写坏的覆盖层不该让默认配置一起失效
                continue;
            }
        }

        return null;
    }
}
