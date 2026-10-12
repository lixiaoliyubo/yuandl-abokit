using System.IO;
using System.Windows.Threading;
using Yuandl.DevTools.Services.Data;
using Yuandl.DevTools.Views;
using Yuandl.Entity.Enums;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Services.Music;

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
/// <param name="MiniVisible">小窗口是否显示。</param>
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
    bool MiniVisible);

/// <summary>
/// 音乐播放会话 —— 应用级单例，播放队列/模式/持久化的唯一权威。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么队列逻辑放宿主而不是前端</b>（与旧 VM 的分工一致）：旧工程
/// <c>MusicPage</c> 与 <c>MusicWindow</c> 共享同一个 ViewModel，页面关掉后小窗口
/// 照常工作；若把队列放 Vue，页面一卸载小窗就成了无源之水。因此本类逐行转录旧
/// <c>MusicPageViewModel</c> 的播放编排（<see cref="NextSongPlay"/> / 播放模式循环 /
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

    /// <summary>进度/歌词推送定时器（旧版 1s DispatcherTimer，口径保留）。</summary>
    private DispatcherTimer? _ticker;

    private List<Music_Info> _queue = [];
    private Music_Info? _current;
    private Music_Config _config = new();
    private bool _configLoaded;
    /// <summary>本地 SQLite 覆盖模式（e2e）下是否已确保两张表存在。</summary>
    private bool _tablesEnsured;

    /// <summary>当前歌的 LRC 解析结果。</summary>
    private List<LrcLine> _lrcLines = [];
    private bool _hasTimestampedLrc;

    private MusicMiniWindow? _mini;
    private MusicLyricWindow? _lyric;
    private bool _miniVisible;
    private bool _lyricVisible;

    /// <summary>
    /// 用户显式收起小窗后置位：页面卸载时不再自动弹出（避免"刚点关闭又冒出来"）。
    /// 重新打开（<see cref="ToggleMini"/>）即清除。
    /// </summary>
    private bool _miniSuppressed;

    /// <summary>静音前的音量（旧版点静音直接置 0、再点恢复 0.5 —— 这里记住原值更合理，属等价增强）。</summary>
    private double _volumeBeforeMute = -1;

    /// <summary>状态推送（桥接层转 <c>music.state</c>）。</summary>
    public event Action<MusicSnapshot>? StateChanged;

    /// <summary>歌库变更（增删/收藏），页面据此重拉列表。</summary>
    public event Action? LibraryChanged;

    public MusicPlayerSession(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _engine.PlaybackEnded += OnEngineEnded;
    }

    // ---------------------------------------------------------------------
    // 查询
    // ---------------------------------------------------------------------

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
            LyricLine: _hasTimestampedLrc ? LrcParser.CurrentLine(_lrcLines, _engine.PositionSeconds) : "暂无歌词",
            HasLyric: _hasTimestampedLrc,
            LyricVisible: _lyricVisible,
            MiniVisible: _miniVisible);
    }

    /// <summary>整库查询（页面挂载 / <see cref="LibraryChanged"/> 后调用）。</summary>
    public async Task<List<Music_Info>> LoadLibraryAsync()
    {
        await EnsureConfigLoadedAsync();
        return await Db().Queryable<Music_Info>().ToListAsync();
    }

    // ---------------------------------------------------------------------
    // 播放控制（转录自旧 VM）
    // ---------------------------------------------------------------------

    /// <summary>
    /// 双击行 / 行内播放按钮：当前歌已在播就停，否则开播（旧 OnItemsButton-Play / OnPlayToggleButton）。
    /// </summary>
    public async Task<MusicSnapshot> PlayOrStopAsync(int songId)
    {
        await EnsureConfigLoadedAsync();
        if (_current is not null && _current.Id == songId && _engine.CurrentFile is not null)
        {
            StopPlay();
            return Publish();
        }

        Music_Info? song = await FindSongAsync(songId);
        if (song is null)
        {
            return Publish();
        }

        await InitPlayAsync(song);
        return Publish();
    }

    /// <summary>继续或暂停（旧 OnPlayButButton：位置为 0 时重新开播）。</summary>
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

    /// <summary>停止并清空当前歌（旧 StopPlay）。</summary>
    public MusicSnapshot StopPlay()
    {
        _engine.Stop();
        _current = null;
        _lrcLines = [];
        _hasTimestampedLrc = false;
        StopTicker();
        return Publish();
    }

    /// <summary>上一首（旧 OnLastSongButton）。</summary>
    public async Task<MusicSnapshot> PreviousAsync()
    {
        if (_current is null)
        {
            return Publish();
        }

        return await NextSongPlayAsync(_current.Id, isLast: true);
    }

    /// <summary>下一首（旧 OnNextSongButton）。</summary>
    public async Task<MusicSnapshot> NextAsync()
    {
        if (_current is null)
        {
            return Publish();
        }

        return await NextSongPlayAsync(_current.Id, isLast: false);
    }

    /// <summary>跳转进度（旧 OnMusicProgressChanged 的 ±1 秒死区是滑块事件抖动的补丁，直接 seek 到目标是等价改写）。</summary>
    public MusicSnapshot Seek(double seconds)
    {
        _engine.Seek(seconds);
        return Publish();
    }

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

    /// <summary>点击静音/还原（旧 OnVolumeBorderMouseDown：0 ↔ 0.5；这里改为 0 ↔ 静音前音量）。</summary>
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

    /// <summary>播放模式循环切换（旧 OnPlayModeButton：列表循环→单曲循环→随机→顺序→列表循环）。</summary>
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
    /// 播放全部：用传入的 Id 列表重建队列并从第一首开始（旧 OnPlayAllButton：队列 = 当前菜单列表）。
    /// </summary>
    public async Task<MusicSnapshot> PlayAllAsync(IReadOnlyList<int> songIds)
    {
        await EnsureConfigLoadedAsync();
        _queue.Clear();
        foreach (int id in songIds)
        {
            Music_Info? song = await FindSongAsync(id);
            if (song is not null)
            {
                _queue.Add(song);
            }
        }

        return await NextSongPlayAsync(0, isLast: false);
    }

    /// <summary>把一首歌加入待播放列表（旧 PlayButtonTypeEnum.Add）。</summary>
    public async Task<MusicSnapshot> EnqueueAsync(int songId)
    {
        await EnsureConfigLoadedAsync();
        if (_queue.Any(a => a.Id == songId))
        {
            return Publish();
        }

        Music_Info? song = await FindSongAsync(songId);
        if (song is not null)
        {
            _queue.Add(song);
        }

        return Publish();
    }

    /// <summary>从待播放列表移除（旧播放列表面板的删除按钮）。</summary>
    public MusicSnapshot RemoveFromQueue(int songId)
    {
        _queue.RemoveAll(a => a.Id == songId);
        return Publish();
    }

    /// <summary>队列内容快照（页面"待播放列表"抽屉用；与 <see cref="Snapshot"/> 的 QueueCount 同源）。</summary>
    public List<Music_Info> GetQueue() => _queue.ToList();

    // ---------------------------------------------------------------------
    // 歌库维护
    // ---------------------------------------------------------------------

    /// <summary>切换收藏（旧 PlayButtonTypeEnum.Like：取反后只更新 IsLike 列）。</summary>
    public async Task<bool> ToggleLikeAsync(int songId)
    {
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

    /// <summary>从歌库删除（旧 PlayButtonTypeEnum.Delete：列表三处移除 + 删库行）。</summary>
    public async Task<MusicSnapshot> DeleteSongAsync(int songId)
    {
        await EnsureConfigLoadedAsync();
        await Db().Deleteable<Music_Info>().Where(a => a.Id == songId).ExecuteCommandAsync();
        _queue.RemoveAll(a => a.Id == songId);
        if (_current?.Id == songId)
        {
            StopPlay();
        }

        LibraryChanged?.Invoke();
        return Publish();
    }

    /// <summary>
    /// 导入本地音频文件（旧 OnSelectFillesButton）。
    /// </summary>
    /// <returns>(新增的歌曲, 逐文件的失败原因)。</returns>
    public async Task<(List<Music_Info> Added, List<string> Errors)> ImportLocalAsync(IReadOnlyList<string> paths)
    {
        await EnsureConfigLoadedAsync();
        List<Music_Info> existing = await Db().Queryable<Music_Info>().ToListAsync();
        List<Music_Info> items = [];
        List<string> errors = [];

        foreach (string path in paths)
        {
            try
            {
                using var reader = new NAudio.Wave.AudioFileReader(path);
                string fileName = Path.GetFileName(reader.FileName);
                var duration = reader.TotalTime;
                // 旧版查重只对"当前菜单列表"，这里对整库查重（等价增强：更严格、不会插出重复行）
                if (existing.Any(a => a.SongName == fileName && a.LocalSongUrl == reader.FileName))
                {
                    continue;
                }

                items.Add(new Music_Info
                {
                    // 随机 8 位数只作内存占位（🔴 Id 是 IsIdentity，显式主键不入库；插完回读真实行）
                    Id = Random.Shared.Next(11111111, 55555555),
                    LocalSongUrl = reader.FileName,
                    FormatSongTime = duration.ToString(@"mm\:ss"),
                    PicUrl = reader.FileName,
                    SongName = fileName,
                    SongTime = duration.TotalSeconds,
                    // 歌词来源聚合（A 同名 .lrc > C 内嵌标签）；读不到就是 null，不打断导入
                    Lyric = LyricSource.CollectFor(reader.FileName),
                });
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(path)}：{ex.Message}");
            }
        }

        if (items.Count > 0)
        {
            await Db().Insertable(items).ExecuteCommandAsync();
            // 🔴 Id 是 IsIdentity：插完按路径回读真实主键行，保证返回给前端的 Id 与库一致
            List<string> insertedPaths = items
                .Select(a => a.LocalSongUrl)
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p => p!)
                .ToList();
            items = await Db().Queryable<Music_Info>().Where(a => insertedPaths.Contains(a.LocalSongUrl)).ToListAsync();
            LibraryChanged?.Invoke();
        }

        return (items, errors);
    }

    // ---------------------------------------------------------------------
    // 云音乐
    // ---------------------------------------------------------------------

    /// <summary>
    /// 保存歌词（方案 B：页面手动粘贴 LRC）。
    /// </summary>
    /// <remarks>若保存的是当前播放歌，立即重新解析并推送 —— 桌面歌词当场生效。</remarks>
    public async Task<MusicSnapshot> SetLyricAsync(int songId, string lyric)
    {
        await EnsureConfigLoadedAsync();
        Music_Info? song = await FindSongAsync(songId);
        if (song is null)
        {
            throw new InvalidOperationException("歌库里没有这首歌");
        }

        await Db().Updateable<Music_Info>().SetColumns(a => a.Lyric == lyric)
            .Where(a => a.Id == songId).ExecuteCommandAsync();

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
    /// 添加一个音频地址到歌库 —— 用户澄清后的"云音乐"语义（贴个 <c>http://host/song.mp3</c> 就能进菜单播放）：
    /// 下载到 <c>cache/songs</c> → <c>AudioFileReader</c> 探时长（顺带校验是音频）→ 插入 <c>Music_Info</c>。
    /// </summary>
    /// <remarks>
    /// 原地址记进 <c>SongUrl</c>，因此会出现在"下载列表"菜单；与旧 <c>GetSongUrl()</c> 的缓存目录一致。
    /// 🔴 <c>Music_Info.Id</c> 是 <c>IsIdentity</c>（显式主键不入库、远程库自增赋值），插入后按地址回读真实行返回，
    /// 否则返回给前端的 Id 与库里不一致（探针实测：内存 22300281 / 库里 120001）。
    /// </remarks>
    public async Task<(Music_Info Song, string? LyricWarning)> AddByUrlAsync(
        string url, string? name, string? author, string? lyricUrl = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("请填写有效的 http/https 音频地址");
        }

        await EnsureConfigLoadedAsync();

        // 同地址已添加过且文件还在 → 幂等返回（不重复下载、不插重复行）；补填了歌词地址且该行还没歌词时顺手补拉
        List<Music_Info> existing = await Db().Queryable<Music_Info>().ToListAsync();
        Music_Info? sameUrl = existing.FirstOrDefault(a => a.SongUrl == url);
        if (sameUrl is not null && File.Exists(sameUrl.LocalSongUrl))
        {
            string? idempotentWarning = null;
            if (!string.IsNullOrWhiteSpace(lyricUrl) && string.IsNullOrEmpty(sameUrl.Lyric))
            {
                idempotentWarning = await ApplyLyricFromUrlAsync(sameUrl, lyricUrl.Trim());
            }

            return (sameUrl, idempotentWarning);
        }

        // 随机 8 位数只作缓存文件名键（唯一性足够，旧"随机 Id"怪癖在 IsIdentity 下本就只存在于内存层）
        int fileKey = sameUrl?.Id ?? GenerateSongId(existing);

        using var cloud = new MusicCloudService();
        string? local = await cloud.DownloadAsync(url, fileKey)
            ?? throw new InvalidOperationException("音频下载失败（地址无响应或内容为空）");

        // 用 AudioFileReader 探时长，顺带校验这确实是可解码的音频（失败就删缓存再报错）
        double seconds;
        try
        {
            using var reader = new NAudio.Wave.AudioFileReader(local);
            seconds = reader.TotalTime.TotalSeconds;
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

            throw new InvalidOperationException("该地址不是有效的音频文件（或编码不受支持）");
        }

        // 歌名缺省取 URL 文件名（与本地导入同口径：含扩展名）；作者截 50（列宽 varchar(50)）
        string urlFileName = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath).TrimEnd('/'));
        string songName = name is { Length: > 0 } ? name.Trim()
            : string.IsNullOrWhiteSpace(urlFileName) ? "网络歌曲"
            : urlFileName;
        string authorText = (author?.Trim() ?? string.Empty) is { Length: > 50 } trimmed ? trimmed[..50] : author?.Trim() ?? string.Empty;

        var info = new Music_Info
        {
            SongUrl = url,
            LocalSongUrl = local,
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
        string? lyricWarning = null;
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
    /// 从用户填写的歌词地址下载文本并存库（返回 <see langword="null"/> 表示成功，否则为可读 warning）。
    /// </summary>
    /// <remarks>用户显式给的 URL 失败要如实回报，但不打断添加；成功后清掉 warning。</remarks>
    private async Task<string?> ApplyLyricFromUrlAsync(Music_Info saved, string lyricUrl)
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
        catch (Exception ex)
        {
            return $"歌词下载失败（{ex.Message}）；歌曲已添加，可稍后在行内「歌词」里手动粘贴";
        }
    }

    /// <summary>摇一个不与库内冲突的随机 8 位数（仅作缓存文件名键，见 <see cref="AddByUrlAsync"/> 的 IsIdentity 备注）。</summary>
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

    // ---------------------------------------------------------------------
    // 窗口与页面生命周期
    // ---------------------------------------------------------------------

    /// <summary>显示/隐藏小窗口（页面上的"小窗口播放"按钮 / 小窗右上角关闭钮）。</summary>
    public MusicSnapshot ToggleMini()
    {
        if (_miniVisible)
        {
            _mini?.Hide();
            _miniVisible = false;
            _miniSuppressed = true; // 用户主动收起
        }
        else
        {
            EnsureMini();
            _mini!.Show();
            _miniVisible = true;
            _miniSuppressed = false;
        }

        return Publish();
    }

    /// <summary>显示/隐藏桌面歌词（旧 LyricButtonCommand 是空方法，此处为补全的有意增强）。</summary>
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
    /// 页面挂载：只同步状态，**不动小窗**。
    /// </summary>
    /// <remarks>
    /// 旧 <c>MusicPage_Loaded</c> 会 <c>msicWindow.Hide()</c>，照搬后用户反馈"播放中切到别的页
    /// 再回来，小窗被关了"（问题反馈 #3）。小窗口既然是用户显式开关的，页面生命周期就不该碰它；
    /// 引擎是应用级单例，切页本来就不影响播放，这里保持小窗原状即可。
    /// </remarks>
    public MusicSnapshot NotifyPageMounted() => Publish();

    /// <summary>
    /// 页面卸载：正在播放且小窗没被用户显式收起时，弹出小窗保证离开页面后仍可控（旧 MusicPage_Unloaded 的对应物）。
    /// </summary>
    public void NotifyPageUnmounted()
    {
        if (!_miniVisible && !_miniSuppressed && _engine.IsPlaying)
        {
            EnsureMini();
            _mini!.Show();
            _miniVisible = true;
        }

        Publish();
    }

    /// <summary>
    /// 保存播放状态到 <c>Music_Config</c>（旧 Destroy）。
    /// </summary>
    /// <remarks>旧版只在主窗销毁时保存；这里在页面卸载 / 应用退出时都保存（等价增强，防丢）。</remarks>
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

    /// <summary>显式保存播放状态并回快照（桥接 MusicSaveState 用）。</summary>
    public async Task<MusicSnapshot> SaveStateSnapshotAsync()
    {
        await SaveStateAsync();
        return Publish();
    }

    // ---------------------------------------------------------------------
    // 内部
    // ---------------------------------------------------------------------

    private void OnEngineEnded()
    {
        // 音频线程 → UI 线程；播完自动下一首（旧 OnMediaEnded）
        _ = _dispatcher.InvokeAsync(async () =>
        {
            int endedSongId = _current?.Id ?? 0;
            _engine.Stop();
            _current = null;
            StopTicker();
            Publish();
            await NextSongPlayAsync(endedSongId, isLast: false);
        });
    }

    /// <summary>
    /// 逐行转录自旧 <c>MusicPageViewModel.NextSongPlay</c>：按播放模式选出下一首并开播。
    /// </summary>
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
                // 顺序播完即止（旧实现一样：没有下一首就什么都不做，播放自然停住）
                if (count > index + 1)
                {
                    await InitPlayAsync(_queue[index + 1]);
                }

                break;
        }

        return Publish();
    }

    /// <summary>开播一首歌（旧 InitPlay）：开文件 → 播放 → 起进度定时器。</summary>
    private async Task InitPlayAsync(Music_Info music)
    {
        if (string.IsNullOrEmpty(music.LocalSongUrl) || !File.Exists(music.LocalSongUrl))
        {
            // 旧版此处会走 GetSongUrl() 下载（死代码）；现由"添加歌曲地址"在入库前下载好
            throw new InvalidOperationException($"找不到本地音频文件：{music.LocalSongUrl}（可在音乐页用「添加歌曲地址」重新添加）");
        }

        StopTicker();
        _engine.Stop();
        _current = music;

        double total = _engine.Open(music.LocalSongUrl);
        if (music.SongTime <= 0 && total > 0)
        {
            // 旧数据可能没填时长，顺手补上（只进内存，不回写库 —— 避免每次播放都写库）
            music.SongTime = total;
            music.FormatSongTime = TimeSpan.FromSeconds(total).ToString(@"mm\:ss");
        }

        // 音量随引擎延续（换歌不打断用户调好的音量），仅首次会话从 Music_Config.Volume 恢复
        _engine.Play();

        // 库里没歌词 → 播放时兜底找一次同名 .lrc（兼容"先下歌、后放歌词"的习惯），
        // 找到就顺手回写库，下次播放不必再扫文件
        if (string.IsNullOrWhiteSpace(music.Lyric) && !string.IsNullOrEmpty(music.LocalSongUrl))
        {
            string? sibling = LyricSource.FindSiblingFile(music.LocalSongUrl);
            if (sibling is not null)
            {
                string? text = LyricSource.ReadFileSafely(sibling);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    music.Lyric = text;
                    await Db().Updateable<Music_Info>().SetColumns(a => a.Lyric == text)
                        .Where(a => a.Id == music.Id).ExecuteCommandAsync();
                }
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

    private void OnTickerTick(object? sender, EventArgs e)
    {
        // 定时器在 UI 线程上，直接驱动原生窗口 + 推送前端
        MusicSnapshot snapshot = Snapshot();
        _mini?.UpdateState(snapshot);
        _lyric?.UpdateState(snapshot);
        StateChanged?.Invoke(snapshot);
    }

    /// <summary>统一的状态出口：驱动窗口 + 推送。</summary>
    private MusicSnapshot Publish()
    {
        MusicSnapshot snapshot = Snapshot();
        _mini?.UpdateState(snapshot);
        _lyric?.UpdateState(snapshot);
        StateChanged?.Invoke(snapshot);
        return snapshot;
    }

    private async Task<Music_Info?> FindSongAsync(int songId)
    {
        if (songId <= 0)
        {
            return null;
        }

        return await Db().Queryable<Music_Info>().FirstAsync(a => a.Id == songId);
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
            // 恢复上次会话：队列与播放模式照旧版从配置灌入；当前歌只恢复引用不自动播放
            _queue = config.SongPlayList ?? [];
            Music_Info last = config.SongPlay;
            if (last is not null && !string.IsNullOrEmpty(last.SongName))
            {
                _current = last;
            }

            double volume = config.Volume ?? 1;
            _engine.Volume = Math.Clamp(volume, 0, 1);
        }

        _configLoaded = true;
    }

    /// <summary>取共享客户端；本地 SQLite 覆盖模式下顺带确保两张表存在。</summary>
    /// <remarks>
    /// 音乐走的是**专用桥接**而不是 <see cref="Services.Data.AppTableRegistry"/> 的泛型 CRUD 白名单，
    /// 所以"按需建表"不会顺带把音乐两张表建出来 —— 隔离库（<c>YUANDL_DB_TYPE=Sqlite</c>）启动时
    /// 会直接报 <c>no such table: Music_Info</c>。这里显式补一次，
    /// 与 <c>NavigationCardStore</c> / <c>PortProxyStore</c> 同款做法。
    /// 远程库不受影响（<see cref="Services.Data.AppDatabase.AllowsSchemaInit"/> 为假）。
    /// </remarks>
    private SqlSugar.ISqlSugarClient Db()
    {
        if (!AppDatabase.Shared.TryGetClient(out SqlSugar.SqlSugarScope? client, out string? problem) || client is null)
        {
            throw new InvalidOperationException(problem ?? "数据库未配置");
        }

        if (!_tablesEnsured && AppDatabase.Shared.AllowsSchemaInit)
        {
            AppDatabase.Shared.InitTablesIfLocal(client, typeof(Music_Info), typeof(Music_Config));
            _tablesEnsured = true;
        }

        return client;
    }

    private void EnsureMini()
    {
        if (_mini is null)
        {
            _mini = new MusicMiniWindow(this);
        }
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
        _mini?.Close();
        _lyric?.Close();
    }
}
