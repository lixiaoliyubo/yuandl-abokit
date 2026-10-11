using System.Windows;
using System.Windows.Threading;
using Yuandl.DevTools.Services.Data;
using Yuandl.DevTools.Services.Music;
using Yuandl.DevTools.Web;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——音乐播放器（MusicPage）。
/// </summary>
/// <remarks>
/// <para>
/// <b>分工</b>：播放队列 / 播放模式 / 持久化全在 <see cref="MusicPlayerSession"/>（宿主），
/// 因为小窗口与桌面歌词窗是原生窗口、页面卸载后播放不能断（旧 VM 被页面与
/// MusicWindow 共享的等价物）。前端只发命令 + 收 <c>music.state</c> 推送。
/// </para>
/// <para>
/// 🔴 <b>线程约定</b>：会话要求 UI 线程调用，桥接方法一律
/// <see cref="Dispatcher.InvokeAsync{TValue}(Func{Task})"/> 切线程（与 GIF 域同款）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>应用级会话单例（引擎/队列/两个原生窗口都归它管）。</summary>
    private static MusicPlayerSession? _musicSession;

    private static readonly object MusicSessionGate = new();

    /// <summary>取（必要时创建）当前会话；首次创建时挂好事件与退出保存钩子。</summary>
    private MusicPlayerSession GetOrCreateMusicSession()
    {
        lock (MusicSessionGate)
        {
            if (_musicSession is null)
            {
                var session = new MusicPlayerSession(_dispatcher);
                session.StateChanged += OnMusicStateChanged;
                session.LibraryChanged += OnMusicLibraryChanged;
                // 应用退出时兜底保存播放状态（旧 Destroy 的对应物；异步落库改同步等待，退出路径上可接受）
                Application.Current.Exit += (_, _) =>
                {
                    try
                    {
                        _musicSession?.SaveStateAsync().GetAwaiter().GetResult();
                    }
                    catch
                    {
                        // 退出路径上库不可用就只能放弃保存，不能再抛
                    }
                };
                _musicSession = session;
            }

            return _musicSession;
        }
    }

    // ---------------------------------------------------------------------
    // 状态与歌库
    // ---------------------------------------------------------------------

    /// <summary>当前播放快照（页面挂载时对齐界面）。</summary>
    public async Task<string> MusicState()
    {
        try
        {
            MusicSnapshot snapshot = await _dispatcher.InvokeAsync(() => GetOrCreateMusicSession().Snapshot());
            return BridgeResult.OkJson(snapshot);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("MusicStateFailed", ex.Message);
        }
    }

    /// <summary>整库查询（页面挂载 / 收到 music.library 后重拉）。</summary>
    public async Task<string> MusicLibrary()
    {
        try
        {
            List<Music_Info> library = await UiAsync(() => GetOrCreateMusicSession().LoadLibraryAsync());
            return BridgeResult.OkJson(new { songs = library });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("MusicLibraryFailed", ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // 播放控制
    // ---------------------------------------------------------------------

    /// <summary>双击行/行内播放：在播就停，否则开播。</summary>
    public Task<string> MusicPlayOrStop(string songIdJson) => InvokeMusicAsync(
        session => session.PlayOrStopAsync(BridgeJson.Deserialize<int>(songIdJson)));

    /// <summary>继续/暂停。</summary>
    public Task<string> MusicTogglePlay() => InvokeMusicAsync(session => session.TogglePlayAsync());

    /// <summary>上一首。</summary>
    public Task<string> MusicPrevious() => InvokeMusicAsync(session => session.PreviousAsync());

    /// <summary>下一首。</summary>
    public Task<string> MusicNext() => InvokeMusicAsync(session => session.NextAsync());

    /// <summary>跳转进度（秒）。</summary>
    public Task<string> MusicSeek(string secondsJson) => InvokeMusic(_session =>
        _session.Seek(BridgeJson.Deserialize<double>(secondsJson)));

    /// <summary>设置音量（0~1）。</summary>
    public Task<string> MusicSetVolume(string volumeJson) => InvokeMusic(_session =>
        _session.SetVolume(BridgeJson.Deserialize<double>(volumeJson)));

    /// <summary>静音/还原。</summary>
    public Task<string> MusicToggleMute() => InvokeMusic(_session => _session.ToggleMute());

    /// <summary>播放模式循环切换。</summary>
    public Task<string> MusicCycleMode() => InvokeMusic(_session => _session.CycleMode());

    // ---------------------------------------------------------------------
    // 队列
    // ---------------------------------------------------------------------

    /// <summary>播放全部：按传入 Id 序列重建队列并从第一首开播。</summary>
    public Task<string> MusicPlayAll(string songIdsJson) => InvokeMusicAsync(_session =>
        _session.PlayAllAsync(
            BridgeJson.Deserialize<int[]>(songIdsJson) ?? []));

    /// <summary>把一首歌加入待播放列表。</summary>
    public Task<string> MusicEnqueue(string songIdJson) => InvokeMusicAsync(
        _session => _session.EnqueueAsync(BridgeJson.Deserialize<int>(songIdJson)));

    /// <summary>从待播放列表移除。</summary>
    public Task<string> MusicRemoveFromQueue(string songIdJson) => InvokeMusic(
        _session => _session.RemoveFromQueue(BridgeJson.Deserialize<int>(songIdJson)));

    /// <summary>队列内容（"待播放列表"抽屉用）。</summary>
    public async Task<string> MusicQueue()
    {
        try
        {
            List<Music_Info> queue = await _dispatcher.InvokeAsync(() => GetOrCreateMusicSession().GetQueue());
            return BridgeResult.OkJson(new { songs = queue });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("MusicQueueFailed", ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // 歌库维护
    // ---------------------------------------------------------------------

    /// <summary>切换收藏，返回新的 IsLike。</summary>
    public async Task<string> MusicToggleLike(string songIdJson)
    {
        try
        {
            bool isLike = await UiAsync(
                () => GetOrCreateMusicSession().ToggleLikeAsync(BridgeJson.Deserialize<int>(songIdJson)));
            return BridgeResult.OkJson(new { isLike });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("MusicLikeFailed", ex.Message);
        }
    }

    /// <summary>从歌库删除（若删的是当前歌会先停播）。</summary>
    public Task<string> MusicDeleteSong(string songIdJson) => InvokeMusicAsync(
        _session => _session.DeleteSongAsync(BridgeJson.Deserialize<int>(songIdJson)));

    /// <summary>导入本地音频文件（多选），返回新增歌曲与逐文件错误。</summary>
    public async Task<string> MusicImportLocal(string pathsJson)
    {
        try
        {
            string[]? paths = BridgeJson.Deserialize<string[]>(pathsJson);
            if (paths is null || paths.Length == 0)
            {
                return BridgeResult.FailJson("InvalidOptions", "没有可导入的文件");
            }

            (List<Music_Info> added, List<string> errors) = await UiAsync(
                () => GetOrCreateMusicSession().ImportLocalAsync(paths));
            return BridgeResult.OkJson(new { added, errors });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ImportFailed", ex.Message);
        }
    }

    /// <summary>保存歌词（页面手动粘贴 LRC；保存当前歌时桌面歌词立即生效）。参数：<c>{ songId, lyric }</c>。</summary>
    public Task<string> MusicSetLyric(string optionsJson) => InvokeMusicAsync(session =>
    {
        MusicSetLyricOptions? options = BridgeJson.Deserialize<MusicSetLyricOptions>(optionsJson);
        if (options is null || options.SongId <= 0)
        {
            throw new InvalidOperationException("参数不完整");
        }

        return session.SetLyricAsync(options.SongId, options.Lyric ?? string.Empty);
    });

    // ---------------------------------------------------------------------
    // 云音乐（添加歌曲地址）
    // ---------------------------------------------------------------------

    /// <summary>添加一个音频地址到歌库（下载后入库）。参数：<c>{ url, name?, author? }</c>。</summary>
    public async Task<string> MusicAddByUrl(string optionsJson)
    {
        try
        {
            MusicAddByUrlOptions? options = BridgeJson.Deserialize<MusicAddByUrlOptions>(optionsJson);
            if (options is null || string.IsNullOrWhiteSpace(options.Url))
            {
                return BridgeResult.FailJson("InvalidOptions", "请填写音频地址");
            }

            (Music_Info song, string? lyricWarning) = await UiAsync(() =>
                GetOrCreateMusicSession().AddByUrlAsync(options.Url.Trim(), options.Name, options.Author, options.LyricUrl));
            return BridgeResult.OkJson(new { song, lyricWarning });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AddByUrlFailed", ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // 窗口与生命周期
    // ---------------------------------------------------------------------

    /// <summary>显示/隐藏小窗口（页面上的"小窗口"按钮）。</summary>
    public Task<string> MusicToggleMini() => InvokeMusic(_session => _session.ToggleMini());

    /// <summary>显示/隐藏桌面歌词。</summary>
    public Task<string> MusicToggleLyric() => InvokeMusic(_session => _session.ToggleLyric());

    /// <summary>页面挂载：只同步状态，不动小窗（用户反馈 #3：切页回来小窗不能被关掉）。</summary>
    public Task<string> MusicPageMounted() => InvokeMusic(_session => _session.NotifyPageMounted());

    /// <summary>页面卸载：播放中且小窗未显式收起时弹出小窗 + 保存播放状态（旧 MusicPage_Unloaded + Destroy 的合并）。</summary>
    public async Task<string> MusicPageUnmounted()
    {
        try
        {
            await UiAsync(async () =>
            {
                MusicPlayerSession session = GetOrCreateMusicSession();
                session.NotifyPageUnmounted();
                await session.SaveStateAsync();
                return true;
            });
            return BridgeResult.OkJson(new { saved = true });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("MusicUnmountFailed", ex.Message);
        }
    }

    /// <summary>显式保存播放状态（页面在切歌/调音量后可节流调用）。</summary>
    public Task<string> MusicSaveState() => InvokeMusicAsync(_session => _session.SaveStateSnapshotAsync());

    // ---------------------------------------------------------------------
    // 私有
    // ---------------------------------------------------------------------

    private Task<string> InvokeMusic(Func<MusicPlayerSession, MusicSnapshot> action)
    {
        try
        {
            MusicSnapshot snapshot = _dispatcher.Invoke(() => action(GetOrCreateMusicSession()));
            return Task.FromResult(BridgeResult.OkJson(snapshot));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("MusicActionFailed", ex.Message));
        }
    }

    private async Task<string> InvokeMusicAsync(Func<MusicPlayerSession, Task<MusicSnapshot>> action, string errorCode = "MusicActionFailed")
    {
        try
        {
            // 会话的播放方法是 async 的（内部查库），要在 UI 线程上把整个异步链跑完
            return await AwaitSnapshot(UiAsync(() => action(GetOrCreateMusicSession())), errorCode);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson(errorCode, ex.Message);
        }
    }


    /// <summary>
    /// 在 UI 线程上跑异步链并解包：<c>InvokeAsync(async ...)</c> 返回的是
    /// <c>Task&lt;Task&lt;T&gt;&gt;</c>，不解包 <c>await</c> 拿到的是外层 Task（本文件前几版编译错误全都源于此）。
    /// </summary>
    private Task<T> UiAsync<T>(Func<Task<T>> func) =>
        _dispatcher.InvokeAsync(func).Task.Unwrap();


    /// <summary>把会话快照任务转成 BridgeResult；故障（如"找不到本地音频文件"）转失败契约。</summary>
    private static async Task<string> AwaitSnapshot(Task<MusicSnapshot> task, string errorCode = "MusicActionFailed")
    {
        try
        {
            return BridgeResult.OkJson(await task);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson(errorCode, ex.Message);
        }
    }

    private void OnMusicStateChanged(MusicSnapshot snapshot) =>
        _eventHub.Publish(HostMessageNames.MusicState, snapshot);

    private void OnMusicLibraryChanged() =>
        _eventHub.Publish(HostMessageNames.MusicLibrary, new { changed = true });
}

/// <summary><see cref="NativeBridge.MusicSetLyric"/> 的参数。</summary>
internal sealed class MusicSetLyricOptions
{
    /// <summary>歌曲 Id。</summary>
    public int SongId { get; set; }

    /// <summary>歌词全文（LRC 或纯文本）。</summary>
    public string? Lyric { get; set; }
}

/// <summary><see cref="NativeBridge.MusicAddByUrl"/> 的参数。</summary>
internal sealed class MusicAddByUrlOptions
{
    /// <summary>http/https 音频直链。</summary>
    public string? Url { get; set; }

    /// <summary>歌名（可选，缺省取 URL 文件名）。</summary>
    public string? Name { get; set; }

    /// <summary>歌手（可选）。</summary>
    public string? Author { get; set; }

    /// <summary>
    /// 歌词地址（可选；用户 2026-10-11 需求）—— http/https 歌词文件直链（.lrc/.txt），
    /// 添加时下载文本存 <c>Lyric</c> 列。
    /// </summary>
    public string? LyricUrl { get; set; }
}
