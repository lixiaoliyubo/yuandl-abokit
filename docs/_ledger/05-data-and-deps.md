# 数据依赖与依赖项审计

> 审计对象：旧工程 `E:/开发工具集/Yuandl.ToolsApp`（行为基线，只读）及其配套库
> `Yuandl.Entity` / `Yuandl.Common` / `Yuandl.Extensions` / `Yuandl.Updater`；
> 新工程 `E:/Yuandl.ToolsApp.Vue`（含 `Yuandl.Entity`、`Yuandl.Common`、`Yuandl.Extensions`、`Yuandl.DevTools` 宿主、`Yuandl.Web` 前端）。
>
> 本文只做只读清点，**不修改任何代码**。所有结论均附 `文件:行` 证据。
> **不含任何 API Key / 口令真实值**，仅登记键名与使用位置。

---

## 一、数据库依赖

### 1.0 结论先行：数据库落点存在两套互不相同的实现

| 实现 | 位置 | 目标库 | 是否被实际使用 |
|---|---|---|---|
| DI 版（应用真正用的） | `Yuandl.Extensions/ServiceExtensions/SqlSugarSetup.cs:16-42` | **MySQL / TiDB Cloud（远程）**，连接串硬编码 | ✅ 是。全部页面构造函数注入的 `ISqlSugarClient` 均来自这里（`ServiceCollectionExtension.cs:49`） |
| 静态遗留版 | `Yuandl.Extensions/SqlSugar/DbContext.cs:18-32` | **SQLite 本地 `mydatabase.db`** | ❌ 未使用。全仓搜 `DbContext` 只命中该文件自身，无任何调用点 |

> ⚠️ 关键差异：**旧工程运行期的业务数据实际落在远程 MySQL（TiDB Cloud）**，而新工程曾把「端口转发规则 / 数据库同步任务」改为落本地 SQLite `mydatabase.db`
> （`Yuandl.DevTools/Services/Network/PortProxyStore.cs:60-77`、`Services/DatabaseSync/DatabaseSyncTaskStore.cs:58-84`）——**已按 D2 决策改回远程库，与旧一致**。
> 新工程多处注释把旧落点描述为 `mydatabase.db`（例：`PortProxyStore.cs:12-19`），**与旧代码实际注入的 MySQL 客户端不符** —— 见 §四 风险 R1。
> `mydatabase.db` 文件确实存在于旧 `bin` 目录（新工程注释 `PortProxyEntity.cs:15-16` 声称其中有 `PortProxy` 表与数据），推测由**更早版本**的 `DbContext`/`DBSeed` 时代生成，当前代码已不再写它。

### 1.1 全部表与实体（旧 → 新）

表名来源：`[SugarTable("...")]` 优先，否则取类名（SqlSugar Attribute 模式）。
建表与否：`DBSeed.SeedAsync` 会对命名空间 == `Yuandl.Entity.Models` 的**全部类** 调 `InitTables`
（`Yuandl.Extensions/SqlSugar/DBSeed.cs:28-44`），**但该调用已被注释停用**
（`Yuandl.Extensions/HostedService/SeedDataHostedService.cs:33` 为 `//await DBSeed.SeedAsync(...)`）。
故当前代码路径下**只有剪贴板表在运行时被真正建表**（`ClipboardManagerPageViewModel.cs:197-198`）。

| 表名 | 实体文件（旧 `Yuandl.Entity/Models/`） | 旧工程是否真正建表 | 旧工程读写点（证据） | 新工程现状 | 备注 |
|---|---|---|---|---|---|
| `Bookmark_Info` | BookmarkInfo.cs:10（`BookmarkInfo`） | ❌ 当前代码从不建 | R：`BookmarkPageViewModel.cs:140`；W：`:215,260,363,367,601,679` | ✅ 已回归远程库（D2）（原前端改用 `localStorage`，`Yuandl.Web/src/views/BookmarkView.vue:50-63`） | 原标注见风险 R2（存储介质改变），已按 D2 消除 |
| `BookmarkCategory_Info` | BookmarkInfo.cs:51（`BookmarkCategoryInfo`） | ❌ | R：`BookmarkPageViewModel.cs:155,170`；W/D：`:175,575,658` | ✅ 已回归远程库（D2） | 层级分类 |
| `ChatMessage_Info` | ChatMessageInfo.cs:10 | ❌ | R：`ChatPageViewModel.cs:234,357`；W：`:227,309` | ✅ **已迁**（复用旧表，通用表桥接；README §6.53） | AI 聊天记录 |
| `ChatSession_Info` | ChatSessionInfo.cs:10 | ❌ | R：`ChatPageViewModel.cs:119`；W：`:173,264` | ✅ **已迁**（复用旧表，通用表桥接；README §6.53） | AI 会话 |
| `ClipboardHistory_Info` | ClipboardHistoryInfo.cs:10 | ✅ **唯一运行时建表**（`ClipboardManagerPageViewModel.cs:197-198`） | R：`:201`；W：`:170`；D：`:182,275,286` | ✅ 已回归远程库（D2）（原改前端 `localStorage`，`ClipboardManagerView.vue:40-49`） | 历史上限 200 条 |
| `DatabaseSync_Info` | DatabaseSyncInfo.cs:10 | ❌（旧库实测无此表） | R：`DatabaseSyncPageViewModel.cs:224`；W：`:286,337`；D：`:303` | ✅ 新有实体+Store+InitTables（`Yuandl.Entity/Models/DatabaseSyncInfo.cs:36`、`DatabaseSyncTaskStore.cs:84`） | 旧版「添加任务」必抛 no such table |
| `PortProxy` | PortProxyEntity.cs:11 | ❌（旧代码从不建；遗留 `mydatabase.db` 中疑似历史生成） | R：`PortProxyPageViewModel.cs:173,251`；W：`:132,181`；D：`:213` | ✅ 新有实体+Store+InitTables（`Yuandl.DevTools/.../PortProxyEntity.cs:48`、`PortProxyStore.cs:77`） | 列名逐项保留 |
| `NavigationCard` | NavigationCard.cs:11 | ❌ | R：`MainWindowViewModel.cs:242,277`、`HomePageViewModel.cs:123,146`；W：`:296`、`HomePageViewModel.cs:134`；D：`MainWindowViewModel.cs:280` | ❌ 未迁（导航改为 Vue Router） | 首页卡片 |
| `keywords_info` | keywords_info.cs:8 | ❌ | R：`KeywordManage.xaml.cs:29`、`VideoManagePage.xaml.cs:54,358`；W：`KeywordManage.xaml.cs:63`；D：`:71,85,92` | ❌ 未迁（随视频管理页） | 视频关键词 |
| `video_info` | video_info.cs:14 | ❌ | R：`VideoManagePage.xaml.cs:194,357`；W：`:448` | ❌ 未迁 | 视频信息 |
| `video_keywords` | video_keywords.cs:9 | ❌ | R：`VideoManagePage.xaml.cs:194,359`；W：`:491`；D：`:72` | ❌ 未迁 | 多对多关联 |
| `video_names` | video_names.cs:8 | ❌ | R：`VideoManagePage.xaml.cs:43,360`；W：`:495`；D：`:71` | ❌ 未迁 | 视频名映射 |
| `RdpConnection_Info` | RdpConnection_Info.cs:9 | ❌ | R：`RemoteDesktopPageViewModel.cs:143,215,291,431`；W：`:193,246,480`；D：`:387` | ✅ 已回归远程库（D2）（原改前端 `localStorage`，`RemoteDesktopView.vue:37-45`；密码沿用宿主侧加解密，旧版 DES 语义） | 密码落库（旧） |
| `RdpConnectionGroup_Info` | RdpConnection_Info.cs:62 | ❌ | R：`RemoteDesktopPageViewModel.cs:540`；W：`:570,605,669,693`；D：`:637` | ✅ 已回归远程库（D2）（原改前端 `localStorage`） | 分组 |
| `Music_Config` | Music_Config.cs:9 | ❌ | R：`MusicPageViewModel.cs:210`；W：`:823,827` | ✅ **已迁**（README §6.56）｜宿主 `MusicPlayerSession` 直连（`AppDatabase`），`SongPlay`/`SongPlayList` 为 `varchar(4000)` IsJson 列 | 播放配置 |
| `Music_Info` | Music_Info.cs:10 | ❌ | R：`MusicPageViewModel.cs:211`；W：`:797`；U：`:282`；D：`:303` | ✅ **已迁**（README §6.56）｜宿主 `MusicPlayerSession` 直连；**最小 DDL**（2026-10-11，`tools/migrate-music-lyric-ddl.py`）：`Lyric` `nvarchar(2000)` → `text`（歌词多来源，CHARACTER SET 紧跟类型在 NULL 之前）；🔴 `Id` 实为 `IsIdentity`，插入后须回读真实行 | 曲库 |
| `BarCode_Info` | BarCode_Info.cs:11 | ❌ | R：`QRCodePageViewModel.cs:186`；W：`:263,341`；D：`:203` | ✅ **已迁**（README §6.54）｜经通用表桥接读写；**最小 DDL**：`Content`/`LogoSource`/`PicUrl` → `text`、补 `BarcodeType varchar(50) NOT NULL DEFAULT 'CODE_128'`（`BarcodeType` 由字段改属性），16 → 17 列；`ImgSource` 只存相对路径 | 条码/二维码 |
| `Color_Info` | Color_Info.cs:8 | ❌ | R：`ColorPageViewModel.cs:201`；W：`:175`；D：`:86,171` | ✅ 已回归远程库（D2）（原改前端 `localStorage`，`ColorView.vue:45-54`） | 颜色收藏 |
| `CheckedItem` | CheckedItem.cs:11 | ❌ | R：`FileSearchPageViewModel.cs:302`；W：`:319` | ✅ 已回归远程库（D2）（原改前端 `localStorage`，`FileSearchView.vue:49-58`） | 文件搜索过滤目录 |
| `Keyboard_Info` | Keyboard_Info.cs:9 | ❌ | R：`MouseKeyPageViewModel.cs:408,434`；W：`:178,182,415,438`；D：`:200` | ❌ 未迁 | 快捷键 |
| `Mock_Acttion` | Mock_Acttion.cs:10 | ❌ | R：`MouseKeyPageViewModel.cs:447` | ❌ 未迁 | Mock 动作 |
| `Request_info` | HttpRequest_info.cs:11（`Request_info`） | ❌ | R：`ApiClientPageViewModel.cs:149`；W：`:496,500`；D：`:650,685` | ✅ **已迁**（README §6.50）｜D2 复用旧表 + **最小 DDL 加列**（23 列；`Url`/`Raw` 由 `varchar(255)` 扩为 `text NOT NULL`） | API 客户端请求 |
| `RequestGroup_info` | HttpRequest_info.cs:76（`RequestGroup_info`） | ❌ | R：`ApiClientPageViewModel.cs:148`；W：`:596,617`；D：`:649` | ✅ **已迁**（README §6.50）｜D2 复用旧表 + **最小 DDL 加列**（7 → 16 列；新增 `ParentId`/`NodeType`/`Sort`/`VarsJson`/`AuthJson`/`EnvJson`/`CookieJson`，全部可空或有默认值） | API 分组 |
| `DotNet_Version` | DotNet_Version.cs:10 | ❌ | R：`Yuandl.Extensions/Services/DotNetVersionManager.cs:92`；W：`:153,166` | ❌ 未迁 | .NET 版本缓存 |

**统计：`Yuandl.Entity.Models` 命名空间下共 24 个 DB 实体类（21 个文件，含 2 个文件各带 2 个类），对应 24 张表。**

**「实体存在但从未被建表」判定（关键）：**
- `DBSeed`（唯一会批量建表的代码）**被注释停用** → 24 张表中 **23 张从未被任何代码路径建表**。
- 唯一例外：`ClipboardHistory_Info`（`ClipboardManagerPageViewModel.cs:197` 运行期 `InitTables`）。
- 旧 `DbContext.CreateTableByEntity`（`DbContext.cs:251-281`）亦为**死代码**，无人调用。
- `DatabaseSyncService.CreateTable`（`DatabaseSyncService.cs:888-924`）只针对**用户选择的外部源/目标库**动态建表，**与本应用自身表无关**。
- 旁证：新工程类头注释明确记录「旧工程从未给 `DatabaseSyncInfo` 建过表，旧 `mydatabase.db` 里根本没有该表」（`Yuandl.Entity/Models/DatabaseSyncInfo.cs:21-28`、`PortProxyEntity.cs:15-16`）。

**「错位命名空间」异常实体（若启用 DBSeed 会被误建表）：**
- `HeaderParamsModel`（`Yuandl.Entity/VMModel/HeaderParamsModel.cs:6` `namespace Yuandl.Entity.Models;`）——它是个 `ObservableObject` 视图模型（被 `Request_info` 的 `[SugarColumn(IsJson=true)]` 列表引用，`HttpRequest_info.cs:42`），**却因命名空间命中而被 `DBSeed` 当作表实体**。属应登记的结构性隐患。
- `VideoInfo`（`Yuandl.Entity/VideoInfo.cs:7`，命名空间为根 `Yuandl.Entity`）——**纯内存模型，非 DB 实体**，故从未（也不应）建表。

### 1.2 功能 → 数据依赖映射

| 功能/页面（旧） | 需要的表或数据 | 读写 | 新工程是否已就绪 |
|---|---|---|---|
| 书签管理 `BookmarkPage` | `Bookmark_Info`、`BookmarkCategory_Info`（+ 导入 Edge/Chrome `places.sqlite`） | 读写 | ✅ 已就绪：前端曾用 `localStorage`（`BookmarkView.vue`），**已按 D2 改回远程库**，与旧一致 |
| AI 聊天 `ChatPage` | `ChatSession_Info`、`ChatMessage_Info` + AI HTTP API | 读写 | ✅ 已迁（README §6.53）：复旧表经通用表桥接读写，AI HTTP 在宿主侧（`ChatView.vue` + `ChatAiClient`） |
| 剪贴板管理 `ClipboardManagerPage` | `ClipboardHistory_Info`（唯一运行期建表） | 读写 | ✅ 已就绪：曾用 `localStorage`（`ClipboardManagerView.vue`），已按 D2 改回远程库 |
| 数据库同步 `DatabaseSyncPage` | `DatabaseSync_Info`（任务清单，落自身库） | 读写 | ✅ 已迁（实体+Store+桥，`DatabaseSyncTaskStore.cs`、`NativeBridge.DatabaseSync.cs`） |
| 端口转发 `PortProxyPage` | `PortProxy` | 读写 | ✅ 已迁（`PortProxyStore.cs`、`NativeBridge.PortProxy.cs`） |
| 首页导航 `HomePage` | `NavigationCard` | 读写 | ❌ 未迁（导航由 Vue Router 承担，`NavigationCard` 未搬） |
| 视频管理 `VideoManagePage` | `video_info`、`video_keywords`、`video_names`、`keywords_info` | 读写 | ❌ 未迁 |
| 远程桌面 `RemoteDesktopPage` | `RdpConnection_Info`、`RdpConnectionGroup_Info` | 读写 | ✅ 已就绪：曾用 `localStorage`（`RemoteDesktopView.vue`），已按 D2 改回远程库；密码沿用宿主侧加解密，不再用 base64 |
| 音乐播放 `MusicPage` | `Music_Config`、`Music_Info` | 读写 | ✅ 已迁（README §6.56）：宿主 `MusicPlayerSession` 直连；`Music_Info.Lyric` nvarchar(2000)→text（最小 DDL，歌词多来源） |
| 二维码/条码 `QRCodePage` | `BarCode_Info` | 读写 | ✅ 已迁（README §6.54）：复用旧表 + 最小 DDL（16 → 17 列），经通用表桥接读写 |
| 颜色调试 `ColorPage` | `Color_Info` | 读写 | ✅ 已就绪：曾用 `localStorage`（`ColorView.vue`），已按 D2 改回远程库 |
| 文件搜索 `FileSearchPage` | `CheckedItem`（过滤目录） | 读写 | ✅ 已就绪：曾用 `localStorage`（`FileSearchView.vue`），已按 D2 改回远程库 |
| 鼠标键盘 `MouseKeyPage` | `Keyboard_Info`、`Mock_Acttion` | 读写 | ❌ 未迁 |
| API 客户端 `ApiClientPage` | `Request_info`、`RequestGroup_info`（+`HeaderParamsModel` JSON） | 读写 | ✅ 已就绪（README §6.50）：沿用旧表，仅做最小 DDL 加列；`HeaderParamsModel` 已搬进 `Yuandl.Entity` |
| .NET 安装 `DotNetInstallPage` | `DotNet_Version` | 读写 | ❌ 未迁 |

### 1.3 实体可空性风险清单

规则：SqlSugar 对**未显式标 `IsNullable` 的列一律按 `NOT NULL` 建表**。
下列字段 C# 侧为 `T?` 却**未标 `IsNullable`**，一旦 CodeFirst 建表即 `NOT NULL`，写入 `null` 报 `SQLite Error 19 / NOT NULL constraint failed`：

| 实体.字段 | 类型 | 是否标 IsNullable（旧） | 风险 |
|---|---|---|---|
| `NavigationCard.Name` | `string?`（`NavigationCard.cs:16`） | ❌ 未标 | 建表 `NOT NULL`，`Name` 为空即报错 |
| `Music_Config.Volume` | `double?`（`Music_Config.cs:19`） | ❌ 未标 | 建表 `NOT NULL` |
| `DatabaseSyncInfo.LastSyncTime` | `DateTime?`（`DatabaseSyncInfo.cs:78`） | ❌ 未标 | 建表 `NOT NULL`（**新工程已修**，`Models/DatabaseSyncInfo.cs:106`） |
| `DatabaseSyncInfo.StartTime` | `TimeSpan?`（`DatabaseSyncInfo.cs:83`） | ❌ 未标 | 同上（**新工程已修**，`:113`） |
| `DatabaseSyncInfo.EndTime` | `TimeSpan?`（`DatabaseSyncInfo.cs:88`） | ❌ 未标 | 同上（**新工程已修**，`:120`） |

附：**非 `T?` 但同样未标 `IsNullable` 的引用类型字段**（同属此坑，量多，示例）：
`PortProxyEntity.Remark`（`PortProxyEntity.cs:40`，**新工程已修**为 `string?` + `IsNullable`，`Models/PortProxyEntity.cs:79-80`）、
`NavigationCard.Icon/Title/Description/KeyboardValue`、`keywords_info.Value`、`video_info.videoName/videoPath/...`、`BookmarkInfo.Name/Url` 等。

对照（**正确标注**，可作修复范式）：
- `DateEntityTkey.ModifyTime`（`RootTkey/DateEntityTkey.cs:36`）——`DateTime?` 且 `IsNullable=true`，建表为 NULL。✅
- `BarCode_Info.LogoSource`（`BarCode_Info.cs:63-64`）——`string?` + `IsNullable=true`。✅

**合计 5 处 `T?` 缺标注风险字段（其中 3 处已在 `DatabaseSyncInfo` 新实体修复）。**

### 1.4 库文件与连接串

| 项 | 值/位置 | 说明 |
|---|---|---|
| **运行期主连接（DI）** | `SqlSugarSetup.cs:16` `DataBaseType.MySql` + `Connection = "server=gateway01.ap-southeast-1.prod.aws.tidbcloud.com;Port=4000;Database=test;..."` | **硬编码的远程 TiDB Cloud 连接串（含账号/口令）**，`ConfigId="MainDb"`；见风险 R1 |
| 遗留 SQLite 连接 | `DbContext.cs:26` `Data Source=mydatabase.db;` | 相对路径，落在**进程当前工作目录**（旧 bin 输出目录）；**未被调用** |
| 新工程库文件 | `YUANDL_PORTPROXY_DB` / `YUANDL_DBSYNC_DB` 可覆盖，默认 `mydatabase.db`（`PortProxyStore.cs:40-65`、`DatabaseSyncTaskStore.cs:40-64`） | 相对**进程当前工作目录**；新库仅含 `PortProxy`、`DatabaseSync_Info` 两张表 |
| 库文件落点判定 | `Path.GetFullPath("mydatabase.db")` = 可执行文件工作目录 | 与旧 `DbContext` 语义一致（若启用） |

---

## 二、非数据库持久化

### 2.1 注册表

| 场景 | 位置 | 键路径 | 读写 |
|---|---|---|---|
| 启动项管理（Run 键） | `Yuandl.DevTools/Bridge/NativeBridge.cs:259-321`（新）；旧 `WinsOptimizer/WinStartup` | `...\CurrentVersion\Run`、`StartupApproved` | 读/写/删（新为 `Registry.CurrentUser`/`LocalMachine`） |
| 系统优化开关（约 40+ 项） | `WinsOptimizerPageViewModel.cs:632-866`（旧） / `Yuandl.DevTools/Services/Optimize/WinsOptimizerService.cs:83-99`（新） | 如 `Control Panel\International`、`...\Explorer\Advanced`、`SYSTEM\CurrentControlSet\...`、`SOFTWARE\Policies\...` | 读+写（**大量 `LocalMachine` 写，需管理员**） |
| 注册表扫描/删除 | `RegistryScanPageViewModel.cs:175-334`（旧） / `NativeBridge.cs:377-519`（新） | HKCU/HKLM/HKCR/HKU 全量遍历 | 读+删 |
| 注册表清理 | `Yuandl/Extensions/Services/RegistryCleanupService.cs`（旧，1364 行）/ `Yuandl.DevTools/Services/Cleanup/RegistryCleanupService.cs`（新，逐段搬运） | 多 | 读+删 |
| **打开 regedit 定位最后一个键** | `RegistryScanPageViewModel.cs:246-247`、`WinStartupPageViewModel.cs:337-338`、`JunkCleanerPageViewModel.cs:530-531`、`SoftManagePageViewModel.cs:307-308`（旧） / `NativeBridge.Cleanup.cs:484`（新） | `HKCU\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit` → `LastKey` | **写**（新已搬） |
| 卸载信息扫描 | `NativeBridge.cs:651-703`（新） | `...\Uninstall` / `WOW6432Node\...\Uninstall` | 读 |

### 2.2 配置文件

| 文件 | 旧工程 | 新工程 | 说明 |
|---|---|---|---|
| `appsettings.json` | ✅ `Yuandl.ToolsApp/appsettings.json`（含明文 API Key，见 §3.6）；csproj `Always` 复制（`Yuandl.ToolsApp.csproj:81-83`） | ❌ **无** | 新工程未落 AI Key 配置 |
| `nlog.config` | ✅ `Yuandl.ToolsApp/nlog.config`；`internalLogFile="logs/yuandl-nlog-wpf.txt"`；File target `logs/${shortdate}.log` / `logs/${shortdate}_error.log`（`:7,23,24`） | ❌ 无 | 新工程用 `startup-status.txt`（见下） |
| `App.config` | ✅ 空 `<configuration/>`（`Yuandl.ToolsApp/App.config`） | — | 无有效配置 |
| `Directory.Build.props` | ❌ 无（旧仓根仅 `.editorconfig` 抑制 `CS8618`） | ✅ `E:/Yuandl.ToolsApp.Vue/Directory.Build.props`（`LangVersion=latest`/`Nullable`/`ImplicitUsings`/`NeutralLanguage=zh-CN`/版本号等） | 新工程统一设置 |
| 启动诊断日志 | — | ✅ `startup-status.txt`，与 exe 同目录（`Yuandl.DevTools/Web/StartupDiagnostics.cs:20-21`） | 新工程唯一的日志落点 |

> 注：旧工程 `nlog.config` 引用的 `logs/` 目录在 `Yuandl.ToolsApp/logs/`（存在）。

### 2.3 文件目录 / AppData

| 落点 | 位置（证据） | 用途 |
|---|---|---|
| `%LOCALAPPDATA%\Microsoft\Edge\User Data\Default\Bookmarks` | `BookmarkPageViewModel.cs:445` | 导入 Edge 书签 |
| `%LOCALAPPDATA%\Google\Chrome\User Data\Default\Bookmarks` | `BookmarkPageViewModel.cs:483` | 导入 Chrome 书签 |
| `%APPDATA%`（Firefox profile） | `BookmarkPageViewModel.cs:517`；`places.sqlite` `:535` | 导入 Firefox 书签（直连 SQLite 只读） |
| `%LOCALAPPDATA%\...\IconCache.db` 等缓存 | `Yuandl.Extensions/Services/FileCleanupService.cs:119`；新 `FileCleanupService.cs:132` | 垃圾清理目标 |
| `%LOCALAPPDATA%\Yuandl.DevTools\WebView2` | `Yuandl.DevTools/Web/WebViewEnvironmentProvider.cs:59-62` | **新工程新增**：WebView2 用户数据目录 |
| `Desktop`（Keytool 输出） | `AndroidKeytoolPageViewModel.cs:80` | keystore 输出目录 |
| `AppContext.BaseDirectory\Assets\Data\{实体名}.tsv` | `DBSeed.cs:62,70` | 种子数据（因 DBSeed 停用而未生效） |
| 工作目录 `mydatabase.db` | `DbContext.cs:26`；新 Store 默认 | SQLite 库文件 |
| 前端本地存储 | 曾用 `localStorage`（`BookmarkView.vue:50,62`、`ClipboardManagerView.vue:40,49`、`ColorView.vue:45,54`、`FileSearchView.vue:49,58`、`RemoteDesktopView.vue:37,45`）；**已按 D2 改回远程库**（走宿主桥接 `hostApi.data.*` + `NativeBridge` 通用表方法） | 旧 SqlSugar 持久化曾一度被 `localStorage` 取代，现已回归远程库，与旧一致 |

### 2.4 新增依赖（待迁功能需要的）

| 待迁功能 | 需新增的持久化依赖 | 证据 |
|---|---|---|
| 书签 / 剪贴板 / 颜色 / 文件搜索过滤 / 远程桌面（新现有实现） | ✅ 无需再补依赖：已按 D2 回归远程库（走宿主桥接 + `NativeBridge` 通用表方法），落库、跨设备/跨窗口一致、无 5MB 上限随之一并恢复（原「当前仅 `localStorage`，属降级」的状态已消除） | §1.2、`BookmarkView.vue:5` 注释自述「用 localStorage 替代 SqlSugar」（历史） |
| 首页导航卡片 | 需 `NavigationCard` 实体/表 + 桥（当前无） | `MainWindowViewModel.cs:242-296` |
| 视频管理 / 音乐 / API 客户端 / 鼠标键盘 / 聊天 | 对应 6 张表的实体 + Store + 桥 | §1.2 |

---

## 三、依赖项审计

### 3.1 NuGet 逐项对账

**旧 `Yuandl.ToolsApp.csproj:47-62`（应用层包）：**

| 旧包 | 版本 | 用途（证据） | 新工程是否需要 | 新是否已有 | 判定理由 |
|---|---|---|---|---|---|
| `Autofac` | 8.0.0 | **代码未使用**（全仓仅 csproj 命中，`grep Autofac` 只匹配 csproj） | 否 | ❌ 无 | 死依赖，剔除 |
| `Hardcodet.NotifyIcon.Wpf` | 2.0.1 | WPF 托盘图标（`Controls/NotifyIcon.xaml.cs`） | 否 | ❌ 无 | 新用自研原生托盘 `Yuandl.DevTools/Interop/TrayIcon.cs` 替代 |
| `Microsoft.CodeAnalysis.CSharp` | 4.12.0 | JSON→C# 代码生成（`JsonToCSharpPageViewModel.cs`） | 视迁移方式 | ❌ 无 | 新侧 `JsonToCodeView` 用 JS/工具（`tools/oracle-json2code`）；若宿主侧需 Roslyn 再补 |
| `Microsoft.Extensions.Http` | 9.0.2 | `HttpClientFactory`（AI 提供商，`ServiceCollectionExtension.cs:116-139`） | ✅ 已用于 AI 聊天 | ✅ 有（宿主已含） | `ChatPage` 已迁（README §6.53） |
| `Microsoft.Web.WebView2` | 1.0.2903.40 | WebView2 承载 | ✅ **核心** | ✅ 有 `1.0.4258.31`（`Yuandl.DevTools.csproj:36`） | 版本更高，OK |
| `OpenCvSharp4` + `.Extensions` + `.runtime.win` + `.WpfExtensions` | 4.10.0.20241108 | 摄像头枚举/帧（二维码识别）+ 视频裁剪/人脸/截图处理（`VideoCropPage.xaml.cs:382,403`、`VideoManagePage.xaml.cs:424`） | ✅ 需要（已用于二维码/条形码；后续视频/截图复用） | ✅ 有 3 个（`OpenCvSharp4{,.Extensions,.runtime.win} 4.10.0.20241108`）；`.WpfExtensions` 未引入 | 已落地（README §6.54）；宿主改用 `System.Drawing`，不需要 `.WpfExtensions` |
| `PaddleOCRSharp` | 4.4.0.1 | 截图 OCR（`ScreenCutPageViewModel.cs:36,231,258-300`） | ✅ 待迁截图 OCR 时 | ❌ 无 | 待迁 |
| `System.Speech` | 8.0.0 | TTS（`SpeechHelper.cs:11`、`MainWindow.xaml.cs:117`） | ✅ 待迁 TTS/翻译时 | ❌ 无 | 待迁 |
| `System.Text.RegularExpressions` | 4.3.1 | 正则（`RegexMatchPage`） | 否 | ❌ 无 | 前端 JS `RegExp` 替代 |
| `XamlAnimatedGif` | 2.3.0 | WPF 播放 GIF | 否 | ❌ 无 | 前端/WebView 原生播放 GIF |
| `Yuandl.ThemeUI` | 2.0.7 | WPF 主题/图标 | 否 | ❌ 无 | 前端用 Element Plus 主题替代 |

**旧配套库包（`Yuandl.Extensions` / `Yuandl.Common` / `Yuandl.Entity`）：** 仅登记关键项与处置取向：

| 旧包 | 所在工程 | 新工程现状 | 判定 |
|---|---|---|---|
| `SqlSugarCore 5.1.4.217` | Entity / (新 Entity、DevTools) | ✅ 同版本（`Yuandl.Entity.csproj:18`、`Yuandl.DevTools.csproj:45`） | 保留（版本对齐） |
| `MQTTnet 4.3.7.1207` | Extensions / (新 Extensions) | ✅ 同版本（`Yuandl.Extensions.csproj:15`） | 保留 |
| `Newtonsoft.Json 13.0.3` | Common / (新 Common) | ✅ 同版本（`Yuandl.Common.csproj:15`） | 保留（JSON 字面量一致） |
| `System.IO.Ports 8.0.0` | Common / (新 DevTools) | ✅ 同版本（`Yuandl.DevTools.csproj:38`） | 保留（串口调试） |
| `System.Text.Encoding.CodePages 8.0.0` | — （旧工程靠 `Encoding.GetEncoding` 直接拿到 GBK 系） | ✅ 新增（`Yuandl.DevTools.csproj`） | **新引入**：.NET Core 起非 Unicode 代码页不再内置，API 客户端要按 `Content-Type` 里的 `charset=gb2312/gbk` 解码响应正文，必须先 `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` |
| `MySqlBackup.NET.MySqlConnector 2.7.1` | Extensions | ❌ 新无 | 数据库同步「SqlSugar 优先备份」依赖；缺失时回落命令行（`MySqlBackupProvider.cs:136-139`） |
| `NAudio 2.2.1` | Extensions | ❌ 新无 | 录音/音频（随音乐/录音页待迁） |
| `ZXing.Net`(+Bindings) | Extensions/Entity | ✅ 有 `ZXing.Net 0.16.9` + `ZXing.Net.Bindings.Windows.Compatibility 0.16.12` | 二维码/条码（已落地，README §6.54；**版本必须与旧工程、预言机三者一致**） |
| `NAudio`/`HPSocket.Net` | Extensions/Common | ❌ 新无 | Socket 调试（新 `NativeBridge.Socket.cs` 用 BCL？需复核） |
| `Cronos` / `CronExpressionDescriptor` | Extensions | ❌ 新无 | Cron 解析（新 `CronParserView` 用 npm `cron-parser`/`cronstrue` 替代） |
| `YamlDotNet 16.1.3` | Extensions | ❌ 新无 | YAML（新 `JsonYamlView` 用 npm `js-yaml` 替代） |
| `HtmlAgilityPack` / `Microsoft.PowerShell.SDK` / `Tavily` / `Google.Protobuf` / `WindowsContracts...StartupTaskContract` / `System.ServiceProcess.ServiceController` / `Microsoft.Extensions.*`（Hosting/Caching/Memory）/ `NLog` 系列 / `System.Management` / `System.Runtime.Caching` / `Microsoft.IO.RecyclableMemoryStream` / `System.IO.Abstractions` / `System.ComponentModel.Composition` / `Microsoft.Xaml.Behaviors.Wpf` / `CommunityToolkit.*` / `System.Private.Uri` | Extensions/Common/Entity | ❌ 新无 | 多随 WPF 表现层消失；`System.Management`（启动项/进程）、`NLog`（日志）若功能待迁需再补 |
| ~~`System.Drawing.Common`~~ | Extensions | ✅ 有 `8.0.10`（`Yuandl.DevTools.csproj`） | **已落地**：二维码/条形码出图与像素比对，见 README §6.54 |

**NuGet「缺失」汇总（待迁功能所需、当前新工程未引入）**：`PaddleOCRSharp`、`System.Speech`、`NAudio`、`MySqlBackup.NET`、`System.Management`、`NLog` 系列 —— **至少 6 类缺口**（多数随对应页面迁移再补）。
**已落地**（原缺口，现已引入）：`ZXing.Net 0.16.9` + `ZXing.Net.Bindings.Windows.Compatibility 0.16.12`、`System.Drawing.Common 8.0.10`、`OpenCvSharp4{,.Extensions,.runtime.win} 4.10.0.20241108`（二维码/条形码，README §6.54）、`Microsoft.Extensions.Http`（AI 聊天，README §6.53）。

### 3.2 npm 依赖（`E:/Yuandl.ToolsApp.Vue/Yuandl.Web/package.json`）

**dependencies：**

| 包 | 版本 | 用途 | 体积影响 |
|---|---|---|---|
| `vue` | ^3.5.43 | 框架核心 | 中（~34KB gzip） |
| `vue-router` | ^5.4.0 | 路由 | 小 |
| `pinia` | ^4.0.3 | 状态管理 | 小 |
| `element-plus` | ^2.14.7 | UI 组件库（**重量级**） | **大**：整库很大，含大量组件/样式；未按需引入则首屏显著增大 |
| `@element-plus/icons-vue` | ^2.3.2 | 图标 | 中 |
| `cron-parser` | ^5.10.2 | Cron 解析 | 小 |
| `cronstrue` | ^3.31.0 | Cron 描述（含多语言） | 中 |
| `sql-formatter` | ^15.9.0 | SQL 格式化 | 中 |
| `js-yaml` | ^4.3.2 | YAML 解析 | 小 |

**devDependencies：** `@types/js-yaml ^4.0.9`、`@types/node ^26.6.4`、`@vitejs/plugin-vue ^6.0.9`、`sass ^1.105.1`、`typescript ^5.9.3`、`vite ^8.3.4`、`vue-tsc ^3.3.12`。

**实测体积：** `Yuandl.Web/dist` = **11 MB**；`Yuandl.Web/node_modules` = **218 MB**（构建期，不进包）。
体积主因：`element-plus`（整库）+ 其 font/样式；`cronstrue` 多语言资源。

> 备选：`npm` 侧无 `segment`/字体包；前端图标全部来自 `@element-plus/icons-vue`。

### 3.3 外部 CLI 与二进制

从 `Process.Start` / `ProcessStartInfo` / `FileName=` 提取的**全部被 shell 出去的命令**：

| 命令 | 参数形态 | 旧工程位置 | 新工程 |
|---|---|---|---|
| `explorer.exe` | `/select,"<path>"`、`shell:RecycleBinFolder`、无参打开 | `VideoManagePage.xaml.cs:102`、`MusicPageViewModel.cs:308`、`WinStartupPageViewModel.cs:367,420`、`FileSearchPageViewModel.cs:525`、`JunkCleanerPageViewModel.cs:498,513`、`Yuandl.Extensions/Helpers/WinToolHelper.cs:55,431` | ✅ `NativeBridge.cs:92,127`、`NativeBridge.Cleanup.cs:506`、`WinsOptimizerService.cs:415`、`NativeBridge.PortManager.cs:151` |
| `calc.exe` | 无参 | `SerialPortPage.xaml.cs:601`、`WinToolHelper.cs:62` | ❌ |
| `regedit` | 无参（先写 `...\Applets\Regedit\LastKey`） | `JunkCleanerPageViewModel.cs:532`、`WinStartupPageViewModel.cs:339`、`RegistryScanPageViewModel.cs:248`、`SoftManagePageViewModel.cs:309` | ✅ `NativeBridge.Cleanup.cs:485` |
| `cmd.exe` | `/c <cmd>` 等 | `TextReplacePageViewModel.cs:516,539`、`WinToolHelper.cs:260,293,443,474`、`ProcessHelper.cs:102` | ✅ `NativeBridge.cs:678`、`WinsOptimizerService.cs:474`、`PortManagerService.cs:163` |
| `powershell.exe` | 脚本 | `WinToolHelper.cs:145` | ❌（需复核） |
| `ffmpeg.exe` | `-i "<file>"` …；**路径硬编码 `D:\Program Files\ffmpeg-master-latest-win64-gpl\bin\ffmpeg.exe`** | `VideoCropPage.xaml.cs:118,125,176`、`Yuandl.Extensions/Common/VideoClipping.cs:10,38` | ❌ 未迁 |
| `adb` / `adb.exe` | `devices`、`start-server` 等；路径 `D:\Android\android-sdk\platform-tools\adb.exe` 或环境变量 | `AvdCommandService.cs:167-188`、`DeviceInfoService.cs:487-544`、`ApkService.cs:54`、`EnvironmentConfig.cs:44,98-131` | ❌ 未迁 |
| `sdkmanager.bat` | emulator/avd 命令 | `AvdCommandService.cs:22` | ❌ |
| `scrcpy.exe` | `-s <deviceId>`；工作目录取 adb 目录或当前目录 | `AdbToolPageViewModel.cs:331,335` | ❌ |
| `keytool(.exe)` | `-genkeypair ...`（Android 签名） | `AndroidKeytoolPageViewModel.cs:124,139,168,219` | ✅ 新有 `AndroidKeytoolView` + `tools/verify-android-keytool.mjs`（需复核实际调用） |
| `cmdkey.exe` | `/generic:... /user:... /pass:...` | `RemoteDesktopPageViewModel.cs:309` | ✅ `NativeBridge.cs:604` |
| `mstsc.exe` | `/v:<host>` | `RemoteDesktopPageViewModel.cs:335` | ✅ `NativeBridge.cs:624` |
| `netstat` | `-ano`（进程端口） | `Yuandl.Extensions/Services/PortManagerService.cs:333` | ✅ `Yuandl.DevTools/Services/Network/PortManagerService.cs` |
| `where` | 定位数据库备份 CLI | `DatabaseBackupHelper.cs:118` | ✅ `DatabaseBackupHelper.cs:116` |
| `ping.exe` | `-n/-w` | `Yuandl.Extensions/Helpers/PingHelper.cs:88` | ✅ `NativeBridge.cs:160` |
| `shutdown` | `/r /t 0` | `WinsOptimizerPageViewModel.cs:390` | ✅ `WinsOptimizerService.cs:430` |
| `ps` | 进程枚举（adb 辅助） | `DeviceInfoService.cs:489` | ❌ |
| `msiexec.exe` | Node-MSIX 安装 | `NodeJsEnvService.cs:114` | ❌ |
| `handle.exe` | 句柄探测 | `Yuandl.Common/Helper/UpdateHerper.cs:309` | ❌（更新器） |
| `tools\aapt.exe` | `dump badging "<apk>"` | `Yuandl.Extensions/AdbTool/ApkService.cs:300` | ❌ 新工程无 `tools/aapt.exe` |

**本地资产核对：**

| 资产 | 是否被引用 | 新工程是否已有 |
|---|---|---|
| `E:/开发工具集/ffmpeg.exe`（64 MB） | ❌ **未被当前代码引用**（代码用的是硬编码 `D:\Program Files\...\ffmpeg.exe`） | ❌ 无 |
| `E:/开发工具集/scrcpy/`（scrcpy.exe + 依赖 DLL） | ✅ 间接引用（`AdbToolPageViewModel.cs:331,335` 从 adb 目录/当前目录启动 `scrcpy.exe`） | ❌ 无 |
| `E:/开发工具集/lib`（`FFmpeg.NET.dll`、`ScreenRecorderLib.dll`） | ✅ 旧 csproj 直接程序集引用（`Yuandl.ToolsApp.csproj:39-44`） | ⚠️ **`ScreenRecorderLib.dll` 已复制进新工程 `lib/`**（§6.65）；`FFmpeg.NET.dll` 仍未复制（FFConverter 改用 ffmpeg CLI，见 §6.62） |
| `E:/开发工具集/Yuandl.ToolsApp/tools/aapt.exe` | ✅ 引用（`ApkService.cs:300`） | ❌ 无 |

### 3.4 本地库与静态资产

| 资产 | 旧路径 | 引用点 | 新工程 |
|---|---|---|---|
| `FFmpeg.NET.dll` | `E:/开发工具集/lib/` | `Yuandl.ToolsApp.csproj:39-41`（`<Reference>`）；`FFConverterPageViewModel.cs:2-7`、`MediaFileInfo.cs:2-3` | ❌ 无 |
| `ScreenRecorderLib.dll` | `E:/开发工具集/lib/` | `Yuandl.ToolsApp.csproj:42-44`；`RecorderWindow.xaml.cs:2,516`、`RecorderPageViewModel.cs:3` | ✅ **已复制 → `E:/Yuandl.ToolsApp.Vue/lib/`**（994,816 字节、托管 x64、sha256 `2c4ef5e0…e22227`）；新 csproj 已 `<Reference>` + `PlatformTarget=x64`（README §6.65） |
| `ffmpeg.exe` | `E:/开发工具集/`（根） | 代码中**未引用**（硬编码 D 盘路径） | ❌ 无 |
| `scrcpy/` | `E:/开发工具集/scrcpy/` | `AdbToolPageViewModel.cs:331,335` | ❌ 无 |
| `tools/aapt.exe` | 旧输出目录 | `ApkService.cs:300` | ❌ 无 |
| 图标字体 | 未见 `.ttf` 实体；`TranslatePage.xaml:30` 引用外部程序集 `/STranslate.Style;component/Fonts/#iconfont`；其余图标来自 `Yuandl.ThemeUI` 与系统 `Segoe MDL2 Assets` | — | 新工程改用 `@element-plus/icons-vue` + `Yuandl.DevTools/Resources/app.ico`（`Yuandl.DevTools.csproj:12,50`）；**无自带 ttf** |

### 3.5 执行级别（提权）差异影响清单

| 项 | 旧 | 新 |
|---|---|---|
| 清单 | `Yuandl.ToolsApp/app.manifest:19` `requireAdministrator` | `Yuandl.DevTools/app.manifest` `asInvoker`（阶段 0，注释明确「接入原生能力时改回 requireAdministrator」） |

**因降权（管理员→普通用户）会失效/受限的具体功能（逐条给出功能名 + 旧代码位置）：**

| # | 功能 | 旧代码位置 | 降权后表现 |
|---|---|---|---|
| 1 | 系统优化——改 `HKLM` 项（约 30+ 处，如宿主名/休眠/系统还原/Lanman/EnableLUA/SecurityHealthService 等） | `WinsOptimizerPageViewModel.cs:632,633,634,739,741,762,765,783,784,788,789,800,801,804,810,814,817,824,830,832` | 写 `LocalMachine` 通常被拒（返回 false/抛差异），设置项失效或静默失败 |
| 2 | 系统优化——重启计算机 | `WinsOptimizerPageViewModel.cs:390`（`Process.Start("shutdown","/r /t 0")`） | `shutdown /r` 权限不足，失败 |
| 3 | 注册表扫描页——删除 `HKLM/HKCR/HKU` 值/子键 | `RegistryScanPageViewModel.cs:175-334`（写 `Registry.ClassesRoot/Users` 等） | 删除受保护键失败 |
| 4 | 注册表清理服务（1364 行，遍历并删除各根键） | `Yuandl.Extensions/Services/RegistryCleanupService.cs` | 部分根键不可写 |
| 5 | 启动项管理——写 `HKLM\...\Run`（AllUsers 启动项） | `WinStartupPageViewModel.cs` 相关（新 `NativeBridge.cs:274`） | `HKLM\Run` 写被拒 |
| 6 | 软件管理/垃圾清理——卸载程序、删除受保护路径、写 `regedit LastKey`(HKCU 尚可) | `AppUninstaller.cs:122-146`、`JunkCleanerPageViewModel.cs:513,530`、`SoftManagePageViewModel.cs:284,307` | 卸载/删除系统目录项失败 |
| 7 | 系统工具——打开 hosts、`System32` 工具、`sc`/服务控制 | `SystemToolPageViewModel.cs:33,86`、`System.ServiceProcess.ServiceController` 相关 | 编辑 hosts/控制服务需提权 |
| 8 | 端口转发——监听 `0.0.0.0:<1024 的端口>` | `Yuandl.Extensions/Services/PortForwardingService.cs:41`（`TcpListener(IPAddress.Any, port)`） | 绑定特权端口（<1024）会 `Access Denied`（高端口不受影响） |
| 9 | 环境部署——`Add-AppxPackage`/写 `Program Files`/`Path`（machine 级） | `FrontEnvDevPageViewModel.cs:235-236`、`NodeJsEnvService.cs:112-165`、`AvdInstallService.cs` | 写 machine Path/Program Files 失败 |
| 10 | 文件/注册表清理需要删除系统级缓存与 `ServiceProfiles` 目录 | `FileCleanupService.cs:212-214`（`Windows\ServiceProfiles\...`） | 删除被拒 |

> 说明：纯用户态、高权限端口、HKCU 写入等**不受影响**；受影响集中在 **HKLM/受保护目录/系统服务/特权端口** 类操作。

### 3.6 敏感信息与配置落点

| 键名 | 谁在用（文件:行） | 值 | 新工程是否已有落点 |
|---|---|---|---|
| `AiApiKeys:GiteeAI` | `appsettings.json:3`；读取 `ServiceCollectionExtension.cs:124`（`GetApiKey("GiteeAI")`） | **不登记**（明文） | ❌ 无 `appsettings.json` |
| `AiApiKeys:AliyunAI` | `appsettings.json:4`；`ServiceCollectionExtension.cs:130` | **不登记** | ❌ 无 |
| `AiApiKeys:Siliconflow` | `appsettings.json:5`；`ServiceCollectionExtension.cs:137` | **不登记** | ❌ 无 |
| （`DeepSeek` HttpClient 无 Key） | `ServiceCollectionExtension.cs:116-120` | — | ❌ 无 |

> 读取逻辑：`ServiceCollectionExtension.GetApiKey()`（`:163-181`）运行时读 `AppDomain.BaseDirectory/appsettings.json` 的 `AiApiKeys` 段。
> **另有硬编码敏感信息**：`SqlSugarSetup.cs:16` 的 TiDB MySQL 连接串**明文含账号与口令**（见风险 R1），此为源码内泄露，优先级高于 appsettings。

**其他配置落点：** `nlog.config` 日志 → `logs/${shortdate}.log` / `logs/${shortdate}_error.log`（`nlog.config:23-24`）；新工程仅 `startup-status.txt`（`StartupDiagnostics.cs:20`）。图标字体无自带 ttf（见 §3.4）。

---

## 四、审计结论：缺失项与风险项

| # | 缺失/风险 | 影响面 | 建议处置 | 严重度 |
|---|---|---|---|---|
| R1 | **旧工程真实落点是硬编码远程 TiDB MySQL，而非新工程认定的本地 `mydatabase.db`**（`SqlSugarSetup.cs:16` vs `DbContext.cs:26` 死代码；`DbContext` 无任何调用点） | 全部数据功能；新工程 SQLite 方案与旧「行为基线」**介质不一致**，且源码内泄露 DB 口令 | 先确认旧版发布物实际落点；作为「已知差异」登记；轮换/移除硬编码口令 | 🔴 高 |
| R2 | **旧工程从未给自身表建表**（`DBSeed` 被注释 `SeedDataHostedService.cs:33`；仅 `ClipboardHistory_Info` 运行期建表） | 旧版多数页面依赖**手工/历史遗留的表**；新库重建后若沿用旧实体将暴露 `NOT NULL` 坑 | 新工程按需逐表 `InitTables`，并统一补齐 `IsNullable`（已在 DatabaseSync/PortProxy 落地） | 🔴 高 |
| R3 | **可空性缺标注**：`NavigationCard.Name`、`Music_Config.Volume`、`DatabaseSyncInfo.{LastSyncTime,StartTime,EndTime}`（+ 大量引用类型字段） | 新库 CodeFirst 建表后写 null 报 `NOT NULL constraint failed` | 迁移对应实体时**逐个补 `IsNullable=true`**（参照 PortProxy/DatabaseSync 已修范式） | 🟠 中 |
| R4 | ~~**存储介质降级**：书签/剪贴板/颜色/文件搜索过滤/远程桌面 由 SqlSugar 表改为前端 `localStorage`~~ → ✅ **已消除**：按 **D2 决策**回归远程库，与旧完全一致 | 原影响面：数据容量（~5MB）、跨窗口/跨设备一致性、密码保护（RDP 曾改 base64） | ✅ **已闭环（D2）**：5 页改走宿主桥接落远程库；RDP 密码沿用宿主侧加解密，不再用 base64 | ✅ 已消除 |
| R5 | **提权降级（requireAdministrator→asInvoker）**：§3.5 列表 10 类功能中，凡写 `HKLM`/受保护目录/系统服务/特权端口者失效 | 系统优化、注册表清理、启动项(AllUsers)、系统工具、环境部署、部分端口转发 | 发布形态改回 `requireAdministrator`，或对需提权子功能做按需 UAC 提升（`ElevationHelper.cs`） | 🟠 中 |
| R6 | **NuGet 缺口**：PaddleOCRSharp、System.Speech、NAudio、MySqlBackup.NET、System.Management、NLog 系列等未引入（`ZXing.Net`×2、`System.Drawing.Common`、`OpenCvSharp4`×3、`Microsoft.Extensions.Http` 已随二维码/AI 聊天落地） | 截图/OCR/TTS/录音等**待迁页面** | 随各页面迁移逐项补包；日志建议尽早引入 NLog 或等效 | 🟠 中 |
| R7 | **外部二进制/本地资产缺失**：`ffmpeg.exe`(D 盘硬编码路径)、`scrcpy/`、`lib/FFmpeg.NET.dll`、`tools/aapt.exe` 新工程均无。（~~`lib/ScreenRecorderLib.dll`~~ **已核实在位并已复制**，见 §3.3/§3.4） | 视频转换/裁剪、Android 设备/APK、scrcpy 投屏 | 迁移前统一资产目录与解析策略（勿再硬编码 D 盘） | 🟠 中 |
| R8 | **敏感信息**：`appsettings.json` 三枚明文 AI Key + 源码硬编码 DB 口令；新工程无对应落点 | 安全；AI 聊天页待迁时无 Key 来源 | 用环境变量/用户机密替代；新工程补配置落点（键名沿用，值不入库/不入仓） | 🟠 中 |
| R9 | **错位命名空间** `HeaderParamsModel`（`VMModel` 目录却在 `Yuandl.Entity.Models` 命名空间） | 若有人重启用 DBSeed，会**误建 `HeaderParamsModel` 表** | 迁移时移出 `Models` 命名空间 | 🟢 低 |
| R10 | **死代码/死依赖**：`Autofac` 包未使用；`DbContext` 类整段无调用；`E:/开发工具集/ffmpeg.exe` 未被引用 | 维护噪音 | 新工程不迁入即可 | 🟢 低 |

---

### 附：证据索引（关键文件）

- 建表/连接：`Yuandl.Extensions/ServiceExtensions/SqlSugarSetup.cs`、`SqlSugar/DbContext.cs`、`SqlSugar/DBSeed.cs`、`HostedService/SeedDataHostedService.cs`
- 实体：`Yuandl.Entity/Models/*.cs`、`RootTkey/DateEntityTkey.cs`、`VMModel/HeaderParamsModel.cs`
- 新落点：`Yuandl.DevTools/Services/Network/PortProxyStore.cs`、`Services/DatabaseSync/DatabaseSyncTaskStore.cs`、`Yuandl.Entity/Models/{PortProxyEntity,DatabaseSyncInfo}.cs`
- 配置/清单：`Yuandl.ToolsApp/{appsettings.json,nlog.config,app.manifest,Yuandl.ToolsApp.csproj}`、`Yuandl.DevTools/{app.manifest,Yuandl.DevTools.csproj}`、`Directory.Build.props`
- 前端：`Yuandl.Web/package.json`、`src/views/*.vue`、`src/api/host.ts`
