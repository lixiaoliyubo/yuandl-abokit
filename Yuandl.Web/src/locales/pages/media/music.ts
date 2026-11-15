/**
 * music 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 歌名 / 歌手 / 专辑 / 时长 / 路径是**数据**，不翻译；
 * - 原生文件对话框的 filter 用 `|` 分隔多个「描述|通配符」，而 `|` 是
 *   vue-i18n 的复数分隔符 → filter 拆成不含 `|` 的四条词条，
 *   由页面用 `join('|')` 拼回去（见 `textDiff.ts` / `scaffold.ts`）；
 * - 列表分隔符按 locale 分支（中文「、」/ 英文 ", "）；
 * - 宿主返回的错误消息是**数据**，不翻译（只有包裹它的固定话术翻译）。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  nowNone: "未在播放",
  nowNoLyric: "暂无歌词",
  nowPickHint: "从下方列表选一首开始播放",
  tipDesktopLyric: "桌面歌词",
  tipImportLocal: "导入本地音乐",
  menuAll: "全部歌曲",
  menuLike: "我喜欢",
  menuLocal: "本地音乐",
  menuDown: "下载列表",
  listCount: "{count} 首",
  playAll: "播放全部",
  listEmpty: "列表为空（右上角可导入本地音乐 / 添加歌曲地址）",
  colSong: "歌曲",
  colAuthor: "歌手",
  colDuration: "时长",
  colAlbum: "专辑",
  colActions: "操作",
  menuStop: "停止",
  menuPlay: "播放",
  menuEnqueue: "加入待播",
  menuUnlike: "取消喜欢",
  rowLike: "喜欢",
  menuEditLyric: "编辑歌词",
  menuAddLyric: "添加歌词",
  menuOpenFolder: "打开所在文件夹",
  cloudTitle: "云音乐",
  cloudSettings: "接口设置",
  cloudNotConfigured: "还没有配置云音乐 API 接口地址",
  cloudGuideTip1: "云音乐需要一个提供",
  cloudGuideTipCode: "/api/search?keyword=&page=",
  cloudGuideTip2: "的搜索服务，接口地址在「设置 → 云音乐」里填写。",
  cloudGoSettings: "前往设置",
  cloudSearchPlaceholder: "搜索歌曲 / 歌手 / 专辑，回车开始",
  cloudSearch: "搜索",
  cloudPrev: "上一页",
  cloudNext: "下一页",
  cloudPageCount: "本页 {count} 首",
  cloudNoDirect: "（{count} 首无直链）",
  cloudErrorHint: "检查「设置 → 云音乐」里的接口地址是否可用，或稍后重试。",
  unknownArtist: "未知歌手",
  tagNoDirect: "无直链",
  tagDownloaded: "已下载",
  queueTitle: "待播放列表",
  queueEmpty: "队列是空的：在列表里点 + 加入歌曲，或直接「播放全部」",
  dialogAddUrl: "添加歌曲地址",
  placeholderUrl: "音频直链，如 http://www.example.com/song.mp3",
  labelUrl: "地址",
  placeholderName: "歌名（可选，缺省取地址中的文件名）",
  placeholderAuthor: "歌手（可选）",
  placeholderLyricUrl: "歌词地址（可选，添加时自动下载，如 http://…/song.lrc）",
  btnCancel: "取消",
  btnAdd: "添加",
  btnSave: "保存",
  dialogLyric: "歌词 — {name}",
  lyricAlert:
    "支持带时间戳的 LRC（[01:23.45]歌词），保存后桌面歌词立即生效，并在音频同目录写一份同名 .lrc（第三方播放器可直接读取）",
  placeholderLyric: "粘贴 LRC 歌词…",
  modeListLoop: "列表循环",
  modeSingleLoop: "单曲循环",
  modeRandom: "随机循环",
  modeOrder: "顺序循环",
  errPlay: "播放失败：{msg}",
  errControl: "操作失败：{msg}",
  confirmDeleteBody: "确定从歌库删除这首歌曲？",
  confirmDeleteOk: "删除",
  menuCtxDeleteAll: "删除歌曲",
  confirmDeleteAllTitle: "删除全部歌曲",
  confirmDeleteAllBody:
    "将从歌库删除「{name}」中的 {count} 首歌曲，本地音频文件不会被删除。确定继续？",
  msgDeletedAll: "已删除 {count} 首",
  errOpenFolder: "打开文件夹失败",
  pickAudioTitle: "选择音频文件",
  filterAudioDesc: "音频文件 (*.mp3;*.wav;*.flac;*.m4a;*.aiff;*.wma)",
  filterAudioPattern: "*.mp3;*.wav;*.flac;*.m4a;*.aiff;*.wma",
  filterAllDesc: "所有文件 (*.*)",
  filterAllPattern: "*.*",
  msgImported: "已导入 {count} 首",
  errUrlRequired: "请填写音频地址",
  msgAdded: "已添加：{name}",
  cloudSubtitleNotConfigured: "未配置接口地址",
  cloudSubtitleIdle: "按关键字搜索在线歌曲 · 播放只缓存，下载才进本地音乐",
  cloudSubtitleSearched:
    "「{keyword}」共 {pages} 页 · 播放只缓存，下载才进本地音乐",
  cloudEmptySearching: "搜索中…",
  cloudEmptyNoMatch: "没有找到与「{keyword}」匹配的歌曲，换个关键字或翻页试试",
  cloudEmptyNoKeyword: "输入歌名 / 歌手 / 专辑关键字后回车，或点右侧「搜索」",
  menuInLibrary: "已在本地",
  menuDownload: "下载",
  warnKeywordRequired: "请先填写搜索关键字",
  infoLastPage: "已经是最后一页了",
  warnNoPlayableUrl: "这条结果没有可用的播放地址",
  msgEnqueued: "已加入待播：{name}",
  msgNowPlaying: "正在播放：{name}",
  msgCachedPlaying:
    "已缓存并开始播放：{name}（仅缓存，点「下载」才会加入本地音乐）",
  msgPlayingCacheOnly: "正在播放：{name}（仅缓存，点「下载」才会加入本地音乐）",
  infoNoLyric: "这首歌没取到歌词",
  infoAlreadyInLibrary: "「{title}」已经在本地音乐里了",
  msgDownloaded: "已下载并加入本地音乐：{name}",
  msgAddedReuse: "已加入本地音乐：{name}（复用了缓存文件，未重复下载）",
  infoNoLyricManual: "这首歌没取到歌词，可到本地音乐里手动添加",
  warnNoPlayableOnPage: "当前页没有可播放的歌曲",
  msgQueuedAll:
    "已加入播放列表：{count} 首（仅缓存，点「下载」才会进本地音乐）",
  msgQueuedAllSkipped: "；已跳过 {items}",
  missedNoDirect: "{count} 首无直链",
  missedFailed: "{count} 首下载失败",
  listSeparator: "、",
  msgLyricSaved: "歌词已保存",
  errors: {
    noImportableFiles: "没有可导入的文件",
    invalidParams: "参数不完整",
    audioUrlRequired: "请输入音频地址",
    keywordRequired: "请输入搜索关键字",
    songInfoRequired: "缺少歌曲信息（地址 / 名称）",
    songListRequired: "缺少歌曲列表",
    badAudioUrl: "请填写有效的 http/https 音频地址",
    songNotFound: "歌库里没有这首歌",
    playUrlRequired: "缺少播放地址",
    downloadUrlRequired: "缺少下载地址",
    downloadEmpty: "音频下载失败（地址无响应或内容为空）",
    notAudio: "该地址不是有效的音频文件（或编码不受支持）",
    localFileMissing:
      "找不到本地音频文件：{path}（可在音乐页用「添加歌曲地址」重新添加）",
    dbNotConfigured: "数据库未配置",
  },
  cloudErr: {
    connect: "无法连接云音乐接口（{detail}）",
    timeout: "云音乐接口请求超时",
    server: "云音乐接口报错：{detail}",
    httpStatus: "云音乐接口返回 HTTP {status}（{url}）",
    empty: "云音乐接口返回了空响应 —— 地址或参数可能不对（{url}）",
    notJson:
      "云音乐接口返回的不是 JSON —— 接口地址可能填错了（应指向搜索服务根地址，如 http://localhost:5050）：{url}",
    shape:
      "云音乐搜索接口返回的结构不认识（期望顶层 songs 数组）—— 地址可能填错了：{url}",
    songs:
      "云音乐搜索接口的 songs 字段不是数组（实际 {kind}）—— 服务端返回结构可能变了：{url}",
  },
  lyricErr: {
    badUrl:
      "歌词地址必须是有效的 http/https 链接；歌曲已添加，可稍后在行内「歌词」里手动粘贴",
    httpStatus:
      "歌词地址返回了 {status}；歌曲已添加，可稍后在行内「歌词」里手动粘贴",
    empty: "歌词地址没有返回内容；歌曲已添加，可稍后在行内「歌词」里手动粘贴",
    unknown:
      "歌词下载失败（{detail}）；歌曲已添加，可稍后在行内「歌词」里手动粘贴",
  },
} as const;

const en: PageMessages<typeof zh> = {
  nowNone: "Not playing",
  nowNoLyric: "No lyrics",
  nowPickHint: "Pick a song from the list below to start playing",
  tipDesktopLyric: "Desktop lyrics",
  tipImportLocal: "Import local music",
  menuAll: "All songs",
  menuLike: "Favorites",
  menuLocal: "Local music",
  menuDown: "Downloads",
  listCount: "{count}",
  playAll: "Play all",
  listEmpty:
    "The list is empty (use the buttons at the top right to import local music or add a song URL)",
  colSong: "Song",
  colAuthor: "Artist",
  colDuration: "Duration",
  colAlbum: "Album",
  colActions: "Actions",
  menuStop: "Stop",
  menuPlay: "Play",
  menuEnqueue: "Add to the queue",
  menuUnlike: "Remove from favorites",
  rowLike: "Add to favorites",
  menuEditLyric: "Edit the lyrics",
  menuAddLyric: "Add the lyrics",
  menuOpenFolder: "Show in the folder",
  cloudTitle: "Cloud music",
  cloudSettings: "API settings",
  cloudNotConfigured: "No cloud music API base URL has been configured yet",
  cloudGuideTip1: "Cloud music needs a search service that provides",
  cloudGuideTipCode: "/api/search?keyword=&page=",
  cloudGuideTip2: " — set its base URL under “Settings → Cloud music”.",
  cloudGoSettings: "Go to the settings",
  cloudSearchPlaceholder:
    "Search for a song / artist / album, press Enter to start",
  cloudSearch: "Search",
  cloudPrev: "Previous page",
  cloudNext: "Next page",
  cloudPageCount: "{count} on this page",
  cloudNoDirect: "({count} without a direct link)",
  cloudErrorHint:
    "Check whether the API base URL under “Settings → Cloud music” works, or try again later.",
  unknownArtist: "Unknown artist",
  tagNoDirect: "No direct link",
  tagDownloaded: "Downloaded",
  queueTitle: "Play queue",
  queueEmpty:
    "The queue is empty: click + in the list to add songs, or use “Play all”",
  dialogAddUrl: "Add a song URL",
  placeholderUrl: "Direct audio link, e.g. http://www.example.com/song.mp3",
  labelUrl: "URL",
  placeholderName: "Song name (optional, defaults to the file name in the URL)",
  placeholderAuthor: "Artist (optional)",
  placeholderLyricUrl:
    "Lyrics URL (optional, downloaded on add, e.g. http://…/song.lrc)",
  btnCancel: "Cancel",
  btnAdd: "Add",
  btnSave: "Save",
  dialogLyric: "Lyrics — {name}",
  lyricAlert:
    "Timestamped LRC is supported ([01:23.45]lyrics); saving also writes a same-named .lrc next to the audio file, which the desktop lyrics and third-party players read directly",
  placeholderLyric: "Paste the LRC lyrics…",
  modeListLoop: "List loop",
  modeSingleLoop: "Single loop",
  modeRandom: "Shuffle",
  modeOrder: "Order loop",
  errPlay: "Playback failed: {msg}",
  errControl: "Operation failed: {msg}",
  confirmDeleteBody: "Delete this song from the library?",
  confirmDeleteOk: "Delete",
  menuCtxDeleteAll: "Delete songs",
  confirmDeleteAllTitle: "Delete all songs",
  confirmDeleteAllBody:
    "This removes {count} song(s) in “{name}” from the library. The audio files on disk are not deleted. Continue?",
  msgDeletedAll: "Deleted {count} song(s)",
  errOpenFolder: "Failed to open the folder",
  pickAudioTitle: "Pick the audio files",
  filterAudioDesc: "Audio files (*.mp3;*.wav;*.flac;*.m4a;*.aiff;*.wma)",
  filterAudioPattern: "*.mp3;*.wav;*.flac;*.m4a;*.aiff;*.wma",
  filterAllDesc: "All files (*.*)",
  filterAllPattern: "*.*",
  msgImported: "Imported {count} song(s)",
  errUrlRequired: "Enter the audio URL",
  msgAdded: "Added: {name}",
  cloudSubtitleNotConfigured: "No API base URL configured",
  cloudSubtitleIdle:
    "Search for songs online by keyword · playing only caches, downloading adds to the local music",
  cloudSubtitleSearched:
    "“{keyword}” — {pages} page(s) · playing only caches, downloading adds to the local music",
  cloudEmptySearching: "Searching…",
  cloudEmptyNoMatch:
    "No song matches “{keyword}”, try another keyword or turn the page",
  cloudEmptyNoKeyword:
    "Type a song / artist / album keyword and press Enter, or click “Search” on the right",
  menuInLibrary: "Already local",
  menuDownload: "Download",
  warnKeywordRequired: "Enter a search keyword first",
  infoLastPage: "This is already the last page",
  warnNoPlayableUrl: "This result has no usable playback URL",
  msgEnqueued: "Added to the queue: {name}",
  msgNowPlaying: "Now playing: {name}",
  msgCachedPlaying:
    "Cached and started playing: {name} (cache only — click “Download” to add it to the local music)",
  msgPlayingCacheOnly:
    "Now playing: {name} (cache only — click “Download” to add it to the local music)",
  infoNoLyric: "No lyrics were found for this song",
  infoAlreadyInLibrary: "“{title}” is already in the local music",
  msgDownloaded: "Downloaded and added to the local music: {name}",
  msgAddedReuse:
    "Added to the local music: {name} (the cached file was reused, nothing was downloaded again)",
  infoNoLyricManual:
    "No lyrics were found for this song; you can add them manually in the local music",
  warnNoPlayableOnPage: "There is no playable song on this page",
  msgQueuedAll:
    "Added to the play queue: {count} song(s) (cache only — click “Download” to add them to the local music)",
  msgQueuedAllSkipped: "; skipped {items}",
  missedNoDirect: "{count} without a direct link",
  missedFailed: "{count} failed to download",
  listSeparator: ", ",
  msgLyricSaved: "The lyrics were saved",
  errors: {
    noImportableFiles: "There are no importable files",
    invalidParams: "The parameters are incomplete",
    audioUrlRequired: "Enter the audio URL",
    keywordRequired: "Enter a search keyword",
    songInfoRequired: "The song information is missing (URL / name)",
    songListRequired: "The song list is missing",
    badAudioUrl: "Enter a valid http/https audio URL",
    songNotFound: "This song is not in the library",
    playUrlRequired: "The playback URL is missing",
    downloadUrlRequired: "The download URL is missing",
    downloadEmpty: "The audio download failed (no response or empty content)",
    notAudio: "The URL is not a valid audio file (or its codec is unsupported)",
    localFileMissing:
      "The local audio file was not found: {path} (add it again with “Add song URL” on the music page)",
    dbNotConfigured: "The database is not configured",
  },
  cloudErr: {
    connect: "Unable to connect to the cloud music API ({detail})",
    timeout: "The cloud music API request timed out",
    server: "The cloud music API reported an error: {detail}",
    httpStatus: "The cloud music API returned HTTP {status} ({url})",
    empty:
      "The cloud music API returned an empty response — the URL or parameters may be wrong ({url})",
    notJson:
      "The cloud music API did not return JSON — the API URL may be wrong (it should point to the search service root, e.g. http://localhost:5050): {url}",
    shape:
      "Unrecognized response from the cloud music search API (expected a top-level songs array) — the URL may be wrong: {url}",
    songs:
      "The songs field of the cloud music search API is not an array (got {kind}) — the server response shape may have changed: {url}",
  },
  lyricErr: {
    badUrl:
      "The lyrics URL must be a valid http/https link; the song was added, you can paste the lyrics later in the row’s “Lyrics” dialog",
    httpStatus:
      "The lyrics URL returned {status}; the song was added, you can paste the lyrics later in the row’s “Lyrics” dialog",
    empty:
      "The lyrics URL returned no content; the song was added, you can paste the lyrics later in the row’s “Lyrics” dialog",
    unknown:
      "The lyrics download failed ({detail}); the song was added, you can paste the lyrics later in the row’s “Lyrics” dialog",
  },
};

export default { zh, en };

