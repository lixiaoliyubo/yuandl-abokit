using System.IO;

namespace Yuandl.DevTools.Services.FFConverter;

/// <summary>
/// 定位 <c>ffmpeg.exe</c> —— 媒体格式转换页（FFConverter）的可执行文件解析器。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不再用旧版的 <c>FFmpeg.NET.dll</c> + 硬编码 D 盘路径</b>：旧实现
/// <c>new Engine(Path.Combine(Directory.GetCurrentDirectory(), "ffmpeg.exe"))</c>
/// 既绑死了「从哪个目录启动」又绑死了「ffmpeg 必须叫这名字放在根目录」。新实现改为
/// <b>多候选顺序探测</b>：配置覆盖 → exe 同级 → 工作目录 → PATH。
/// </para>
/// <para>
/// <b>配置覆盖</b>：<c>appsettings.json</c> 的 <c>Ffmpeg</c> 段（标准形态
/// <c>{ "Path": "…" }</c>，也接受简写 <c>"Ffmpeg": "…"</c>），或环境变量
/// <c>YUANDL_FFMPEG</c>。两者任一命中且文件存在即为最高优先级，方便用户把 62MB 的
/// ffmpeg 放任意位置。
/// </para>
/// </remarks>
internal static class FFmpegLocator
{
    /// <summary>解析到的 ffmpeg.exe 绝对路径；找不到时为 <see langword="null"/>。</summary>
    public static string? Resolve()
    {
        // 1) 环境变量显式指定
        string? fromEnv = Environment.GetEnvironmentVariable("YUANDL_FFMPEG");
        if (IsUsable(fromEnv))
        {
            return Path.GetFullPath(fromEnv!);
        }

        // 2) appsettings.json 的 Ffmpeg 段 —— `{ "Path": "…" }` 与直接写字符串两种都认
        //    （手写配置时"路径就是一个字符串"是最自然的写法，见 AppSettingsFile.ReadPathValue）
        string? fromConfig = Config.AppSettingsFile.ReadPathValue("Ffmpeg");
        if (IsUsable(fromConfig))
        {
            return Path.GetFullPath(fromConfig!);
        }

        // 3) exe 同级目录（发布形态：ffmpeg.exe 与宿主一起拷出）
        string beside = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (IsUsable(beside))
        {
            return beside;
        }

        // 4) 当前工作目录（兼容旧版"从项目根启动"的用法）
        string inCwd = Path.Combine(Directory.GetCurrentDirectory(), "ffmpeg.exe");
        if (IsUsable(inCwd))
        {
            return inCwd;
        }

        // 5) PATH 里找
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir))
                {
                    continue;
                }
                try
                {
                    string candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch
                {
                    // 非法路径段直接跳过
                }
            }
        }

        return null;
    }

    private static bool IsUsable(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path);
}
