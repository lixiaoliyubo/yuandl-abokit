using System.IO;
using System.Text.Json;

namespace Yuandl.DevTools.Services.Config;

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
/// <b>候选目录顺序</b>：exe 所在目录优先，其次当前工作目录（去重）。
/// 这与旧工程 <c>AppDomain.CurrentDomain.BaseDirectory</c> 的口径一致，并额外容忍"从别的目录启动 exe"。
/// </para>
/// </remarks>
internal static class AppSettingsFile
{
    /// <summary>配置文件名。</summary>
    public const string FileName = "appsettings.json";

    /// <summary>依次给出可能存放配置的目录（exe 目录优先，工作目录兜底且去重）。</summary>
    public static IEnumerable<string> CandidateDirectories()
    {
        string baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(baseDir))
        {
            yield return baseDir;
        }

        string current = Directory.GetCurrentDirectory();
        if (!string.IsNullOrEmpty(current) &&
            !string.Equals(Path.GetFullPath(current), Path.GetFullPath(baseDir), StringComparison.OrdinalIgnoreCase))
        {
            yield return current;
        }
    }

    /// <summary>
    /// 按 <paramref name="path"/> 给出的属性路径逐层下钻读取字符串值（如
    /// <c>ReadString("AiApiKeys", "GiteeAI")</c>）。
    /// </summary>
    /// <remarks>
    /// 任何一层缺失、文件不存在或 JSON 解析失败都返回 <see langword="null"/> ——
    /// 配置缺失**不是异常**：调用方据此降级（数据库回 <c>DbNotConfigured</c>，
    /// AI 平台回"未配置密钥"），应用照常启动。
    /// </remarks>
    /// <param name="path">属性路径，至少一段。</param>
    public static string? ReadString(params string[] path)
    {
        if (path.Length == 0)
        {
            return null;
        }

        foreach (string dir in CandidateDirectories())
        {
            string file = Path.Combine(dir, FileName);
            if (!File.Exists(file))
            {
                continue;
            }

            try
            {
                using FileStream stream = File.OpenRead(file);
                using JsonDocument document = JsonDocument.Parse(stream);
                JsonElement current = document.RootElement;
                foreach (string segment in path)
                {
                    if (current.ValueKind != JsonValueKind.Object ||
                        !current.TryGetProperty(segment, out JsonElement next))
                    {
                        return null;
                    }

                    current = next;
                }

                return current.ValueKind == JsonValueKind.String ? current.GetString() : null;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // 与旧工程一致：配置读取失败静默降级，不阻断应用启动
                return null;
            }
        }

        return null;
    }
}
