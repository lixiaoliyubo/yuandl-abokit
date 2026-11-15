// 【模块】Yuandl.Services.Desktop/Music/MusicPlayerSession.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Yuandl.Services.Data;
using Yuandl.Services.Desktop.Views;
using Yuandl.Entity.Enums;
using Yuandl.Entity.Models;

namespace Yuandl.Services.Desktop.Music;

/// <summary>
/// 播放器快照 —— 推给前端（<c>music.state</c>）并驱动两个原生窗口的统一状态。
/// </summary>
/// <param name="Active">是否有当前歌曲（false 时页面只显示空态）。</param>
/// <param name="Playing">是否正在播放（暂停为 false）。</param>
/// <param name="PositionSeconds">播放位置（秒）。</param>
/// <param name="TotalSeconds">总时长（秒）。</param>
/// <param name="SongId">当前歌曲 Id（无则 0）。</param>
/// <param name="SongName">当前歌曲名。</param>
/// <param name="Author">当前歌手。</param>
/// <param name="Volume">音量 0.0~1.0。</param>
/// <param name="Mode">播放模式名（与 <see cref="PlayModelEnum"/> 成员名逐字一致）。</param>
/// <param name="QueueCount">待播放列表长度。</param>
/// <param name="LyricLine">当前歌词行（桌面歌词窗与页面共用）。</param>
/// <param name="HasLyric">当前歌曲是否有可用（带时间戳的）歌词。</param>
/// <param name="LyricVisible">桌面歌词窗是否显示。</param>
/// <param name="CoverImage">封面：本地缓存文件绝对路径优先，云端歌未缓存时给远程 URL；无封面为空串。</param>
/// <param name="CoverVersion">封面本地文件的版本戳（写入时刻 Ticks）；前端拼到 URL 后面破缓存，换封面立即生效。</param>
public sealed record MusicSnapshot(
    bool Active,
    bool Playing,
    double PositionSeconds,
    double TotalSeconds,
    int SongId,
    string SongName,
    string Author,
    double Volume,
    string Mode,
    int QueueCount,
    string LyricLine,
    bool HasLyric,
    bool LyricVisible,
    string CoverImage,
    string CoverVersion);

/// <summary>
/// <see cref="MusicPlayerSession.PlayCloudCachedAsync"/> 的结果。
/// </summary>
/// <remarks>
/// 🔴 必须是 <c>public</c>：宿主它的 <c>PlayCloudCachedAsync</c> 是 public（WPF partial 约束，
/// 见类注释），public 方法不能返回 internal 类型（CS0050）—— 与 <see cref="MusicSnapshot"/> 同理。
/// </remarks>
/// <param name="Song">实际用于播放/入队的歌曲 —— 库内行，或「仅缓存」的瞬态实体（<c>Id &lt; 0</c>）。</param>
/// <param name="State">播放状态快照。</param>
/// <param name="Fetched">本次是否真的下载了缓存文件（false = 命中歌库或已有缓存）。</param>
/// <param name="InLibrary">这首歌是否已在本地歌库（前端据此把「下载」项显示成「已在本地」）。</param>
/// <param name="LyricLoaded">播放时是否有可用歌词。</param>
public sealed record CloudPlayOutcome(
    Music_Info Song,
    MusicSnapshot State,
    bool Fetched,
    bool InLibrary,
    bool LyricLoaded);

/// <summary>
/// 「播放全部」里的一首云歌曲（前端把搜索结果整页交过来）。
/// </summary>
/// <param name="Url">直链；空 = 该条没有可播地址，会被跳过。</param>
/// <param name="Name">歌名。</param>
/// <param name="Artist">歌手。</param>
/// <param name="Lyric">歌词全文（搜索结果内联的那份）。</param>
/// <param name="CoverUrl">封面地址（搜索结果内联的那份；空 = 无封面）。</param>
public sealed record CloudSongRequest(string? Url, string Name, string? Artist, string? Lyric, string? CoverUrl = null);

/// <summary>
/// 一次「非致命失败」的可本地化警告（如添加歌曲时歌词地址拉取失败）。
/// </summary>
/// <param name="MessageKey">前端词条键。</param>
/// <param name="MessageParams">词条占位符参数。</param>
/// <param name="Detail">诊断原文（仅作数据，界面不直接展示）。</param>
public sealed record MusicWarning(
    string MessageKey,
    Dictionary<string, string>? MessageParams = null,
    string? Detail = null);

/// <summary>
/// <see cref="MusicPlayerSession.PlayCloudAllAsync"/> 的结果。
/// </summary>
/// <param name="Queued">实际进了待播列表的歌（顺序 = 播放顺序）。</param>
/// <param name="Skipped">没有可播地址而被跳过的条数。</param>
/// <param name="Failed">下载/探测失败而被跳过的条数。</param>
/// <param name="State">播放状态快照。</param>
public sealed record CloudPlayAllOutcome(
    List<Music_Info> Queued,
    int Skipped,
    int Failed,
    MusicSnapshot State);

/// <summary>
/// 音乐播放会话 —— 应用级单例，播放队列/模式/持久化的唯一权威。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么队列逻辑放宿主而不是前端</b>：桌面歌词窗 / 灵动岛 / WebView2 页面
/// 共享同一份播放状态，页面关掉后播放照常继续；
/// 若把队列放 Vue，页面一卸载播放就成了无源之水。本类承载全部播放编排
/// （<see cref="NextSongPlayAsync"/> / 播放模式循环 /
/// 播完自动下一首 / 双击切换），前端只发命令 + 收状态。
/// </para>
/// <para>
/// 🔴 <b>线程约定</b>：所有公开方法只在 UI 线程调用（桥接层负责切）。
/// <see cref="MusicPlayerEngine.PlaybackEnded"/> 来自音频线程，已在
/// <see cref="OnEngineEnded"/> 里切回。
/// </para>
/// <para>
/// 🔴 <b>类是 public 但成员全是 internal</b>：WPF 生成的窗口 partial 构造器是
/// public 的，参数类型必须可从外部访问（与 GIF 批次 <c>GifRecorderPhase</c> 同款约束）。
/// </para>
/// </remarks>
public sealed class MusicPlayerSession : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly MusicPlayerEngine _engine = new();

    /// <summary>
    /// 进度/歌词推送定时器（1s 周期）。
    /// </summary>
    private DispatcherTimer? _ticker;

    private List<Music_Info> _queue = [];
    private Music_Info? _current;
    private Music_Config _config = new();
    private bool _configLoaded;

    /// <summary>
    /// 本地曲库（JSON 存储，不入库 —— 本地文件上云没有意义）。
    /// 在 <see cref="EnsureConfigLoadedAsync"/> 里随配置一起懒加载（含一次性迁移）。
    /// </summary>
    private List<LocalSongEntry> _localSongs = [];

    /// <summary>本地曲库是否已加载 / 已迁移。</summary>
    private bool _localLoaded;
    /// <summary>
    /// 本地 SQLite 覆盖模式（e2e）下是否已确保两张表存在。
    /// </summary>
    private bool _tablesEnsured;

    /// <summary>
    /// 「仅缓存」云歌曲的合成 Id 分配器（递减的负数）。
    /// </summary>
    /// <remarks>
    /// 🔴 这类歌曲**没有库内主键**（按用户 2026-10-12 的要求：播放只缓存、不入库），
    /// 但队列定位（<c>FindIndex(Id)</c>）、「当前歌是哪首」、前端区分本地行都需要一个 Id。
    /// 库内主键恒为正（1..10 / 30001 / 12xxxx / 随机 8 位），故用负数作合成 Id，
    /// 永不可能与库内行撞号。会话恢复时会把分配器压到已持久化负 Id 之下
    /// （见 <see cref="EnsureConfigLoadedAsync"/>），避免新歌复用到上一会话残留的编号。
    /// </remarks>
    private int _nextTransientId = -1;

    /// <summary>
    /// 「仅缓存」云歌曲的内存台账：<c>歌名 + 歌手</c> → 瞬态实体。
    /// </summary>
    /// <remarks>
    /// 同一个键复用同一份缓存文件与同一个合成 Id，反复点播不会攒下一堆缓存。
    /// </remarks>
    private readonly Dictionary<string, Music_Info> _cacheOnlySongs = new(StringComparer.Ordinal);

    /// <summary>
    /// 同名歌词文件的读取缓存：歌词文件路径 → (最后写入时刻, 文本)。
    /// </summary>
    /// <remarks>
    /// 🔴 整库查询每次都会核对一遍「磁盘歌词」，不缓存就等于每次刷新把几百个 <c>.lrc</c> 全读一遍；
    /// 按写入时刻比对后，只有用户真的改过歌词的那几首才重新读盘。
    /// </remarks>
    private readonly Dictionary<string, (DateTime WriteTime, string Text)> _lyricFileCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 当前歌的 LRC 解析结果。
    /// </summary>
    private List<LrcLine> _lrcLines = [];
    private bool _hasTimestampedLrc;

    private MusicLyricWindow? _lyric;
    private bool _lyricVisible;

    /// <summary>
    /// 静音前的音量（点静音记住原值、取消静音时恢复，比直接置 0/0.5 更合理）。
    /// </summary>
    private double _volumeBeforeMute = -1;

    /// <summary>
    /// 状态推送（桥接层转 <c>music.state</c>）。
    /// </summary>
    public event Action<MusicSnapshot>? StateChanged;

    /// <summary>
    /// 歌库变更（增删/收藏），页面据此重拉列表。
    /// </summary>
    public event Action? LibraryChanged;

    public MusicPlayerSession(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _engine.PlaybackEnded += OnEngineEnded;
    }

    // 查询

    /// <summary>
    /// 取当前播放状态快照（页面、桌面歌词窗、灵动岛共用同一份）。
    /// </summary>
    /// <returns>状态快照；无当前歌时 <c>Active=false</c>、时长与进度回落到 0，歌词行为空串。</returns>
    public MusicSnapshot Snapshot()
    {
        double total = _engine.TotalSeconds;
        if (total <= 0 && _current is not null && _current.SongTime > 0)
        {
            total = _current.SongTime;
        }

        return new MusicSnapshot(
            Active: _current is not null && !string.IsNullOrEmpty(_current.SongName),
            Playing: _engine.IsPlaying,
            PositionSeconds: _engine.PositionSeconds,
            TotalSeconds: total,
            SongId: _current?.Id ?? 0,
            SongName: _current?.SongName ?? string.Empty,
            Author: _current?.Author ?? string.Empty,
            Volume: _engine.Volume,
            Mode: _config.PlayModelStat.ToString(),
            QueueCount: _queue.Count,
            // 无时间轴歌词时回空串 —— 界面按词条渲染「暂无歌词」
            LyricLine: _hasTimestampedLrc ? LrcParser.CurrentLine(_lrcLines, _engine.PositionSeconds) : string.Empty,
            HasLyric: _hasTimestampedLrc,
            LyricVisible: _lyricVisible,
            CoverImage: ResolveCoverImage(_current),
            CoverVersion: ResolveCoverVersion(_current));
    }

    /// <summary>
    /// 整库查询（页面挂载 / <see cref="LibraryChanged"/> 后调用 / 页面「刷新」按钮）。
    /// </summary>
    /// <remarks>
    /// 🔴 顺手做一次「歌词以磁盘为准」的同步：本地歌与云端歌只要音频旁边有同名 <c>.lrc</c>，
    /// 就以它为准回写清单/数据库 —— 用户在外部编辑器改了歌词、或先下歌后放歌词，
    /// 点一次刷新（或重进页面）就能生效，不必先播一遍。
    /// </remarks>
    /// <returns>歌库全部歌曲：云端 <c>Music_Info</c> 行在前，本地曲库（负 Id）追加在后。</returns>
    public async Task<List<Music_Info>> LoadLibraryAsync()
    {
        await EnsureConfigLoadedAsync();
        List<Music_Info> songs = await Db().Queryable<Music_Info>().ToListAsync();

        // 云端库行：本地同名 .lrc 更新过就按它回写（串行更新，SqlSugar 单例不支持并发）
        foreach (Music_Info song in songs)
        {
            string? diskLyric = TryReadSiblingLyric(song.LocalSongUrl);
            if (string.IsNullOrWhiteSpace(diskLyric) || diskLyric == song.Lyric)
            {
                continue;
            }

            song.Lyric = diskLyric;
            await Db().Updateable<Music_Info>().SetColumns(a => a.Lyric == diskLyric)
                .Where(a => a.Id == song.Id).ExecuteCommandAsync();
        }

        if (SyncLocalLibraryLyrics())
        {
            LocalLibraryFile.Save(_localSongs);
        }

        SyncCurrentLyric();

        // 本地曲库（JSON）与云歌库合并返回；本地歌恒为负 Id，前端按行渲染无感知
        songs.AddRange(_localSongs.Select(LocalToEntity));
        return songs;
    }

    // 播放控制

    /// <summary>
    /// 双击行 / 行内播放按钮：当前歌已在播就停，否则开播。
    /// </summary>
    /// <remarks>
    /// 负数 Id 是「仅缓存」的云歌曲（不在库内，<see cref="FindSongAsync"/> 查不到），从台账取实体。
    /// </remarks>
    /// <param name="songId">歌曲 Id：正数为库内行，负数按「仅缓存/本地」两段路由。</param>
    /// <returns>操作后的状态快照；找不到该歌时原样返回当前状态。</returns>
    public async Task<MusicSnapshot> PlayOrStopAsync(int songId)
    {
        await EnsureConfigLoadedAsync();

        Music_Info? song = IsCacheOnlyId(songId)
            ? _cacheOnlySongs.Values.FirstOrDefault(a => a.Id == songId)
            : FindSongAny(songId);

        return song is null ? Publish() : await PlayEntityAsync(song);
    }

    /// <summary>
    /// 播放一个**已知实体** —— 允许传「仅缓存」的云歌曲（未入库）。
    /// </summary>
    /// <remarks>
    /// <see cref="PlayOrStopAsync"/> 与云音乐点播共用这一处「已播就停 / 否则开播」的判定。
    /// </remarks>
    /// <param name="song">目标歌曲实体，<c>LocalSongUrl</c> 必须指向已存在的本地文件。</param>
    /// <returns>切换后的状态快照（同一首正在播时返回停止后的快照）。</returns>
    private async Task<MusicSnapshot> PlayEntityAsync(Music_Info song)
    {
        await EnsureConfigLoadedAsync();
        if (_current is not null && _current.Id == song.Id && _engine.CurrentFile is not null)
        {
            StopPlay();
            return Publish();
        }

        await InitPlayAsync(song);
        return Publish();
    }

    /// <summary>
    /// 继续或暂停（位置为 0 时重新开播）。
    /// </summary>
    /// <returns>切换后的状态快照；无当前歌时原样返回。</returns>
    public async Task<MusicSnapshot> TogglePlayAsync()
    {
        await EnsureConfigLoadedAsync();
        if (_current is null)
        {
            return Publish();
        }

        if (_engine.CurrentFile is null || _engine.PositionSeconds == 0)
        {
            await InitPlayAsync(_current);
            return Publish();
        }

        if (_engine.IsPlaying)
        {
            _engine.Pause();
        }
        else
        {
            _engine.Play();
        }

        return Publish();
    }

    /// <summary>
    /// 停止并清空当前歌。
    /// </summary>
    /// <returns>停止后的状态快照（<c>Active=false</c>、进度与歌词已清空）。</returns>
    public MusicSnapshot StopPlay()
    {
        _engine.Stop();
        _current = null;
        _lrcLines = [];
        _hasTimestampedLrc = false;
        StopTicker();
        return Publish();
    }

    /// <summary>
    /// 上一首。
    /// </summary>
    /// <returns>切换后的状态快照；无当前歌时原样返回。</returns>
    public async Task<MusicSnapshot> PreviousAsync()
    {
        if (_current is null)
        {
            return Publish();
        }

        return await NextSongPlayAsync(_current.Id, isLast: true);
    }

    /// <summary>
    /// 下一首。
    /// </summary>
    /// <returns>切换后的状态快照；无当前歌时原样返回。</returns>
    public async Task<MusicSnapshot> NextAsync()
    {
        if (_current is null)
        {
            return Publish();
        }

        return await NextSongPlayAsync(_current.Id, isLast: false);
    }

    /// <summary>
    /// 跳转进度（直接 seek 到目标位置，不做滑块抖动死区）。
    /// </summary>
    /// <param name="seconds">目标播放位置（秒），超出范围会被引擎夹到 <c>[0, 总时长]</c>。</param>
    /// <returns>跳转后的状态快照。</returns>
    public MusicSnapshot Seek(double seconds)
    {
        _engine.Seek(seconds);
        return Publish();
    }

    /// <summary>
    /// 设置音量（会夹到 0.0 ~ 1.0；设成非 0 时清掉静音前的记忆值）。
    /// </summary>
    /// <param name="value">音量比例，0.0 静音、1.0 最大。</param>
    /// <returns>设置后的状态快照。</returns>
    public MusicSnapshot SetVolume(double value)
    {
        value = Math.Clamp(value, 0, 1);
        _engine.Volume = value;
        if (value > 0)
        {
            _volumeBeforeMute = -1;
        }

        return Publish();
    }

    /// <summary>
    /// 点击静音/还原（0 ↔ 静音前音量）。
    /// </summary>
    /// <returns>切换后的状态快照；无声可恢复时取消静音回落到 0.5。</returns>
    public MusicSnapshot ToggleMute()
    {
        if (_engine.Volume > 0)
        {
            _volumeBeforeMute = _engine.Volume;
            _engine.Volume = 0;
        }
        else
        {
            _engine.Volume = _volumeBeforeMute > 0 ? _volumeBeforeMute : 0.5;
            _volumeBeforeMute = -1;
        }

        return Publish();
    }

    /// <summary>
    /// 播放模式循环切换：列表循环→单曲循环→随机→顺序→列表循环。
    /// </summary>
    /// <returns>切换后的状态快照（<c>Mode</c> 为新模式名）。</returns>
    public MusicSnapshot CycleMode()
    {
        PlayModelEnum next = _config.PlayModelStat switch
        {
            PlayModelEnum.ListLoop => PlayModelEnum.SimpleLoop,
            PlayModelEnum.SimpleLoop => PlayModelEnum.RandomPlay,
            PlayModelEnum.RandomPlay => PlayModelEnum.OrderPlay,
            _ => PlayModelEnum.ListLoop,
        };
        _config.PlayModelStat = next;
        return Publish();
    }

    /// <summary>
    /// 播放全部：用传入的 Id 列表重建队列并从第一首开始。
    /// </summary>
    /// <param name="songIds">要播放的歌曲 Id 列表（库内正 Id 或本地负 Id），查不到的条目会被忽略。</param>
    /// <returns>开始播放后的状态快照；列表为空时返回当前状态。</returns>
    public async Task<MusicSnapshot> PlayAllAsync(IReadOnlyList<int> songIds)
    {
        await EnsureConfigLoadedAsync();
        _queue.Clear();
        foreach (int id in songIds)
        {
            Music_Info? song = FindSongAny(id);
            if (song is not null)
            {
                _queue.Add(song);
            }
        }

        return await NextSongPlayAsync(0, isLast: false);
    }

    /// <summary>
    /// 把一首歌加入待播放列表。
    /// </summary>
    /// <remarks>
    /// 负数 Id 是「仅缓存」的云歌曲（不在库内），从台账取实体。
    /// </remarks>
    /// <param name="songId">歌曲 Id：正数为库内行，负数为「仅缓存」或本地曲库的合成 Id。</param>
    /// <returns>入队后的状态快照；找不到该歌时原样返回。</returns>
    public async Task<MusicSnapshot> EnqueueAsync(int songId)
    {
        await EnsureConfigLoadedAsync();

        Music_Info? song = IsCacheOnlyId(songId)
            ? _cacheOnlySongs.Values.FirstOrDefault(a => a.Id == songId)
            : FindSongAny(songId);

        return song is null ? Publish() : await EnqueueEntityAsync(song);
    }

    /// <summary>
    /// 把一个**已知实体**加入待播 —— 允许传「仅缓存」的云歌曲（未入库）。
    /// </summary>
    /// <param name="song">目标歌曲实体；按 <c>Id</c> 去重，已在队列中则不再追加。</param>
    /// <returns>入队后的状态快照。</returns>
    private async Task<MusicSnapshot> EnqueueEntityAsync(Music_Info song)
    {
        await EnsureConfigLoadedAsync();
        if (!_queue.Any(a => a.Id == song.Id))
        {
            _queue.Add(song);
        }

        return Publish();
    }

    /// <summary>
    /// 从待播放列表移除。
    /// </summary>
    /// <param name="songId">要移除的歌曲 Id；不在队列中时什么也不做。</param>
    /// <returns>移除后的状态快照。</returns>
    public MusicSnapshot RemoveFromQueue(int songId)
    {
        _queue.RemoveAll(a => a.Id == songId);
        return Publish();
    }

    /// <summary>
    /// 队列内容快照（页面"待播放列表"抽屉用；与 <see cref="Snapshot"/> 的 QueueCount 同源）。
    /// </summary>
    /// <returns>待播歌曲列表的**副本**（按播放顺序），修改它不影响内部队列。</returns>
    public List<Music_Info> GetQueue() => _queue.ToList();

    // 歌库维护

    /// <summary>
    /// 切换收藏（取反后只更新 IsLike 列）。
    /// </summary>
    /// <param name="songId">歌曲 Id：本地歌（≤ -1e9）只写本地 JSON，其余写库。</param>
    /// <returns>切换后的收藏状态；本地歌未收录或库内查无此行时返回 <c>false</c>。</returns>
    public async Task<bool> ToggleLikeAsync(int songId)
    {
        // 本地歌：收藏只写本地 JSON（上云没有意义）
        if (IsLocalId(songId))
        {
            int idx = _localSongs.FindIndex(a => a.Id == songId);
            if (idx == -1)
            {
                return false;
            }

            _localSongs[idx] = _localSongs[idx] with { IsLike = !_localSongs[idx].IsLike };
            LocalLibraryFile.Save(_localSongs);
            // 内存副本（队列 / 当前歌）同步翻转，界面立即生效
            foreach (Music_Info queued in _queue.Where(a => a.Id == songId))
            {
                queued.IsLike = _localSongs[idx].IsLike;
            }

            if (_current?.Id == songId)
            {
                _current.IsLike = _localSongs[idx].IsLike;
            }

            LibraryChanged?.Invoke();
            return _localSongs[idx].IsLike;
        }

        Music_Info? song = await FindSongAsync(songId);
        if (song is null)
        {
            return false;
        }

        song.IsLike = !song.IsLike;
        await Db().Updateable(song).UpdateColumns(a => new { a.IsLike })
            .Where(a => a.Id == song.Id).ExecuteCommandAsync();
        LibraryChanged?.Invoke();
        return song.IsLike;
    }

    /// <summary>
    /// 从歌库删除（列表三处移除 + 删库行）。
    /// </summary>
    /// <param name="songId">歌曲 Id：本地歌只摘 JSON 清单、不动音频文件；云端歌删库行。</param>
    /// <returns>删除后的状态快照（删除的是当前歌时会顺带停止播放）。</returns>
    public async Task<MusicSnapshot> DeleteSongAsync(int songId)
    {
        await EnsureConfigLoadedAsync();
        if (IsLocalId(songId))
        {
            // 本地歌：从 JSON 存储移除（只摘清单，不碰用户的音频文件）
            _localSongs.RemoveAll(a => a.Id == songId);
            LocalLibraryFile.Save(_localSongs);
        }
        else
        {
            await Db().Deleteable<Music_Info>().Where(a => a.Id == songId).ExecuteCommandAsync();
        }

        _queue.RemoveAll(a => a.Id == songId);
        if (_current?.Id == songId)
        {
            StopPlay();
        }

        LibraryChanged?.Invoke();
        return Publish();
    }

    /// <summary>
    /// 从歌库批量删除（左侧菜单右键「清空本分类」用）。
    /// </summary>
    /// <param name="songIds">要删除的歌曲 Id 集合：本地歌（≤ -1e9）只摘 JSON 清单，其余按批次删库行；空集合直接返回当前快照。</param>
    /// <returns>删除后的状态快照（删到当前歌时会顺带停止播放）。</returns>
    /// <remarks>
    /// 🔴 与 <see cref="DeleteSongAsync"/> 的差别只有「一次落账」：本地 JSON 只保存一次、
    /// 库行用一条 <c>IN</c> 删除（逐条删在几十首时会有几十次 IO），
    /// 队列/当前歌/事件广播的收尾语义与单曲删除完全一致。
    /// </remarks>
    public async Task<MusicSnapshot> DeleteSongsAsync(IReadOnlyList<int> songIds)
    {
        await EnsureConfigLoadedAsync();
        if (songIds.Count == 0)
        {
            return Publish();
        }

        HashSet<int> idSet = [.. songIds];
        bool localChanged = _localSongs.RemoveAll(a => idSet.Contains(a.Id)) > 0;
        if (localChanged)
        {
            LocalLibraryFile.Save(_localSongs);
        }

        int[] remoteIds = [.. idSet.Where(a => !IsLocalId(a))];
        if (remoteIds.Length > 0)
        {
            await Db().Deleteable<Music_Info>().In(remoteIds).ExecuteCommandAsync();
        }

        _queue.RemoveAll(a => idSet.Contains(a.Id));
        if (_current is not null && idSet.Contains(_current.Id))
        {
            StopPlay();
        }

        LibraryChanged?.Invoke();
        return Publish();
    }

    /// <summary>
    /// 导入本地音频文件。
    /// </summary>
    /// <returns>(新增的歌曲, 逐文件的失败原因)。</returns>
    public async Task<(List<Music_Info> Added, List<string> Errors)> ImportLocalAsync(IReadOnlyList<string> paths)
    {
        await EnsureConfigLoadedAsync();
        // 本地歌写 JSON 存储（不入库）：音频文件在本地，同步到云端是死数据（#R3）
        List<Music_Info> items = [];
        List<string> errors = [];
        HashSet<string> knownPaths = _localSongs.Select(a => a.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (string path in paths)
        {
            try
            {
                using var reader = new NAudio.Wave.AudioFileReader(path);
                string fileName = Path.GetFileName(reader.FileName);
                var duration = reader.TotalTime;
                // 按绝对路径查重（已在本地库就跳过，不会插出重复条目）
                if (!knownPaths.Add(reader.FileName))
                {
                    continue;
                }

                int nextLocalId = LocalLibraryFile.NextId(_localSongs);
                var entry = new LocalSongEntry(
                    nextLocalId,
                    reader.FileName,
                    fileName,
                    duration.TotalSeconds,
                    duration.ToString(@"mm\:ss"),
                    // 歌词来源聚合（A 同名 .lrc > C 内嵌标签）；读不到就是 null，不打断导入
                    LyricSource.CollectFor(reader.FileName),
                    IsLike: false,
                    DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz"),
                    // 封面：内嵌图优先，其次同名/同目录图片（网络下载的老资源大多无内嵌封面）
                    MusicCoverStore.FindCoverFor(reader.FileName, CoverKeyForLocal(nextLocalId)));
                _localSongs.Add(entry);
                items.Add(LocalToEntity(entry));
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(path)}：{ex.Message}");
            }
        }

        if (items.Count > 0)
        {
            LocalLibraryFile.Save(_localSongs);
            LibraryChanged?.Invoke();
        }

        return (items, errors);
    }

    // 云音乐

    /// <summary>
    /// 保存歌词（方案 B：页面手动粘贴 LRC）。
    /// </summary>
    /// <remarks>
    /// 若保存的是当前播放歌，立即重新解析并推送 —— 桌面歌词当场生效。
    /// 🔴 除入库/入清单外，还会把歌词**回写到音频同目录同名的 <c>.lrc</c>**（用户 2026-11-15 需求），
    /// 这样第三方播放器也能读到，清空 JSON 清单也不丢；写文件失败不影响歌词本身已保存。
    /// </remarks>
    /// <param name="songId">歌曲 Id（本地歌写 JSON，云端歌写库）。</param>
    /// <param name="lyric">LRC 全文；无时间戳时界面按静态歌词处理。</param>
    /// <returns>保存后的状态快照（保存的是当前歌时 <c>LyricLine</c> 立即刷新）。</returns>
    /// <exception cref="HostMessageException">本地歌未收录或库内查无此行时抛出（词条 key）。</exception>
    public async Task<MusicSnapshot> SetLyricAsync(int songId, string lyric)
    {
        await EnsureConfigLoadedAsync();
        Music_Info? song = await FindSongAsync(songId);
        if (IsLocalId(songId))
        {
            int idx = _localSongs.FindIndex(a => a.Id == songId);
            if (idx == -1)
            {
                throw new HostMessageException("pages.music.errors.songNotFound");
            }

            _localSongs[idx] = _localSongs[idx] with { Lyric = lyric };
            LocalLibraryFile.Save(_localSongs);
            TryPersistLyricFile(_localSongs[idx].Path, lyric);
            if (_current?.Id == songId)
            {
                _current.Lyric = lyric;
                (bool stamped, List<LrcLine> lines) = LrcParser.Parse(lyric);
                _hasTimestampedLrc = stamped;
                _lrcLines = lines;
            }

            LibraryChanged?.Invoke();
            return Publish();
        }

        if (song is null)
        {
            throw new HostMessageException("pages.music.errors.songNotFound");
        }

        await Db().Updateable<Music_Info>().SetColumns(a => a.Lyric == lyric)
            .Where(a => a.Id == songId).ExecuteCommandAsync();

        // 音频已缓存到本地 → 同样写一份同名 .lrc（第三方播放器也能直接读到）
        TryPersistLyricFile(song.LocalSongUrl, lyric);

        if (_current?.Id == songId)
        {
            // FindSongAsync 查回的是新实例，当前歌引用要单独补
            _current.Lyric = lyric;
            (bool stamped, List<LrcLine> lines) = LrcParser.Parse(lyric);
            _hasTimestampedLrc = stamped;
            _lrcLines = lines;
        }

        LibraryChanged?.Invoke();
        return Publish();
    }

    /// <summary>
    /// 设置 / 更换 / 移除一首歌的封面（操作列「封面」入口）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 三种入参（优先级从上到下）：<paramref name="coverPath"/> 本地图片文件 → 复制进 <c>cache/covers</c>；
    /// <paramref name="coverUrl"/> http/https 地址 → 下载进缓存并记下远程地址；
    /// 都为空 = 移除封面（连缓存图一起清掉）。
    /// </para>
    /// <para>
    /// 🔴 本地歌只写清单的 <c>CoverPath</c>（本地曲目没有"远程地址"语义）；
    /// 云端歌写 <c>LocalPicUrl</c> + <c>PicUrl</c> 两列 —— 前者离线可看，后者换机后还能重拉。
    /// </para>
    /// <para>
    /// 🔴 换封面必须先 <see cref="MusicCoverStore.Remove"/> 旧图：同一键可能残留别的扩展名，
    /// 不清理的话“换了却没变”（<c>FindExisting</c> 会先命中旧文件）。
    /// </para>
    /// </remarks>
    /// <param name="songId">歌曲 Id（负数 = 本地曲库歌曲）。</param>
    /// <param name="coverUrl">封面地址（用户粘贴的 URL，可空）。</param>
    /// <param name="coverPath">本地图片绝对路径（用户从磁盘选的图，可空）。</param>
    /// <returns>设置后的状态快照（设的是当前歌时会立即带上新封面版本戳）。</returns>
    /// <exception cref="HostMessageException">歌不存在、本地图片读不出来 / 写不进缓存、地址非法时抛出（词条 key）。</exception>
    public async Task<MusicSnapshot> SetCoverAsync(int songId, string? coverUrl, string? coverPath)
    {
        await EnsureConfigLoadedAsync();

        bool isLocal = IsLocalId(songId);
        Music_Info? song = isLocal ? LocalEntity(songId) : await FindSongAsync(songId);
        if (song is null)
        {
            throw new HostMessageException("pages.music.errors.songNotFound");
        }

        string key = isLocal
            ? CoverKeyForLocal(songId)
            : CoverKeyForCloud(song.SongName, song.Author ?? string.Empty);
        string imagePath = coverPath?.Trim() ?? string.Empty;
        string url = coverUrl?.Trim() ?? string.Empty;

        string? savedPath = null;
        string? remoteUrl = null;

        if (imagePath.Length > 0)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(imagePath);
            }
            catch (Exception ex)
            {
                throw new HostMessageException("pages.music.errors.coverUnreadable", detail: ex.Message);
            }

            MusicCoverStore.Remove(key);
            savedPath = MusicCoverStore.Save(key, bytes)
                        ?? throw new HostMessageException("pages.music.errors.coverSaveFailed");
        }
        else if (url.Length > 0)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            {
                throw new HostMessageException("pages.music.errors.badCoverUrl");
            }

            MusicCoverStore.Remove(key);
            // 下载失败不算致命：远程地址照样能显示，只是离线/换机后会退成占位图
            savedPath = await DownloadCoverAsync(url, key);
            remoteUrl = url;
        }
        else
        {
            MusicCoverStore.Remove(key);
        }

        if (isLocal)
        {
            int idx = _localSongs.FindIndex(a => a.Id == songId);
            if (idx == -1)
            {
                throw new HostMessageException("pages.music.errors.songNotFound");
            }

            _localSongs[idx] = _localSongs[idx] with { CoverPath = savedPath };
            LocalLibraryFile.Save(_localSongs);
        }
        else
        {
            await Db().Updateable(new Music_Info
                {
                    Id = songId,
                    LocalPicUrl = savedPath,
                    PicUrl = remoteUrl,
                })
                .UpdateColumns(a => new { a.LocalPicUrl, a.PicUrl })
                .ExecuteCommandAsync();
        }

        if (_current is not null && _current.Id == songId)
        {
            _current.LocalPicUrl = savedPath;
            _current.PicUrl = remoteUrl;
        }

        LibraryChanged?.Invoke();
        return Publish();
    }

    /// <summary>
    /// 把歌词写回音频同目录同名的 <c>.lrc</c>（用户 2026-11-15 需求：保存时落到歌曲旁边、名字一致）。
    /// </summary>
    /// <remarks>
    /// 🔴 尽力而为：歌词此时已入库/入清单，写文件失败只记日志、不打断保存 ——
    /// 典型失败场景是音频在只读盘、UAC 保护目录或文件被别的程序独占。
    /// </remarks>
    /// <param name="audioPath">音频文件绝对路径（本地歌取清单里的 <c>Path</c>，云端歌取 <c>LocalSongUrl</c>）。</param>
    /// <param name="lyric">LRC 全文；空串表示清空（写空文件，不删用户文件）。</param>
    private static void TryPersistLyricFile(string? audioPath, string lyric)
    {
        if (string.IsNullOrEmpty(audioPath))
        {
            return;
        }

        string? saved = LyricSource.SaveSiblingFile(audioPath, lyric);
        AppLog.Info(saved is null
            ? $"[音乐] 歌词已入库，但写同名 .lrc 失败（目录不存在/只读/被占用）：{audioPath}"
            : $"[音乐] 歌词已写入同名文件：{saved}");
    }

    /// <summary>
    /// 读音频旁边同名 <c>.lrc</c> / <c>.txt</c> 的歌词，按文件写入时刻缓存读盘结果。
    /// </summary>
    /// <remarks>
    /// 🔴 这是「本地有就用本地」的唯一入口：磁盘同名文件是用户/第三方播放器都能改的共享数据，
    /// 比数据库里那份更容易是最新的。
    /// </remarks>
    /// <param name="audioPath">音频文件绝对路径（可空）。</param>
    /// <returns>歌词原文；没有同名文件、文件为空或读取失败时返回 <see langword="null"/>。</returns>
    private string? TryReadSiblingLyric(string? audioPath)
    {
        if (string.IsNullOrEmpty(audioPath))
        {
            return null;
        }

        string? sibling = LyricSource.FindSiblingFile(audioPath);
        if (sibling is null)
        {
            return null;
        }

        try
        {
            DateTime stamp = File.GetLastWriteTimeUtc(sibling);
            if (_lyricFileCache.TryGetValue(sibling, out (DateTime WriteTime, string Text) cached)
                && cached.WriteTime == stamp)
            {
                return cached.Text;
            }

            string? text = LyricSource.ReadFileSafely(sibling);
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            _lyricFileCache[sibling] = (stamp, text);
            return text;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 把本地曲库（JSON 清单）里与磁盘同名歌词不一致的条目就地更新。
    /// </summary>
    /// <returns>有任意一条被改动返回 <see langword="true"/>（调用方负责落盘）。</returns>
    private bool SyncLocalLibraryLyrics()
    {
        bool changed = false;
        for (int i = 0; i < _localSongs.Count; i++)
        {
            LocalSongEntry entry = _localSongs[i];
            string? diskLyric = TryReadSiblingLyric(entry.Path);
            if (string.IsNullOrWhiteSpace(diskLyric) || diskLyric == entry.Lyric)
            {
                continue;
            }

            _localSongs[i] = entry with { Lyric = diskLyric };
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// 只把当前歌的歌词按磁盘同名文件刷新一次（播放中刷新列表时，桌面歌词要当场跟上）。
    /// </summary>
    private void SyncCurrentLyric()
    {
        if (_current is null)
        {
            return;
        }

        string? diskLyric = TryReadSiblingLyric(_current.LocalSongUrl);
        if (string.IsNullOrWhiteSpace(diskLyric) || diskLyric == _current.Lyric)
        {
            return;
        }

        _current.Lyric = diskLyric;
        (bool stamped, List<LrcLine> lines) = LrcParser.Parse(diskLyric);
        _hasTimestampedLrc = stamped;
        _lrcLines = lines;
    }

    /// <summary>
    /// 添加一个音频地址到歌库 —— 用户澄清后的"云音乐"语义（贴个 <c>http://host/song.mp3</c> 就能进菜单播放）：
    /// 下载到 <c>cache/songs</c> → <c>AudioFileReader</c> 探时长（顺带校验是音频）→ 插入 <c>Music_Info</c>。
    /// </summary>
    /// <remarks>
    /// 原地址记进 <c>SongUrl</c>，因此会出现在"下载列表"菜单。
    /// 🔴 <c>Music_Info.Id</c> 是 <c>IsIdentity</c>（显式主键不入库、远程库自增赋值），插入后按地址回读真实行返回，
    /// 否则返回给前端的 Id 与库里不一致（探针实测：内存 22300281 / 库里 120001）。
    /// </remarks>
    /// <param name="url">http/https 音频直链。</param>
    /// <param name="name">歌名（可空，缺省取地址里的文件名）。</param>
    /// <param name="author">歌手（可空）。</param>
    /// <param name="lyricUrl">歌词地址（可空，添加时下载入库）。</param>
    /// <param name="coverUrl">封面地址（可空；用户 2026-11-16 需求 —— 添加表单里可直接填封面图地址）。</param>
    /// <returns>入库行与（可空的）歌词拉取警告。</returns>
    public async Task<(Music_Info Song, MusicWarning? LyricWarning)> AddByUrlAsync(
        string url, string? name, string? author, string? lyricUrl = null, string? coverUrl = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new HostMessageException("pages.music.errors.badAudioUrl");
        }

        await EnsureConfigLoadedAsync();

        // 同地址已添加过且文件还在 → 幂等返回（不重复下载、不插重复行）；补填了歌词地址且该行还没歌词时顺手补拉
        List<Music_Info> existing = await Db().Queryable<Music_Info>().ToListAsync();
        Music_Info? sameUrl = existing.FirstOrDefault(a => a.SongUrl == url);
        if (sameUrl is not null && File.Exists(sameUrl.LocalSongUrl))
        {
            MusicWarning? idempotentWarning = null;
            if (!string.IsNullOrWhiteSpace(lyricUrl) && string.IsNullOrEmpty(sameUrl.Lyric))
            {
                idempotentWarning = await ApplyLyricFromUrlAsync(sameUrl, lyricUrl.Trim());
            }

            // 补填封面：这次带了地址就顺手缓存下来（与云音乐页重复点播的补图同一条路径）
            await BackfillCloudCoverAsync(sameUrl, coverUrl);
            return (sameUrl, idempotentWarning);
        }

        // 随机 8 位数只作缓存文件名键（唯一性足够；IsIdentity 主键不入库，内存层的随机 Id 不会持久化）
        int fileKey = sameUrl?.Id ?? GenerateSongId(existing);

        (string local, double seconds) = await DownloadToCacheAsync(url, fileKey);

        // 歌名缺省取 URL 文件名（与本地导入同口径：含扩展名）；作者截 50（列宽 varchar(50)）
        // 连文件名都取不到时用原地址兜底（纯数据，不写界面文案）
        string urlFileName = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath).TrimEnd('/'));
        string songName = name is { Length: > 0 }
            ? name.Trim()
            : string.IsNullOrWhiteSpace(urlFileName) ? url : urlFileName;

        // 封面：用户填了地址就下载进缓存（同键覆盖旧图）；没填就看下载来的文件里有没有内嵌/同名图
        string authorText = NormalizeAuthor(author);
        string coverKey = CoverKeyForCloud(songName, authorText);
        string? coverPath = string.IsNullOrWhiteSpace(coverUrl)
            ? null
            : await DownloadCoverAsync(coverUrl.Trim(), coverKey);

        var info = new Music_Info
        {
            SongUrl = url,
            LocalSongUrl = local,
            PicUrl = string.IsNullOrWhiteSpace(coverUrl) ? null : coverUrl.Trim(),
            LocalPicUrl = coverPath ?? MusicCoverStore.FindCoverFor(local, coverKey),
            SongName = songName,
            Author = authorText,
            SongTime = seconds,
            FormatSongTime = TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss"),
            // 内嵌歌词（C）：下载来的文件里若带 USLT/LYRICS 标签顺手提取
            Lyric = LyricSource.ReadEmbedded(local),
        };

        Music_Info saved;
        if (sameUrl is not null)
        {
            // 库里有同地址行但文件丢了：更新原行而不是插入重复行（Id 即真实主键，可安全 UPDATE）
            info.Id = sameUrl.Id;
            await Db().Updateable(info).ExecuteCommandAsync();
            saved = info;
        }
        else
        {
            await Db().Insertable(info).ExecuteCommandAsync();
            // Id 是 IsIdentity：插完按地址回读真实主键行
            saved = await Db().Queryable<Music_Info>().FirstAsync(a => a.SongUrl == url && a.LocalSongUrl == local) ?? info;
        }

        // 用户 2026-10-11 需求：对话框可显式填「歌词地址」——添加时把歌词文件下载下来存库。
        // 用户显式给的 URL 失败要如实回报（lyricWarning 随结果回显），但不打断"添加歌曲"本身。
        MusicWarning? lyricWarning = null;
        if (!string.IsNullOrWhiteSpace(lyricUrl))
        {
            lyricWarning = await ApplyLyricFromUrlAsync(saved, lyricUrl.Trim());
        }

        LibraryChanged?.Invoke();
        return (saved, lyricWarning);
    }

    /// <summary>
    /// 按「歌名 + 歌手」找一首**已入库且本地文件仍在**的歌 —— 云音乐重复播放的去重入口。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么不能按地址去重</b>：云音乐直链由平台下发，很多 CDN 的地址里带时效片段
    /// （同一首歌两次拿到 <c>SongUrl</c> 可能不同）。若照 <see cref="AddByUrlAsync"/> 的
    /// "同地址才算同一首"去判，每次点播都会**新插一行**、歌库越用越脏。
    /// 用户可见的身份就是"歌名 + 歌手"，按它去重既稳定又符合预期。
    /// </remarks>
    /// <param name="songName">歌名（与库中逐字比较，去首尾空格）。</param>
    /// <param name="author">歌手（同上；空串与 null 视为同一档）。</param>
    /// <returns>命中的行；没有则 <see langword="null"/>（调用方走"下载合并"路径）。</returns>
    public async Task<Music_Info?> FindPlayableByNameAsync(string songName, string? author)
    {
        await EnsureConfigLoadedAsync();

        string name = songName.Trim();
        string artist = author?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return null;
        }

        List<Music_Info> all = await Db().Queryable<Music_Info>().ToListAsync();
        return all.FirstOrDefault(a =>
            a.SongName == name
            && (a.Author ?? string.Empty).Trim() == artist
            && !string.IsNullOrWhiteSpace(a.LocalSongUrl)
            && File.Exists(a.LocalSongUrl));
    }

    /// <summary>
    /// 从用户填写的歌词地址下载文本并存库（返回 <see langword="null"/> 表示成功，否则为可本地化的警告）。
    /// </summary>
    /// <remarks>
    /// 用户显式给的 URL 失败要如实回报，但不打断添加；成功后清掉 warning。
    /// </remarks>
    /// <param name="saved">目标歌曲实体（已有 <c>Id</c>，会就地更新其 <c>Lyric</c>）。</param>
    /// <param name="lyricUrl">歌词地址（http/https，调用前已 Trim）。</param>
    /// <returns>成功返回 <see langword="null"/>；失败返回可本地化的警告（含词条 key 与诊断原文）。</returns>
    private async Task<MusicWarning?> ApplyLyricFromUrlAsync(Music_Info saved, string lyricUrl)
    {
        try
        {
            string lyricText = await LyricSource.FetchFromUrlAsync(lyricUrl);
            saved.Lyric = lyricText;
            await Db().Updateable<Music_Info>().SetColumns(a => a.Lyric == lyricText)
                .Where(a => a.Id == saved.Id).ExecuteCommandAsync();
            LibraryChanged?.Invoke();
            return null;
        }
        catch (HostMessageException ex)
        {
            return new MusicWarning(ex.MessageKey, ex.MessageParams, ex.Detail);
        }
        catch (Exception ex)
        {
            // 系统/第三方异常：原文只作 {detail} 透出
            return new MusicWarning(
                "pages.music.lyricErr.unknown",
                new Dictionary<string, string> { ["detail"] = ex.Message },
                ex.Message);
        }
    }

    /// <summary>
    /// 摇一个不与库内冲突的随机 8 位数（仅作缓存文件名键，见 <see cref="AddByUrlAsync"/> 的 IsIdentity 备注）。
    /// </summary>
    /// <param name="existing">库内现有行，用于排除已占用的 Id。</param>
    /// <returns><c>11111111</c> ~ <c>55555554</c> 之间且未被库内行使用的随机数。</returns>
    private static int GenerateSongId(List<Music_Info> existing)
    {
        HashSet<int> used = existing.Select(a => a.Id).ToHashSet();
        while (true)
        {
            int candidate = Random.Shared.Next(11111111, 55555555);
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    // 云音乐：仅缓存播放 / 显式下载入库

    /// <summary>
    /// 播放（或加入待播）一首云歌曲 —— <b>只缓存到本地，不写歌库</b>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 用户 2026-10-12 澄清的语义：云歌曲**点播不该顺带进「本地音乐」列表**，
    /// 只有显式点「下载」（<see cref="AddCloudToLibraryAsync"/>）才入库。
    /// 所以这里下到 <c>cache/songs</c> 后直接用瞬态实体开播，**不插 <c>Music_Info</c>**。
    /// </para>
    /// <para>
    /// 命中顺序：① 已在歌库且文件还在 → 播库内那行（零网络；它本来就该出现在本地音乐里）；
    /// ② 未入库但缓存文件在 → 直接播缓存（零网络）；③ 都没有 → 下载后播。
    /// </para>
    /// </remarks>
    /// <param name="url">直链（搜索结果里的 <c>mp3Url</c>）。</param>
    /// <param name="name">歌名（也是缓存复用与去重的身份键之一）。</param>
    /// <param name="artist">歌手（身份键之二）。</param>
    /// <param name="lyric">搜索结果带来的 LRC 全文；只在内存/会话里用，不入库。</param>
    /// <param name="enqueue">true = 只加入待播列表，不立刻开播。</param>
    /// <param name="coverUrl">搜索结果带来的封面地址；下载到 <c>cache/covers</c> 供界面显示（拉不到不影响播放）。</param>
    /// <returns>本次点播的结果：实际播放/入队的歌曲（含是否命中库内行）、状态快照、是否下载了缓存与是否有可用歌词。</returns>
    public async Task<CloudPlayOutcome> PlayCloudCachedAsync(
        string url, string name, string? artist, string? lyric, bool enqueue, string? coverUrl = null)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new HostMessageException("pages.music.errors.playUrlRequired");
        }

        await EnsureConfigLoadedAsync();

        string songName = name.Trim();
        string artistText = (artist ?? string.Empty).Trim();
        string lyricText = lyric?.Trim() ?? string.Empty;

        // ① 已在歌库且文件还在 → 播库内那行（零网络）
        Music_Info? inLibrary = await FindPlayableByNameAsync(songName, artistText);
        if (inLibrary is not null)
        {
            // 老入库行可能没有封面：这次搜索带来了地址就补上（已是当前歌也能立即看到）
            await BackfillCloudCoverAsync(inLibrary, coverUrl);

            MusicSnapshot reusedState = enqueue
                ? await EnqueueEntityAsync(inLibrary)
                : await PlayEntityAsync(inLibrary);

            return new CloudPlayOutcome(
                inLibrary,
                reusedState,
                Fetched: false,
                InLibrary: true,
                LyricLoaded: !string.IsNullOrEmpty(inLibrary.Lyric));
        }

        // ② / ③ 未入库：取（必要时建）「仅缓存」实体
        (Music_Info song, bool fetched) = await EnsureCacheOnlySongAsync(url, songName, artistText, lyricText, coverUrl);

        MusicSnapshot state = enqueue ? await EnqueueEntityAsync(song) : await PlayEntityAsync(song);
        return new CloudPlayOutcome(
            song,
            state,
            fetched,
            InLibrary: false,
            LyricLoaded: !string.IsNullOrEmpty(song.Lyric));
    }

    /// <summary>
    /// 云音乐「播放全部」：把一整页云歌曲**重建**为待播列表，并从第一首开始播。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 与本地歌单的「播放全部」（<see cref="PlayAllAsync"/>）同口径：**重建**队列而不是追加 ——
    /// 追加的话连点两次「播放全部」会把同一页塞两遍。
    /// </para>
    /// <para>
    /// 🔴 未入库的歌走「仅缓存」（与 <see cref="PlayCloudCachedAsync"/> 同一语义）：
    /// 下到 <c>cache/songs</c> 后直接进队列，**不写 <c>Music_Info</c>**；
    /// 已在库的歌直接引用库内那行，零网络。
    /// </para>
    /// <para>
    /// 单条失败不打断整批：无直链记 <c>Skipped</c>、下载失败记 <c>Failed</c>。
    /// 一页里有一首取不到就整页不播，对用户是最糟的结果。
    /// </para>
    /// </remarks>
    /// <param name="songs">前端交来的一整页云歌曲（顺序即播放顺序）。</param>
    /// <returns>实际入队的歌、被跳过的条数、下载/探测失败的条数与开播后的状态快照。</returns>
    public async Task<CloudPlayAllOutcome> PlayCloudAllAsync(IReadOnlyList<CloudSongRequest> songs)
    {
        await EnsureConfigLoadedAsync();
        _queue.Clear();

        int skipped = 0;
        int failed = 0;
        foreach (CloudSongRequest item in songs)
        {
            if (string.IsNullOrWhiteSpace(item.Url) || string.IsNullOrWhiteSpace(item.Name))
            {
                skipped++;
                continue;
            }

            string songName = item.Name.Trim();
            string artistText = (item.Artist ?? string.Empty).Trim();
            try
            {
                Music_Info? inLibrary = await FindPlayableByNameAsync(songName, artistText);
                Music_Info song = inLibrary
                    ?? (await EnsureCacheOnlySongAsync(
                        item.Url.Trim(), songName, artistText, item.Lyric?.Trim() ?? string.Empty, item.CoverUrl)).Song;
                await EnqueueEntityAsync(song);
            }
            catch (Exception)
            {
                // 单首拿不到（地址失效 / 不是音频）不该毁掉整页
                failed++;
            }
        }

        // 队列空时 NextSongPlayAsync 直接返回（不会下标越界）
        return new CloudPlayAllOutcome(_queue.ToList(), skipped, failed, await NextSongPlayAsync(0, isLast: false));
    }

    /// <summary>
    /// 把一首云歌曲**下载并加入本地歌库**（用户显式点「下载」）—— 从此出现在「本地音乐」里。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 与 <see cref="PlayCloudCachedAsync"/> 的分工正是用户 2026-10-12 的要求：播放只缓存，这条才入库。
    /// </para>
    /// <para>
    /// 🔴 <b>已缓存的文件直接复用、不重新下载</b>：仅缓存播放过的歌早就落在 <c>cache/songs</c> 了
    /// （文件名键按「歌名 + 歌手」稳定散列，见 <see cref="CacheKeyFor"/>），再下一次纯属浪费。
    /// </para>
    /// <para>
    /// 封面同口径：<c>已缓存歌曲带的封面 &gt; cache/covers 里同键的图 &gt; 现下载</c>。
    /// </para>
    /// </remarks>
    /// <returns>入库行、本次是否新插了行、本次是否真的下载了文件。</returns>
    public async Task<(Music_Info Song, bool Added, bool Downloaded)> AddCloudToLibraryAsync(
        string url, string name, string? artist, string? lyric, string? coverUrl = null)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new HostMessageException("pages.music.errors.downloadUrlRequired");
        }

        await EnsureConfigLoadedAsync();

        string songName = name.Trim();
        string artistText = (artist ?? string.Empty).Trim();
        string lyricText = lyric?.Trim() ?? string.Empty;

        // ① 已在歌库且文件还在 → 幂等返回；库中还没歌词就顺手补上（不覆盖用户手改过的）
        Music_Info? existing = await FindPlayableByNameAsync(songName, artistText);
        if (existing is not null)
        {
            if (lyricText.Length > 0 && string.IsNullOrEmpty(existing.Lyric))
            {
                await SetLyricAsync(existing.Id, lyricText);
                existing.Lyric = lyricText;
            }

            await BackfillCloudCoverAsync(existing, coverUrl);
            return (existing, Added: false, Downloaded: false);
        }

        // ② 复用在「仅缓存播放」里下过的文件；③ 没有才真下载
        string local;
        double seconds;
        bool downloaded;
        if (_cacheOnlySongs.TryGetValue(CacheOnlyKey(songName, artistText), out Music_Info? cached)
            && !string.IsNullOrEmpty(cached.LocalSongUrl)
            && File.Exists(cached.LocalSongUrl))
        {
            local = cached.LocalSongUrl;
            seconds = cached.SongTime > 0 ? cached.SongTime : ProbeDuration(local);
            downloaded = false;
        }
        else
        {
            (local, seconds) = await DownloadToCacheAsync(url, CacheKeyFor(songName, artistText));
            downloaded = true;
        }

        // 封面：已缓存歌曲带的图 > cache/covers 同键图 > 现下载（拉不到就是无封面，界面用占位）
        string coverKey = CoverKeyForCloud(songName, artistText);
        string? coverPath = string.IsNullOrWhiteSpace(coverUrl) ? null : cached?.LocalPicUrl;
        if (string.IsNullOrWhiteSpace(coverPath) || !File.Exists(coverPath))
        {
            coverPath = MusicCoverStore.FindExisting(coverKey) ?? await DownloadCoverAsync(coverUrl, coverKey);
        }

        var info = new Music_Info
        {
            SongUrl = url,
            LocalSongUrl = local,
            // PicUrl 记远程地址（换机/清缓存后还能重新拉），LocalPicUrl 是当前可直接显示的本地缓存
            PicUrl = string.IsNullOrWhiteSpace(coverUrl) ? null : coverUrl,
            LocalPicUrl = coverPath,
            SongName = songName,
            Author = NormalizeAuthor(artistText),
            SongTime = seconds,
            FormatSongTime = TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss"),
            // 搜索结果带来歌词就用它；否则看文件里有没有内嵌（与「添加歌曲地址」同口径）
            Lyric = lyricText.Length > 0 ? lyricText : LyricSource.ReadEmbedded(local),
        };

        // 同一地址的历史行（文件丢了那种）就地更新，别插重复行
        List<Music_Info> all = await Db().Queryable<Music_Info>().ToListAsync();
        Music_Info? sameUrl = all.FirstOrDefault(a => a.SongUrl == url);
        Music_Info saved;
        if (sameUrl is not null)
        {
            info.Id = sameUrl.Id;
            await Db().Updateable(info).ExecuteCommandAsync();
            saved = info;
        }
        else
        {
            await Db().Insertable(info).ExecuteCommandAsync();
            // 🔴 Id 是 IsIdentity：插完按缓存路径回读真实主键行（内存那个 Id 是 0）
            saved = await Db().Queryable<Music_Info>().FirstAsync(a => a.LocalSongUrl == local) ?? info;
        }

        PromoteCacheOnlySong(saved, songName, artistText);
        LibraryChanged?.Invoke();
        return (saved, Added: sameUrl is null, Downloaded: downloaded);
    }

    /// <summary>
    /// 取（必要时建）「仅缓存」的云歌曲实体 —— 命中同一首歌的缓存文件时不重新下载。
    /// </summary>
    /// <remarks>
    /// 合成 Id 与缓存共用一个键：同一首歌反复点播只会拿到同一个实体、同一份文件。
    /// 直链会过期，命中缓存时顺手把 <c>SongUrl</c> 刷成这次拿到的（不影响播放）。
    /// </remarks>
    private async Task<(Music_Info Song, bool Fetched)> EnsureCacheOnlySongAsync(
        string url, string songName, string artist, string lyric, string? coverUrl = null)
    {
        string key = CacheOnlyKey(songName, artist);
        string coverKey = CoverKeyForCloud(songName, artist);
        if (_cacheOnlySongs.TryGetValue(key, out Music_Info? hit)
            && !string.IsNullOrEmpty(hit.LocalSongUrl)
            && File.Exists(hit.LocalSongUrl))
        {
            hit.SongUrl = url;
            if (lyric.Length > 0 && string.IsNullOrEmpty(hit.Lyric))
            {
                hit.Lyric = lyric;
            }

            // 直链会过期，封面地址同理：本次带了新地址就刷上去；本地还没有图则补下一次
            if (!string.IsNullOrWhiteSpace(coverUrl))
            {
                hit.PicUrl = coverUrl;
                if (string.IsNullOrWhiteSpace(hit.LocalPicUrl) || !File.Exists(hit.LocalPicUrl))
                {
                    hit.LocalPicUrl = MusicCoverStore.FindExisting(coverKey) ?? await DownloadCoverAsync(coverUrl, coverKey);
                }
            }

            return (hit, false);
        }

        (string local, double seconds) = await DownloadToCacheAsync(url, CacheKeyFor(songName, artist));

        var song = new Music_Info
        {
            Id = _nextTransientId--,
            SongUrl = url,
            LocalSongUrl = local,
            PicUrl = string.IsNullOrWhiteSpace(coverUrl) ? null : coverUrl,
            LocalPicUrl = string.IsNullOrWhiteSpace(coverUrl)
                ? null
                : MusicCoverStore.FindExisting(coverKey) ?? await DownloadCoverAsync(coverUrl, coverKey),
            SongName = songName,
            Author = NormalizeAuthor(artist),
            SongTime = seconds,
            FormatSongTime = TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss"),
            Lyric = lyric.Length > 0 ? lyric : LyricSource.ReadEmbedded(local),
        };

        _cacheOnlySongs[key] = song;
        return (song, true);
    }

    /// <summary>
    /// 入库后把队列/当前歌里的同曲瞬态实体换成真实行。
    /// </summary>
    /// <remarks>
    /// 不换的话，「先仅缓存播放过、之后又点下载」的歌会在待播列表里出现两遍
    /// （一条负数合成 Id、一条真实主键）。正在播的那首只换实体引用 ——
    /// 引擎当前文件就是同一个缓存路径，播放不打断。
    /// </remarks>
    /// <param name="saved">刚入库的真实行（含库内主键）。</param>
    /// <param name="songName">身份键之一：歌名。</param>
    /// <param name="artist">身份键之二：歌手（与 <see cref="FindPlayableByNameAsync"/> 同口径）。</param>
    private void PromoteCacheOnlySong(Music_Info saved, string songName, string artist)
    {
        _cacheOnlySongs.Remove(CacheOnlyKey(songName, artist));

        for (int i = 0; i < _queue.Count; i++)
        {
            Music_Info queued = _queue[i];
            if (IsCacheOnlyId(queued.Id) && queued.SongName == saved.SongName && queued.Author == saved.Author)
            {
                _queue[i] = saved;
            }
        }

        if (_current is not null
            && IsCacheOnlyId(_current.Id)
            && _current.SongName == saved.SongName
            && _current.Author == saved.Author)
        {
            _current = saved;
        }
    }

    // 🔴 负数 Id 分两段：「仅缓存」云歌曲用 -1 起的递减段；本地曲库恒 ≤ -1e9（LocalIdFloor）。
    //    两段隔离后，本地歌不会误入云歌曲台账，缓存 Id 分配器也永远不会撞上本地段。
    /// <summary>
    /// 库内主键恒为正；负数 = 「仅缓存」的云歌曲（见 <see cref="_nextTransientId"/>）。
    /// </summary>
    /// <param name="songId">待判定的歌曲 Id。</param>
    /// <returns>落在「仅缓存」负 Id 段（<c>-1e9 &lt; Id &lt; 0</c>）时为 <c>true</c>；库内正 Id 与本地曲库 Id 均为 <c>false</c>。</returns>
    private static bool IsCacheOnlyId(int songId) => songId < 0 && songId > LocalLibraryFile.LocalIdFloor;

    /// <summary>判断是否本地曲库合成 Id（≤ -1e9）。</summary>
    /// <param name="songId">待判定的歌曲 Id。</param>
    /// <returns>本地曲库合成 Id（≤ <see cref="LocalLibraryFile.LocalIdFloor"/>）时为 <c>true</c>。</returns>
    private static bool IsLocalId(int songId) => songId <= LocalLibraryFile.LocalIdFloor;

    /// <summary>
    /// 云歌曲的身份键：<c>歌名 + 歌手</c>（与 <see cref="FindPlayableByNameAsync"/> 同一口径）。
    /// </summary>
    /// <param name="songName">歌名（内部 Trim）。</param>
    /// <param name="artist">歌手（内部 Trim，可为空串）。</param>
    /// <returns>以 <c>\u0001</c> 分隔的稳定身份键，用于缓存台账与文件名散列。</returns>
    private static string CacheOnlyKey(string songName, string artist) =>
        $"{songName.Trim()}\u0001{artist.Trim()}";

    /// <summary>
    /// 「仅缓存」云歌曲的缓存文件名键：由身份键稳定散列到 6 亿段。
    /// </summary>
    /// <remarks>
    /// 🔴 必须**稳定**（同一首歌反复点播要复用同一个文件，不能越用越多）且**不与库内主键撞号**：
    /// <see cref="AddByUrlAsync"/> 直接拿库内主键当缓存文件名，实际取值是 1..10 / 30001 / 12xxxx /
    /// 随机 8 位（11111111~55555555），6 亿段与它们都不重叠。
    /// 用 FNV-1a 而不是 <c>string.GetHashCode()</c> —— 后者按进程随机化，重启后算出来的文件名会变。
    /// </remarks>
    /// <param name="songName">歌名（参与身份键计算）。</param>
    /// <param name="artist">歌手（参与身份键计算）。</param>
    /// <returns>稳定的缓存文件名键：<c>600000000</c> ~ <c>699999999</c> 之间，与库内主键段不重叠。</returns>
    private static int CacheKeyFor(string songName, string artist)
    {
        const uint offset = 2166136261;
        const uint prime = 16777619;
        uint hash = offset;
        foreach (byte b in Encoding.UTF8.GetBytes(CacheOnlyKey(songName, artist)))
        {
            hash ^= b;
            hash *= prime;
        }

        return 600_000_000 + (int)(hash % 100_000_000);
    }

    /// <summary>
    /// 给「已在歌库但没封面」的云歌补封面（搜索结果带来了地址就顺手缓存下来并回写库）。
    /// </summary>
    /// <remarks>
    /// 封面是后加能力，历史入库行只有远程地址甚至没有 —— 用户在云音乐页再点一次时补最省事，
    /// 不必等「下载」入口（它对着已入库的歌会直接幂等返回）。
    /// </remarks>
    /// <param name="song">库内歌曲实体（<c>LocalPicUrl</c> 会被就地补齐）。</param>
    /// <param name="coverUrl">本次搜索带来的封面地址；空则不做任何事。</param>
    private async Task BackfillCloudCoverAsync(Music_Info song, string? coverUrl)
    {
        if (string.IsNullOrWhiteSpace(coverUrl)
            || (!string.IsNullOrWhiteSpace(song.LocalPicUrl) && File.Exists(song.LocalPicUrl)))
        {
            return;
        }

        try
        {
            string key = CoverKeyForCloud(song.SongName, song.Author ?? string.Empty);
            string? path = MusicCoverStore.FindExisting(key) ?? await DownloadCoverAsync(coverUrl, key);
            if (path is null)
            {
                return;
            }

            song.LocalPicUrl = path;
            song.PicUrl = coverUrl.Trim();
            if (song.Id > 0)
            {
                await Db().Updateable(new Music_Info
                    {
                        Id = song.Id,
                        LocalPicUrl = path,
                        PicUrl = song.PicUrl,
                    })
                    .UpdateColumns(a => new { a.LocalPicUrl, a.PicUrl })
                    .ExecuteCommandAsync();
            }
        }
        catch (Exception ex)
        {
            AppLog.Info($"[音乐] 补封面失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 播放时补封面：本地歌抽内嵌图（抽到就回写清单），云歌按本地缓存 / 远程地址补下载。
    /// </summary>
    /// <remarks>
    /// 🔴 纯增强且**安静失败**：任何异常都不该让一首歌播不出来。放在 <c>_engine.Play()</c> 之后调用，
    /// 下载封面的网络等待发生在开播之后，不会拖慢「点歌到出声」。
    /// </remarks>
    /// <param name="music">当前歌曲实体（<c>LocalPicUrl</c> 会被就地补齐）。</param>
    private async Task EnsureCoverAsync(Music_Info music)
    {
        if (!string.IsNullOrWhiteSpace(music.LocalPicUrl) && File.Exists(music.LocalPicUrl))
        {
            return;
        }

        try
        {
            if (IsLocalId(music.Id) && !string.IsNullOrEmpty(music.LocalSongUrl))
            {
                string localKey = CoverKeyForLocal(music.Id);
                string? cover = MusicCoverStore.FindExisting(localKey)
                                ?? MusicCoverStore.FindCoverFor(music.LocalSongUrl, localKey);
                if (cover is null)
                {
                    return;
                }

                music.LocalPicUrl = cover;
                int idx = _localSongs.FindIndex(a => a.Id == music.Id);
                if (idx != -1)
                {
                    _localSongs[idx] = _localSongs[idx] with { CoverPath = cover };
                    LocalLibraryFile.Save(_localSongs);
                }

                return;
            }

            if (!string.IsNullOrWhiteSpace(music.PicUrl))
            {
                string cloudKey = CoverKeyForCloud(music.SongName, music.Author ?? string.Empty);
                music.LocalPicUrl = MusicCoverStore.FindExisting(cloudKey)
                                    ?? await DownloadCoverAsync(music.PicUrl, cloudKey);
            }
        }
        catch (Exception ex)
        {
            AppLog.Info($"[音乐] 封面补齐失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 本地歌的封面缓存键。
    /// </summary>
    /// <param name="id">本地合成 Id（恒为负）。</param>
    /// <returns>形如 <c>local1000000001</c> 的稳定键（不含扩展名）。</returns>
    private static string CoverKeyForLocal(int id) => $"local{Math.Abs((long)id)}";

    /// <summary>
    /// 云歌的封面缓存键（与音频缓存同一套散列，保证「同一首歌一份封面」）。
    /// </summary>
    /// <param name="songName">歌名。</param>
    /// <param name="artist">歌手。</param>
    /// <returns>形如 <c>cloud612345678</c> 的稳定键（不含扩展名）。</returns>
    private static string CoverKeyForCloud(string songName, string artist) => $"cloud{CacheKeyFor(songName, artist)}";

    /// <summary>
    /// 决定快照里给界面的封面来源。
    /// </summary>
    /// <remarks>
    /// 本地缓存文件优先（离线可看、无跨域问题）；云端歌还没缓存图时直接给远程地址兜底。
    /// </remarks>
    /// <param name="song">当前歌曲实体，可为 <see langword="null"/>。</param>
    /// <returns>本地绝对路径或 http/https 地址；都没有时为空串。</returns>
    private static string ResolveCoverImage(Music_Info? song)
    {
        if (song is null)
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(song.LocalPicUrl) && File.Exists(song.LocalPicUrl))
        {
            return song.LocalPicUrl;
        }

        return !string.IsNullOrWhiteSpace(song.PicUrl)
               && Uri.TryCreate(song.PicUrl, UriKind.Absolute, out Uri? uri)
               && uri.Scheme is "http" or "https"
            ? song.PicUrl
            : string.Empty;
    }

    /// <summary>
    /// 决定快照里给界面的封面版本戳（前端拼成 <c>?v=…</c> 破 WebView2 的图片缓存）。
    /// </summary>
    /// <remarks>
    /// 🔴 封面文件名按稳定键生成（换封面仍是同一个文件名），不带版本戳浏览器就会一直显示旧图 ——
    /// 「加了封面却没变」正是这个缓存造成的。
    /// </remarks>
    /// <param name="song">当前歌曲实体，可为 <see langword="null"/>。</param>
    /// <returns>本地封面文件的写入时刻 Ticks；没有本地图时为空串。</returns>
    private static string ResolveCoverVersion(Music_Info? song)
    {
        if (string.IsNullOrWhiteSpace(song?.LocalPicUrl) || !File.Exists(song.LocalPicUrl))
        {
            return string.Empty;
        }

        try
        {
            return File.GetLastWriteTimeUtc(song.LocalPicUrl).Ticks.ToString(CultureInfo.InvariantCulture);
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 下载一张封面到 <c>cache/covers</c>（短生命周期客户端，与音频下载同款做法）。
    /// </summary>
    /// <param name="coverUrl">封面地址；空串直接返回 <see langword="null"/>。</param>
    /// <param name="fileKey">缓存稳定键（不含扩展名）。</param>
    /// <returns>落盘后的封面路径；失败返回 <see langword="null"/>。</returns>
    private static async Task<string?> DownloadCoverAsync(string? coverUrl, string fileKey)
    {
        if (string.IsNullOrWhiteSpace(coverUrl))
        {
            return null;
        }

        using var cloud = new MusicCloudService();
        return await cloud.DownloadCoverAsync(coverUrl, fileKey);
    }

    /// <summary>
    /// 下载直链到 <c>cache/songs</c> 并探时长（三步共用：添加地址 / 仅缓存播放 / 下载入库）。
    /// </summary>
    /// <remarks>
    /// 探时长失败说明不是可解码音频 —— 会**先删掉半截缓存**再抛，否则下次点播会命中坏文件。
    /// </remarks>
    private static async Task<(string Local, double Seconds)> DownloadToCacheAsync(string url, int fileKey)
    {
        using var cloud = new MusicCloudService();
        string local = await cloud.DownloadAsync(url, fileKey)
            ?? throw new HostMessageException("pages.music.errors.downloadEmpty");

        try
        {
            return (local, ProbeDuration(local));
        }
        catch (Exception)
        {
            try
            {
                File.Delete(local);
            }
            catch
            {
                // 缓存清理失败无所谓，不影响报错
            }

            throw new HostMessageException("pages.music.errors.notAudio");
        }
    }

    /// <summary>
    /// 用 <c>AudioFileReader</c> 探时长；读不出来即抛（调用方按"不是音频"处理）。
    /// </summary>
    /// <param name="local">本地音频文件绝对路径。</param>
    /// <returns>总时长（秒），大于 0。</returns>
    /// <exception cref="Exception">文件不存在 / 不是可解码音频时由 NAudio 抛出。</exception>
    private static double ProbeDuration(string local)
    {
        using var reader = new NAudio.Wave.AudioFileReader(local);
        return reader.TotalTime.TotalSeconds;
    }

    /// <summary>
    /// 歌手名截到 50 —— <c>Music_Info.Author</c> 是 <c>varchar(50)</c>。
    /// </summary>
    /// <param name="author">原始歌手名，允许 <c>null</c>。</param>
    /// <returns>Trim 后的歌手名；超过 50 个字符时截断，<c>null</c> 返回空串。</returns>
    private static string NormalizeAuthor(string? author)
    {
        string text = author?.Trim() ?? string.Empty;
        return text.Length > 50 ? text[..50] : text;
    }

    // 窗口与页面生命周期

    /// <summary>
    /// 显示/隐藏桌面歌词。
    /// </summary>
    /// <returns>切换后的状态快照（<c>LyricVisible</c> 反映最新可见性）。</returns>
    public MusicSnapshot ToggleLyric()
    {
        if (_lyricVisible)
        {
            _lyric?.Hide();
            _lyricVisible = false;
        }
        else
        {
            EnsureLyric();
            _lyric!.Show();
            _lyricVisible = true;
        }

        return Publish();
    }

    /// <summary>
    /// 页面挂载：只同步状态（切页不影响播放，引擎与会话都是应用级单例）。
    /// </summary>
    /// <returns>当前状态快照（仅推送，不改变任何可见性）。</returns>
    public MusicSnapshot NotifyPageMounted() => Publish();

    /// <summary>
    /// 保存播放状态到 <c>Music_Config</c>。
    /// </summary>
    /// <remarks>
    /// 页面卸载 / 应用退出时都会保存（防丢）。
    /// </remarks>
    public async Task SaveStateAsync()
    {
        await EnsureConfigLoadedAsync();
        if (_queue.Count > 0)
        {
            _config.SongPlay = _current ?? new Music_Info();
        }

        _config.Volume = _engine.Volume;
        _config.ThemeColor = string.Empty;
        _config.SongPlayList = _queue.ToList();
        if (_config.Id == 0)
        {
            await Db().Insertable(_config).ExecuteCommandAsync();
        }
        else
        {
            await Db().Updateable(_config).ExecuteCommandAsync();
        }
    }

    /// <summary>
    /// 显式保存播放状态并回快照（桥接 MusicSaveState 用）。
    /// </summary>
    /// <returns>保存后的状态快照。</returns>
    public async Task<MusicSnapshot> SaveStateSnapshotAsync()
    {
        await SaveStateAsync();
        return Publish();
    }

    // 内部

    /// <summary>
    /// 播放引擎的「自然播完」回调：切到 UI 线程后自动播下一首。
    /// </summary>
    /// <remarks>
    /// 🔴 两道闸都要有：
    /// ① 引擎侧只认当前输出设备的回调（排掉换歌时旧设备迟到的 <c>PlaybackStopped</c>）；
    /// ② 这里再比对一次「播完的是哪首」—— 音频线程回调与 UI 线程执行之间还夹着一次
    /// <c>Dispatcher</c> 排队，期间用户可能已经点了别的歌，那这次"播完"就该作废，
    /// 否则会把用户刚点的歌当成播完给顶掉。
    /// </remarks>
    private void OnEngineEnded()
    {
        // 音频线程上先记住"是这首播完了"（引用读取是原子的，不需要加锁）
        int endedId = _current?.Id ?? 0;
        if (endedId == 0)
        {
            return;
        }

        // 音频线程 → UI 线程；播完自动下一首
        _ = _dispatcher.InvokeAsync(async () =>
        {
            // 🔴 没有"当前歌"、或期间用户已换歌 → 这次"播完"作废。
            // 前者来自 `StopPlay` 前后迟到的 PlaybackStopped；照常往下走会算出 endedSongId = 0，
            // 然后 `NextSongPlayAsync(0)` 把队列第一首播起来 —— 用户刚点的「停止」被撤销（有非空待播队列时必现）。
            Music_Info? ended = _current;
            if (ended is null || ended.Id != endedId)
            {
                return;
            }

            _engine.Stop();
            _current = null;
            StopTicker();
            Publish();
            await NextSongPlayAsync(ended.Id, isLast: false);
        });
    }

    /// <summary>
    /// 按播放模式选出下一首并开播。
    /// </summary>
    /// <param name="songId">当前歌 Id；<c>0</c> 表示"从队列第一首开始"。</param>
    /// <param name="isLast"><c>true</c> 求上一首（<c>false</c> 求下一首）。</param>
    /// <returns>开播后的状态快照；队列为空或按顺序模式已到末尾时返回当前状态。</returns>
    private async Task<MusicSnapshot> NextSongPlayAsync(int songId, bool isLast)
    {
        int count = _queue.Count;
        if (count == 0)
        {
            return Publish();
        }

        if (songId == 0)
        {
            await InitPlayAsync(_queue[0]);
            return Publish();
        }

        int index = _queue.FindIndex(t => t.Id.Equals(songId));

        // 🔴 当前歌不在待播列表里是**正常态**：「仅缓存」的云歌曲直接点播就不进队列。
        // 不特判的话下面的 SimpleLoop 会算成 _queue[-1] 直接抛 IndexOutOfRange；按"从头开始"处理。
        if (index < 0)
        {
            await InitPlayAsync(_queue[0]);
            return Publish();
        }

        if (isLast)
        {
            await InitPlayAsync(_queue[index - 1 < 0 ? count - 1 : index - 1]);
            return Publish();
        }

        switch (_config.PlayModelStat)
        {
            case PlayModelEnum.ListLoop:
                await InitPlayAsync(_queue[count > index + 1 ? index + 1 : 0]);
                break;

            case PlayModelEnum.SimpleLoop:
                await InitPlayAsync(_queue[index]);
                break;

            case PlayModelEnum.RandomPlay:
                await InitPlayAsync(_queue[Random.Shared.Next(0, count)]);
                break;

            case PlayModelEnum.OrderPlay:
                // 顺序播完即止：没有下一首就什么都不做，播放自然停住
                if (count > index + 1)
                {
                    await InitPlayAsync(_queue[index + 1]);
                }

                break;
        }

        return Publish();
    }

    /// <summary>
    /// 开播一首歌：开文件 → 播放 → 起进度定时器。
    /// </summary>
    /// <param name="music">目标歌曲实体，<c>LocalSongUrl</c> 必须指向已存在的本地文件。</param>
    /// <returns>初始化完成的任务（内部无真正的异步等待，仅为与调用方签名对齐）。</returns>
    /// <exception cref="HostMessageException">本地音频文件缺失（词条 key 为 <c>localFileMissing</c>）时抛出。</exception>
    private async Task InitPlayAsync(Music_Info music)
    {
        if (string.IsNullOrEmpty(music.LocalSongUrl) || !File.Exists(music.LocalSongUrl))
        {
            // 音频在入库前必须已下载到本地
            throw HostMessageException.With(
                "pages.music.errors.localFileMissing", "path", music.LocalSongUrl,
                music.LocalSongUrl);
        }

        StopTicker();
        _engine.Stop();
        _current = music;

        double total = _engine.Open(music.LocalSongUrl);
        if (music.SongTime <= 0 && total > 0)
        {
            // 库数据可能没填时长，顺手补上（只进内存，不回写库 —— 避免每次播放都写库）
            music.SongTime = total;
            music.FormatSongTime = TimeSpan.FromSeconds(total).ToString(@"mm\:ss");
        }

        // 音量随引擎延续（换歌不打断用户调好的音量），仅首次会话从 Music_Config.Volume 恢复
        _engine.Play();

        // 封面兜底：封面是后加能力，历史记录（本地歌无 CoverPath / 云歌无本地图）播放时补一次
        await EnsureCoverAsync(music);

        // 歌词以磁盘同名 .lrc 为准（用户/第三方播放器改了歌词、或先下歌后放歌词都能跟上）；
        // 没有同名文件就用已有的那份（本地歌在 JSON 清单、云歌在数据库）。
        // 🔴 负数合成 Id 的「仅缓存」云歌曲不在库内 —— 写库会 UPDATE 到不存在的行，只留内存。
        string? diskLyric = TryReadSiblingLyric(music.LocalSongUrl);
        if (!string.IsNullOrWhiteSpace(diskLyric) && diskLyric != music.Lyric)
        {
            music.Lyric = diskLyric;
            if (IsLocalId(music.Id))
            {
                int localIdx = _localSongs.FindIndex(a => a.Id == music.Id);
                if (localIdx != -1)
                {
                    _localSongs[localIdx] = _localSongs[localIdx] with { Lyric = diskLyric };
                    LocalLibraryFile.Save(_localSongs);
                    music.Lyric = _localSongs[localIdx].Lyric;
                }
            }
            else if (music.Id > 0)
            {
                await Db().Updateable<Music_Info>().SetColumns(a => a.Lyric == diskLyric)
                    .Where(a => a.Id == music.Id).ExecuteCommandAsync();
            }
        }

        (bool stamped, List<LrcLine> lines) = LrcParser.Parse(music.Lyric);
        _hasTimestampedLrc = stamped;
        _lrcLines = lines;

        StartTicker();
        await Task.CompletedTask;
    }

    private void StartTicker()
    {
        _ticker ??= new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _ticker.Tick -= OnTickerTick;
        _ticker.Tick += OnTickerTick;
        _ticker.Start();
        OnTickerTick(null, EventArgs.Empty); // 立即推一次，别让界面空等 1s
    }

    private void StopTicker()
    {
        _ticker?.Stop();
    }

    /// <summary>
    /// 进度定时器回调（1 秒一次）：刷新桌面歌词窗并推送前端状态。
    /// </summary>
    /// <param name="sender">事件源（<see cref="DispatcherTimer"/>）；首次手动调用时为 <c>null</c>。</param>
    /// <param name="e">空事件参数。</param>
    private void OnTickerTick(object? sender, EventArgs e)
    {
        // 定时器在 UI 线程上，直接驱动原生窗口 + 推送前端
        MusicSnapshot snapshot = Snapshot();
        _lyric?.UpdateState(snapshot);
        StateChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// 统一的状态出口：驱动桌面歌词窗 + 推送前端。
    /// </summary>
    /// <returns>刚推送出去的状态快照（与 <see cref="Snapshot"/> 同源）。</returns>
    private MusicSnapshot Publish()
    {
        MusicSnapshot snapshot = Snapshot();
        _lyric?.UpdateState(snapshot);
        StateChanged?.Invoke(snapshot);
        return snapshot;
    }

    /// <summary>
    /// 按 Id 查库内歌曲（只查 <c>Music_Info</c>，本地曲库与「仅缓存」实体不在此列）。
    /// </summary>
    /// <param name="songId">库内主键；≤ 0 直接短路。</param>
    /// <returns>命中的行；<paramref name="songId"/> 非正或库内无此行时返回 <see langword="null"/>。</returns>
    private async Task<Music_Info?> FindSongAsync(int songId)
    {
        if (songId <= 0)
        {
            return null;
        }

        return await Db().Queryable<Music_Info>().FirstAsync(a => a.Id == songId);
    }

    /// <summary>
    /// 全域查歌：本地曲库（≤ -1e9）→ 本地存储；其余 → 数据库。
    /// </summary>
    /// <param name="songId">歌曲 Id。</param>
    /// <returns>实体；找不到为 <see langword="null"/>。</returns>
    private Music_Info? FindSongAny(int songId)
    {
        if (IsLocalId(songId))
        {
            return LocalEntity(songId);
        }

        return songId <= 0 ? null : Db().Queryable<Music_Info>().First(a => a.Id == songId);
    }

    /// <summary>按 Id 取本地实体（存储记录 → <see cref="Music_Info"/> 投影）。</summary>
    /// <param name="id">本地合成 Id。</param>
    /// <returns>实体；未找到为 <see langword="null"/>。</returns>
    private Music_Info? LocalEntity(int id)
    {
        LocalSongEntry? entry = _localSongs.FirstOrDefault(a => a.Id == id);
        return entry is null ? null : LocalToEntity(entry);
    }

    /// <summary>本地存储记录 → <see cref="Music_Info"/> 投影（不落库，仅供管线消费）。</summary>
    /// <param name="e">存储记录。</param>
    /// <returns>实体。</returns>
    private static Music_Info LocalToEntity(LocalSongEntry e) =>
        new()
        {
            Id = e.Id,
            LocalSongUrl = e.Path,
            SongName = e.SongName,
            SongTime = e.DurationSeconds,
            FormatSongTime = e.FormatSongTime,
            // 本地歌的封面是缓存文件（PicUrl 是"远程地址"语义，本地曲目留空）
            LocalPicUrl = e.CoverPath,
            Lyric = e.Lyric,
            IsLike = e.IsLike,
        };

    /// <summary>
    /// 加载本地曲库并做一次性迁移：把历史上写进 <c>Music_Info</c> 的本地行
    /// （<c>LocalSongUrl</c> 非空）搬进 JSON 存储后从库里删除。
    /// </summary>
    /// <remarks>
    /// 迁移里顺带回绑持久化队列 / 当前歌里的旧 Id —— 会话恢复先于本方法，
    /// <c>Music_Config.SongPlayList</c> 里可能还引用着迁移前的库内主键。
    /// </remarks>
    private async Task EnsureLocalLibraryAsync()
    {
        if (_localLoaded)
        {
            return;
        }

        _localSongs = LocalLibraryFile.Load();
        List<Music_Info> dbLocal = await Db().Queryable<Music_Info>()
            .Where(a => a.LocalSongUrl != null && a.LocalSongUrl != "").ToListAsync();
        if (dbLocal.Count > 0)
        {
            HashSet<string> knownPaths = _localSongs.Select(a => a.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, int> migratedIds = [];
            List<LocalSongEntry> added = [];
            foreach (Music_Info song in dbLocal)
            {
                if (song.LocalSongUrl is null || !knownPaths.Add(song.LocalSongUrl))
                {
                    continue; // 路径已在本地库（或空路径的脏行）：库行下面统一删
                }

                int id = LocalLibraryFile.NextId(_localSongs);
                _localSongs.Add(new LocalSongEntry(
                    id, song.LocalSongUrl, song.SongName, song.SongTime,
                    song.FormatSongTime ?? string.Empty, song.Lyric, song.IsLike,
                    DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz")));
                migratedIds[song.Id] = id;
            }

            LocalLibraryFile.Save(_localSongs);
            await Db().Deleteable<Music_Info>()
                .Where(a => a.LocalSongUrl != null && a.LocalSongUrl != "").ExecuteCommandAsync();

            // 回绑持久化队列 / 当前歌：旧库内主键 → 新本地合成 Id
            foreach (Music_Info queued in _queue)
            {
                if (migratedIds.TryGetValue(queued.Id, out int newId))
                {
                    queued.Id = newId;
                }
            }

            if (_current is not null && migratedIds.TryGetValue(_current.Id, out int currentNew))
            {
                _current.Id = currentNew;
            }

            LibraryChanged?.Invoke();
        }

        _localLoaded = true;
    }

    private async Task EnsureConfigLoadedAsync()
    {
        if (_configLoaded)
        {
            return;
        }

        Music_Config? config = await Db().Queryable<Music_Config>().FirstAsync();
        if (config is not null)
        {
            _config = config;
            // 恢复上次会话：队列与播放模式从配置灌入；当前歌只恢复引用不自动播放
            _queue = config.SongPlayList ?? [];
            Music_Info last = config.SongPlay;
            if (last is not null && !string.IsNullOrEmpty(last.SongName))
            {
                _current = last;
            }

            // 🔴 「仅缓存」的云歌曲（负数合成 Id）会随队列/当前歌一起被持久化进
            // Music_Config 的两个 JSON 列。这里必须把分配器压到已有最小负 Id 之下，
            // 否则新歌会复用到上一会话残留的编号，队列按 Id 判重就会误判「已在待播里」。
            // 顺手把台账按队列重建 —— 不然"重新播放同一首歌"会另建一份缓存与编号。
            List<Music_Info> cacheOnly = _queue.Where(a => IsCacheOnlyId(a.Id)).ToList();
            if (_current is not null && IsCacheOnlyId(_current.Id))
            {
                cacheOnly.Add(_current);
            }

            foreach (Music_Info song in cacheOnly)
            {
                _cacheOnlySongs.TryAdd(CacheOnlyKey(song.SongName, song.Author ?? string.Empty), song);
            }

            if (cacheOnly.Count > 0)
            {
                _nextTransientId = cacheOnly.Min(a => a.Id) - 1;
            }

            double volume = config.Volume ?? 1;
            _engine.Volume = Math.Clamp(volume, 0, 1);
        }

        _configLoaded = true;
        await EnsureLocalLibraryAsync();
    }

    /// <summary>
    /// 取共享客户端；本地 SQLite 覆盖模式下顺带确保两张表存在。
    /// </summary>
    /// <remarks>
    /// 音乐走的是**专用桥接**而不是 <see cref="Services.Data.AppTableRegistry"/> 的泛型 CRUD 白名单，
    /// 所以"按需建表"不会顺带把音乐两张表建出来 —— 隔离库（<c>YUANDL_DB_TYPE=Sqlite</c>）启动时
    /// 会直接报 <c>no such table: Music_Info</c>。这里显式补一次，
    /// 与 <c>NavigationCardStore</c> / <c>PortProxyStore</c> 同款做法。
    /// 远程库不受影响（<see cref="Services.Data.AppDatabase.AllowsSchemaInit"/> 为假）。
    /// </remarks>
    /// <returns>共享的 SqlSugar 客户端（本地覆盖模式下本次已确保两张表存在）。</returns>
    /// <exception cref="HostMessageException">数据库未配置 / 连不上时抛出（词条 key 为 <c>dbNotConfigured</c>）。</exception>
    private SqlSugar.ISqlSugarClient Db()
    {
        if (!AppDatabase.Shared.TryGetClient(out SqlSugar.SqlSugarScope? client, out string? problem) || client is null)
        {
            throw new HostMessageException("pages.music.errors.dbNotConfigured", detail: problem);
        }

        if (!_tablesEnsured && AppDatabase.Shared.AllowsSchemaInit)
        {
            AppDatabase.Shared.InitTablesIfLocal(client, typeof(Music_Info), typeof(Music_Config));
            _tablesEnsured = true;
        }

        return client;
    }

    private void EnsureLyric()
    {
        if (_lyric is null)
        {
            _lyric = new MusicLyricWindow(this);
        }
    }

    public void Dispose()
    {
        StopTicker();
        _engine.Dispose();
        _lyric?.Close();
    }
}
