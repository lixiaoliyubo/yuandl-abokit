using System.IO;
using System.Text;
using System.Text.Json;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// gitreview 域 settings.json 读写（移植自 GitDiffReviewer SettingsStore）：
/// %LOCALAPPDATA%\Yuandl.DevTools\gitreview\settings.json，临时文件 + 原子替换。
/// </summary>
public sealed class GitReviewSettingsStore
{
    private readonly string _file;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>以 appDataDir 为根构造（读写 appDataDir\gitreview\settings.json）。</summary>
    public GitReviewSettingsStore(string appDataDir)
    {
        _file = Path.Combine(appDataDir, "gitreview", "settings.json");
    }

    /// <summary>读取设置；文件缺失或损坏时返回默认值（不抛异常）。</summary>
    public async Task<GitReviewSettings> LoadAsync()
    {
        if (!File.Exists(_file))
        {
            return new GitReviewSettings();
        }
        try
        {
            string json = await File.ReadAllTextAsync(_file);
            return JsonSerializer.Deserialize<GitReviewSettings>(json, JsonOpts) ?? new GitReviewSettings();
        }
        catch (Exception)
        {
            return new GitReviewSettings();
        }
    }

    /// <summary>保存设置（临时文件 + 原子替换，避免半截 JSON）。</summary>
    public async Task SaveAsync(GitReviewSettings s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        string json = JsonSerializer.Serialize(s, JsonOpts);
        string tmp = _file + ".tmp";
        await File.WriteAllTextAsync(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, _file, overwrite: true);
    }
}
