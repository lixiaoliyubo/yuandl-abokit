// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewBaselineService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// state/&lt;repoKey&gt;.json 的内容。
/// </summary>
/// <param name="BaselineHead">基线 SHA（只在「标记已审阅/手选基线」时推进）。</param>
/// <param name="LastSeenHead">最近一次观察到的 HEAD。</param>
/// <param name="BaselineAt">基线设定时间（ISO8601）。</param>
/// <param name="BaselineSource">基线来源（initial/manual/picked）。</param>
public sealed record GitReviewBaselineState(
    string BaselineHead,
    string LastSeenHead,
    string BaselineAt,
    string BaselineSource);

/// <summary>
/// 基线状态机（移植自 GitDiffReviewer BaselineService，FR-2）：
/// 无 baselineHead → 初始化为当前 HEAD；HEAD 变化<b>绝不</b>自动推进 baselineHead，
/// 只更新 lastSeenHead —— 这是「审阅进度不被 commit 冲掉」的根。
/// </summary>
public sealed class GitReviewBaselineService
{
    private readonly string _repoRoot;
    private readonly GitReviewCommands _cmds;
    private readonly string _stateFile;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>
    /// 当前基线状态（<see cref="InitializeAsync"/> 后非空）。
    /// </summary>
    public GitReviewBaselineState? State { get; private set; }

    /// <summary>
    /// 构造（状态文件 = appDataDir\gitreview\state\&lt;repoKey&gt;.json）。
    /// </summary>
    /// <param name="repoRoot">仓库根目录绝对路径，用于生成状态文件名。</param>
    /// <param name="cmds">git 命令封装（读 HEAD、校验 commit）。</param>
    /// <param name="appDataDir">宿主数据目录，状态文件放在其 <c>gitreview/state</c> 下。</param>
    public GitReviewBaselineService(string repoRoot, GitReviewCommands cmds, string appDataDir)
    {
        _repoRoot = repoRoot;
        _cmds = cmds;
        string stateDir = Path.Combine(appDataDir, "gitreview", "state");
        _stateFile = Path.Combine(stateDir, ComputeRepoKey(repoRoot) + ".json");
    }

    /// <summary>
    /// 启动/切换仓库时调用：加载或初始化基线，并刷新 lastSeenHead。
    /// </summary>
    /// <returns>刷新后的基线状态；基线 commit 已被 gc 时重置为当前 HEAD。</returns>
    public async Task<GitReviewBaselineState> InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
        string head = await _cmds.GetHeadShaAsync();

        GitReviewBaselineState? st = await ReadAsync();
        if (st is null || string.IsNullOrEmpty(st.BaselineHead))
        {
            st = new GitReviewBaselineState(head, head, DateTime.UtcNow.ToString("o"), "initial");
        }
        else
        {
            // 基线 commit 已被 gc：重置为当前 HEAD
            try
            {
                await _cmds.VerifyCommitAsync(st.BaselineHead);
            }
            catch (GitReviewException)
            {
                st = new GitReviewBaselineState(head, head, DateTime.UtcNow.ToString("o"), "initial");
            }
        }

        State = st with { LastSeenHead = head };
        await SaveAsync(State);
        return State;
    }

    /// <summary>
    /// HEAD 变化时调用：只更新 lastSeenHead，绝不碰 baselineHead。
    /// </summary>
    /// <returns>更新后的基线状态（HEAD 未变时原样返回当前状态）。</returns>
    public async Task<GitReviewBaselineState> UpdateLastSeenAsync()
    {
        if (State is null)
        {
            return await InitializeAsync();
        }
        string head = await _cmds.GetHeadShaAsync();
        if (head == State.LastSeenHead)
        {
            return State;
        }
        State = State with { LastSeenHead = head };
        await SaveAsync(State);
        return State;
    }

    /// <summary>
    /// 读取状态文件。
    /// </summary>
    /// <returns>文件不存在或反序列化失败时为 <c>null</c>（按首次使用处理）。</returns>
    private async Task<GitReviewBaselineState?> ReadAsync()
    {
        if (!File.Exists(_stateFile))
        {
            return null;
        }
        try
        {
            string json = await File.ReadAllTextAsync(_stateFile);
            return JsonSerializer.Deserialize<GitReviewBaselineState>(json, JsonOpts);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 写状态文件：先写 <c>.tmp</c> 再原子替换，避免进程中断留下半截 JSON。
    /// </summary>
    /// <param name="st">要持久化的基线状态。</param>
    private async Task SaveAsync(GitReviewBaselineState st)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
        string json = JsonSerializer.Serialize(st, JsonOpts);
        string tmp = _stateFile + ".tmp";
        await File.WriteAllTextAsync(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, _stateFile, overwrite: true);
    }

    /// <summary>
    /// repoKey = SHA256(规范化绝对路径小写) 前 16 位 hex。
    /// </summary>
    /// <param name="repoRoot">仓库根目录。</param>
    /// <returns>32 位小写 hex 中的前 16 位，作为状态文件名。</returns>
    private static string ComputeRepoKey(string repoRoot)
    {
        string full = Path.GetFullPath(repoRoot).ToLowerInvariant();
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(full));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }
}
