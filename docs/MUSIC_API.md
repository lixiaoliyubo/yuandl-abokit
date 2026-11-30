# 在线音乐播放器接口说明

本文描述阿波工具箱「音乐播放器」的两层接口：

1. **云音乐搜索服务 HTTP 接口** —— 由用户自建、播放器主动调用的外部服务；
2. **前端 ↔ 宿主桥接接口** —— 页面通过 `hostApi.native.*` 调用宿主能力。

阅读对象：想自建云音乐搜索服务、或想了解播放器接口契约的开发者。普通使用只需在「设置 → 云音乐」填一个地址，见 [配置说明](./CONFIGURATION.md)。

---

## 一、云音乐搜索服务 HTTP 接口

播放器内置一个云音乐搜索客户端（`MusicCloudApi`），对接**用户自建**的搜索服务。播放器不内置任何第三方音乐接口，也不代理任何公共音乐服务——你需要自己提供一个符合下面契约的 HTTP 服务，例如 `http://localhost:5050`。

### 1.1 搜索端点

```
GET {base}/api/search?keyword={关键字}&page={页码}
```

| 参数 | 必填 | 说明 |
| :-- | :-- | :-- |
| `keyword` | 是 | 歌名 / 歌手 / 专辑关键字;服务端按自身逻辑匹配 |
| `page` | 是 | 页码，从 **1** 起。**漏传会返回 400 + 空 body** |

- 关键字需做 URL 编码（宿主用 `Uri.EscapeDataString`）。
- `base` 是设置里填写的**根地址**，不含路径。播放器会自动补 `http://` 前缀、去掉尾部斜杠；若误贴了整条搜索地址，会截掉 `/api/search…` 部分只留根地址。
- 仅支持 `http` / `https`，其它协议视为未配置。
- 其它参数（`perPage` / `limit` / `pageSize` / `type` 等）服务端会忽略，**每页条数由服务端固定为 10，不可配**。

### 1.2 成功响应

HTTP 200，`Content-Type: application/json`：

```json
{
  "keyword": "周杰伦",
  "page": 1,
  "totalPages": 12,
  "perPage": 10,
  "count": 10,
  "songs": [
    {
      "title": "七里香",
      "artist": "周杰伦",
      "album": "七里香",
      "coverUrl": "https://example.com/cover.jpg",
      "mp3Url": "https://example.com/audio.mp3",
      "quarkUrl": "https://example.com/detail",
      "songUrl": "https://example.com/song/page",
      "lrcText": "[00:00.00]七里香\n[00:03.00]词：方文山"
    }
  ]
}
```

**歌曲对象字段**（播放器逐个读取，大小写敏感）：

| 字段 | 类型 | 播放器用途 |
| :-- | :-- | :-- |
| `title` | string | 歌名。**为空的行会被丢弃** |
| `artist` | string | 歌手;缺失显示「未知歌手」 |
| `album` | string | 专辑;可为空串 |
| `coverUrl` | string | 封面地址;播放器下载到 `cache/covers` |
| `mp3Url` | string | **音频直链**。为空表示该条不可播，界面禁用播放按钮 |
| `lrcText` | string | LRC 歌词全文;可为空串 |
| `songUrl` | string | 来源页地址，仅作记录（映射为客户端的 `PageUrl`） |
| `quarkUrl` | string | 服务端可返回的附加字段，播放器不消费 |

> **重要契约**：这个接口**不提供歌曲 Id，也不提供时长**。音频直链（`mp3Url`）和歌词（`lrcText`）随搜索结果**一次给全**。因此点播时播放器是把**直链本身**交给宿主下载，而不是像 `NeteaseCloudMusicApi` 那类方案回传 Id 再换一次地址。

**分页字段**：

| 字段 | 说明 |
| :-- | :-- |
| `page` | 服务端回显的当前页;缺省时取请求页码 |
| `totalPages` | 总页数，**分页导航以它为准**;播放器保证至少为 1 |
| `perPage` | 每页条数;缺省时取本页实际条数 |
| `count` | 本页实际条数;缺省时取列表长度 |

数字字段既接受 JSON 数字，也接受数字字符串。`songs` 必须是数组——返回 `null` 或其它类型会被判为「接口结构变了」并报错，而不是当成空列表。

### 1.3 错误响应与边界行为

| 情况 | 服务端行为 | 播放器处理 |
| :-- | :-- | :-- |
| 关键字为空 | `400` + `{"error":"keyword 不能为空"}` | 提取 `error` 作为提示;非空 2xx 不能只看状态码 |
| 漏传 `page` | `400` + 空 body | 报「响应为空」 |
| 越界页（如 page=99999） | `200` + `songs: []` + `totalPages` 被压成 `1` | 分页导航**不能只靠 totalPages 判边界**，否则「下一页」点出去回不来 |
| 非 JSON 响应 | 任意 | 报「响应不是 JSON」 |
| 超时 | — | 宿主侧 **45 秒**超时（刻意低于前端 60 秒，让具体错误有机会显示） |
| 地址不可达 | — | 报连接失败 |

错误 body 会依次尝试读取 `error` / `message` / `msg` 字段；都不是 JSON 时截取前 120 字符作为提示。

### 1.4 连通性探测

设置页「测试连接」会发起一次真实搜索：

```
GET {base}/api/search?keyword=test&page=1
```

用于同时验证「地址可达」和「协议对得上」。结果包含是否连通、往返耗时（毫秒）、命中条数（命中 0 条也算接口可用）。

### 1.5 服务实现要点小结

- 只需实现一个 `GET /api/search` 端点；
- `keyword` 与 `page` 都必须处理，`page` 尤其不能忽略；
- 每条结果至少给 `title` 与 `mp3Url`，最好同时给 `artist` / `coverUrl` / `lrcText`；
- 直链建议带合理有效期，播放器会对已缓存歌曲做「歌名 + 歌手」去重，不按直链去重（直链常含时效片段）；
- 服务与播放器可部署在同一台机器（如 `localhost:5050`），也可在内网其它主机。

---

## 二、前端 ↔ 宿主桥接接口

页面通过 `hostApi.native.<方法>` 调用宿主。所有方法返回统一的 `BridgeResult` JSON：

```json
{ "ok": true, "data": { "songs": [] } }
```

（`data` 结构随方法而异，上例仅为示意。）

失败时：

```json
{ "ok": false, "code": "CloudNotConfigured", "message": "...", "messageKey": "pages.host.errors.CloudNotConfigured", "messageParams": null }
```

- `ok`：业务是否成功，前端只判这个字段；
- `code`：机器可读错误码；
- `message`：英文兜底文本（界面文案正式来源是 `messageKey`）;
- `messageKey` / `messageParams`：前端按当前语言渲染的词条键与占位符。
- 参数多为一个 JSON 字符串（桥接层反序列化），如下文标 `optionsJson`。

### 2.1 状态与歌库

| 方法 | 参数 | 成功 `data` | 说明 |
| :-- | :-- | :-- | :-- |
| `MusicState()` | — | 播放快照 | 页面挂载时对齐界面 |
| `MusicLibrary()` | — | `{ songs }` | 整库查询 |
| `MusicQueue()` | — | `{ songs }` | 待播列表 |
| `MusicSaveState()` | — | 播放快照 | 显式保存播放状态 |
| `MusicPageMounted()` | — | 播放快照 | 页面挂载，不影响播放 |
| `MusicPageUnmounted()` | — | `{ saved: true }` | 页面卸载，保存状态 |

### 2.2 播放控制

| 方法 | 参数 | 说明 |
| :-- | :-- | :-- |
| `MusicPlayOrStop(songIdJson)` | 歌曲 Id（JSON 数字字符串） | 在播就停，否则开播 |
| `MusicTogglePlay()` | — | 继续 / 暂停 |
| `MusicPrevious()` / `MusicNext()` | — | 上一首 / 下一首 |
| `MusicSeek(secondsJson)` | 秒数（JSON 数字字符串） | 跳转进度，超出曲长由播放器钳制 |
| `MusicSetVolume(volumeJson)` | 0~1（JSON 数字字符串） | 设置音量，越界钳制 |
| `MusicToggleMute()` | — | 静音 / 还原 |
| `MusicCycleMode()` | — | 播放模式循环切换 |
| `MusicToggleLyric()` | — | 显示 / 隐藏桌面歌词 |

以上方法成功时 `data` 均为新的播放快照（失败码 `MusicActionFailed`）。

### 2.3 队列与歌库维护

| 方法 | 参数 | 成功 `data` |
| :-- | :-- | :-- |
| `MusicPlayAll(songIdsJson)` | Id 数组字符串 | 播放快照 |
| `MusicEnqueue(songIdJson)` | 歌曲 Id | 播放快照 |
| `MusicRemoveFromQueue(songIdJson)` | 歌曲 Id | 播放快照 |
| `MusicToggleLike(songIdJson)` | 歌曲 Id | `{ isLike }` |
| `MusicDeleteSong(songIdJson)` | 歌曲 Id | 播放快照（删的是当前歌会先停播） |
| `MusicDeleteSongs(songIdsJson)` | Id 数组字符串 | 播放快照 |
| `MusicImportLocal(pathsJson)` | 本地音频绝对路径数组字符串 | `{ added, errors }` |
| `MusicSetLyric(optionsJson)` | `{ songId, lyric }` | 播放快照 |
| `MusicSetCover(optionsJson)` | `{ songId, coverUrl?, coverPath? }` | 播放快照 |

> `songId` 为 0 视为无效；本地曲库歌曲 Id 为**负数**，不要写成 `<= 0` 校验。`coverPath`（本地图片）优先于 `coverUrl`。

### 2.4 云音乐方法

| 方法 | 参数（`optionsJson`） | 成功 `data` | 失败码 |
| :-- | :-- | :-- | :-- |
| `MusicCloudStatus()` | — | `{ configured, baseUrl }` | `CloudStatusFailed` |
| `MusicCloudSearch(optionsJson)` | `{ keywords, page? }` | `{ keywords, page, totalPages, perPage, count, songs }` | `CloudSearchFailed` / `CloudNotConfigured` / `InvalidParams` |
| `MusicCloudPlay(optionsJson)` | `{ url, name, artist?, lyric?, coverUrl?, enqueue? }` | `{ song, state, fetched, inLibrary, lyricLoaded }` | `CloudPlayFailed` |
| `MusicCloudDownload(optionsJson)` | `{ url, name, artist?, lyric?, coverUrl? }` | `{ song, added, downloaded, lyricLoaded }` | `CloudDownloadFailed` |
| `MusicCloudPlayAll(songsJson)` | `[{ url, name, artist?, lyric? }, …]` | `{ songs, queuedCount, skipped, failed, state }` | `CloudPlayFailed` |
| `MusicCloudTest(optionsJson)` | `{ baseUrl? }` | `CloudProbe`（见下） | `CloudTestFailed` |
| `MusicAddByUrl(optionsJson)` | `{ url, name?, author?, lyricUrl?, coverUrl? }` | `{ song, lyricWarningKey?, lyricWarningParams?, lyricWarning? }` | `AddByUrlFailed` |

**`MusicCloudPlay` 与 `MusicCloudDownload` 的区别**：

- `MusicCloudPlay`：**只缓存不入库**。音频下载到 `cache/songs`，返回瞬态实体（`id < 0`），不出现在「本地音乐」列表。`enqueue=true` 时只加入待播列表。重复点播按「歌名 + 歌手」复用缓存，零网络。
- `MusicCloudDownload`：**下载并入库**。显式点「下载」时才写 `Music_Info`，此后出现在「本地音乐」。`enqueue` 被忽略；已入库则幂等返回。

`MusicCloudPlayAll` 把一整页歌曲**一次桥接调用**串行处理，避免前端循环下载时「下一次点播」与「上一个未下完」打架；单条无直链记入 `skipped`、下载失败记入 `failed`，不打断整批。

**`CloudProbe`（`MusicCloudTest` 成功 data）**：

```json
{
  "ok": true,
  "latencyMs": 230,
  "songCount": 10,
  "messageKey": null,
  "messageParams": null
}
```

失败时 `ok=false`，并带 `messageKey`（如 `pages.settings.cloud.err.badUrl`）与占位符参数。

### 2.5 宿主推送事件

宿主主动向页面推送：

| 事件名 | 载荷 | 触发时机 |
| :-- | :-- | :-- |
| `music.state` | 播放快照 | 播放状态变化 |
| `music.library` | `{ changed: true }` | 歌库变化，页面据此重拉整库 |

### 2.6 播放状态快照

`MusicState` / 各类播放方法返回的快照包含当前歌曲、队列、播放模式、音量、进度、是否播放等信息。页面卸载后播放不中断——引擎与会话是**应用级单例**，页面只是同一份状态的一个视图;下次进入页面按保存的状态恢复。

---

## 三、相关源码

| 内容 | 文件 |
| :-- | :-- |
| HTTP 搜索客户端与契约 | `src/Yuandl.Services.Desktop/Music/MusicCloudApi.cs` |
| 桥接方法定义 | `src/Yuandl.AboKit/Bridge/media/NativeBridge.Music.cs` |
| 播放会话 / 引擎 | `src/Yuandl.Services.Desktop/Music/MusicPlayerSession.cs`、`MusicPlayerEngine.cs` |
| 前端调用入口 | `Yuandl.Web/src/api/host.ts`（`music` 域） |
| 前端页面 | `Yuandl.Web/src/views/media/MusicView.vue` |
| 配置项 | `appsettings.json` 的 `Music:CloudApiBaseUrl`，见 [配置说明](./CONFIGURATION.md) |
