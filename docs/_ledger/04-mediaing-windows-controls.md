# 04 · Mediaing 组页面 / 独立窗口 / 用户控件 需求立账

> 旧工程（行为基线，只读）：`E:/开发工具集/Yuandl.ToolsApp`
> 新工程（迁移目标）：`E:/Yuandl.ToolsApp.Vue`（宿主 `Yuandl.DevTools`(WPF) + `Yuandl.Web`(Vue3)，WebView2 承载）
> 本文档只做需求立账，不改任何代码。所有功能点均带 `文件:行`，控件引用点均经 grep 实测。

---

## 一、Mediaing 组未迁页面

### 1. Gif 录制（GifGatherPage）
- 旧路径：`Views/Pages/Mediaing/GifGatherPage.xaml`（43 行）+ `GifGatherPage.xaml.cs`（62 行）+ `ViewModels/Pages/Mediaing/GifGatherPageViewModel.cs`（294 行）
- 页面定位：把屏幕活动录成 GIF 动画。**页面本身只有一个 GIF 预览 + "录制鼠标"复选框 + 开始/停止按钮**；真正的录制交互发生在 `GifGatherExtension.CutOverlayOnEveryScreen` 生成的 `GifGatherWindow` 覆盖层上（配套控件 `GifGatherTools`）。页面是"入口 + 成品回显"。

#### 功能点清单
| # | 功能 | 触发点 | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 开始/停止录制（同按钮切换） | `StartRecordingCommand`（`CommandParameter="Out"`） | `GifGatherPage.xaml:27-40`；VM `OnStartRecording` `GifGatherPageViewModel.cs:84-138` | 参数 `"Out"` 实际未使用 |
| 2 | 按钮文案随状态切换（开始录制/停止录制） | `IsEnabledStart` DataTrigger | `GifGatherPage.xaml:31-37`；VM `:24-25` | 语义反直觉：`IsEnabledStart=True`→"开始录制" |
| 3 | 录制鼠标指针复选框 | `Model.IncludeCursor` | `GifGatherPage.xaml:26` | 透传给覆盖层 `RectangleProvider` |
| 4 | 录完 GIF 动画预览 | XamlAnimatedGif `AnimationBehavior.SourceUri` 绑定 `BaseImage` | `GifGatherPage.xaml:20-22`；VM `BaseImage` `:37-38` | 预览图为 `Stretch=None`，大图靠 ScrollViewer 滚动 |
| 5 | 全局热键触发录制 | `KeyboardMonitor.KeyboardPressed` | VM `:69-78`；注册于 `MainWindow.xaml.cs:61-62` | 只认 `Ctrl+NumPad7`/`Ctrl+NumPad8`，二者都执行同一命令 |
| 6 | 录制前最小化主窗口 | `App.Current.MainWindow.WindowState = Minimized` | VM `:95-96` | 固定 `Task.Delay(200)` 等待动画 |
| 7 | 多屏选区覆盖层 | `GifGatherExtension.CutOverlayOnEveryScreen` | VM `:101-137` | 每个屏幕生成一个 `GifGatherWindow` |
| 8 | 覆盖层按钮状态机（开始/暂停/继续/取消/完成） | `RecorderButtonClickEventArgs<GifGatherModel>` 回调 | VM `:103-133` | Start→快录；Pause→`resetEvent.Reset()`；Resume→`Set()`；Cancel/Finish→取消 CTS 并关覆盖层 |
| 9 | 快速录制（逐帧直接编码，低内存） | `ToRecordFaster(rect)` | VM `:145-190` | 实际被调用；帧率不保证（注释自述）；输出桌面 `{yyyy-MM-dd-HH-mm-ss}.gif` |
| 10 | 慢速录制（生产者/消费者，保证帧率，占大内存） | `ToRecordSlower(rect)` | VM `:197-276` | **死代码，无任何调用点** |
| 11 | 精确节流 Sleep（SpinWait 补偿） | `Sleep(int ms)` | VM `:279-292` | 减 16ms 后 Thread.Sleep + SpinWait |
| 12 | 输出文件命名/落盘 | `Environment.SpecialFolder.DesktopDirectory` | VM `:148-150`、`:201-203` | 硬编码桌面，无路径 UI |
| 13 | 卸载时取消录制 | `GifGatherPage_Unloaded` | `.xaml.cs:35-40` | 取消并 Dispose CTS |
| 14 | （死代码）轮询鼠标坐标/窗口矩形 | `timer1_Tick` | `.xaml.cs:42-59` | 已被注释掉（`:29-32`），Win32 `GetCursorPos`/`DwmGetWindowAttribute` 保留 |

#### 交互与状态
- UI 状态：`IsEnabledStart`（按钮/文案）、`BaseImage`（成品预览）。
- 运行状态：`cancellationTokenSource`（录制取消）、`resetEvent`（暂停/继续闸门）。
- 覆盖层通过回调 `(sender, RecorderButtonClickEventArgs<GifGatherModel>)` 与 VM 双向通信，`sender` 为 `GifGatherWindow`（用 `window.GetRegion()` 取录制矩形）。

#### 数据依赖
| 类型 | 具体 | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| 模型 | `GifGatherModel`（`Fps`、`IncludeCursor`、`SaveFilePath`、`StateTypeEnum`） | 录制参数 | `Yuandl.Entity` |
| 文件 | GIF 输出 | 录制成品 | 桌面 `{yyyy-MM-dd-HH-mm-ss}.gif` |
| 枚举 | `RecorderButtonTypeEnum`、`RecorderStateTypeEnum` | 覆盖层按钮语义 | `Yuandl.Entity.Enums` |

#### 外部依赖
- NuGet：`XamlAnimatedGif`（GIF 预览）、`Yuandl.ThemeUI`（ui 命名空间）。
- 自研扩展：`Yuandl.Extensions.AnimatedGif`（`AnimatedGifCreator`/`RectangleProvider`/`GifFrame`/`GifQuality`）、`Yuandl.Extensions.Events`、`Yuandl.Extensions.Keyboard`（`KeyboardMonitor`）、`Yuandl.Extensions.Windows`（DWM/光标 Win32）。
- 硬件：屏幕捕获（GDI/DWM）。

#### 实现要点与风险
- **业务分散**：录制区域选择、暂停/继续按钮在 `GifGatherWindow` 与 `GifGatherTools`；编码循环在 VM。
- 快/慢两套算法只保留快录生效，慢录为未接线代码，迁移时需二选一或都实现并显式开关。
- 帧率/DPI：快录依赖 `ToRecordFaster` 的 `1000/Model.Fps` 节流；多屏 DPI 换算在 `GifGatherWindow.GetRegion()`（`GifGatherWindow.xaml.cs:289-297`），`+2/-4` 有像素补偿。
- 热键硬编码，与主窗口 `Ctrl+NumPad9` 共存。

#### 未决问题
- 慢录（`ToRecordSlower`）是否要恢复并提供 UI 开关？
- 输出目录是否允许用户配置（现强制桌面）？
- FPS 是否要暴露为界面可调项（现仅有默认值）？

---

### 2. 音乐播放器（MusicPage）
- 旧路径：`Views/Pages/Mediaing/MusicPage.xaml`（368 行）+ `MusicPage.xaml.cs`（73 行）+ `ViewModels/Pages/Mediaing/MusicPageViewModel.cs`（876 行）
- 页面定位：本地音乐播放器 + 歌单管理（全部歌曲/我喜欢/本地音乐/下载列表）。**页面与一个独立悬浮窗 `MusicWindow` 共享同一个 `MusicPageViewModel`**；播放用的 `MediaElement` 位于 `MusicWindow` 内，而非页面本身。

#### 功能点清单
| # | 功能 | 触发点 | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 左侧菜单（全部/我喜欢/本地/下载） | `MenuItems` + `SelectionChanged`→`MenuChangedCommand` | `MusicPage.xaml:36-54`；VM `:174-201`、`:388-408` | 4 项 `MusicMenuInfo`，含 `PanelTypeEnum`/`Icon` |
| 2 | 菜单切换过滤列表 | `OnMenuChanged` | VM `:388-408` | All=全部；Like=IsLike；Local=LocalSongUrl 非空；Down=SongUrl+LocalSongUrl 都非空 |
| 3 | 歌曲列表（虚拟化） | `ListBox elListBox` | `MusicPage.xaml:80-88` | Pixel 滚动 + Recycling |
| 4 | 双击/点按切换播放 | `PlayToggleButtonCommand`（`PassEventArgsToCommand`） | `MusicPage.xaml:131-135`；VM `:425-445` | **仅 `args.ClickCount==2` 才响应**（单击无效） |
| 5 | 歌名跑马灯（悬停滚动） | `MouseEnter/MouseLeave` Storyboard | `MusicPage.xaml:108-130` | 依赖 `NegativeValueConverter` |
| 6 | 行内按钮：加入播放列表 | `ItemsButtonCommand` + Tag=`Add` | `MusicPage.xaml:151-158`；VM `:277-279` | 加入 `PlayAllItems`（不去重） |
| 7 | 行内按钮：喜欢/取消 | Tag=`Like` | `MusicPage.xaml:159-179`；VM `:280-283` | 写库 `Updateable(...).UpdateColumns(IsLike)` |
| 8 | 行内按钮：播放/暂停 | Tag=`Play` | `MusicPage.xaml:180-199`；VM `:284-298` | 图标由 `Status` 驱动 |
| 9 | 行内按钮：更多（占位） | Tag=`Right` | `MusicPage.xaml:200-211`；VM `:305-306` | **空实现** |
| 10 | 右键菜单：删除歌曲 | `ContextMenu` + Tag=`Delete` | `MusicPage.xaml:91`；VM `:299-304` | 同时从 Items/PlayAllItems/AllItems 移除并删库 |
| 11 | 右键菜单：打开所在文件夹 | Tag=`OpenFolder` | `MusicPage.xaml:92`；VM `:307-309` | `explorer.exe /select,<path>` |
| 12 | 播放全部 | `PlayAllButtonCommand` | `MusicPage.xaml:70`、`:318`；VM `:341-358` | 把当前 `Items` 灌入 `PlayAllItems` 后从第 1 首播放 |
| 13 | 添加音频文件 | `SelectFillesButtonCommand`（OpenFileDialog 多选） | `MusicPage.xaml:72-77`；VM `:748-803` | NAudio `AudioFileReader` 读时长；Id 用随机数 11111111–55555555；去重按(名+路径) |
| 14 | 底部播放控制条 | `PlayerControl` | `MusicPage.xaml:239` | 上一首/播放/下一首/模式/词 + 进度条 |
| 15 | 音量控件 | `VolumeControl` | `MusicPage.xaml:242` | 悬停弹 Popup 竖向滑块 |
| 16 | 右侧抽屉播放列表 | `ToggleButton` 动画展开 | `MusicPage.xaml:243-273`、`:279-366` | 点击背景收起 |
| 17 | 右侧列表删除按钮 | `DeleteButtonClickCommand` | `MusicPage.xaml:349-357`；VM `:320-335` | 从 `PlayAllItems` 移除 |
| 18 | 播放模式循环切换 | `PlayModeButtonCommand` | VM `:364-382`、`SetPlayModelStat` `:639-664` | 列表循环→单曲→随机→顺序 |
| 19 | 上一首 | `LastSongButtonCommand` | VM `:414-419` | 调 `NextSongPlay(id, isLast=true)` |
| 20 | 下一首 | `NextSongButtonCommand` | VM `:479-484` | 调 `NextSongPlay(id,false)` |
| 21 | 继续/暂停 | `PlayButButtonCommand` | VM `:450-473` | 位置为 0 时重新 `InitPlay` |
| 22 | 拖动进度条 | `MusicProgressChangedCommand` | VM `:500-515` | 前进/后退阈值 1 秒 |
| 23 | 时间/圆环进度刷新 | `DispatcherTimer`(1s) | VM `:717-734` | 圆环 `EndAngleValue` 按 359° 归一 |
| 24 | 歌词按钮 | `LyricButtonCommand` | VM `:490-494` | **空实现** |
| 25 | 媒体播放结束自动下一首 | `MediaEndedCommand` | VM `:251-261` | 停当前→`NextSongPlay` |
| 26 | 媒体加载初始化 | `MediaLoadedCommand` | VM `:232-245` | 注入 `MediaElement`，读 Config 决定初始歌/模式 |
| 27 | 播放初始化 | `InitPlay(music)` | VM `:670-741` | 停旧曲→新 `DispatcherTimer`→`PlayMedia.Play()` |
| 28 | 停止播放 | `StopPlay()` | VM `:577-584` | 停媒体、复位图标、清 `PlayMusicItem` |
| 29 | 下一首选择（含各模式） | `NextSongPlay(id,isLast)` | VM `:591-633` | 索引 FindIndex；随机用 `new Random().Next` |
| 30 | 音量数值变动/图标 | `VolumeValueChangedCommand` | VM `:521-534` | =0 时 `SpeakerOff20` |
| 31 | 音量弹窗开合 | `VolumeButMouseEnterCommand` | VM `:539-544` | 悬停打开 |
| 32 | 静音/还原 | `VolumeBorderMouseDownCommand` | VM `:558-571` | 0↔0.5 |
| 33 | 配置持久化 | `Destroy()`（关闭时） | `.xaml.cs:48-52`；VM `:810-829` | 存 `Music_Config`（音量/模式/当前曲/播放列表） |
| 34 | 初始化加载 | `PageLoaded()` / `UpdataAllItems` | VM `:208-224` | 读 `Music_Config` + `Music_Info` |
| 35 | 悬浮窗生命周期 | `Loaded`/`Unloaded`/主窗 `Closing` | `.xaml.cs:20-52` | 进页面 `Hide()` 迷你窗，离页面 `Show()`；主窗关闭时同步关窗并 `Destroy` |
| 36 | 悬浮窗圆环进度 | `EndAngleValue` 绑定 `ui:Arc` | `MusicWindow.xaml:32-43`；VM `:161-162` | — |
| 37 | （未接线）在线下载歌曲 | `GetSongUrl()` | VM `:836-874` | **无调用点**；硬编码 `http://119.3.177.255:3000/song/url`；缓存目录 `cache/songs` |
| 38 | （死代码）示例歌词 | `MainWindow_Loaded` | `.xaml.cs:54-72` | 写入 `MusicWord` 列表但被注释不生效（`MusicWord` 亦非 `SongWords`） |

#### 交互与状态
- 可观察属性：`Config`、`PlayButIcon`、`PlayModeIcon`、`MusicProgressIsEnabled/Value/Maximum`、`PlayMode`/`PlayModeToolTip`、`SelectedMenuItem`、`PlayMusicItem`、`SelectedItem`、`Items`/`PlayAllItems`/`AllItems`、`MenuItems`、`PlayMedia`、`StartProgressText`/`EndProgressText`、`VolumeValue`/`VolumePopupIsOpen`/`VolumeButIcon`、`EndAngleValue`。
- 枚举：`PlayModelEnum`（ListLoop/SimpleLoop/RandomPlay/OrderPlay）、`PanelTypeEnum`、`PlayButtonTypeEnum`、`PlayStatus`（StopPlay/StartPlay）。
- **关键怪癖**：`PlayMedia`（`MediaElement`）只存在于 `MusicWindow.xaml:160`，`MusicPage.xaml` 内无 `MediaElement`；页面预览/播放能力实际依赖悬浮窗先被构造（`.xaml.cs:26-31`）。

#### 数据依赖
| 类型 | 具体 | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| 表 | `Music_Config` | 播放器配置 | `_sql.Queryable/Insertable/Updateable`，列含 `Id`、`Volume`、`PlayModelStat`、`SongPlay`、`SongPlayList`、`ThemeColor` |
| 表 | `Music_Info` | 歌曲库 | 列含 `Id`、`LocalSongUrl`、`SongUrl`、`SongName`、`SongTime`、`FormatSongTime`、`PicUrl`、`IsLike` |
| 本地文件 | wav/mp3 音频 | 播放源 | 绝对路径 `LocalSongUrl` |
| 缓存目录 | `cache/songs` | 在线歌曲缓存（未接线） | `{cwd}\cache\songs\<Id>.mp3` |
| 菜单模型 | `MusicMenuInfo` | 左侧菜单 | `Yuandl.Entity` |

#### 外部依赖
- NuGet：`NAudio.Wave`（`AudioFileReader`）、`SqlSugar`、`Yuandl.ThemeUI`。
- 自研：`HttpHelper`/`StringHelper`/`DateHelper`（下载，未接线）。
- 网络：硬编码 `119.3.177.255:3000`（网易云 API 风格，**不可依赖**）。

#### 实现要点与风险
- **Page 与 Window 共享 VM**：Vue 化后需明确"迷你播放器"如何与页面共享播放状态（建议提升为全局 store）。
- 播放/下载/歌词三块能力不完整：下载（`GetSongUrl`）与歌词均为空/未接线。
- 大量注释代码（`InitJsonData`、`PlayDelegate` 等），迁移时**不要实现注释里的旧思路**。
- 写库依赖 SqlSugar 实体映射，新工程需重建数据层与迁移脚本。

#### 未决问题
- 在线音乐下载（依赖第三方 API）是否纳入迁移范围？
- 迷你悬浮窗（`MusicWindow`）是否保留为独立窗口？
- "我喜欢/下载列表"数据是否从旧库导入？

---

### 3. 录屏（RecorderPage）
- 旧路径：`Views/Pages/Mediaing/RecorderPage.xaml`（120 行）+ `RecorderPage.xaml.cs`（27 行）+ `ViewModels/Pages/Mediaing/RecorderPageViewModel.cs`（210 行）
- 页面定位：ScreenRecorderLib 录屏**参数配置面板**；真正录制交互在独立覆盖层 `RecorderWindow`（配套控件 `RecorderTools`）。页面是"设置 + 一键开始"。

#### 功能点清单
| # | 功能 | 触发点 | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 保存文件路径显示 | `Model.SaveFilePath` | `RecorderPage.xaml:18` | 只读展示 + 选择按钮 |
| 2 | 选择保存文件夹 | `ButtonClickCommand`（OpenFolderDialog） | `RecorderPage.xaml:19`；VM `:149-163` | 仅替换目录、保留文件名 |
| 3 | 锚点设置 | `Model.AnchorPoint` NumberBox(0–100) | `RecorderPage.xaml:24` | 用于摄像头 overlay 定位 |
| 4 | 鼠标左键点击颜色 | 按钮背景=颜色 + Flyout `ui:ColorPicker` | `RecorderPage.xaml:26-51`；VM `:180-191` | 名称含 `LeftColor` 判定 |
| 5 | 鼠标右键点击颜色 | 同上（`RightColor`） | `RecorderPage.xaml:52-77`；VM `:180-191` | — |
| 6 | 颜色 Flyout 关闭 | `FlyoutClosedCommand` | `RecorderPage.xaml:35-39`；VM `:168-173` | 同时关左右两个 |
| 7 | 颜色选择 Flyout 打开 | `ColorSelectCommand` | VM `:198-209` | 参数 `LeftColor`/`RightColor` |
| 8 | 启用日志记录 | `Model.IsLogEnabled` | `RecorderPage.xaml:81` | — |
| 9 | 日志文件路径 | `Model.LogFilePath` | `RecorderPage.xaml:83` | — |
| 10 | 音频输入设备下拉 | `AudioInputDevice` + `Model.AudioInputDevice` | `RecorderPage.xaml:86-90`；VM `:61-72` | `Recorder.GetSystemAudioDevices(InputDevices)` |
| 11 | 音频输出设备下拉 | `AudioOutputDevice` | `RecorderPage.xaml:91-94` | `OutputDevices`；默认取第一项 |
| 12 | 视频帧率 | `Model.Framerate` | `RecorderPage.xaml:98` | — |
| 13 | 视频比特率 | `Model.Bitrate` | `RecorderPage.xaml:103` | 消费时 `*1024`（kbps→bps） |
| 14 | 8 个录制开关 | 复选框组 | `RecorderPage.xaml:105-114` | 分段MP4/固定帧率/1080P/录音频/输入设备/输出设备/检测鼠标点击/摄像头 |
| 15 | 开始录制 | `StartRecordingCommand` | `RecorderPage.xaml:118`；VM `:85-122` | 最小化主窗→`RecorderExtension.CutOverlayOnEveryScreen` |
| 16 | 文件已存在校验 | `File.Exists(Model.SaveFilePath)` | VM `:88-91` | 存在则警告并中止 |
| 17 | 完成→复制路径到剪贴板 | Finish 回调 | VM `:106-117` | `ClipboardHelper.SetClipBoardText` |
| 18 | 取消→恢复主窗 | Cancel 回调 | VM `:101-105` | `WindowState=Normal` |
| 19 | 默认保存路径 | 构造时 | VM `:74-77` | `%TEMP%/ScreenRecorder/{yyyyMMddHHmmss}.mp4` |
| 20 | 停止录制 | `StopRecordingCommand` | VM `:128-132` | **XAML 未绑定**（死命令/备用） |
| 21 | 设置点击 | `SettingsClickCommand` | VM `:138-142` | **空实现（预留）** |

#### 交互与状态
- 单一 `Model:RecorderModel` 承载全部参数；两个 `ColorPicker` Flyout 由 `LeftColorFlyout`/`RightColorFlyout` 控制。
- 录制状态机（开始/暂停/继续/保存/取消/完成）在 `RecorderWindow` + `RecorderTools`，通过 `RecorderButtonClickEventArgs<RecorderModel>` 回调 VM。

#### 数据依赖
| 类型 | 具体 | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| 模型 | `RecorderModel` | 录制参数 | `Yuandl.Entity`；字段见功能点 1–14 |
| 集合 | `ObservableCollection<AudioDevice>` | 输入/输出设备 | `ScreenRecorderLib.AudioDevice` |
| 文件 | mp4 输出 | 录屏成品 | 默认 `%TEMP%/ScreenRecorder/*.mp4` |

#### 外部依赖
- **本地库 `lib/ScreenRecorderLib.dll`**（`Recorder`、`RecorderOptions`、`AudioDevice`、`Recorder.GetSystemAudioDevices`、`Recorder.GetDisplays`、`Recorder.GetSystemVideoCaptureDevices`）。
  🔴 **该 DLL 经实测存在**（994,816 字节、托管 x64、sha256 `2c4ef5e0…e22227`），**已复制进新工程 `lib/`**；录屏页已于 §6.65 迁出。音频依赖由既有 NAudio 2.2.1 满足。
- 自研：`RecorderExtension`（`CutOverlayOnEveryScreen`/`CloseAllCutOverlays`）、`ClipboardHelper`、`ProcessHelper.RunWithElevation`、`Notification`。
- 硬件：麦克风/扬声器/摄像头/多显示器。

#### 实现要点与风险
- **真正的录制选项组装在 `RecorderWindow.CreateRecording()`**（`RecorderWindow.xaml.cs:436-544`）——迁移时这是核心，不在本页 VM。
- `InputVolume`/`OutputVolume` 在 `CreateRecording` 中被使用（`RecorderWindow.xaml.cs:461-462`），但 XAML 未暴露绑定。
- 默认输出到 `%TEMP%`，Finish 后仅复制路径，不弹保存框（保存另走 `RecorderTools` 的 Save）。

#### 未决问题
- 输入/输出音量是否需要界面调节项？
- `StopRecordingCommand`/`SettingsClickCommand` 是否要接 UI 或删除？

---

### 4. 截图工具（ScreenCutPage）
> ✅ **已结案迁出（README §6.61，2026-10-11）**：20 个功能点**迁 5**（#1 图片区、#10 选文件、
> #11 存文件、#12 开始截图、#19 拖拽平移）；
> **#13–#18 六个 OCR 功能点**（`PaddleOCRSharp` + `inference/` 模型 + 12 个本地 DLL）与
> **#2–#9、#20 九个右侧文本区功能点**（分栏 / 文本框 / 字号缩放 / 右键菜单 / TTS / 复制 /
> 移除换行 / 移除空格 / 内容控可见性）**均经用户授权裁掉出范围**——页面收敛为「只做截图」。
> 新落点：`ScreenCutView.vue` + 宿主 `ScreenCutSession` / `ScreenCutOverlayWindow` / `NativeBridge.ScreenCut.cs`；
> `ScreenCutWindow` 覆盖层迁为 `ScreenCutOverlayWindow`（见总账 §1.3）。
- 旧路径：`Views/Pages/Mediaing/ScreenCutPage.xaml`（144 行）+ `ScreenCutPage.xaml.cs`（67 行）+ `ViewModels/Pages/Mediaing/ScreenCutPageViewModel.cs`（612 行）
- 页面定位：截图 + **PaddleOCR 文字识别** + TTS 朗读 + 文本清洗。真正截屏选区/标注在独立覆盖层 `ScreenCutWindow`（配套 `CutToolStrip`）。

#### 功能点清单
| # | 功能 | 触发点 | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 左侧图片显示区 | `ui:Image myImage` + ScrollViewer | `ScreenCutPage.xaml:36-40` | `Stretch=None` |
| 2 | 左右分栏可拖拽 | `GridSplitter`(Columns) | `ScreenCutPage.xaml:41-50` | 70:30 |
| 3 | 右侧多行输入框 | `ui:TextBox InputTB` | `ScreenCutPage.xaml:52-60` | OneWay 绑定 `InputContent` |
| 4 | Ctrl+滚轮缩放文本框字体 | `PreviewMouseWheel` | `.xaml.cs:26-66` | Ctrl 时 10–40 步进 2；否则滚动 |
| 5 | 输入框右键：全选/复制/粘贴/清空 | ContextMenu 4 项 | `ScreenCutPage.xaml:62-87`；VM `:410-466` | 粘贴为自实现（含插入定位） |
| 6 | TTS 朗读 | `TTSCommand`（`IncludeCancelCommand`） | `ScreenCutPage.xaml:98-105`；VM `:400-404`、`:580-609` | `System.Speech`；Volume=100/Rate=1 |
| 7 | 复制输入内容 | `CopyContentCommand` | `ScreenCutPage.xaml:106-112`；VM `:474-480` | — |
| 8 | 移除换行 | `RemoveLineBreaksCommand` | `ScreenCutPage.xaml:113-124`；VM `:486-490`、`:513-522` | `\r\n/\n/\r`→空格 |
| 9 | 移除空格 | `RemoveSpaceCommand` | `ScreenCutPage.xaml:125-132`；VM `:496-507` | 替换全部空格 |
| 10 | 选择图片文件 | `SelectImageCommand` | `ScreenCutPage.xaml:138`；VM `:178-195` | — |
| 11 | 保存图片 | `SaveImageCommand` | `ScreenCutPage.xaml:139`；VM `:155-173` | 无效图告警 |
| 12 | 开始截图 | `ScreenCutButtonCommand` | `ScreenCutPage.xaml:140`；VM `:200-224` | 最小化主窗→`ScreenCutExtension.CutOverlayOnEveryScreen`；成功即复制到剪贴板 |
| 13 | OCR 识别 | `ExecuteCommand` | `ScreenCutPage.xaml:141`；VM `:111-150` | 结果画红框并回填文本框 |
| 14 | OCR 引擎单例缓存 | `GetEngine(lang)` | VM `:231-262` | 仅 X64；`enable_mkldnn=true` |
| 15 | OCR 多语言模型（ja/ko/auto） | `GetOcrModelConfig(lang)` | VM `:287-310` | auto→默认中英 V4 |
| 16 | OCR 数据完整性校验 | `DataIntegrity()` | VM `:268-280`、DLL 清单 `:46-60` | DEBUG 直接放过；Release 校验 `inference\` 目录 + 12 个 dll |
| 17 | OCR 结果画框标注 | `GenerateImg(ocrResult, bs)` | VM `:542-573` | WriteableBitmap + GDI 画多边形 |
| 18 | OCR 后台线程 + 取消 | `ExecuteAsync(bytes,lang,token)` | VM `:319-391` | 独立 STA 线程 + `TimerDisposable` 计时 |
| 19 | 拖拽图片 | `UIElementMoveManager.DragMove(myImage)` | `.xaml.cs:21` | — |
| 20 | 输入内容控制工具栏可见性 | `StringToVisibilityHiddenConverter` | `ScreenCutPage.xaml:96` | 空内容时隐藏清洗按钮 |

#### 交互与状态
- 属性：`Placeholder`、`HasData`、`ImgSource`、`IsExecuting`、`InputContent`（自定义 setter）。
- 覆盖层（`ScreenCutWindow`）承载：矩形/椭圆/箭头/直线/文字标注、画笔颜色/粗细、保存/重做/退出/完成；完成后通过 `event ScreenShotDone(Bitmap)` 回调本页。
- 快捷键（覆盖层）：Esc 取消、Delete 删除选中、Backspace/Ctrl+Z 撤销。

#### 数据依赖
| 类型 | 具体 | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| 图片 | `BitmapSource`/`Bitmap` | 待识别/截图结果 | 内存 |
| OCR 模型 | `{BaseDirectory}\inference\` | PaddleOCR 模型目录 | Multilingual det / japan|korean rec / cls / dict |
| 剪贴板 | 图片/文本 | 截图复制、复制内容 | 系统剪贴板 |

#### 外部依赖
- NuGet：`PaddleOCRSharp`（`PaddleOCREngine`/`OCRParameter`/`OCRModelConfig`）、`System.Speech`（`SpeechSynthesizer`）、`OpenCvSharp4`（间接）、`Yuandl.ThemeUI`。
- 本地 DLL（Release 校验，须随包分发）：`common.dll`、`libiomp5md.dll`、`mkldnn.dll`、`mklml.dll`、`opencv_world470.dll`、`PaddleOCR.dll`、`paddle_inference.dll`、`tbb12.dll`、`tbbmalloc.dll`、`tbbmalloc_proxy.dll`、`vcruntime140.dll`、`vcruntime140_1.dll`。
- 自研：`ScreenCutExtension`、`ImageHelper`、`ClipboardHelper`、`UIElementMoveManager`、`TimerDisposable`。

#### 实现要点与风险
- **模型/DLL 体积大且需离线分发**（`inference\` 目录），Web 端方案（WebView2 + Vue）需评估：OCR 是否留在 C# 宿主，或改为在线/WebAssembly 方案。
- OCR 线程要求 STA 且仅 X64，`GetEngine` 单例跨语言会 Dispose 重建。
- OCR 失败提示引导用户"前往 PaddleOCR 配置页面下载"——暗示存在配套下载页（需在其它账目中核对）。

#### 未决问题
- PaddleOCR 模型下载/配置页是否迁移？
- TTS 是否保留（依赖系统语音）？Web 侧可用 `SpeechSynthesis` 替代。
- OCR 是否考虑服务端/云端方案以减小安装包？

---

### 5. 视频剪辑（VideoCropPage）
- 旧路径：`Views/Pages/Mediaing/VideoCropPage.xaml`（78 行）+ `VideoCropPage.xaml.cs`（**410 行**）+ `ViewModels/Pages/Mediaing/VideoCropPageViewModel.cs`（66 行）
- 页面定位：视频剪辑（选文件/取时长/截取/取首帧/人脸检测/带进度截取）+ 视频列表管理。**业务逻辑几乎全在 code-behind，VM 只管一个视频列表**。

#### 功能点清单
| # | 功能 | 触发点 | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 选择视频文件 | `SelectFileButton_Click` | `VideoCropPage.xaml:31`；`.xaml.cs:32-43` | 过滤器 mp4/avi/mkv |
| 2 | 获取视频时长（OpenCV） | `GetVideoDurationButton_Click` | `VideoCropPage.xaml:32`；`.xaml.cs:45-65`、`:275-285` | 帧数/FPS |
| 3 | 识别人脸 | `DetectFacesInVideo_Click` | `VideoCropPage.xaml:33`；`.xaml.cs:354-409` | **bug**：`CascadeClassifier(inputFilePath)` 把视频当分类器模型路径，永远失败 |
| 4 | 时长文本回显 | `DurationTextBlock` | `VideoCropPage.xaml:34` | 也用于显示"耗时" |
| 5 | 起始时间/时长输入 | `StartTimeTextBox`(默认10)/`DurationTextBox`(默认40) | `VideoCropPage.xaml:35-36` | 纯文本，`ToDouble()` 解析 |
| 6 | 截取视频（OpenCV） | `TrimVideoButton_Click` | `VideoCropPage.xaml:37`；`.xaml.cs:79-114`、`:293-309` | 后台 Task + 禁用按钮 + 显示耗时；输出 `trimmed_原文件名` |
| 7 | 获取视频第一帧 | `DisplayFirstFrame_Click` | `VideoCropPage.xaml:38`；`.xaml.cs:67-77`、`:256-274` | 转 BitmapSource 显示 |
| 8 | 添加视频到列表 | `AddVideoCommand`（多选） | `VideoCropPage.xaml:39`；VM `:31-54` | 构造 `VideoInfo` |
| 9 | 带进度截取 | `OpenCvTrimVideoBtn_Click` | `VideoCropPage.xaml:40`；`.xaml.cs:211-249`、`:311-338` | `IProgress<int>` 更新进度条；输出 MJPG |
| 10 | 进度条 | `progressBar` | `VideoCropPage.xaml:46`；`.xaml.cs:339-342` | `UpdateProgress` |
| 11 | 视频列表（名称/预览/路径/删除） | `DataGrid` | `VideoCropPage.xaml:48-75` | 预览用 `MediaElement` |
| 12 | 删除视频 | `DeleteVideoCommand` | `VideoCropPage.xaml:70`；VM `:60-64` | — |
| 13 | （死代码）FFmpeg 取时长 | `FfmPegGetVideoDuration` | `.xaml.cs:116-157` | **硬编码 `D:\Program Files\ffmpeg-master-latest-win64-gpl\bin\ffmpeg.exe`，无调用点** |
| 14 | （死代码）FFmpeg 截取 | `FfmPegTrimVideo` | `.xaml.cs:167-204` | 同上，无调用点 |

#### 交互与状态
- VM 仅 1 个属性 `Videos:ObservableCollection<VideoInfo>` + 2 个命令（Add/Delete）。
- 页内所有交互以 `Click` code-behind 直接操作控件（`InputFilePathTextBox`/`DurationTextBlock`/`progressBar`/`ImageControl`），**非 MVVM**。

#### 数据依赖
| 类型 | 具体 | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| 模型 | `VideoInfo`（`Name`、`FilePath`、`VideoUri`） | 视频列表项 | `Yuandl.Entity` |
| 文件 | 输入视频(mp4/avi/mkv) + 输出 `trimmed_*` | 剪辑 | 与输入同目录 |
| 目录 | `{BaseDirectory}faceMat\` | 人脸检测输出（现逻辑写错目录） | `.xaml.cs:402` |

#### 外部依赖
- NuGet：`OpenCvSharp4` / `OpenCvSharp4.Extensions` / `OpenCvSharp4.runtime.win` / `OpenCvSharp4.WpfExtensions`（`VideoCapture`/`VideoWriter`/`CascadeClassifier`/`ToBitmapSource`）。
- 外部 CLI：**根目录 `E:/开发工具集/ffmpeg.exe`（64MB）存在**，但代码引用的是另一条不存在的硬编码路径（死代码）。
- 自研：`Notification`、`ToDouble()` 扩展。

#### 实现要点与风险
- **页面无 `[GalleryPage]` 特性**（`.xaml.cs:15` 被注释），可能未出现在导航卡片中——需确认入口。
- 人脸检测逻辑错误（分类器路径用错）、结果写盘也用错目录且从未被读取，建议**不照搬**，先确认意图。
- 输出统一 `trimmed_` 前缀且不可选目标，重名会覆盖。
- FFmpeg 两函数是死代码，但解决方案根目录确实带 `ffmpeg.exe`，需确认是否本应由它承担剪辑。

#### 未决问题
- 人脸检测功能是保留(修复)还是废弃？
- 是否改用根目录 `ffmpeg.exe` 做剪辑（`FFmpeg.NET.dll` 本地库也在 `lib/`）？
- 该页是否在导航中暴露？

---

## 二、独立窗口清单

| 窗口 | 行数 | 用途 | 关键功能点 | 对应页面/功能 | 新工程现状 |
| --- | --- | --- | --- | --- | --- |
| `Views/MainWindow.xaml(.cs)` | 174 + 215 | 应用主壳：标题栏/侧边导航/多标签/托盘/热键/后端服务 | 见下方细功能点 | 全局壳 | **已存在同类**：`Yuandl.DevTools/MainWindow.xaml`(194) + `.xaml.cs`(584) + `WindowManager.cs`(108)，承载 WebView2 宿主，但壳级功能需逐项对齐 |
| `Views/MusicWindow.xaml(.cs)` | 171 + 40 | 音乐迷你悬浮窗（无边框、置顶、圆形进度） | 圆环进度、歌名/控制面板 hover 切换、上/下一首、模式、词、关闭 | 音乐播放器（MusicPage） | 无 |
| `Views/GifGatherWindow.xaml(.cs)` | 60 + 315 | GIF 录制选区覆盖层（每屏一个） | 全屏遮罩+镂空选区、窗口吸附、尺寸提示、`GifGatherTools` 工具条、取消 | Gif 录制（GifGatherPage） | 无 |
| `Views/RecorderWindow.xaml(.cs)` | 61 + 565 | 录屏选区覆盖层（每屏一个） | 选区绘制、多屏单屏约束、`RecorderTools` 工具条、`CreateRecording` 组装 ScreenRecorderLib 选项、保存/暂停/继续/完成 | 录屏（RecorderPage） | **✅ 已迁（§6.65）** |
| `Views/ScreenCutWindow.xaml(.cs)` | 92 + 949 | 截图标注覆盖层（每屏一个） | 选区、矩形/椭圆/箭头/直线/文字标注、撤销/删除、颜色/粗细、保存/完成、`CutToolStrip` | 截图工具（ScreenCutPage） | 无 |
| `Views/UpdaterWindow.xaml(.cs)` | 82 + 152 | 软件升级窗口 | 检查更新、下载(进度)、解压、`RunCmd` 重启、预览版标记、查看详情链接 | 全局（升级服务 `IUpdaterService`） | 无（新工程宿主无升级窗） |
| `Views/ZoomView.xaml(.cs)` | 66 + 38 | 屏幕放大镜预览窗（含网格着色器） | 放大区域、Resize/Grid 行为、`ZoomArea` 绑定 | 取色放大（配合 `ZoomWindow`） | 无 |
| `Views/ZoomWindow.xaml(.cs)` | 82 + 220 | 取色放大信息窗（跟随鼠标） | 实时颜色 HEX/名称、跟随定位（含边界避让）、滚轮缩放、右键/点击取色回调 | 取色器（ColorPickerPage 相关） | 无 |

### MainWindow 承载的壳级功能（需逐项对齐）
- **标题栏（`ui:TitleBar`）**：`ExtendsContentIntoTitleBar=True`、`WindowBackdropType=Mica`、圆角、标题绑定 `PageTitle`、应用图标 `app_icon.ico`（`MainWindow.xaml:15-27`、`:38-41`）。
- **标题栏按钮**：首页 / 返回 / 重启 / 刷新(ArrowClockwise24) / 取色(Color24) / 切换主题(DarkTheme24)（`MainWindow.xaml:44-61`）；取色 Flyout 内嵌 `ui:ColorPicker`（`:62-66`）。
- **侧边导航**：`ui:SidebarMenu`（`NavigationItems`/`SelectedItem`、"工具栏"标题、搜索框 AutoSuggestBox、开合动画 50↔210 宽）（`MainWindow.xaml:77-112`）；`ItemClick`→`ItemClickCommand`。
- **多标签页**：`ui:TabControl`（`TabItems`、可关闭、`SelectionChanged`→`TabItemChangedCommand`）（`MainWindow.xaml:115-130`）。
- **页头条**：当前页图标/标题 + "加入收藏"按钮（`FollowButtonCommand`、`Star24`）（`MainWindow.xaml:136-153`）。
- **内容宿主**：`ui:NavigationViewContentPresenter`（`Transition`/`TransitionDuration`）（`MainWindow.xaml:154-160`）。
- **全局服务挂载点**：`SnackbarPresenter`、`RootContentDialog`、`ChildContentDialog`、`Notification` 容器（`MainWindow.xaml:164-168`）。
- **系统托盘**：`controls:NotifyIcon`（绑定 `NotifyIconVM`）（`MainWindow.xaml:172`）。
- **全局热键**：注册 `KeyboardMonitor`（默认 `Ctrl+NumPad9`），按 `NavigationCard.KeyboardValue` 从库查导航名并跳转（`MainWindow.xaml.cs:61-62`、`:67-84`）。
- **关闭拦截**：`Closing` 时 `e.Cancel=!isCancel` 并 `Hide()` 到托盘；`Closed` 时释放键盘监视并 `ShutdownApp(0)`（`MainWindow.xaml.cs:97-101`、`:86-95`）。
- **事件服务**：`Loaded` 时订阅 `EventName.MessageSubscribe` 弹出 `Notification`（`MainWindow.xaml.cs:113-116`、`:102-111`）。
- **失焦保持置顶/可见开关**：`MainWindow_Deactivated` 预留（`MainWindow.xaml.cs:169-175`）。
- **（未生效）启动引导**：`Loaded` 里 `return` 之前的语音播报/命令行 `update` 提示（`MainWindow.xaml.cs:117-161`，中文串存在 GBK 乱码）。
- **接口实现**：`IWindow`（`GoBack`/`Refresh`/`Navigate`/`Close`）（`MainWindow.xaml.cs:189-212`）。

---

## 三、用户控件清单

> 引用点均由 grep 在 `Views/`、`ViewModels/`、`Controls/`、`Resources/` 实测得出；"行数"为该控件 XAML 行数。

| 控件 | 行数 | 用途 | 被谁引用（文件:行） | 迁移处置建议 |
| --- | --- | --- | --- | --- |
| `CardButtons` | 51（cs 70） | 视频卡片：缩略图 + 名称，单击/双击事件 | `Views/Pages/Management/VideoManagePage.xaml:127` | 视频管理页用→随该页迁移，纯展示可 Vue 组件化 |
| `CodeEditor` | 20（cs 236） | Monaco 编辑器（WebView2 承载 `Assets/Monaco`）+ 降级 TextBox | `Views/Pages/Debugging/ApiClientPage.xaml:586`；`Views/Pages/Management/ChatPage.xaml:107`（注释） | 新工程已是 Web 栈，直接换 Vue 版 Monaco/CodeMirror |
| `ColorFormatControl` | 22（cs 62） | 单条颜色格式（HEX/RGB…）+ 一键复制 | `Views/Pages/Debugging/ColorPickerPage.xaml:161` | 取色页用→Vue 化；依赖 `ColorFormatModel` |
| `ColorPickerControl` | 206（cs 405） | 完整取色器面板（色轮/滑块/格式） | `Views/Pages/Debugging/ColorPickerPage.xaml:147`；资源 `Assets/ColorPicker/colorPicker.cur`、`icon.ico` | 取色页核心→Vue 重写（`Yuandl.Web/src/utils/color*.ts` 已有基础） |
| `CutToolStrip` | 270（cs 277） | 截图标注工具条：矩形/椭圆/箭头/直线/文字、颜色/粗细/字号、保存/重做/退出/完成 | `Views/ScreenCutWindow.xaml:89` | 截图覆盖层专用→随截图功能迁移 |
| `DeviceDetailWindow` | 89（cs 18） | 安卓设备详情 `ContentDialog`（系统/硬件/属性三 Tab） | `ViewModels/Pages/Utility/AdbToolPageViewModel.cs:227` | ADB 工具页用→Vue 弹窗 |
| `GifGatherTools` | 113（cs 93） | GIF 录制工具条：计时 00:00 + 开始/暂停/继续 + 退出/完成 | `Views/GifGatherWindow.xaml:57` | Gif 录制专用 |
| `KeyVisual`（`Controls/KeyVisual/`） | 143（cs 148） | 单个按键可视化（Text/Icon/Code、Large/Small 变体） | `Resources/Styles.xaml:174`、`:191`（注册字典）；`Views/Pages/Node/HomePage.xaml:102`；`Controls/ShortcutControl/ShortcutDialogContentControl.xaml:36`；`Controls/ShortcutControl/ShortcutWithTextLabelControl.xaml:27` | 快捷键体系基础控件→Vue 化 |
| `KeywordManage` | 44（cs 109） | 关键字管理独立窗口（增删/多选/确定，SqlSugar `keywords_info`） | `Views/Pages/Management/VideoManagePage.xaml.cs:338` | 视频管理页用→Vue 弹窗/路由 |
| `MediaPlayer` | 26（cs 78） | 视频播放独立窗口（播放/暂停/停止 + 进度滑块） | `Views/Pages/Management/VideoManagePage.xaml.cs:82` | 视频管理页用→Vue 播放器 |
| `MqttClient` | 106（cs 152） | MQTT 客户端独立窗口（服务器/鉴权/订阅/日志/发送） | `Views/Pages/Debugging/MqttPage.xaml.cs:106`（集合 `:17`） | MQTT 调试页用；新工程已有 `MqttDebugView.vue`，注意能力对齐 |
| `NotifyIcon` | 40（cs 34） | 系统托盘图标 + 右键菜单（Hardcodet TaskbarIcon） | `Views/MainWindow.xaml:172`；VM `ViewModels/NotifyIconViewModel.cs:11`、`ViewModels/MainWindowViewModel.cs:49` | 壳级功能→宿主保留（WPF 侧托盘） |
| `PlayerControl` | 143（cs 18） | 音乐播放控制条（模式/上/播放/下/词 + 进度条） | `Views/Pages/Mediaing/MusicPage.xaml:239` | 音乐页专用 |
| `RecorderTools` | 137（cs 93） | 录屏工具条：计时 + 开始/音频/摄像头/保存/退出/完成 | `Views/RecorderWindow.xaml:58` | 录屏专用 |
| `ShortcutControl/*` | `ShortcutControl.cs` 474；子控件 80/41 | 快捷键录入控件（含 `ShortcutDialogContentControl` 录键对话框、`ShortcutWithTextLabelControl` 展示）+ `KeyVisual` | `Views/Pages/Management/MouseKeyPage.xaml:59`、`:63`；`Views/Pages/Node/HomePage.xaml:66`；模板 `Resources/Styles.xaml:154-181` | 快捷键体系→Vue 化（与 KeyVisual 同批） |
| `SocketClient` | 50（cs 348） | HPSocket 客户端独立窗口（TCP 连接/发送/日志） | `Views/Pages/Debugging/SocketPage.xaml.cs:340`（集合 `:22`） | Socket 调试页用；新工程已有 `SocketDebugView.vue`，注意能力对齐 |
| `VolumeControl` | 75（cs 35） | 音量按钮 + 竖向滑块 Popup + 静音 | `Views/Pages/Mediaing/MusicPage.xaml:242` | 音乐页专用 |
| `SmallPanel.cs`（非 XAML） | 55 | 自定义 `Panel`（无需行列时的轻量布局容器） | grep 未见 XAML 引用（待确认，可能为内部/预留） | 视情况保留或删除 |
| `SongWords.cs`（非 XAML） | 89 | 逐字歌词 `TextBlock` 子类（`RunTime`/`StartDuration`/`SongWords`） | **grep 未见引用点**（音乐页用的是 `MusicWord`，非本类） | 疑似未接线，迁移前确认 |

---

## 四、静态资产与本地库

| 资产 | 位置 | 用途/被谁用 | 是否已在新工程存在 |
| --- | --- | --- | --- |
| `Assets/Monaco/**`（~13MB） | `Assets/Monaco/`（index.html + min/vs…） | `Helpers/MonacoController.cs:89` 通过 WebView2 加载 `Assets\Monaco\index.html`；被 `CodeEditor` 使用 | **否**（新工程用 Vue 内编辑器，无需 Monaco 静态包） |
| `Assets/Data/keywords_info.tsv` | `Assets/Data/` | 关键字导出/参考（`VideoManagePage.xaml.cs:41` 注释里引用写文件路径；实际数据在 SqlSugar `keywords_info` 表） | 否 |
| `Assets/ColorPicker/colorPicker.cur`、`icon.ico` | `Assets/ColorPicker/` | 取色器光标/图标（配合 `ColorPickerControl`/`ColorPickerPage`） | 否 |
| `Assets/img/*` | `Assets/img/` | `error.png/error.ico`（`CardButtons.xaml:36-39`、`CardButtons.xaml.cs:66`）、`dataimage.png`（`IcoConverterPage.xaml:38`）、`pictureBoxOpenPort/ClosePort.png`（`SerialPortPage.xaml:32-33`）、`edge-48/chrome-48/firefox-48.png`（`BookmarkPage.xaml:112-122`）、`android.png`、`logo.png`、`qrcode.jpg` | 否 |
| `Assets/Pages/CssAnimation/index.html` | `Assets/Pages/CssAnimation/` | `CssAnimationPage` 用（WebView2 演示动画） | 否 |
| `Assets/applicationIcon-1024/256.png` | `Assets/` | 应用图标导出素材 | 否（新工程 `Yuandl.DevTools/Resources/app.ico` 已是 ico） |
| `Assets/RemoveEdge.ps1` | `Assets/` | 移除 Edge 的脚本（工具页可能调用） | 否 |
| `Resources/IconStyle.xaml` | `Resources/` | 翻译平台图标资源字典（`Yuandl/DeepL/Baidu/Bing/Google/Youdao/Microsoft`）；`App.xaml:13` 合并 | **否**（翻译页相关，需随功能迁移） |
| `Resources/Img/*`（9 张） | `Resources/Img/` | 翻译平台 logo（baidu/baidubce/bing/deepl/google/microsoft/youdao/yuandl/yuandxxl），被 `IconStyle.xaml` 引用 | 否 |
| `Resources/Styles.xaml` | `Resources/` | 全局样式：`ButtonCopyIconStyle` 等 + `ShortcutControl`/`KeyVisual` 模板（`:33`、`:154-191`）；`App.xaml` 合并 | 否（新工程用 Vue 样式体系 + `Yuandl.Web/src/styles`） |
| `Resources/SystemTool/*`（~45 个图标） | `Resources/SystemTool/` | 系统工具页图标（cmd/wsl/powershell/regedit… 见 `SystemToolPage.xaml:21-273`） | 否（新工程 `WinStartupView.vue`/`SystemToolView.vue` 需图标资源） |
| `app_icon.ico` | 工程根 | 主窗口/托盘/升级窗图标（`MainWindow.xaml:26,40`、`SettingsPage.xaml:84`、`UpdaterWindow.xaml:11`） | 部分：新工程 `Yuandl.DevTools/Resources/app.ico` |
| `D3DCompiler_47_cor3.dll` 等 cor3 依赖 | 工程根 | WPF/.NET 桌面运行时依赖（随框架） | 由 .NET SDK 提供 |
| `tools/aapt.exe` | 工程 `tools/` | 安卓打包工具（ADB/APK 相关页调用，csproj 拷贝到输出） | **否** |
| **本地库 `lib/FFmpeg.NET.dll`** | 解决方案根 `E:/开发工具集/lib/` | 引用见 `Yuandl.ToolsApp.csproj`（`<Reference Include="FFmpeg.NET">`）；供视频处理（VideCrop/其它） | **否** |
| **本地库 `lib/ScreenRecorderLib.dll`（994,816 B）** | 解决方案根 `E:/开发工具集/lib/` | 录屏核心（`RecorderPageViewModel`/`RecorderWindow` 用） | **✅ 已复制**（新 csproj `<Reference>` + `PlatformTarget=x64`，§6.65） |
| **`ffmpeg.exe`（~62MB）** | 解决方案根 `E:/开发工具集/` | 视频转码/剪辑的外部 CLI（代码里引用的是**另一条不存在的硬编码路径**，属死代码；根目录这份可能是预留） | **否** |
| **`scrcpy/`（exe + 若干 dll）** | 解决方案根 `E:/开发工具集/scrcpy/` | 安卓投屏/控制（`scrcpy.exe`、`scrcpy-server`、`SDL2.dll`、`av*.dll`、`libusb-1.0.dll`）；ADB/投屏相关功能 | **否** |
| `PaddleOCRLib/`（解决方案根） | `E:/开发工具集/PaddleOCRLib/` | PaddleOCR 模型/库参考目录（对应 `ScreenCutPage` 的 `inference\` 运行时目录） | **否** |

> 补充：新工程 `Yuandl.Web/src/views/*` 已含 `MqttDebugView.vue`、`SocketDebugView.vue`、`ColorView.vue`、`SystemToolView.vue`、`WinStartupView.vue`、`JunkCleanerView.vue` 等约 50 个视图，说明"调试/系统工具/取色"等组已在推进，但 **Mediaing 组（Gif/音乐/录屏/截图/视频剪辑）与 `Assets/Resources` 静态资产、`lib`/`ffmpeg`/`scrcpy` 本地库在新工程中均不存在**。

---

## 五、附：本账目口径说明
- 功能点均为可核对条目，行号基于旧工程当前快照（`MainWindow.xaml.cs` 等文件中的中文注释存在 GBK 乱码，行号不受影响）。
- 控件引用点均通过 grep 实测；标注"未见引用/死代码"者，请以"是否迁移"作为决策项，而非默认可删。
- "新工程现状"仅供本轮立账参考，未对 `E:/Yuandl.ToolsApp.Vue` 做任何修改。

---

## 六、结案记录（2026-10-10）

### 1. GifGatherPage → ✅ 已迁（README §6.55）

- 新落点：`GifRecorderView.vue`（`/mediaing/gif`）+ 宿主 `Services/Gif/*`（13 文件逐行搬运
  `Yuandl.Extensions/AnimatedGif`）+ `Interop/{GdiCaptureInterop,TopLevelWindows,WindowHitTest,GifRecorderSession}.cs`
  + `Views/{GifCaptureWindow,GifToolbarWindow}` + `Bridge/NativeBridge.Gif.cs`（5 方法 + `gif.state`/`gif.done` 两消息）。
- 账面 14 个功能点全部落地或有显式登记的处置：#10 慢录（`ToRecordSlower`）确认死代码不迁
  （本文件"实现要点"即有此问），#12 输出目录改为可配置（原"未决问题"之一），#14 死代码轮询不迁；
  FPS 暴露为可调项 5–30（原"未决问题"之三）。原"未决问题"第二条（输出目录）已解。
- 附带修正三处旧行为并已在 README §6.55 登记：暂停恢复重设节流基准、手工拖拽后关闭吸附、
  宿主窗口最小化后还原。
- 验证：`tools/verify-gif-recorder.mjs`（静态 15 项 + CDP 探针）注册进 `test-all.mjs`；
  真实录制行为属物理验收（README §6.55 人工清单）。

### 2. MusicPage（含 MusicWindow / PlayerControl / VolumeControl）→ ✅ 已迁（README §6.56）

- 新落点：`MusicView.vue`（`/mediaing/music`）+ 宿主 `Services/Music/{MusicPlayerEngine,MusicPlayerSession,LrcParser,MusicCloudService}.cs`
  + `Views/{MusicMiniWindow,MusicLyricWindow}` + `Bridge/NativeBridge.Music.cs`（23 方法 +
  `music.state`/`music.library` 两消息）+ `Yuandl.Entity` 的 `Music_Info` / `Music_Config` / `PlayModelEnum`。
- 本文件"四、Mediaing 组未迁页面"对 Music 的三项增强问（桌面歌词 / 小窗口 / 云音乐）分别对应：
  ① `LyricButtonCommand` 空实现 → 桌面歌词窗；② `MusicWindow` → `MusicMiniWindow`（`Path`+`ArcSegment`
  手绘圆弧替代 WPF UI 库的 `ui:Arc`）；③ `GetSongUrl()` 死代码硬编码 `119.3.177.255:3000` →
  按用户澄清实现为「添加歌曲地址」（`MusicAddByUrl`，见下方补记）。
- 数据依赖：`Music_Config` / `Music_Info` 复用旧表（本文件"数据依赖"一节的口径原样保留，
  `SongPlay`/`SongPlayList` 为 `varchar(4000)` IsJson 列），白名单追加两表（现 13 张），无 DDL。
- 验证：`tools/verify-music.mjs`（静态 51 项 + 只读 CDP 探针）注册进 `test-all.mjs`；
  播放/音量/小窗/歌词的物理行为属人工验收（README §6.56 清单）。

#### 2026-10-10 用户反馈三问题修复（补记）

1. **云音乐语义纠正**：经用户澄清，"云音乐"期望是**添加歌曲地址**（贴 `http://host/song.mp3` 即入菜单播放），
   不是搜第三方音乐平台 → `MusicCloudSearch`/`MusicCloudAdd` 删除，改为 `MusicAddByUrl`（24→23 方法）；
   `MusicCloudService` 精简为纯下载器；页面顶部按钮与对话框同步改为「添加歌曲地址」（歌名/歌手可选）。
   🔴 实测发现 `Music_Info.Id` 是 `IsIdentity`（显式主键被远程库忽略）——插入后按地址回读真实行返回；
   旧"随机 8 位 Id"怪癖在 IsIdentity 下本就只存在于内存层（`ImportLocalAsync` 同步回读）。
2. **小窗口布局错乱**：`MusicMiniWindow.xaml` 重排 —— 五控制钮统一 30×30 圆钮（`CornerRadius="999"`
   由 Border 自动钳制成正圆、模式钮补上丢失的样式）、信息区内边距明确并避开关闭钮、关闭钮缩至 22×22、
   窗口锁定 320×100（`MaxWidth`/`MaxHeight`）、播放钮主色区分；全屏截图核验无拉伸/无裁断/无错位。
3. **切页回来小窗被关**：旧 `MusicPage_Loaded → msicWindow.Hide()` 不再照搬 —— 页面挂载只同步状态不动小窗；
   页面卸载仅在"播放中且小窗未被用户显式收起"（新增 `_miniSuppressed` 标记）时自动弹出。
   CDP 实测复现：播放中切走（playing=true、进度继续）→ 切回（miniVisible=true、playing=true）。

#### 2026-10-11 歌词功能（补记，README §6.56「歌词功能」节）

- 歌词来源聚合（2026-10-11 当日三次演进：A+B+C+D 全做 → 移除环境变量 → **移除整个在线接口**，
  用户最终口径"没有在线获取"）：**显式歌词地址**（「添加歌曲地址」对话框的歌词地址输入框，
  `LyricSource.FetchFromUrlAsync` 下载存库，失败以 `lyricWarning` 回报不打断添加）、
  **A** 同名 `.lrc`/`.txt`（导入时 + 播放时兜底，编码 BOM→UTF-8→GBK）、
  **B** 页面行内「歌词」按钮手动粘贴（`MusicSetLyric`；当前歌保存后立即重解析推 `music.state`）、
  **C** TagLibSharp 2.3.0 读内嵌标签（`LyricSource.ReadEmbedded`）。
  优先级：显式歌词地址 > 同名 .lrc > 内嵌标签；自动来源全部安静失败。
- 🔴 已移除（勿恢复）：`OnlineLyricClient.cs`、`MusicFetchOnlineLyric` 桥接方法、
  `Music:LyricApiBase` 配置与 `YUANDL_MUSIC_LYRIC_API` 环境变量、页面「在线获取」按钮。
  最终 23 → **24 方法**（新增 `MusicSetLyric`；`InvokeMusicAsync`/`AwaitSnapshot`
  保留可选 `errorCode` 参数供特定动作传专属码）。
- **DDL**：`Music_Info.Lyric` `nvarchar(2000)` → `text`（`tools/migrate-music-lyric-ddl.py --apply`，
  全表备份在 `.workbuddy/tmp/`）——本节数据依赖里"无 DDL"自本项起不再成立。
- 实测（一次性 CDP 探针，跑完已删）：歌词落库/幂等保留/404 warning 13 项 ✅ + UI 删除按钮 5 项 ✅；
  `verify-music.mjs` 78 项全过（静态 52 项）。坑：`AwaitSnapshot` 内层 catch 先吃异常
  （错误码须穿透两层）；CDP 监听 PID ≠ 宿主 exe 锁定 PID（杀实例按映像名）。
