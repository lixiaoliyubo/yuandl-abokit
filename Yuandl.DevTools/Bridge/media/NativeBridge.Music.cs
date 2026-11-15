// 【宿主桥接】Yuandl.DevTools/Bridge/media/NativeBridge.Music.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Windows;
using System.Windows.Threading;
using Yuandl.Services.Data;
using Yuandl.Services.Desktop.Music;
using Yuandl.DevTools.Web;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——音乐播放器（MusicPage）。
/// </summary>
/// <remarks>
/// <para>
/// <b>分工</b>：播放队列 / 播放模式 / 持久化全在 <see cref="MusicPlayerSession"/>（宿主），
/// 因为桌面歌词窗是原生窗口、灵动岛与页面都只是同一份状态的不同视图，
/// 页面卸载后播放不能断。前端只发命令 + 收 <c>music.state</c> 推送。
/// </para>
/// <para>
/// 🔴 <b>线程约定</b>：会话要求 UI 线程调用，桥接方法一律
/// <c>Dispatcher.InvokeAsync</c> 切线程（与 GIF 域同款）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 应用级会话单例（引擎/队列/两个原生窗口都归它管）。
    /// </summary>
    private static MusicPlayerSession? _musicSession;

    /// <summary>
    /// 保护 <c>_musicSession</c> 首次创建与读取的锁对象。
    /// </summary>
    private static readonly object MusicSessionGate = new();

    /// <summary>
    /// 取（必要时创建）当前会话；首次创建时挂好事件与退出保存钩子。
    /// </summary>
    /// <returns>进程内唯一的音乐会话实例，首次调用时创建。</returns>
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

    // 状态与歌库

    /// <summary>
    /// 当前播放快照（页面挂载时对齐界面）。
    /// </summary>
    /// <returns>桥接 JSON：成功为播放快照对象，失败为错误码 <c>MusicStateFailed</c>。</returns>
    public async Task<string> MusicState()
    {
        try
        {
            MusicSnapshot snapshot = await _dispatcher.InvokeAsync(() => GetOrCreateMusicSession().Snapshot());
            return BridgeResult.OkJson(snapshot);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("MusicStateFailed", ex);
        }
    }

    /// <summary>
    /// 整库查询（页面挂载 / 收到 music.library 后重拉）。
    /// </summary>
    /// <returns>桥接 JSON：成功为 <c>{ songs }</c>，失败为错误码 <c>MusicLibraryFailed</c>。</returns>
    public async Task<string> MusicLibrary()
    {
        try
        {
            List<Music_Info> library = await UiAsync(() => GetOrCreateMusicSession().LoadLibraryAsync());
            return BridgeResult.OkJson(new { songs = library });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("MusicLibraryFailed", ex);
        }
    }

    // 播放控制

    /// <summary>
    /// 双击行/行内播放：在播就停，否则开播。
    /// </summary>
    /// <param name="songIdJson">JSON 数字字符串形式的歌曲 Id。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicPlayOrStop(string songIdJson) => InvokeMusicAsync(
        session => session.PlayOrStopAsync(BridgeJson.Deserialize<int>(songIdJson)));

    /// <summary>
    /// 继续/暂停。
    /// </summary>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicTogglePlay() => InvokeMusicAsync(session => session.TogglePlayAsync());

    /// <summary>
    /// 上一首。
    /// </summary>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicPrevious() => InvokeMusicAsync(session => session.PreviousAsync());

    /// <summary>
    /// 下一首。
    /// </summary>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicNext() => InvokeMusicAsync(session => session.NextAsync());

    /// <summary>
    /// 跳转进度（秒）。
    /// </summary>
    /// <param name="secondsJson">JSON 数字字符串形式的播放进度，单位秒，超出曲长时由播放器钳制。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicSeek(string secondsJson) => InvokeMusic(_session =>
        _session.Seek(BridgeJson.Deserialize<double>(secondsJson)));

    /// <summary>
    /// 设置音量（0~1）。
    /// </summary>
    /// <param name="volumeJson">JSON 数字字符串形式的音量，取值 0~1（超出范围由播放器钳制）。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicSetVolume(string volumeJson) => InvokeMusic(_session =>
        _session.SetVolume(BridgeJson.Deserialize<double>(volumeJson)));

    /// <summary>
    /// 静音/还原。
    /// </summary>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicToggleMute() => InvokeMusic(_session => _session.ToggleMute());

    /// <summary>
    /// 播放模式循环切换。
    /// </summary>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicCycleMode() => InvokeMusic(_session => _session.CycleMode());

    // 队列

    /// <summary>
    /// 播放全部：按传入 Id 序列重建队列并从第一首开播。
    /// </summary>
    /// <param name="songIdsJson">JSON 数字数组字符串形式的歌曲 Id 序列，空数组视为无效输入。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicPlayAll(string songIdsJson) => InvokeMusicAsync(_session =>
        _session.PlayAllAsync(
            BridgeJson.Deserialize<int[]>(songIdsJson) ?? []));

    /// <summary>
    /// 把一首歌加入待播放列表。
    /// </summary>
    /// <param name="songIdJson">JSON 数字字符串形式的歌曲 Id。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicEnqueue(string songIdJson) => InvokeMusicAsync(
        _session => _session.EnqueueAsync(BridgeJson.Deserialize<int>(songIdJson)));

    /// <summary>
    /// 从待播放列表移除。
    /// </summary>
    /// <param name="songIdJson">JSON 数字字符串形式的歌曲 Id。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicRemoveFromQueue(string songIdJson) => InvokeMusic(
        _session => _session.RemoveFromQueue(BridgeJson.Deserialize<int>(songIdJson)));

    /// <summary>
    /// 队列内容（"待播放列表"抽屉用）。
    /// </summary>
    /// <returns>桥接 JSON：成功为 <c>{ songs }</c>（当前待播顺序），失败为错误码 <c>MusicQueueFailed</c>。</returns>
    public async Task<string> MusicQueue()
    {
        try
        {
            List<Music_Info> queue = await _dispatcher.InvokeAsync(() => GetOrCreateMusicSession().GetQueue());
            return BridgeResult.OkJson(new { songs = queue });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("MusicQueueFailed", ex);
        }
    }

    // 歌库维护

    /// <summary>
    /// 切换收藏，返回新的 IsLike。
    /// </summary>
    /// <param name="songIdJson">JSON 数字字符串形式的歌曲 Id。</param>
    /// <returns>桥接 JSON：成功为 <c>{ isLike }</c>，失败为错误码 <c>MusicLikeFailed</c>。</returns>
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
            return BridgeResult.FailJsonFromException("MusicLikeFailed", ex);
        }
    }

    /// <summary>
    /// 从歌库删除（若删的是当前歌会先停播）。
    /// </summary>
    /// <param name="songIdJson">JSON 数字字符串形式的歌曲 Id。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicDeleteSong(string songIdJson) => InvokeMusicAsync(
        _session => _session.DeleteSongAsync(BridgeJson.Deserialize<int>(songIdJson)));

    /// <summary>
    /// 从歌库批量删除（左侧菜单右键「清空本分类」）。
    /// </summary>
    /// <param name="songIdsJson">JSON 数字数组字符串形式的歌曲 Id 列表；空数组直接回当前快照。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicDeleteSongs(string songIdsJson) => InvokeMusicAsync(
        _session => _session.DeleteSongsAsync(BridgeJson.Deserialize<int[]>(songIdsJson) ?? []));

    /// <summary>
    /// 导入本地音频文件（多选），返回新增歌曲与逐文件错误。
    /// </summary>
    /// <param name="pathsJson">JSON 字符串数组形式的本地音频绝对路径列表；空数组回 <c>InvalidOptions</c>。</param>
    /// <returns>桥接 JSON：成功为 <c>{ added, errors }</c>，失败为错误码 <c>ImportFailed</c>。</returns>
    public async Task<string> MusicImportLocal(string pathsJson)
    {
        try
        {
            string[]? paths = BridgeJson.Deserialize<string[]>(pathsJson);
            if (paths is null || paths.Length == 0)
            {
                return BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.music.errors.noImportableFiles");
            }

            (List<Music_Info> added, List<string> errors) = await UiAsync(
                () => GetOrCreateMusicSession().ImportLocalAsync(paths));
            return BridgeResult.OkJson(new { added, errors });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("ImportFailed", ex);
        }
    }

    /// <summary>
    /// 保存歌词（页面手动粘贴 LRC；保存当前歌时桌面歌词立即生效）。参数：<c>{ songId, lyric }</c>。
    /// </summary>
    /// <param name="optionsJson">参数 JSON：<c>{ songId, lyric }</c>；<c>songId</c> 不能为 0（负数 = 本地曲库歌曲），<c>lyric</c> 为 LRC 全文或空串。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicSetLyric(string optionsJson) => InvokeMusicAsync(session =>
    {
        MusicSetLyricOptions? options = BridgeJson.Deserialize<MusicSetLyricOptions>(optionsJson);

        // 🔴 只判 0（未提供 / 无效），**不能判 &lt;= 0**：本地曲库歌曲的 Id 恒为负数
        // （见 MusicPlayerSession 的合成 Id 约定），把负数挡掉就等于"本地音乐永远加不了歌词"。
        if (options is null || options.SongId == 0)
        {
            throw new HostMessageException("pages.music.errors.invalidParams");
        }

        return session.SetLyricAsync(options.SongId, options.Lyric ?? string.Empty);
    });

    /// <summary>
    /// 设置 / 更换 / 移除封面。参数：<c>{ songId, coverUrl?, coverPath? }</c>。
    /// </summary>
    /// <param name="optionsJson">参数 JSON：<c>{ songId, coverUrl?, coverPath? }</c>；两者都空 = 移除封面。</param>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicSetCover(string optionsJson) => InvokeMusicAsync(session =>
    {
        MusicSetCoverOptions? options = BridgeJson.Deserialize<MusicSetCoverOptions>(optionsJson);

        // 与 MusicSetLyric 同口径：只判 0（本地曲库歌曲的 Id 恒为负）
        if (options is null || options.SongId == 0)
        {
            throw new HostMessageException("pages.music.errors.invalidParams");
        }

        return session.SetCoverAsync(options.SongId, options.CoverUrl, options.CoverPath);
    });

    // 云音乐（添加歌曲地址）

    /// <summary>
    /// 添加一个音频地址到歌库（下载后入库）。参数：<c>{ url, name?, author?, lyricUrl?, coverUrl? }</c>。
    /// </summary>
    /// <param name="optionsJson">参数 JSON：<c>{ url, name?, author?, lyricUrl?, coverUrl? }</c>；<c>url</c> 为必填的 http/https 地址。</param>
    /// <returns>桥接 JSON：成功为 <c>{ song, lyricWarning* }</c>，失败为错误码 <c>AddByUrlFailed</c>。</returns>
    public async Task<string> MusicAddByUrl(string optionsJson)
    {
        try
        {
            MusicAddByUrlOptions? options = BridgeJson.Deserialize<MusicAddByUrlOptions>(optionsJson);
            if (options is null || string.IsNullOrWhiteSpace(options.Url))
            {
                return BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.music.errors.audioUrlRequired");
            }

            (Music_Info song, MusicWarning? lyricWarning) = await UiAsync(() =>
                GetOrCreateMusicSession().AddByUrlAsync(
                    options.Url.Trim(), options.Name, options.Author, options.LyricUrl, options.CoverUrl));
            return BridgeResult.OkJson(new
            {
                song,
                lyricWarningKey = lyricWarning?.MessageKey,
                lyricWarningParams = lyricWarning?.MessageParams,
                lyricWarning = lyricWarning?.Detail,
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("AddByUrlFailed", ex);
        }
    }

    // 云音乐（配置的搜索服务 → 搜索 → 下载直链入库 → 播放）

    /// <summary>
    /// 未配置云音乐接口时的统一提示（页面「去设置」引导与测试按钮共用同一句话）。
    /// </summary>
    private const string CloudNotConfiguredMessage =
        "Cloud music API is not configured yet. Go to Settings > Cloud Music to set it up and retry";

    /// <summary>
    /// 云音乐配置状态（页面据此决定显示搜索区还是"去设置"引导）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ configured, baseUrl }</c>；未配置时 <c>baseUrl</c> 为空串。</returns>
    public Task<string> MusicCloudStatus()
    {
        try
        {
            string? baseUrl = MusicCloudApi.ResolveBaseUrl();
            return Task.FromResult(BridgeResult.OkJson(new
            {
                configured = baseUrl is not null,
                baseUrl = baseUrl ?? string.Empty,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("CloudStatusFailed", ex));
        }
    }

    /// <summary>
    /// 按关键字搜索云音乐（分页）。参数：<c>{ keywords, page? }</c>。
    /// </summary>
    /// <param name="optionsJson">参数 JSON：<c>{ keywords, page? }</c>；<c>keywords</c> 去空白后不得为空，<c>page</c> 从 1 起。</param>
    /// <returns>桥接 JSON：成功为 <c>{ keywords, page, totalPages, perPage, count, songs }</c>，未配置回 <c>CloudNotConfigured</c>。</returns>
    /// <remarks>
    /// 每页条数由服务端固定（当前 10），不能调 —— 见 <see cref="MusicCloudApi"/> 的 remarks。
    /// 分页导航请以返回的 <c>totalPages</c> 为准。
    /// </remarks>
    public async Task<string> MusicCloudSearch(string optionsJson)
    {
        try
        {
            MusicCloudSearchOptions? options = BridgeJson.Deserialize<MusicCloudSearchOptions>(optionsJson);
            string keywords = options?.Keywords?.Trim() ?? string.Empty;
            if (keywords.Length == 0)
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.music.errors.keywordRequired");
            }

            if (MusicCloudApi.ResolveBaseUrl() is not { } baseUrl)
            {
                return BridgeResult.FailJson("CloudNotConfigured", string.Empty, "pages.host.errors.CloudNotConfigured");
            }

            using var api = new MusicCloudApi();
            CloudSearchPage result = await api.SearchAsync(baseUrl, keywords, options?.Page ?? 1);

            return BridgeResult.OkJson(new
            {
                keywords,
                page = result.Page,
                totalPages = result.TotalPages,
                perPage = result.PerPage,
                count = result.Count,
                songs = result.Songs,
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("CloudSearchFailed", ex);
        }
    }

    /// <summary>
    /// 播放（或加入待播）一首云歌曲 —— <b>只缓存到本地，不加入「本地音乐」列表</b>。
    /// 参数：<c>{ url, name, artist, lyric?, enqueue? }</c>。
    /// </summary>
    /// <param name="optionsJson">参数 JSON：<c>{ url, name, artist, lyric?, enqueue? }</c>；<c>url</c> 与 <c>name</c> 必填。</param>
    /// <returns>桥接 JSON：成功为 <c>{ song, state, fetched, inLibrary, lyricLoaded }</c>，失败为错误码 <c>CloudPlayFailed</c>。</returns>
    /// <remarks>
    /// <para>
    /// 🔴 <b>用户 2026-10-12 澄清的语义</b>：云歌曲点播**不该**顺带进本地音乐列表 ——
    /// 播放只把音频缓存到 <c>cache/songs</c>，只有显式「下载」
    /// （<see cref="MusicCloudDownload"/>）才写 <c>Music_Info</c>。
    /// 所以本方法**不插库**，返回的 <c>song</c> 是「仅缓存」的瞬态实体（<c>id &lt; 0</c>）。
    /// </para>
    /// <para>
    /// 🔴 与 NeteaseCloudMusicApi 那类接口不同，**这里的直链与歌词都由搜索结果一次给全**
    /// （<c>mp3Url</c> / <c>lrcText</c>），所以本方法不需要再问接口要一次地址 ——
    /// 前端把直链交过来即可。也因此本方法**不校验云音乐配置**：
    /// 重复点播走的是已缓存的文件，配置被清掉也不该影响它。
    /// </para>
    /// <para>
    /// 🔴 <b>重复点播不再重新下载</b>：先按「歌名 + 歌手」找已入库且文件仍在的行，
    /// 再找「仅缓存」的台账（同一首歌复用同一份缓存文件）—— 命中都是**零网络**。
    /// 不能按直链去重 —— 抓来的地址常带时效片段，同一首歌两次拿到的不一样。
    /// </para>
    /// </remarks>
    public async Task<string> MusicCloudPlay(string optionsJson)
    {
        try
        {
            MusicCloudSongOptions? options = BridgeJson.Deserialize<MusicCloudSongOptions>(optionsJson);
            if (options is null
                || string.IsNullOrWhiteSpace(options.Url)
                || string.IsNullOrWhiteSpace(options.Name))
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.music.errors.songInfoRequired");
            }

            string name = options.Name.Trim();
            string artist = options.Artist?.Trim() ?? string.Empty;
            string lyric = options.Lyric?.Trim() ?? string.Empty;

            CloudPlayOutcome outcome = await UiAsync(() =>
                GetOrCreateMusicSession().PlayCloudCachedAsync(
                    options.Url!.Trim(), name, artist, lyric, options.Enqueue, options.CoverUrl));

            return BridgeResult.OkJson(new
            {
                song = outcome.Song,
                state = outcome.State,
                fetched = outcome.Fetched,
                inLibrary = outcome.InLibrary,
                lyricLoaded = outcome.LyricLoaded,
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("CloudPlayFailed", ex);
        }
    }

    /// <summary>
    /// 把一首云歌曲**下载并加入本地歌库**（用户显式点「下载」）—— 从此出现在「本地音乐」里。
    /// 参数：<c>{ url, name, artist, lyric? }</c>（<c>enqueue</c> 忽略）。
    /// </summary>
    /// <param name="optionsJson">参数 JSON：<c>{ url, name, artist, lyric?, enqueue? }</c>；<c>enqueue</c> 被忽略，<c>url</c> 与 <c>name</c> 必填。</param>
    /// <returns>桥接 JSON：成功为 <c>{ song, added, downloaded, lyricLoaded }</c>，失败为错误码 <c>CloudDownloadFailed</c>。</returns>
    /// <remarks>
    /// <para>
    /// 与 <see cref="MusicCloudPlay"/> 的分工就是用户 2026-10-12 的要求：播放只缓存，这条才入库。
    /// </para>
    /// <para>
    /// 🔴 <b>不重复下载</b>：仅缓存播放过的歌文件已经在 <c>cache/songs</c> 里，直接复用插行；
    /// 已在歌库的则幂等返回（库里没歌词就顺手补上）。
    /// </para>
    /// </remarks>
    public async Task<string> MusicCloudDownload(string optionsJson)
    {
        try
        {
            MusicCloudSongOptions? options = BridgeJson.Deserialize<MusicCloudSongOptions>(optionsJson);
            if (options is null
                || string.IsNullOrWhiteSpace(options.Url)
                || string.IsNullOrWhiteSpace(options.Name))
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.music.errors.songInfoRequired");
            }

            string name = options.Name.Trim();
            string artist = options.Artist?.Trim() ?? string.Empty;
            string lyric = options.Lyric?.Trim() ?? string.Empty;

            (Music_Info song, bool added, bool downloaded) = await UiAsync(() =>
                GetOrCreateMusicSession().AddCloudToLibraryAsync(
                    options.Url!.Trim(), name, artist, lyric, options.CoverUrl));

            return BridgeResult.OkJson(new
            {
                song,
                added,
                downloaded,
                lyricLoaded = !string.IsNullOrEmpty(song.Lyric),
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("CloudDownloadFailed", ex);
        }
    }

    /// <summary>
    /// 云音乐「播放全部」：把一整页云歌曲加入**待播列表**并从第一首开始播。
    /// 参数：`[{ url, name, artist?, lyric? }, …]`（就是搜索结果的当前页）。
    /// </summary>
    /// <param name="songsJson">参数 JSON：云歌曲对象数组，元素形如 <c>{ url, name, artist?, lyric? }</c>；空数组回 <c>InvalidParams</c>。</param>
    /// <returns>桥接 JSON：成功为 <c>{ songs, queuedCount, skipped, failed, state }</c>，失败为错误码 <c>CloudPlayFailed</c>。</returns>
    /// <remarks>
    /// <para>
    /// 与 <see cref="MusicCloudPlay"/> 同一语义：未入库的歌**只缓存、不入库**
    /// —— 「播放全部」不该把整页歌塞进「本地音乐」。
    /// </para>
    /// <para>
    /// 🔴 <b>整批一次桥接调用</b>，不在前端循环：一页 10 首要下 10 个文件，
    /// 循环会让"下一次点播"和"上一个还没下完"打架；由宿主串行做完再回一个总结果。
    /// </para>
    /// <para>单条失败不打断整批（无直链记进 <c>skipped</c>、下载失败记进 <c>failed</c>）。</para>
    /// </remarks>
    public async Task<string> MusicCloudPlayAll(string songsJson)
    {
        try
        {
            List<CloudSongRequest> songs = BridgeJson.Deserialize<List<CloudSongRequest>>(songsJson) ?? [];
            if (songs.Count == 0)
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.music.errors.songListRequired");
            }

            CloudPlayAllOutcome outcome = await UiAsync(() =>
                GetOrCreateMusicSession().PlayCloudAllAsync(songs));

            return BridgeResult.OkJson(new
            {
                songs = outcome.Queued,
                queuedCount = outcome.Queued.Count,
                skipped = outcome.Skipped,
                failed = outcome.Failed,
                state = outcome.State,
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("CloudPlayFailed", ex);
        }
    }

    /// <summary>
    /// 探测云音乐接口连通性（设置页「测试连接」）。参数：<c>{ baseUrl? }</c>。
    /// </summary>
    /// <param name="optionsJson">参数 JSON：<c>{ baseUrl? }</c>；可为空串，此时测已保存的配置。</param>
    /// <returns>桥接 JSON：成功为探测结果 <c>{ ok, message, ... }</c>，异常时为错误码 <c>CloudTestFailed</c>。</returns>
    public async Task<string> MusicCloudTest(string optionsJson)
    {
        try
        {
            MusicCloudTestOptions? options =
                string.IsNullOrWhiteSpace(optionsJson) ? null : BridgeJson.Deserialize<MusicCloudTestOptions>(optionsJson);

            using var api = new MusicCloudApi();
            CloudProbe probe = await api.ProbeAsync(options?.BaseUrl);
            return BridgeResult.OkJson(probe);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("CloudTestFailed", ex);
        }
    }

    // 窗口与生命周期

    /// <summary>
    /// 显示/隐藏桌面歌词。
    /// </summary>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicToggleLyric() => InvokeMusic(_session => _session.ToggleLyric());

    /// <summary>
    /// 页面挂载：只同步状态（切页不影响播放，引擎与会话都是应用级单例）。
    /// </summary>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicPageMounted() => InvokeMusic(_session => _session.NotifyPageMounted());

    /// <summary>
    /// 页面卸载：保存播放状态（小窗口已下线，离开页面后的播放控制由灵动岛承载）。
    /// </summary>
    /// <returns>桥接 JSON：成功为 <c>{ saved: true }</c>，失败为错误码 <c>MusicUnmountFailed</c>。</returns>
    public async Task<string> MusicPageUnmounted()
    {
        try
        {
            await UiAsync(async () =>
            {
                MusicPlayerSession session = GetOrCreateMusicSession();
                await session.SaveStateAsync();
                return true;
            });
            return BridgeResult.OkJson(new { saved = true });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("MusicUnmountFailed", ex);
        }
    }

    /// <summary>
    /// 显式保存播放状态（页面在切歌/调音量后可节流调用）。
    /// </summary>
    /// <returns>桥接 JSON：成功为新播放快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    public Task<string> MusicSaveState() => InvokeMusicAsync(_session => _session.SaveStateSnapshotAsync());

    // 私有

    /// <summary>
    /// 在 UI 线程上同步执行一次会话操作，并把结果快照转成桥接 JSON。
    /// </summary>
    /// <param name="action">接收当前会话、返回新快照的同步操作。</param>
    /// <returns>BridgeResult JSON：成功为快照，失败为错误码 <c>MusicActionFailed</c>。</returns>
    private Task<string> InvokeMusic(Func<MusicPlayerSession, MusicSnapshot> action)
    {
        try
        {
            MusicSnapshot snapshot = _dispatcher.Invoke(() => action(GetOrCreateMusicSession()));
            return Task.FromResult(BridgeResult.OkJson(snapshot));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("MusicActionFailed", ex));
        }
    }

    /// <summary>
    /// 在 UI 线程上执行一次异步会话操作，并把结果快照转成桥接 JSON。
    /// </summary>
    /// <param name="action">接收当前会话、返回快照任务的异步操作。</param>
    /// <param name="errorCode">失败时回给前端的错误码，默认 <c>MusicActionFailed</c>。</param>
    /// <returns>BridgeResult JSON：成功为快照，失败为 <paramref name="errorCode"/> 对应的错误契约。</returns>
    private async Task<string> InvokeMusicAsync(Func<MusicPlayerSession, Task<MusicSnapshot>> action, string errorCode = "MusicActionFailed")
    {
        try
        {
            // 会话的播放方法是 async 的（内部查库），要在 UI 线程上把整个异步链跑完
            return await AwaitSnapshot(UiAsync(() => action(GetOrCreateMusicSession())), errorCode);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException(errorCode, ex);
        }
    }

    /// <summary>
    /// 在 UI 线程上跑异步链并解包：<c>InvokeAsync(async ...)</c> 返回的是
    /// <c>Task&lt;Task&lt;T&gt;&gt;</c>，不解包 <c>await</c> 拿到的是外层 Task（本文件前几版编译错误全都源于此）。
    /// </summary>
    /// <typeparam name="T">异步操作的结果类型。</typeparam>
    /// <param name="func">要在 UI 线程上执行的异步委托。</param>
    /// <returns>解包后的内层结果任务。</returns>
    private Task<T> UiAsync<T>(Func<Task<T>> func) =>
        _dispatcher.InvokeAsync(func).Task.Unwrap();

    /// <summary>
    /// 把会话快照任务转成 BridgeResult；故障（如"找不到本地音频文件"）转失败契约。
    /// </summary>
    /// <param name="task">会话返回的快照任务。</param>
    /// <param name="errorCode">失败时回给前端的错误码，默认 <c>MusicActionFailed</c>。</param>
    /// <returns>BridgeResult JSON：成功为快照，失败为 <paramref name="errorCode"/> 对应的错误契约。</returns>
    private static async Task<string> AwaitSnapshot(Task<MusicSnapshot> task, string errorCode = "MusicActionFailed")
    {
        try
        {
            return BridgeResult.OkJson(await task);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException(errorCode, ex);
        }
    }

    /// <summary>
    /// 会话状态变化时向页面推送 <c>music.state</c>。
    /// </summary>
    /// <param name="snapshot">变化后的播放快照。</param>
    private void OnMusicStateChanged(MusicSnapshot snapshot)
    {
        _eventHub.Publish(HostMessageNames.MusicState, snapshot);

        // 灵动岛「音乐播放」场景：快照每秒推一次，转发给岛管理器（失败静默）
        try
        {
            Yuandl.Services.Desktop.DynamicIsland.DynamicIslandManager.Current.UpdateMusic(
                new Yuandl.Services.Desktop.DynamicIsland.IslandMusicInfo(
                    snapshot.Active,
                    snapshot.Playing,
                    snapshot.PositionSeconds,
                    snapshot.TotalSeconds,
                    snapshot.SongName,
                    snapshot.Author,
                    snapshot.LyricLine,
                    snapshot.HasLyric,
                    snapshot.CoverImage));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 音乐快照转发失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 灵动岛等壳层入口拿音乐会话（岛内播放控制按钮）。
    /// </summary>
    /// <param name="dispatcher">UI 线程调度器。</param>
    /// <returns>进程内唯一的音乐会话；桥接尚未创建时返回 <see langword="null"/>（岛按钮此时点了也没东西可控制）。</returns>
    /// <remarks>
    /// 🔴 必须复用桥接创建的会话：岛的控制按钮和页面操作落在同一个引擎上；
    /// 桥接没起来时（理论上用户点不到岛按钮）返回 <see langword="null"/>，由调用方静默忽略。
    /// </remarks>
    internal static MusicPlayerSession? GetSharedMusicSession(Dispatcher dispatcher) =>
        Latest?.GetOrCreateMusicSession() ?? _musicSession;

    /// <summary>
    /// 歌库变化时向页面推送 <c>music.library</c>，提示重新拉取整库。
    /// </summary>
    private void OnMusicLibraryChanged() =>
        _eventHub.Publish(HostMessageNames.MusicLibrary, new { changed = true });
}

/// <summary>
/// <see cref="NativeBridge.MusicSetLyric"/> 的参数。
/// </summary>
internal sealed class MusicSetLyricOptions
{
    /// <summary>
    /// 歌曲 Id。
    /// </summary>
    public int SongId { get; set; }

    /// <summary>
    /// 歌词全文（LRC 或纯文本）。
    /// </summary>
    public string? Lyric { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.MusicSetCover"/> 的参数。
/// </summary>
internal sealed class MusicSetCoverOptions
{
    /// <summary>
    /// 歌曲 Id。
    /// </summary>
    public int SongId { get; set; }

    /// <summary>
    /// 封面图地址（http/https）；宿主下载进 <c>cache/covers</c>。
    /// </summary>
    public string? CoverUrl { get; set; }

    /// <summary>
    /// 本地图片绝对路径（用户从磁盘选的图）；优先于 <see cref="CoverUrl"/>。
    /// </summary>
    public string? CoverPath { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.MusicAddByUrl"/> 的参数。
/// </summary>
internal sealed class MusicAddByUrlOptions
{
    /// <summary>
    /// http/https 音频直链。
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// 歌名（可选，缺省取 URL 文件名）。
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// 歌手（可选）。
    /// </summary>
    public string? Author { get; set; }

    /// <summary>
    /// 歌词地址（可选；用户 2026-10-11 需求）—— http/https 歌词文件直链（.lrc/.txt），
    /// 添加时下载文本存 <c>Lyric</c> 列。
    /// </summary>
    public string? LyricUrl { get; set; }

    /// <summary>
    /// 封面图地址（可选；用户 2026-11-16 需求）—— http/https 图片直链，
    /// 添加时下载进 <c>cache/covers</c> 并记进 <c>PicUrl</c> / <c>LocalPicUrl</c>。
    /// </summary>
    public string? CoverUrl { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.MusicCloudSearch"/> 的参数。
/// </summary>
internal sealed class MusicCloudSearchOptions
{
    /// <summary>
    /// 搜索关键字（歌名 / 歌手 / 专辑均可）。
    /// </summary>
    public string? Keywords { get; set; }

    /// <summary>
    /// 页码（服务端从 1 起，且**必传**：漏了会回空响应）。缺省 1。
    /// </summary>
    public int? Page { get; set; }
}

/// <summary>
/// 云歌曲操作的参数 —— <see cref="NativeBridge.MusicCloudPlay"/> 与
/// <see cref="NativeBridge.MusicCloudDownload"/> **共用一份**（两个方法要的字段完全一样，
/// 拆成两个只有名字不同的类纯属重复）。
/// </summary>
/// <remarks>
/// <see cref="Enqueue"/> 只有播放用得到，下载会忽略它。
/// </remarks>
internal sealed class MusicCloudSongOptions
{
    /// <summary>
    /// http/https 音频直链 —— 就是搜索结果里的 <c>mp3Url</c>。
    /// （该接口不给歌曲 Id，直链与歌词随搜索结果一次给全。）
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// 歌曲名（缓存复用与去重的身份键之一，也是「本地音乐」里显示的歌名）。
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// 歌手（身份键之二）。
    /// </summary>
    public string? Artist { get; set; }

    /// <summary>
    /// 歌词全文（LRC，来自搜索结果的 <c>lrcText</c>）；为空则不写歌词。
    /// </summary>
    public string? Lyric { get; set; }

    /// <summary>
    /// 封面地址（来自搜索结果的 <c>coverUrl</c>）；为空则这首没有封面。
    /// </summary>
    /// <remarks>
    /// 宿主把它下载到 <c>cache/covers</c> 并记进 <c>PicUrl</c> / <c>LocalPicUrl</c> ——
    /// 只存远程地址的话，地址过期或离线时封面就没了。
    /// </remarks>
    public string? CoverUrl { get; set; }

    /// <summary>
    /// 只加入待播列表（true）还是直接开播（false，默认）。
    /// </summary>
    public bool Enqueue { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.MusicCloudTest"/> 的参数。
/// </summary>
internal sealed class MusicCloudTestOptions
{
    /// <summary>
    /// 设置页里**尚未保存**的地址；为空则测已保存的配置。
    /// </summary>
    public string? BaseUrl { get; set; }
}
