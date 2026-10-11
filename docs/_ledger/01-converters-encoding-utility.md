# 01 · Converters / Encoding / Utility 页面迁移需求卡

> 来源：旧工程 `E:/开发工具集/Yuandl.ToolsApp`（只读基线），逐页通读 XAML + code-behind + ViewModel 后立账。
> 目标：新工程 `E:/Yuandl.ToolsApp.Vue`（WPF 宿主 + Vue3/WebView2）功能等价迁移，**绝不删减旧功能**。
>
> 统一说明：
> - 旧工程数据库为**远端 TiDB（MySQL 协议）**，连接串硬编码于 `Yuandl.Extensions/ServiceExtensions/SqlSugarSetup.cs:16`（`server=gateway01.ap-southeast-1.prod.aws.tidbcloud.com;Port=4000;Database=test;...`）。凡 `_sql.Queryable<Xxx>()` / `_sql.Insertable` / `_sql.Deleteable` 均落在此库。下表各页"DB 表"均指此处；**除 QRCodePage 外本批页面无 DB 依赖**。
> - 部分 `*.xaml.cs` 为 **GBK** 编码，已按 GBK 解码核对原文（页面标题/`GalleryPage` 特性文案）。
> - `Notification.*` 为 `Yuandl.ThemeUI` 的通知控件（标题 + 正文，逐字列出）。

---

### 1. 媒体格式转换（FFConverterPage）

- 旧路径：`Views/Pages/Converters/FFConverterPage.xaml`（XAML 119 行 + cs 48 行 + VM 278 行）
- 页面定位：批量把本机音频/视频文件转换为指定输出格式（基于本机 `ffmpeg.exe`），展示转换进度与实时日志。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 输入文件目录文本框（只读） | 数据绑定 | `FFConverterPage.xaml:38-39` → VM `FFConverterPageViewModel.cs:28-29,96` | `InputFolder`；多个文件以 `|` 连接存储（VM:192） |
| 2 | "选择"输入文件按钮 | 点击按钮 | `FFConverterPage.xaml:40` + VM `FFConverterPageViewModel.cs:169-193` | `SelectFilesCommand` 参数 `"Input"`；`OpenFileDialog` `Multiselect=true` |
| 3 | 输出文件目录文本框（只读，Tag=Out） | 数据绑定 | `FFConverterPage.xaml:49-50` → VM `FFConverterPageViewModel.cs:58-59` | `OutFolder` |
| 4 | "选择"输出目录按钮 | 点击按钮 | `FFConverterPage.xaml:51` + VM `FFConverterPageViewModel.cs:195-210` | `SelectFilesCommand` 参数 `"Out"`；`OpenFolderDialog` 初始目录=我的文档 |
| 5 | 输出格式下拉框 | 选择格式 | `FFConverterPage.xaml:55` → VM `FFConverterPageViewModel.cs:34-35,64-72` | `OutFormats` 共 25 项（13 视频 + 12 音频，见交互与状态） |
| 6 | 开始/停止转换按钮（文案随状态切换） | 点击按钮 | `FFConverterPage.xaml:57-70` + VM `FFConverterPageViewModel.cs:77-163` | `StartFormatCommand` 参数 `"Out"`；`IsEnabledStart=True`→"开始转换"，`False`→"停止转换"（Styles 触发器） |
| 7 | 转换中再次点击=取消 | 点击"停止转换" | VM `FFConverterPageViewModel.cs:81-86` | `cancellationTokenSource.Cancel()` 后 `IsEnabledStart=true` 复位 |
| 8 | 校验：输出格式不能为空 | 点开始自动 | VM `FFConverterPageViewModel.cs:89-93` | `Notification.Warning("友情提示", "要转换的格式不能为空.")` |
| 9 | 过滤待转换文件 | 点开始自动 | VM `FFConverterPageViewModel.cs:96` | 仅保留"扩展名∈OutFormats 且 ≠ OutFormat"的文件（转成大写比对，子串取 1..） |
| 10 | 校验：媒体文件夹不能为空 | 点开始自动 | VM `FFConverterPageViewModel.cs:97-101` | 过滤后无文件 → `Notification.Warning("友情提示", "媒体文件夹不能为空.")` |
| 11 | 校验：输出文件夹不能为空 | 点开始自动 | VM `FFConverterPageViewModel.cs:104-108` | `Notification.Warning("友情提示", "输出文件夹不能为空.")` |
| 12 | 初始化转换状态 | 点开始自动 | VM `FFConverterPageViewModel.cs:111-113` | 新建 CTS，`IsEnabledStart=false`，`FileList.Clear()` |
| 13 | 逐文件构造 MediaFileInfo | 点开始自动 | VM `FFConverterPageViewModel.cs:116-131` | FileName 去扩展名、InputPath、OutPath=`OutFolder\{原名}.{小写格式}`、FileType=`.{小写}`、Size=`FileHelper.FormatSize(fileInfo.Length)` |
| 14 | 转换参数固定值 | 点开始自动 | VM `FFConverterPageViewModel.cs:134-140` | `MaxVideoDuration=30s`、`VideoAspectRatio=R16_9`、`VideoSize=Hd1080`、`AudioSampleRate=Hz44100`（**硬编码，用户不可改**） |
| 15 | FFmpeg 引擎初始化 | 每文件自动 | VM `FFConverterPageViewModel.cs:143-147` | `new Engine(Path.Combine(Directory.GetCurrentDirectory(),"ffmpeg.exe"))`；注册 Progress/Data/Error/Complete |
| 16 | 异步执行转换 | 每文件自动 | VM `FFConverterPageViewModel.cs:150-161` | `Task.Run(async () => await ffmpeg.ConvertAsync(...))`；异常时 `cancellationTokenSource.Cancel()` + `IsEnabledStart=true` |
| 17 | 文件列表（GridView） | 数据绑定 | `FFConverterPage.xaml:74-98` → VM `FFConverterPageViewModel.cs:46-47` | 列：文件名称/格式/进度/大小(`SizeKb` + "/" + `Size`)/时长/质量/输出路径 |
| 18 | 进度事件回填 | ffmpeg Progress 事件 | VM `FFConverterPageViewModel.cs:221-238` | 置 `IsEnabledStart=false`；按输出文件名匹配行，写 TotalDuration(`hh:mm:ss`)/ProgressValue(`{0:F2}%`)/Fps/Frame/SizeKb/Bitrate；并输出两行日志 |
| 19 | 数据事件输出日志 | ffmpeg Data 事件 | VM `FFConverterPageViewModel.cs:245-246` | `TextBoxEvent.Invoke("OnData事件[{Input.Name} => {Output?.Name}]: {Data}")` |
| 20 | 完成事件输出日志 | ffmpeg Complete 事件 | VM `FFConverterPageViewModel.cs:253-256` | `"OnComplete事件Completed conversion from {Input.Name} to {Output?.Name}"` |
| 21 | 错误事件处理 | ffmpeg Error 事件 | VM `FFConverterPageViewModel.cs:263-275` | 置 `IsEnabledStart=true`；日志含 ExitCode/InnerException；回填行 ExitCode/InnerException |
| 22 | 日志行上限 500 行 | 每次日志自动 | `FFConverterPage.xaml.cs:36-39` | 超出时移除首行（`logParagraph.Inlines`） |
| 23 | 日志自动滚动到底 | 每次日志自动 | `FFConverterPage.xaml.cs:42-45` | 遍历到 RichTextBox 后 `ScrollToEnd()` |
| 24 | 日志前缀时间戳 | 每次日志自动 | `FFConverterPage.xaml.cs:32` | 格式 `HH:mm:ss > {text}\n` |
| 25 | 进入页面绑定日志委托 | 页面 Loaded | `FFConverterPage.xaml.cs:20-23` + `FFConverterPage.xaml:10` | `ViewModel.TextBoxEvent += ConsoleWriteLog` |
| 26 | 离开页面取消转换 | 页面 Unloaded | `FFConverterPage.xaml.cs:24-27` + `FFConverterPage.xaml:10` | `ViewModel.cancellationTokenSource?.Cancel()` |
| 27 | 日志区域 | 数据展示 | `FFConverterPage.xaml:111-117` | RichTextBox 只读、FlowDocument `logParagraph`、行高 26 |
| 28 | 上下分栏拖拽 | 拖动 GridSplitter | `FFConverterPage.xaml:101-109` | `ShowsPreview=true`，行方向 |

#### 交互与状态
- 默认值：`OutFormat=""`（空）、`IsEnabledStart=true`、`InputFolder=""`、`OutFolder=""`。
- **输出格式清单（25 项，逐字）**：
  - 视频（13）：`MP4`、`AVI`、`MKV`、`MOV`、`WMV`、`FLV`、`WEBM`、`MPEG`、`M4V`、`TS`、`3GP`、`F4V`、`RMVB`
  - 音频（12）：`MP3`、`WAV`、`M4A`、`AAC`、`FLAC`、`OGG`、`WMA`、`ALAC`、`AIFF`、`PCM`、`AC3`、`DSD`
- 输入对话框过滤（逐字）：
  - `视频文件|*.mp4;*.avi;*.mkv;*.mov;*.wmv;*.flv;*.webm;*.mpeg;*.m4v;*.ts;*.3gp;*.f4v;*.rmvb`
  - `音频文件|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg;*.wma;*.alac;*.aiff;*.pcm;*.ac3;*.dsd`
  - `所有文件|*.*`
- 错误/提示原文（逐字，均为 `Notification.Warning`，标题"友情提示"）：`"要转换的格式不能为空."`、`"媒体文件夹不能为空."`、`"输出文件夹不能为空."`
- 状态联动：转换开始后按钮变"停止转换"；Error 或手动取消或异常均把 `IsEnabledStart` 复位为 `true`。
- 无任何 MessageDialog/成功通知；界面反馈仅靠文件列表进度与日志。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | 无 | — | — |
| 配置文件 | 无 | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | 输入文件所在目录 / `OutFolder` 输出目录 | 读取源、写出目标 | `OutFolder\{文件名}.{小写格式}` |
| 网络服务 | 无 | — | — |
| AppData 目录 | 无 | — | — |

#### 外部依赖
- NuGet 包：`FFmpeg.NET`（未走 NuGet，引用 `..\lib\FFmpeg.NET.dll`，见 `Yuandl.ToolsApp.csproj:39-41`）。UI 依赖 `Yuandl.ThemeUI` 2.0.7。
- 外部 CLI / 二进制：**`ffmpeg.exe`**，路径=`{当前工作目录}\ffmpeg.exe`（`Directory.GetCurrentDirectory()`）；调用形态 `ffmpeg [转换参数] -i input output`（由 FFmpeg.NET 组装）。**须随程序目录部署**。
- 硬件 / 设备：无。
- 网络 / 第三方 API：无。

#### 实现要点与风险
- `ffmpeg.exe` 需与宿主工作目录同级；WebView2 宿主下"当前工作目录"可能不是 exe 目录，迁移需显式定位。
- 转换参数（分辨率 1080P、时长上限 30s、码率/采样率）全部硬编码且无 UI 可调 —— 新端如需开放属**新增功能**，不能减少既有默认行为。
- `OutFormats` 的过滤逻辑用 `Path.GetExtension(a).ToUpper().Substring(1)`，对无扩展名文件会抛异常（未捕获），迁移需等价容错或修正（确认）。
- `FileList` 在多文件并发下由多个 `Task.Run` 同时写入同一集合，且进度事件跨线程回填 —— 存在竞态，前端需串行化或加锁。
- 输出"格式"仅按扩展名改写并交给 ffmpeg，ffmpeg 不支持时由 Error 事件兜底。
- 日志 500 行截断在 code-behind 中，前端需在视图层实现等价截断。

#### 未决问题
- `ffmpeg.exe` 是否随新宿主打包、以何方式定位（相对 exe 目录 vs 用户选择）。
- 转换参数是否要开放为可配置（旧实现不可配）。
- 多文件并发是否保留（旧实现无并发上限，风险较高）。

---

### 2. Ico转换（IcoConverterPage）—— ✅ 已结案（2026-10-10）

> **结论：平移（非重做）。** 16 个功能点全部搬运，唯一实质改动是"缩放与 PNG 编码改由前端 canvas 承担"，
> 宿主只新增一处 `file.WriteBase64`（此前只有 `WriteText`，写二进制会被 UTF-8 编码器改写）。
> 实现与差异登记见 **README §6.51**。
>
> **判据与基准**：`tools/oracle-ico` 直接 `Compile Include` 旧 `IconManager.cs`（旧文件 import 的两个
> 命名空间与一处 `IsNullOrEmpty` 扩展由 `LegacyStubs.cs` 提供语义等价空壳），产出的 ICO **头 22 字节**
> 与前端逐字节比对 —— 白名单恰好一项（`[14..17]` 内嵌 PNG 字节数，GDI+ 与 canvas 的编码器必然不同）。
>
> **基准抓到的两处旧版问题**：
> ① 旧模板 `ICON_HEAD_TEMPLATE` 的**图像数据偏移字段恒为 `0`**（规范要求 22；同一文件里另一个函数
> `ConvertImageToIco` 写的却是 22，说明是"漏填"）→ **照留**，因为单图标 ICO 的偏移被 Windows 加载器
> 忽略，改掉会让每个输出文件的字节都与旧版不同；测试里有专门一条把它显式钉住。
> ② **256×256 被硬拒**（`if (iconSize.Width > 255 …) return false;`）而 VM **丢弃返回值**、照样弹
> "转换成功" → 用户看到成功但磁盘上没有文件；同源问题还有「另存为**不校验尺寸**」。三者均修正为
> "允许 256（头里宽高记 0）"+"失败如实报错"。
>
> **其余有意差异**：另存成功文案的拼写 `seve successful!` → `save successful!`；图片路径框由只读改为可编辑
> （能粘贴路径，也便于自动化）。预览的拖动/滚轮缩放语义（滚轮以鼠标为锚点、上限"不超过容器"）
> 按旧 `UIElementMoveManager` 等价实现。

- 旧路径：`Views/Pages/Converters/IcoConverterPage.xaml`（XAML 52 行 + cs 23 行 + VM 186 行）
- 页面定位：把图片（png/jpg/jpeg/bmp）转换为单尺寸 `.ico` 图标，支持文件选择、拖拽入图、另存为，并可拖动/缩放预览图。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 图片路径文本框（只读） | 数据绑定 | `IcoConverterPage.xaml:22` → VM `IcoConverterPageViewModel.cs:18-19` | `ImagePathTextBox` |
| 2 | "选择图片"按钮 | 点击按钮 | `IcoConverterPage.xaml:23` + VM `IcoConverterPageViewModel.cs:61-80` | `SelectImageCommand`，Appearance=Warning；`OpenFileDialog` 过滤 `Image Files|*.png;*.jpg;*.jpeg;*.bmp|All Files|*.*`，Title `Select an Image` |
| 3 | 选择后即时预览 | 选图后自动 | VM `IcoConverterPageViewModel.cs:73-78` | 用 `BitmapImage`+`UriSource` 生成并在 `ImageSource` 显示 |
| 4 | 尺寸下拉框 | 选择尺寸 | `IcoConverterPage.xaml:24` → VM `IcoConverterPageViewModel.cs:30-31,42-55` | `SizeComboBox` 为 `DataItem` 列表，Text=`16x16/24x24/32x32/48x48/64x64/128x128/256x256`，Value=对应整数；`SelectedValue=SelectedValue` 默认 `-1` |
| 5 | "转换"按钮 | 点击按钮 | `IcoConverterPage.xaml:26` + VM `IcoConverterPageViewModel.cs:86-112` | `ConvertToIcoCommand`，Appearance=Primary；输出到**源图同目录同名 `.ico`** |
| 6 | 校测：未选图片 | 点转换/另存自动 | VM `IcoConverterPageViewModel.cs:89-93,122-126` | `Notification.Warning("友情提示", "请选择一个图像文件.")` |
| 7 | 校验：未选尺寸 | 点转换自动 | VM `IcoConverterPageViewModel.cs:95-99` | `Notification.Warning("友情提示", "请选择要输出的Ico大小.")` |
| 8 | 转换成功通知 | 点转换成功 | VM `IcoConverterPageViewModel.cs:106` | `Notification.Success("友情提示", $"转换成功！文件已保存到  {outputPath}.")`（注意"到"后有两个空格） |
| 9 | 转换失败通知 | 点转换异常 | VM `IcoConverterPageViewModel.cs:108-111` | `Notification.Error("错误提示", $"Error: {ex.Message}")` |
| 10 | "另存为"按钮 | 点击按钮 | `IcoConverterPage.xaml:27` + VM `IcoConverterPageViewModel.cs:118-147` | `SaveImageCommand`；`SaveFileDialog` 过滤 `Icon Files|*.ico|All Files|*.*`，Title `Save ICO File As` |
| 11 | 另存成功通知 | 另存成功 | VM `IcoConverterPageViewModel.cs:140` | `Notification.Success("友情提示", $"seve successful! File saved to {outputPath}.")`（**原文拼写 `seve`**） |
| 12 | 另存失败通知 | 另存异常 | VM `IcoConverterPageViewModel.cs:142-145` | `Notification.Error("错误提示", $"Error: {ex.Message}")` |
| 13 | 拖拽入图 | 拖文件到虚线框 | `IcoConverterPage.xaml:30-35` + VM `IcoConverterPageViewModel.cs:152-185` | `Drop` 事件经 `InvokeCommandAction` 调 `FileDropCommand`（`PassEventArgsToCommand=True`）；取 `files[0]`，`File.Exists` 校验 |
| 14 | 拖拽格式校验 | 拖入非图片 | VM `IcoConverterPageViewModel.cs:165-180` | 仅允许 `.png/.jpg/.jpeg/.bmp`；否则 `Notification.Warning("文件类型错误", "只支持以下图片格式：.png, .jpg, .jpeg, .bmp")` |
| 15 | 图片预览区（虚线边框 + 棋盘底纹） | 数据绑定 | `IcoConverterPage.xaml:30-49` | `AllowDrop=True`，背景 `/Assets/img/dataimage.png` 平铺；`ui:Image myImage` 绑定 `ImageSource` |
| 16 | 预览图可拖拽/缩放 | 进入页面自动 | `IcoConverterPage.xaml.cs:21` + `IcoConverterPage.xaml:10` | `Loaded` 调 `UIElementMoveManager.DragMove(myImage)`（左键拖动 + 滚轮缩放 0.5~容器大小） |

#### 交互与状态
- 默认值：`ImagePathTextBox=""`、`SelectedValue=-1`（未选尺寸）、`ImageSource=null`。
- 尺寸选项（7 档）：`16x16/24x24/32x32/48x48/64x64/128x128/256x256`。
- 转换输出路径：`Path.ChangeExtension(源图路径, ".ico")`（与源图同目录）。
- 底层实现 `IconManager.ConvertImageToIcon` 限制 `iconSize ≤ 255`（`Yuandl.Extensions/IconManager.cs:526-529`），而 UI 允许选 **256x256** —— 选 256 会**静默返回 false**（`ConvertImageToIcon` 返回 false 但 VM 不判断返回值，仍弹"转换成功"）—— **旧实现的怪癖/Bug**。
- 错误提示原文（逐字）：`"请选择一个图像文件."`、`"请选择要输出的Ico大小."`、`"转换成功！文件已保存到  {outputPath}."`、`"seve successful! File saved to {outputPath}."`、`"Error: {ex.Message}"`、`"只支持以下图片格式：.png, .jpg, .jpeg, .bmp"`。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | 无 | — | — |
| 配置文件 | 无 | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | 源图片目录；转换默认输出同目录 `.ico`；另存对话框指定路径 | 读图 / 写 ico | `.ico`（ICO 文件头 + PNG 数据，见 `IconManager.cs:509-567`） |
| 网络服务 | 无 | — | — |
| AppData 目录 | 无 | — | — |

#### 外部依赖
- NuGet 包：无专用包（用 `System.Drawing.Common` / `System.Windows.Media.Imaging`，随 WPF 提供）。UI 依赖 `Yuandl.ThemeUI` 2.0.7。
- 外部 CLI / 二进制：无。
- 硬件 / 设备：无。
- 网络 / 第三方 API：无。

#### 实现要点与风险
- 选 256x256 时底层函数直接返回 false 但 UI 仍报成功（见上），迁移需决定"等价保留"还是修正。
- `UIElementMoveManager` 为**静态单例实现**（`Yuandl.Extensions/Mouse/UIElementMoveManager.cs`），同一时刻只服务一个元素；QRCode 页在 Loaded 里连续调两次 `DragMove`（`myImage`、`myImage1`），第二次因 `element != null` 被**忽略** —— 静态状态串页风险，前端需为每元素独立绑定。
- ICO 生成是手写文件头拼接（`ICON_HEAD_TEMPLATE` + PNG 数据），仅支持单尺寸；PNG 存储 32 位深。
- 拖拽校验只认 `.png/.jpg/.jpeg/.bmp`，但选择对话框过滤相同，二者一致。

#### 未决问题
- 256x256 的"假成功"行为是否修正。
- 是否需要支持多尺寸 ICO（旧实现仅单尺寸）。

---

### 3. QrCode加密/解密（QRCodePage）—— ✅ 已结案（2026-10-10）

> **结论：平移（非重做）。** 51 个功能点全部落地，**本工程首个把生成物钉到「逐字节全等」的页面**
> —— 差异集合恰好为空（41 条生成 / 21 条识别 / 11 条转换器往返 / 25 条数字校验 / 7 个扩展名另存为）。
> 实现与差异登记见 **README §6.54**。
>
> **判据与基准**：`tools/oracle-qrcode` 原样 `Compile Include` 旧 `BarcodeHelper.cs` / `ImageHelper.cs` /
> `BarCodeModel.cs` / `BarCodeModelConverter.cs` / `NumberValidationRule.cs` / `BarCode_Info.cs` /
> `CodeTypeEnum.cs`（基准 = 旧实现本人）。新宿主用**同版本** `ZXing.Net 0.16.9` +
> `ZXing.Net.Bindings.Windows.Compatibility 0.16.12` + `System.Drawing.Common 8.0.10` +
> `OpenCvSharp4 4.10.0.20241108`（**版本漂移一次出图字节就变**），PNG 的 SHA256 + Base64 长度 + 像素尺寸全等。
>
> **基准 + 远程库基线联查抓到两处旧版缺陷（已登记 README §6.54）**：
> ① **「保存」与「识别」的入库从未成功过一次** —— 旧版把 PNG 的 Base64 直接写进 `BarCode_Info.ImgSource`，
> 而该列是 `varchar(255)`，远程库开着 `STRICT_TRANS_TABLES`，必然抛 1406（Data too long）；又被旧
> `App.xaml.cs` 全局异常处理器里的 `e.Handled = true` **静默吞掉**（文件已落盘但不弹成功提示、不刷历史），
> 表里至今 **0 行**。→ 走**最小 DDL**：图落本地盘，`ImgSource` 只存**相对路径**（旧 `Base64ToImageConverter`
> 本就支持"含 `\` 的字符串当路径"，只是旧版没走通），并把 `Content` / `LogoSource` / `PicUrl` 三列放宽为 `text`。
> ② **`BarCode_Info.BarcodeType` 是 `public` 字段、不是属性 → 从不落库**。SqlSugar 只映射属性，库里根本没这一列，
> 三个历史表格的「类型」列恒显示字段初始值 `CODE_128`；而 `BarCodeModelConverter` 两个方向都在读写它 ——
> 判定为**漏写 `{ get; set; }` 的笔误**，按缺陷修复：补列 `BarcodeType varchar(50) NOT NULL DEFAULT 'CODE_128'`、实体改为属性。
> 上述 DDL 由 `tools/migrate-barcode-ddl.py` 一次做齐（幂等、执行前自动备份），`BarCode_Info` 16 → **17 列**（0 行，无数据迁移）。
>
> **端到端（`tools/verify-qrcode.mjs`，95 项）另抓到三个「静态看不出」的真问题**：
> ① **本地图片仓库路径基准错一层**（`Save` 返回 `BarCode\x.png`，`TryResolve` 又拼在已含 `BarCode` 的 `Root` 后 →
> `…\BarCode\BarCode\x.png`，导致对自家产出**永远读不回/删不掉**）→ 拆 `BaseDir` / `Root`；
> ② **`el-tabs` 不写 `name` 时首屏一个 pane 都不渲染**（`tab-nav` 把 `pane.index` 赋成字符串 `` `${i}` ``，
> 而 `active = currentName === (props.name ?? index)` 用 `===` → 数字 `0 !== "0"`）→ 三个 pane 显式 `name`；
> ③ **`v-on="obj"` 的键名必须是原生事件名**，写成 `onPointerDown` 会被 `toHandlers` 转成 `on:onPointerDown`
> 这种逐字事件名 → **监听永不存在的事件、静默失效** → 改原生键名 + 补 `pointercancel`。
> 另修掉旧 `UIElementMoveManager` 静态单例导致的「两个预览图只有一个能拖」（本页风险 #51 的正式修复）。
>
> **等价保留 / 有意差异**：`seve successful!` 拼写按旧版**照留**（逐字节判据的一部分）；摄像头**不自动识别**（只预览）
> 保持等价；`NumberValidationRule` 用 JS 复刻（.NET `Regex.IsMatch(@"^\d+$")` 的 Unicode 语义：`１２３` / `١٢٣` /
> `１２3` / `٣4` 合法、`"12\n"` 合法而 `"12\r\n"` 不合法、`¼`/`²`/`①` 不合法）；AZTEC **传容错等级必抛
> `InvalidCastException`**（条形码页签必须传空级别，照留）。功能点 51 条见下表，逐条均已落地。

- 旧路径：`Views/Pages/Encoding/QRCodePage.xaml`（XAML 378 行 + cs 31 行 + VM 486 行）
- 页面定位：三标签页工具——生成条形码 / 生成二维码（含前景背景色、Logo、容错等级）/ 识别条形码二维码（摄像头扫码 + 图片解析），历史记录持久化到数据库。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 三个标签页（条形码/二维码/识别） | 切换 Tab | `QRCodePage.xaml:23-376` → VM `QRCodePageViewModel.cs:98-107` | `TabSelectedIndex` setter 触发 `InitData()`；索引 0=BarCode、1=QrCode、2=None |
| 2 | 条形码-格式下拉框 | 选择格式 | `QRCodePage.xaml:43` → VM `QRCodePageViewModel.cs:80-81,156-169` | `CmbEncoderType` = `MultiFormatWriter.SupportedWriters` **排除 QR_CODE**；绑定 `BarModel.BarcodeType` |
| 3 | 条形码-宽度 NumberBox | 输入 | `QRCodePage.xaml:45` → VM `QRCodePageViewModel.cs:62-63` | 绑定 `BarModel.Width`，Min=100，默认 300 |
| 4 | 条形码-高度 NumberBox | 输入 | `QRCodePage.xaml:47` | `BarModel.Height`，Min=20，默认 100 |
| 5 | 条形码-边距 NumberBox | 输入 | `QRCodePage.xaml:49` | `BarModel.Margin`，Min=0，默认 2 |
| 6 | 条形码-内容输入框（数字校验） | 键盘输入 | `QRCodePage.xaml:52-60` + `Validation/NumberValidationRule.cs:9-18` | `BarModel.Content`，`UpdateSourceTrigger=PropertyChanged`；校验规则 `NumberValidationRule`（非数字报"输入只能为数字！"） |
| 7 | 条形码-预览图 | 数据绑定 | `QRCodePage.xaml:72-79` | `BarModel.ImgSource` 经 `Base64ToImageConverter`；可拖拽/缩放（`myImage`） |
| 8 | "生成条码"按钮 | 点击按钮 | `QRCodePage.xaml:83` + VM `QRCodePageViewModel.cs:274-320` | `EncodeQRCodeCommand` 参数 `"barcode"`，Primary |
| 9 | "保存"条码按钮 | 点击按钮 | `QRCodePage.xaml:84` + VM `QRCodePageViewModel.cs:239-268` | `SaveImageCommand` 参数 `"barcode"`，Success |
| 10 | 条形码历史记录列表 | 数据绑定 | `QRCodePage.xaml:88-120` → VM `QRCodePageViewModel.cs:92-93` | 列：条码(缩略图)/内容/宽度/高度/类型/边距/背景色/前景色 |
| 11 | 历史记录右键"删除"菜单项 | 右键列表项 → 删除 | `QRCodePage.xaml:92-96` + VM `QRCodePageViewModel.cs:196-205` | Icon=Delete24；`DeleteItemCommand`；未选中时报 `"请先选中一条数据."` |
| 12 | 选中历史项回填参数 | 选中列表项 | `QRCodePage.xaml:89` + VM `QRCodePageViewModel.cs:112-134` | `SelectedItem` setter 按当前 Tab 调 `ToBarCodeModel()` 回填 Bar/QR/AzModel |
| 13 | 二维码-宽度 NumberBox | 输入 | `QRCodePage.xaml:149` → VM `QRCodePageViewModel.cs:68-69` | `QrModel.Width`，Min=100，默认 300 |
| 14 | 二维码-高度 NumberBox | 输入 | `QRCodePage.xaml:151` | `QrModel.Height`，Min=20，默认 300 |
| 15 | 二维码-边距 NumberBox | 输入 | `QRCodePage.xaml:153` | `QrModel.Margin`，Min=0，默认 2 |
| 16 | 二维码-容错等级下拉框 | 选择等级 | `QRCodePage.xaml:155` → VM `QRCodePageViewModel.cs:86-87,164-168` | `ErrorLevels` = `M,L,H,Q`（注意顺序）；`DisplayMemberPath=Name`，`IsEditable=True`；默认 `ErrorCorrectionLevel.H` |
| 17 | 二维码-前景色按钮 | 点击弹出取色器 | `QRCodePage.xaml:157-174` + VM `QRCodePageViewModel.cs:350-361` | `ColorSelectCommand` 参数 `"Foreground"`；背景色经 `ColorToBrushConverter` 显示 `QrModel.Foreground` |
| 18 | 前景色 ColorPicker（Flyout 内） | 拖动/选择颜色 | `QRCodePage.xaml:165-171` + VM `QRCodePageViewModel.cs:377-388` | `ColorChanged` → `ColorChangedCommand`（参数=ColorPicker，控件名含 `Foreground` 时写 `QrModel.Foreground`） |
| 19 | 前景色 Flyout 关闭 | 关闭弹出层 | `QRCodePage.xaml:160-162` + VM `QRCodePageViewModel.cs:366-371` | `FlyoutClosedCommand` → `ForegroundFlyout=BackgroundFlyout=false` |
| 20 | 二维码-背景色按钮 | 点击弹出取色器 | `QRCodePage.xaml:176-193` | `ColorSelectCommand` 参数 `"Background"` |
| 21 | 背景色 ColorPicker | 选择颜色 | `QRCodePage.xaml:184-190` + VM `QRCodePageViewModel.cs:377-388` | 控件名含 `Background` 时写 `QrModel.Background` |
| 22 | 背景色 Flyout 关闭 | 关闭弹出层 | `QRCodePage.xaml:178-181` | 同 `FlyoutClosedCommand` |
| 23 | "上传Logo"按钮（按钮背景即 Logo 预览） | 点击按钮 | `QRCodePage.xaml:195-208` + VM `QRCodePageViewModel.cs:211-233` | `SelectImageCommand` 参数 `"logo"`；按钮 `Background` 绑定 `QrModel.LogoSource` 经 `Base64ToImageConverter` |
| 24 | 二维码-内容输入框 | 键盘输入 | `QRCodePage.xaml:212` → VM `QRCodePageViewModel.cs:68-69` | `QrModel.Content` |
| 25 | "生成"二维码按钮 | 点击按钮 | `QRCodePage.xaml:213` + VM `QRCodePageViewModel.cs:274-320` | `EncodeQRCodeCommand` 参数 `"qrcode"`，Primary |
| 26 | "保存"二维码按钮 | 点击按钮 | `QRCodePage.xaml:214` + VM `QRCodePageViewModel.cs:239-268` | `SaveImageCommand` 参数 `"qrcode"`，Success |
| 27 | 二维码-预览图 | 数据绑定 | `QRCodePage.xaml:222-229` | `QrModel.ImgSource`；可拖拽/缩放（`myImage1`） |
| 28 | 二维码历史记录列表 | 数据绑定 | `QRCodePage.xaml:233-266` | 列同上 |
| 29 | 识别-摄像头下拉框 | 选择设备 | `QRCodePage.xaml:287` → VM `QRCodePageViewModel.cs:32-39` | `CaptureDevices` / `CaptureDeviceIndex`（默认 0） |
| 30 | "刷新摄像头"按钮 | 点击按钮 | `QRCodePage.xaml:288` + VM `QRCodePageViewModel.cs:393-402` | `ReloadCaptureDeviceCommand`；`GetVideoCaptureDevices()` 逐个 `VideoCapture(idx)` 探测；无设备 → `"选择的摄像头不存在，请刷新重新获取摄像头！"` |
| 31 | 打开/关闭摄像头按钮（文案随状态） | 点击按钮 | `QRCodePage.xaml:289-304` + VM `QRCodePageViewModel.cs:407-422` | `ToggleCaptureCommand`；`IsStart=False`→"打开摄像头"(Success)，`True`→"关闭摄像头"(Error) |
| 32 | 开启摄像头校验设备 | 点打开自动 | VM `QRCodePageViewModel.cs:409-419` | `CaptureDeviceIndex==-1` → `Notification.Warning("错误提示", "请选选择一个摄像头设备")`（**原文重复"选选"**） |
| 33 | 摄像头实时预览 | 开启后自动 | `QRCodePage.xaml:307-309` + VM `QRCodePageViewModel.cs:449-485` | `CamSource`；`VideoCapture` 分辨率设 400x400，每帧 `Task.Delay(200)` |
| 34 | 摄像头打不开提示 | 开启失败 | VM `QRCodePageViewModel.cs:461-465` | `Notification.Error("摄像头打不开", "摄像头故障")` |
| 35 | 识别-图片路径框（只读） | 数据绑定 | `QRCodePage.xaml:319` → VM `QRCodePageViewModel.cs:74-75` | `AzModel.PicUrl` |
| 36 | "解析"按钮 | 点击按钮 | `QRCodePage.xaml:320` + VM `QRCodePageViewModel.cs:326-344` | `DecodeQRCodeCommand`，Primary；`BarcodeHelper.ParseBarCode` 识别后写 `AzModel.BarcodeType/Content` 并入库 |
| 37 | 解析校验 | 点解析自动 | VM `QRCodePageViewModel.cs:329-333` | `AzModel.PicUrl.Length<=0` → `Notification.Warning("友情提示", "请先选择一张图片.")` |
| 38 | "加载图片"按钮 | 点击按钮 | `QRCodePage.xaml:321` + VM `QRCodePageViewModel.cs:211-233` | `SelectImageCommand` 参数 `""`（走 else 分支：写 `AzModel.PicUrl` + 转 Base64 预览） |
| 39 | 识别-预览图 | 数据绑定 | `QRCodePage.xaml:324-329` | `AzModel.ImgSource` 经 `Base64ToImageConverter` |
| 40 | 识别结果-编码类型 | 数据绑定 | `QRCodePage.xaml:337-338` | `AzModel.BarcodeType` |
| 41 | 识别结果-内容 | 数据绑定 | `QRCodePage.xaml:340` | `AzModel.Content` |
| 42 | 识别历史记录列表 | 数据绑定 | `QRCodePage.xaml:345-372` | 列：识别条码/二维码(缩略图)/识别内容/识别类型；右键删除同 #11 |
| 43 | 历史记录加载/过滤 | Tab 切换自动 | VM `QRCodePageViewModel.cs:174-191` | 查全表 `BarCode_Info` 后按 `CodeType` 过滤到 `Items`；切到第 3 页时自动 `ReloadCaptureDeviceCommand` |
| 44 | 保存生成结果入库 | 保存时自动 | VM `QRCodePageViewModel.cs:261-263` | `BarModel/QrModel.ToBarCodeInfo()` 后 `_sql.Insertable(barCode).ExecuteCommand()` |
| 45 | 识别结果入库 | 解析时自动 | VM `QRCodePageViewModel.cs:341` | `_sql.Insertable(AzModel.ToBarCodeInfo()).ExecuteCommand()` |
| 46 | 历史删除入库 | 删除时 | VM `QRCodePageViewModel.cs:203` | `_sql.Deleteable(SelectedItem).Where(a => a.Id == SelectedItem.Id).ExecuteCommand()` |
| 47 | 条形码长度校验（EAN13/8、UPC_A/E） | 点生成自动 | VM `QRCodePageViewModel.cs:278-297` | EAN_13 需 12 位、EAN_8 需 7 位、UPC_A 需 11 位、UPC_E 需 7 位，否则 `Notification.Warning("友情提示", ...)` |
| 48 | 生成异常处理 | 点生成异常 | VM `QRCodePageViewModel.cs:316-319` | `Notification.Error("错误提示", $"生成QRCode时出现异常，异常：{ex.Message}")` |
| 49 | 保存校验位图源为空 | 点保存自动 | VM `QRCodePageViewModel.cs:242-247` | `Notification.Warning("友情提示", "ImageSource必须是位图源.")` |
| 50 | 保存成功通知 | 点保存成功 | VM `QRCodePageViewModel.cs:264` | `Notification.Success("友情提示", $"seve successful! File saved to {outputPath}.")`（同样拼写 `seve`） |
| 51 | 预览图可拖拽/缩放 | 进入页面自动 | `QRCodePage.xaml.cs:23-28` + `QRCodePage.xaml:14` | `Loaded` 连调两次 `UIElementMoveManager.DragMove(myImage)`、`DragMove(myImage1)`；**第二次被静态单例忽略**（见风险） |

#### 交互与状态
- 默认值：`BarModel`(`CodeType=BarCode`,`Width=300`,`Height=100`,`Margin=2`,`BarcodeType=CODE_128`)；`QrModel`(`Width=300`,`Height=300`,`Margin=2`,`BarcodeType=QR_CODE`,`ErrorLevel=H`)；`AzModel`(`CodeType=None`)。
- 颜色默认：前景 `Colors.Black`、背景 `Colors.White`（`Models/BarCodeModel.cs:44,47`）。
- 容错等级顺序（逐字）：`M`、`L`、`H`、`Q`。
- 条形码格式集合 = ZXing `MultiFormatWriter.SupportedWriters` 去掉 `QR_CODE`（运行时决定，非静态清单）。
- 校验提示原文（逐字）：`"请先选中一条数据."`、`"选择的摄像头不存在，请刷新重新获取摄像头！"`、`"请选选择一个摄像头设备"`、`"摄像头故障"`、`"请先选择一张图片."`、`"输入信息必须是12位数字，不能有字母."`、`"输入信息必须是7位数字，不能有字母."`、`"输入信息必须是11位数字，不能有字母."`、`" 输入信息必须是7位数字，不能有字母，且第一位只能是0或1."`（UPC_E 前有一个空格）、`"ImageSource必须是位图源."`、`"生成QRCode时出现异常，异常：{ex.Message}"`、`"seve successful! File saved to {outputPath}."`。
- 保存文件过滤（逐字）：`PNG *.png|*.png|BMP *.bmp|*.bmp|JPG *.jpg|*.jpg|all files *.*|*.*`，`DefaultExt="*.bmp"`，Title `保存图像`。
- 选图对话框过滤（逐字）：同上一行；Title `Select an Image`。
- 属性变更逻辑：`TabSelectedIndex` 变更 → `InitData()`；`SelectedItem` 变更 → 按 Tab 回填模型。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | `BarCode_Info`（`Yuandl.Entity/Models/BarCode_Info.cs`） | 二维码/条形码历史记录持久化 | 远端 TiDB（MySQL）`test` 库，SqlSugar；字段 Content/PicUrl/CodeType/Width/Height/Margin/Foreground/Background/ErrorLevel/LogoSource/ImgSource/BarcodeType |
| 配置文件 | 无 | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | 保存路径（SaveFileDialog 选择）；选择图片路径 | 读图 / 写图 | PNG/BMP/JPG/任意；生成图以 Base64 存于模型与 DB |
| 网络服务 | 无 | — | — |
| AppData 目录 | 无 | — | — |
| 硬件 / 设备 | 摄像头（`OpenCvSharp` `VideoCapture` 逐索引进设备） | 实时扫码预览 | 分辨率尝试设为 400x400 |

#### 外部依赖
- NuGet 包：`OpenCvSharp4` 4.10.0.20241108、`OpenCvSharp4.Extensions` 4.10.0.20241108、`OpenCvSharp4.runtime.win` 4.10.0.20241108、`OpenCvSharp4.WpfExtensions` 4.10.0.20241108（摄像头）；`ZXing`（经 `BarcodeHelper` 生成/解析，随 `Yuandl.Extensions`）；`SqlSugar`（经 `Yuandl.Extensions`）。UI 依赖 `Yuandl.ThemeUI` 2.0.7。
- 外部 CLI / 二进制：无（摄像头用 OpenCV 原生库）。
- 硬件 / 设备：**摄像头**（枚举/直播帧）。
- 网络 / 第三方 API：无。

#### 实现要点与风险
- **唯一有 DB 依赖**的本批页面：表 `BarCode_Info` 在远端 TiDB；WebView2 端需经宿主代理访问 DB，禁止前端直连。
- 三标签页的历史记录**共用同一 `Items` 集合**，靠 `CodeType` 过滤区分（`InitData` 每次清空重建）。
- `SelectedItem` setter 里 `if (value != null)` 才回填，取消选中一律忽略。
- **UB：`QRCodePage.xaml.cs` 对 `myImage1` 的 `DragMove` 因静态单例 `UIElementMoveManager.element != null` 被忽略**，实际只有第一个预览图可拖拽；迁移应改为每元素独立绑定。
- 摄像头循环 `while(true)` + `Task.Delay(200)`，靠 `cancellationToken` 退出；关闭时 `cancellationToken.Cancel()`（未 `Dispose`）。
- 生成流程图 `BarcodeHelper.GenerateQRCode`（`Yuandl.Extensions/Helpers/BarcodeHelper.cs:32-64`）以 ZXing `BarcodeWriter<Bitmap>` + `BitmapRenderer`（前景/背景色）出图，Logo 大小=二维码宽度 1/5、居中绘制（仅 qrcode 传 Logo，条形码传 `""`）。
- 校验用的是 `BarModel.Content.Length`，而 `NumberValidationRule` 仅拦非数字，**EAN 类长度规则由 VM 手写**；用户输入字母由 XAML 校验规则拦截（界面红框提示），但 VM 内仍可能收到旧值。
- ICO/QR 保存成功的英文 `seve` 拼写为原文，前端要么照抄要么统一修正（需确认）。
- 识别历史记录列与生成页列不同（识别页仅 3 列）。

#### 未决问题
- 摄像头扫码是否需要"识别到码即停"（旧实现只预览不自动识别）—— 旧实现**不自动识别**，需保持等价。
- 远端 TiDB 连接串为**明文硬编码**（`SqlSugarSetup.cs:16`，含账号密码），新宿主如何安全代理访问。
- `NumberValidationRule` 的界面校验在新端以何种方式复刻（HTML 原生 or 自定义）。

> **✅ 结案答复（2026-10-10）**：
> ① 已按旧实现保持「只预览、不自动识别」等价。
> ② 前端**不直连 DB**：历史改走宿主**通用表桥接**（`hostApi.data.*` → `AppTableRegistry` 白名单，现 12 张表）；
>    连接串配置化在宿主 `appsettings.json`（旧源码明文口令**建议轮换**）。
> ③ `NumberValidationRule` 由前端自研复刻，按 .NET `Regex` 的 Unicode 语义对齐（预言机 25 条数字校验零差异）。

---

### 4. ADB工具（AdbToolPage）—— ✅ 已结案（2026-10-11，README §6.58）

- 旧路径：`Views/Pages/Utility/AdbToolPage.xaml`（XAML 382 行 + cs 19 行 + VM 1025 行）
- 页面定位：Android 设备/模拟器一体化管理页——环境检查与安装、设备启停/连接/重启/截屏/投屏/日志、文件推拉、Shell、APK 安装卸载与应用管理。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | "检查环境"按钮 | 点击按钮 | `AdbToolPage.xaml:78` + VM `AdbToolPageViewModel.cs:630-647` | `CheckEnvironmentCommand`，Success；输出"环境检查通过/未通过" |
| 2 | "安装环境"按钮（可取消） | 点击按钮 | `AdbToolPage.xaml:79` + VM `AdbToolPageViewModel.cs:653-696` | `InstallEnvironmentCommand`，Primary，`CommandParameter`=按钮自身；再次点击变"取消安装"并取消 |
| 3 | "刷新设备"按钮 | 点击按钮 | `AdbToolPage.xaml:80` + VM `AdbToolPageViewModel.cs:601-624` | `RefreshDevicesCommand`，Warning；`IsOperationInProgress` 联动进度条 |
| 4 | "平板启动"复选框 | 勾选 | `AdbToolPage.xaml:84` → VM `AdbToolPageViewModel.cs:58-59` | `IsTablet`（默认 false）；影响启动模拟器的内存/皮肤/类型判定 |
| 5 | "显示系统应用"复选框 | 勾选 | `AdbToolPage.xaml:85` → VM `AdbToolPageViewModel.cs:130-131` | `ShowSystemApps`（默认 false）；影响 `RefreshApps` 的 `-3` 参数 |
| 6 | ADB 路径文本框 | 数据绑定/输入 | `AdbToolPage.xaml:107` → VM `AdbToolPageViewModel.cs:27-28` | `AdbPath` 默认 `"adb"`，构造时改为 `EnvironmentConfig.Paths.FindAdbPath()` |
| 7 | "选择ADB"按钮 | 点击按钮 | `AdbToolPage.xaml:108` + VM `AdbToolPageViewModel.cs:706-719` | `SelectAdbPathCommand`；过滤 `ADB程序|adb.exe|所有文件|*.*`，Title `选择ADB程序` |
| 8 | APK 文件路径文本框 | 输入/显示 | `AdbToolPage.xaml:115` → VM `AdbToolPageViewModel.cs:142-143` | `SelectApkFile` |
| 9 | "选择APK"按钮 | 点击按钮 | `AdbToolPage.xaml:116` + VM `AdbToolPageViewModel.cs:849-862` | `SelectApkFileCommand`；过滤 `APK文件|*.apk|所有文件|*.*`，Title `选择APK文件` |
| 10 | "覆盖安装"复选框 | 勾选 | `AdbToolPage.xaml:119` → VM `AdbToolPageViewModel.cs:147-148` | `IsReinstall`（默认 false）；安装时加 `-r` |
| 11 | "安装APK"按钮 | 点击按钮 | `AdbToolPage.xaml:120` + VM `AdbToolPageViewModel.cs:867-897` | `InstallApkCommand`，Primary，参数=按钮自身；安装期间 `button.IsEnabled=false` |
| 12 | 安装前置校验 | 点安装自动 | VM `AdbToolPageViewModel.cs:870-880` | 无设备/无 APK → `"请选择设备和APK文件..."`；设备不在线 → `"您选择设备不在线..."` |
| 13 | 安装前 kill-server | 点安装自动 | VM `AdbToolPageViewModel.cs:885` | `ExecuteAdbCommandAsync("kill-server")`（先杀再装） |
| 14 | PC 文件路径文本框 | 数据绑定/输入 | `AdbToolPage.xaml:134` → VM `AdbToolPageViewModel.cs:70-71` | `PcFilePath` |
| 15 | "选择"PC 文件按钮 | 点击按钮 | `AdbToolPage.xaml:135` + VM `AdbToolPageViewModel.cs:805-818` | `SelectPcFileCommand`；过滤 `所有文件|*.*`，Title `选择要传输的文件` |
| 16 | 手机文件路径文本框 | 输入 | `AdbToolPage.xaml:138` → VM `AdbToolPageViewModel.cs:76-77` | `PhoneFilePath` |
| 17 | "推送到手机"按钮 | 点击按钮 | `AdbToolPage.xaml:140` + VM `AdbToolPageViewModel.cs:752-775` | `PushFileCommand`；`adb -s {id} push "{pc}" "{phone}"` |
| 18 | "从手机拉取"按钮 | 点击按钮 | `AdbToolPage.xaml:141` + VM `AdbToolPageViewModel.cs:779-801` | `PullFileCommand`；`adb -s {id} pull "{phone}" "{pc}"` |
| 19 | 推/拉前置校验 | 点击自动 | VM `AdbToolPageViewModel.cs:756-771,782-797` | 无设备 → `"请选择设备"`；路径空 → `"请选择设备和文件路径"`；离线 → `"您选择设备不在线..."` |
| 20 | "获取ADB版本"按钮 | 点击按钮 | `AdbToolPage.xaml:148` + VM `AdbToolPageViewModel.cs:950-955` | `GetAdbVersionCommand`；`adb version` |
| 21 | "启动ADB服务"按钮 | 点击按钮 | `AdbToolPage.xaml:149` + VM `AdbToolPageViewModel.cs:970-976` | `StartServerCommand`；`adb start-server` 后刷新设备 |
| 22 | "关闭ADB服务"按钮 | 点击按钮 | `AdbToolPage.xaml:150` + VM `AdbToolPageViewModel.cs:960-965` | `KillServerCommand`；`adb kill-server` |
| 23 | Shell 命令输入框 | 输入 | `AdbToolPage.xaml:157` → VM `AdbToolPageViewModel.cs:82-83` | `ShellCommand` |
| 24 | "执行"Shell 按钮 | 点击按钮 | `AdbToolPage.xaml:158` + VM `AdbToolPageViewModel.cs:725-747` | `ExecuteShellCommand`，Primary；`adb -s {id} shell {cmd}` |
| 25 | Shell 前置校验 | 点执行自动 | VM `AdbToolPageViewModel.cs:728-743` | 无设备 → `"请选择设备"`；命令空 → `"请选择设备并输入Shell命令"`；离线 → `"您选择设备不在线..."` |
| 26 | 设备列表（DataGrid） | 数据绑定 | `AdbToolPage.xaml:170-290` → VM `AdbToolPageViewModel.cs:33-34` | 列：设备ID/设备名称/设备类型/状态(Tag)/操作 |
| 27 | 设备状态标签着色 | 数据绑定 | `AdbToolPage.xaml:197-228` | Online→"在线"(Primary)、Offline→"离线"(Info)、Unauthorized→"未授权"(Error)、Loading→"启动中"(Success) |
| 28 | 设备行双击→设备详情 | 双击行 | `AdbToolPage.xaml:189-191` + VM `AdbToolPageViewModel.cs:219-231` | `RowMouseDoubleClickCommand`；弹 `DeviceDetailWindow`（ContentDialog） |
| 29 | 设备管理菜单-启动 | 菜单"启动" | `AdbToolPage.xaml:235-239` + VM `AdbToolPageViewModel.cs:264-280` | `StartDeviceCommand`；`_environmentService.StartSimulator(device, IsTablet)`；失败 → `"没有启动成功"` |
| 30 | 设备管理菜单-停止 | 菜单"停止" | `AdbToolPage.xaml:240-244` + VM `AdbToolPageViewModel.cs:286-303` | `StopDeviceCommand`；离线/无 ID → `"请选择设备"`/`"您选择设备不在线..."` |
| 31 | 设备管理菜单-查看应用 | 菜单"查看应用" | `AdbToolPage.xaml:245` + VM `AdbToolPageViewModel.cs:827-844` | `RefreshAppsCommand`；`_apkService.GetInstalledApps(...)` |
| 32 | 设备管理菜单-重启到Recovery | 菜单"重启到Recovery" | `AdbToolPage.xaml:246-250` + VM `AdbToolPageViewModel.cs:344-354` | `RebootToRecoveryCommand`；`adb -s {id} reboot recovery`（仅物理设备可见） |
| 33 | 设备管理菜单-重启设备 | 菜单"重启设备" | `AdbToolPage.xaml:251` + VM `AdbToolPageViewModel.cs:529-545` | `RebootDeviceCommand`；`adb -s {id} reboot` |
| 34 | 设备管理菜单-连接/断开设备 | 菜单（文案随状态） | `AdbToolPage.xaml:252-257` + VM `AdbToolPageViewModel.cs:389-436` | `ConnectDeviceCommand`；头文案绑定 `ConnectButtonText`（"连接设备"/"断开设备"）；`adb connect/disconnect {IpAddress}` |
| 35 | 设备管理菜单-截取屏幕 | 菜单"截取屏幕" | `AdbToolPage.xaml:258-262` + VM `AdbToolPageViewModel.cs:550-593` | `CaptureScreenCommand`；`screencap → pull → rm`，加载到 `ScreenCapture` |
| 36 | 设备管理菜单-查看/停止日志 | 菜单（文案随状态） | `AdbToolPage.xaml:263-266` + VM `AdbToolPageViewModel.cs:440-524` | `ViewLogCommand`；头文案 `IsOpenLog` 经 `BooleanToTextConverter`（"停止查看日志"/"查看日志"），背景色 `BooleanToAppearanceConverter`（`blue|red`）；`adb -s {id} logcat` |
| 37 | 设备管理菜单-启动投屏 | 菜单"启动投屏" | `AdbToolPage.xaml:267-271` + VM `AdbToolPageViewModel.cs:308-340` | `ScrcpyStartRunCommand`；`scrcpy.exe -s {id}` |
| 38 | 设备管理菜单-点亮屏幕 | 菜单"点亮屏幕" | `AdbToolPage.xaml:272-276` + VM `AdbToolPageViewModel.cs:359-369` | `InputKeyguardCommand`；`adb -s {id} shell input keyevent KEYCODE_POWER` |
| 39 | 设备管理菜单-熄屏 | 菜单"熄屏" | `AdbToolPage.xaml:277-281` + VM `AdbToolPageViewModel.cs:374-384` | `InputKeyguardOffCommand`；`adb -s {id} shell input keyevent 26` |
| 40 | 设备操作前置校验 | 各设备菜单自动 | VM `AdbToolPageViewModel.cs:290,294` 等 | 无设备/无 ID → `"请选择设备"`；离线 → `"您选择设备不在线..."` |
| 41 | 应用列表（DataGrid） | 数据绑定 | `AdbToolPage.xaml:297-311` → VM `AdbToolPageViewModel.cs:100-101` | `InstalledApps`；列：图标/应用名称/包名/版本/操作；`IsOpenLog=False` 时才显示（`InvertedBooleanToVisibilityConverter`） |
| 42 | APK 行双击→系统信息对话框 | 双击行 | `AdbToolPage.xaml:312-316` + VM `AdbToolPageViewModel.cs:238-254` | `ApkMouseDoubleClickCommand`；弹 ContentDialog("系统信息")，Content=`DialogContent`（Page.Resources） |
| 43 | 应用详情对话框内容 | 弹出显示 | `AdbToolPage.xaml:24-59` + VM `AdbToolPageViewModel.cs:243-252` | 显示 `SelectedApk` 图标/文件路径/应用名/包名/版本/最小SDK/文件大小/是否系统应用 |
| 44 | 应用管理菜单-启动 | 菜单"启动" | `AdbToolPage.xaml:334` + VM `AdbToolPageViewModel.cs:917-922` | `StartApkCommand`；`monkey -p {pkg} -c android.intent.category.LAUNCHER 1` |
| 45 | 应用管理菜单-停止 | 菜单"停止" | `AdbToolPage.xaml:335` + VM `AdbToolPageViewModel.cs:927-932` | `StopApkCommand`；`am force-stop {pkg}` |
| 46 | 应用管理菜单-清除数据 | 菜单"清除数据" | `AdbToolPage.xaml:336` + VM `AdbToolPageViewModel.cs:937-942` | `ClearApkDataCommand`；`pm clear {pkg}` |
| 47 | 应用管理菜单-卸载 | 菜单"卸载" | `AdbToolPage.xaml:337` + VM `AdbToolPageViewModel.cs:901-912` | `UninstallApkCommand`；`uninstall {pkg}`；成功则从 `InstalledApps` 移除 |
| 48 | 日志显示区（logcat） | `IsOpenLog` 自动 | `AdbToolPage.xaml:347-354` → VM `AdbToolPageViewModel.cs:119-120` | `LogContent`，等宽字体 Consolas，`IsOpenLog=True` 时显示；仅保留最后 100 行（VM:504-510） |
| 49 | 进度条（不确定态） | `IsOperationInProgress` 自动 | `AdbToolPage.xaml:359-361` → VM `AdbToolPageViewModel.cs:52-53` | 刷新设备时为 true |
| 50 | 输出日志文本框 | 数据绑定 + TextChanged | `AdbToolPage.xaml:364-380` → VM `AdbToolPageViewModel.cs:88-89,210-217` | `OutputLog`；`TextChanged` 触发器调 `TextChangedCommand` 滚动到底 |
| 51 | 日志格式化与截断 | 每次写日志自动 | VM `AdbToolPageViewModel.cs:985-1023` | 去 ANSI/控制符，加 `[HH:mm:ss.fff]` 前缀，最多 300 行，超出清早期并追加"... 早期日志已清除 ..." |
| 52 | 进入页面自动刷新设备 | 构造时自动 | VM `AdbToolPageViewModel.cs:196-201` | 订阅 `_environmentService.OnLogMessage`，`_ = OnRefreshDevices()` |

#### 交互与状态
- 默认值：`AdbPath="adb"`（构造后=FindAdbPath 结果）、`IsTablet=false`、`ShowSystemApps=false`、`IsReinstall=false`、`ConnectButtonText="连接设备"`、`ConnectButtonAppearance="Primary"`、`IsOpenLog=false`、`IsOperationInProgress=false`。
- 状态机（设备）：`DeviceState` = `Unknown/Offline/Online/Unauthorized/Loading`；`DeviceType` = `Unknown/Emulator/Phone/Tablet/TV/Wear`；`IsConnectDev`（物理设备）= Tablet|Wear|Phone|TV。
- 菜单可见性联动：`启动`/`停止` 仅 `IsConnectDev=Inverted`（即模拟器）可见；`重启到Recovery`/`连接设备`/`截取屏幕`/`启动投屏`/`点亮屏幕`/`熄屏` 仅 `IsConnectDev=True`（物理设备）可见；`查看应用`/`重启设备`/`日志` 恒可见。
- 连接成功判定：结果包含 `"connected"` → `ConnectButtonText="断开设备"`、`Appearance="Warning"`；断开包含 `"disconnected"` → 复位。
- ADB 命令（逐字）：`kill-server`、`start-server`、`version`、`-s {id} install -g [-r] "{apk}"`、`-s {id} uninstall [-k] {pkg}`、`-s {id} shell pm list packages -f -3 -i`、`-s {id} shell pm clear {pkg}`、`-s {id} shell monkey -p {pkg} -c android.intent.category.LAUNCHER 1`、`-s {id} shell am force-stop {pkg}`、`-s {id} push`、`-s {id} pull`、`-s {id} reboot [recovery]`、`-s {id} shell screencap -p /sdcard/screen.png`、`-s {id} logcat`、`connect/disconnect {ip}`、`-s {id} emu kill`、`-s {id} shell input keyevent KEYCODE_POWER|26`。
- 提示原文（逐字，`Notification.Warning("友情提示", ...)` 为主）：`"没有启动成功"`、`"请选择设备"`、`"您选择设备不在线..."`、`"请选择设备和文件路径"`、`"请选择设备并输入Shell命令"`、`"请选择设备和APK文件..."`；`Notification.Error("摄像头打不开", "摄像头故障")`（注：此 Error 属 QRCode 页，本页无 Error 弹窗）。
- `IsOpenLog` 为**全局日志开关**：任一设备 `IsOpenLog=true` 时应用列表隐藏、日志区显示。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | 无 | — | — |
| 配置文件 | 无 | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | `D:\Android`（优先）或 `C:\Android`（工具根）；`.android\avd`；`android-sdk\{platform-tools,platforms,emulator,build-tools,system-images,cmdline-tools}`；`%TEMP%` 截图临时文件；`tools\aapt.exe` | 存放 SDK/AVD/临时文件/解析 APK | `Yuandl.Extensions/AdbTool/EnvironmentConfig.cs:24-176` |
| 环境变量 | `ANDROID_HOME`、`ANDROID_SDK_ROOT`、`ANDROID_AVD_HOME`、`REPO_URL` | 定位 SDK/模拟器、设置镜像源 | `EnvironmentConfig.cs:101,34-36` |
| 网络服务 | 下载镜像（腾讯云/Google/华为云等） | 安装 Java/SDK/模拟器/系统镜像 | 见"外部依赖" |
| AppData 目录 | 无（默认走 D:\Android 或 C:\Android，非 AppData） | — | — |

#### 外部依赖
- NuGet 包：`SqlSugar`（经 `Yuandl.Extensions`，本页未用）；UI 依赖 `Yuandl.ThemeUI` 2.0.7。
- 外部 CLI / 二进制：
  - **`adb.exe`**（`{Sdk}\platform-tools\adb.exe`，或环境变量/默认路径查得，兜底 `"adb"`）
  - **`emulator.exe`**（`{Sdk}\emulator\emulator.exe`）—— 启动参数含 `-avd {name} -gpu host -no-audio -scale 1 -show-kernel -netdelay none -netspeed full -grpc-use-token -idle-grpc-timeout 30000 -verbose -no-mouse-reposition -memory {2048|4096} -feature HardwareDecoder -skin {2960x1440|1440x2960}`
  - **`sdkmanager.bat`**（`{Sdk}\cmdline-tools\latest\bin\sdkmanager.bat`）—— `{args} --sdk_root="{Sdk}" --verbose`，`REPO_URL=https://mirrors.cloud.tencent.com/android/repository/`
  - **`avdmanager.bat`**（`{Sdk}\cmdline-tools\latest\bin\avdmanager.bat`）
  - **`scrcpy.exe`**（`scrcpy.exe -s {deviceId}`）
  - **`tools\aapt.exe`**（`dump badging "{apk}"`，解析 APK 信息，`ApkService.cs:300`）
  - 部分命令以 `Verb="runas"`（管理员）启动（`ProcessHelper.ExecuteCommandAsync`，`ProcessHelper.cs:287`）。
- 硬件 / 设备：Android 真机（USB/网络 ADB）与 Android 模拟器。
- 网络 / 第三方 API（下载源，逐字）：
  - JDK17：`https://aka.ms/download-jdk/microsoft-jdk-17.0.12-windows-x64.zip` 等 5 个镜像
  - Command-line Tools：`https://mirrors.cloud.tencent.com/AndroidSDK/commandlinetools-win-13114758_latest.zip` 等
  - Platform Tools：`https://mirrors.cloud.tencent.com/AndroidSDK/platform-tools_r36.0.2-win.zip` 等
  - Emulator：`https://mirrors.cloud.tencent.com/AndroidSDK/emulator-windows_x64-14518053.zip` 等
  - System Image：`https://dl.google.com/android/repository/sys-img/google_apis/x86_64-30_r09.zip`
  - 无 API Key。

#### 实现要点与风险
- **平台限制**：ADB/模拟器/scrcpy/aapt 均为 Windows 外部进程，WebView2 端必须由 WPF 宿主侧执行；前端只能发指令并接收日志流。
- `_avdCommandService`/`_apkService` 内 `ExecuteAdbCommand` 会在 **ExitCode≠0 时抛异常**，故"设备未连接"等常被当作异常吞进日志。
- `InstallEnvironment` 的取消依赖把 `_cancellationToken` 置空并递归回调（VM:670-685），逻辑绕，迁移易错。
- `_logger` 泛型为 `ILogger<RegistryScanPageViewModel>`（VM:156，**泛型类型写错成别的 VM**）——既有 Bug，建议保留日志行为但修正类型。
- 状态标签用 `x:Static enums:DeviceState.*` 与 `DataTrigger Value=...` 比较，Tag 的 `Tag.ShowCloseButton=False`。
- 日志文本框 `IsReadOnly="False"`（允许编辑但实际只读回写由 `Mode=OneWay` 控制）。
- `ViewLog` 的 logcat 进程只有单个 `_logcatProcess`，多设备同时开日志会互相干扰。
- 设备列表 `HorizontalAlignment="Center"` 但 `Width=*` 列，布局在新端需重排。

#### 未决问题
- ADB/SDK/模拟器相关全部外部进程在新架构中由宿主承载，需冻结一套"宿主命令协议"。
- 环境安装需管理员权限（runas），新端如何提示/提权。
- `ILogger<RegistryScanPageViewModel>` 是否修正为 `AdbToolPageViewModel`。

**结案补记（2026-10-11）**：

- 落点：服务层整包搬 `Yuandl.Extensions/AdbTool/`（10 服务 + 3 异常）+ `ProcessHelper` + `Win32Api`
  （逐字）+ `ProcessCommandLine`（自包含 PEB 版）；实体 POCO 化；编排转录 `Services/Adb/AdbSession.cs`
  （27 命令逐条）；桥接 23 方法 + `adb.state`（含全量设备）/`adb.output`/`adb.logcat` 三推送；
  前端 `AdbView.vue`（`/utility/adb`，字形 `\uE8EA`）。
- 🔴 三处适配登记：① `DeviceInfo`/`ApkInfo` 去 CommunityToolkit（`[ObservableProperty]` → POCO 属性，
  名字不变、引用点零改动）；② **WMI `Win32_Process` → PEB 直读**（本工程红线禁 `System.Management`；
  Extensions 层自包含实现，行为对齐"按名枚举返回第一个非空命令行"）；③ `ApkService` 去
  `Application.Current.Dispatcher`（直接 Add，UI 亲和不再必要）。
- 怪癖裁决：卸载日志打"所选 APK 文件名"照留；启动模拟器传页面级 `IsTablet` 照留；
  安装 APK 的空 catch 照留；`ILogger<RegistryScanPageViewModel>` 泛型名不修正（新架构 NullLogger 注入）。
- 验证：`tools/verify-adb.mjs` **99 项全过**（静态成对 + 端到端）。本机有 Android SDK
  （`FindAdbPath` 真实探到 `D:\Android\android-sdk\...`），环境检查真跑；**无在线设备/模拟器** →
  设备操作只覆盖失败分支（`AdbWarning` 拦截 ×2、空设备列表），有真机后按 README 人工清单补验。
- 资产：`Assets/img/android.png`（图标兜底）随宿主输出复制。

---

### 5. 语言翻译（TranslatePage）

- 旧路径：`Views/Pages/Utility/TranslatePage.xaml`（XAML 601 行 + cs 91 行 + VM 931 行）
- 页面定位：多翻译服务并行翻译页——输入文本自动/手动多引擎翻译，支持语言识别、语言互换、TTS、结果多种命名转换复制、回译、每服务独立开关与自动执行，历史记录（当前实现**未入库**）。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 输入文本框（多行、实时回写） | 键盘输入 | `TranslatePage.xaml:64-75` → VM `TranslatePageViewModel.cs:147-172` | `InputContent` TwoWay + `UpdateSourceTrigger=PropertyChanged`；占位符= `"Enter 翻译/缓存`\n`Ctrl+Enter 强制翻译`\n`Shift+Enter 换行"`（VM:137） |
| 2 | 回车翻译 | 输入框按 Enter | `TranslatePage.xaml:78` + VM `TranslatePageViewModel.cs:658-686` | `KeyBinding` → `TranslateCommand`（经 BindingProxy）；参数=null |
| 3 | Ctrl+回车强制翻译 | 输入框按 Ctrl+Enter | `TranslatePage.xaml:79-83` | `KeyBinding` → `TranslateCommand` 参数 `"True"`（强制非缓存） |
| 4 | 右键菜单"全选" | 右键文本框 → 全选 | `TranslatePage.xaml:89-93` + VM `TranslatePageViewModel.cs:221-225` | `TbSelectAllCommand`；Icon=SelectAllOn24 |
| 5 | 右键菜单分隔线 | — | `TranslatePage.xaml:94,105` | `SeparatorStyle` |
| 6 | 右键菜单"复制" | 右键 → 复制 | `TranslatePage.xaml:95-99` + VM `TranslatePageViewModel.cs:231-238` | `TbCopyCommand`；仅复制选中文本并写剪贴板 |
| 7 | 右键菜单"粘贴" | 右键 → 粘贴 | `TranslatePage.xaml:100-104` + VM `TranslatePageViewModel.cs:244-267` | `TbPasteCommand`；手动替换选中片段并重置光标（不用 `tb.Paste()`） |
| 8 | 右键菜单"清空" | 右键 → 清空 | `TranslatePage.xaml:106-110` + VM `TranslatePageViewModel.cs:273-277` | `TbClearCommand`；Icon=Delete24 |
| 9 | TTS 朗读输入 | 点击喇叭按钮 | `TranslatePage.xaml:121-128` + VM `TranslatePageViewModel.cs:211-215,360-389` | `TTSCommand` 参数=`InputContent`；`System.Speech.Synthesis.SpeechSynthesizer`（Volume=100,Rate=1），支持取消 |
| 10 | 复制输入内容 | 点击复制按钮 | `TranslatePage.xaml:129-135` + VM `TranslatePageViewModel.cs:296-302` | `CopyContentCommand` 参数=`InputContent`；成功 `Notification.Info("复制成功")` |
| 11 | 移除换行 | 点击按钮（Preview 事件） | `TranslatePage.xaml:136-147` + VM `TranslatePageViewModel.cs:349-353,395-404` | `RemoveLineBreaksCommand`，参数=`InputTB`；把 `\r\n/\n/\r` 替换为空格；成功 `Notification.Success("移除换行")` |
| 12 | 移除空格 | 点击按钮 | `TranslatePage.xaml:148-155` + VM `TranslatePageViewModel.cs:410-421` | `RemoveSpaceCommand`，参数=`InputTB`；`Replace(" ","")`；成功 `Notification.Success("移除空格")` |
| 13 | "识别为"下拉按钮（检测方式） | 点击展开菜单 | `TranslatePage.xaml:156-182` | 可见性 `IdentifyLanguage` 经 `VisibilityConverter`；菜单项=`LangDetectType` 枚举（本地/百度/腾讯/小牛/必应/谷歌识别） |
| 14 | 选择语言检测方式 | 菜单选择 | `TranslatePage.xaml:174-179` + VM `TranslatePageViewModel.cs:329-343` | `SelectedLangDetectTypeCommand`；写 `DetectType` 后取消并重译 |
| 15 | 语言识别结果 ToggleButton | 点击展开语言列表 | `TranslatePage.xaml:183-189` | Content=`IdentifyLanguage` |
| 16 | 语言列表弹窗 | 展开弹窗 | `TranslatePage.xaml:190-224` | `Popup` 绑定 `IdentifyTb.IsChecked`；`ListBox IdentifyLb`，ItemsSource=`LangEnum` 经 `MultiLangFilterConverter`（按 `OftenUsedLang` 过滤） |
| 17 | 选择识别语言 | 列表选择 | `TranslatePage.xaml:215-220` + VM `TranslatePageViewModel.cs:308-323` | `SelectedLanguageCommand` 参数=选中项；写 `IdentifyLanguage` 后自动重译 |
| 18 | 源语言下拉框 | 选择源语言 | `TranslatePage.xaml:236-249` → VM `TranslatePageViewModel.cs:89-90` | `SourceLangCb`，`SelectedValue=SourceLang`，ItemsSource 同语言过滤 |
| 19 | 语言互换按钮 | 点击按钮 | `TranslatePage.xaml:251` + VM `TranslatePageViewModel.cs:284-290` | `ExchangeSourceTargetCommand`；源=目标 或 输入空则忽略；否则互换并重译 |
| 20 | 目标语言下拉框 | 选择目标语言 | `TranslatePage.xaml:253-266` → VM `TranslatePageViewModel.cs:95-96` | `TargetLangCb`，`SelectedValue=TargetLang` |
| 21 | 翻译服务卡片列表 | 数据绑定 | `TranslatePage.xaml:269-598` → VM `TranslatePageViewModel.cs:107-108` | `ItemsControl` `ItemsSource=CurTransServiceList`；每服务一个 `CardExpander` |
| 22 | 服务卡片可见性 | `IsEnabled` 自动 | `TranslatePage.xaml:287` | 服务禁用则整卡片隐藏（`BooleanToVisibilityConverter`） |
| 23 | 服务图标 | 数据绑定 | `TranslatePage.xaml:314-317` | `Icon` 经 `IconResourcesConverter`（从应用资源取 BitmapImage） |
| 24 | 服务名称 | 数据绑定 | `TranslatePage.xaml:318-322` | `Name`，`MaxWidth=100` 省略号截断 |
| 25 | 卡片更多设置菜单 | 点击齿轮 | `TranslatePage.xaml:334-373` | MenuItem 齿轮；子项"自动执行"/"执行翻译"/"关闭服务" |
| 26 | 菜单-自动执行（勾选态） | 菜单项点击 | `TranslatePage.xaml:336-345` + VM `TranslatePageViewModel.cs:533-556` | `SetingBtnRightMenuCommand`，`Tag="Auto"`；切换 `translate.AutoExecute`（勾选图标随 `AutoExecute` 显示） |
| 27 | 菜单-执行翻译 | 菜单项点击 | `TranslatePage.xaml:346-355` + VM `TranslatePageViewModel.cs:543-545` | `Tag="Translate"`；执行单服务翻译 |
| 28 | 菜单-关闭服务 | 菜单项点击 | `TranslatePage.xaml:356-365` + VM `TranslatePageViewModel.cs:546-554` | `Tag="Close"`；启用服务 <2 时报 `Notification.Warning("至少保留一个服务")`，否则 `IsEnabled=false` |
| 29 | 服务重试按钮 | 点击按钮 | `TranslatePage.xaml:375-384` + VM `TranslatePageViewModel.cs:563-631` | `SingleTranslateCommand`，参数=服务卡片；`IsSuccess=True` 时可见 |
| 30 | 卡片头部 TTS | 点击喇叭 | `TranslatePage.xaml:396-404` | `TTSCommand` 参数=`Data.Result` |
| 31 | 卡片头部-大驼峰复制 | 点击按钮 | `TranslatePage.xaml:406-420` + VM `TranslatePageViewModel.cs:470-478` | `CopyLargeHumpResultCommand`；`StringHelper.GenHumpString(str)`；成功"大驼峰复制成功" |
| 32 | 卡片头部-小驼峰复制 | 点击按钮 | `TranslatePage.xaml:421-436` + VM `TranslatePageViewModel.cs:456-464` | `CopySmallHumpResultCommand`；`GenHumpString(str,true)`；成功"小驼峰复制成功" |
| 33 | 卡片头部-蛇形复制 | 点击按钮 | `TranslatePage.xaml:437-452` + VM `TranslatePageViewModel.cs:442-450` | `CopySnakeResultCommand`；`StringHelper.GenSnakeString(str)`；成功"蛇形复制成功" |
| 34 | 卡片头部-普通复制 | 点击按钮 | `TranslatePage.xaml:453-462` + VM `TranslatePageViewModel.cs:429-436` | `CopyResultCommand`；成功"复制成功" |
| 35 | 头部复制区显隐 | 展开状态+开关自动 | `TranslatePage.xaml:387-394` | `MultiValue2VisibilityConverter`（`IsExpanded` + `ShowCopyOnHeader` + `IsSuccess`） |
| 36 | 展开卡片触发翻译 | 展开 Expander | `TranslatePage.xaml:470-481` + VM `TranslatePageViewModel.cs:498-516` | `ExpanderHeaderCommand`；输入空则收起；已在执行或有结果则跳过；否则单服务翻译 |
| 37 | 结果文本框 | 数据绑定 | `TranslatePage.xaml:485-494` | `Data.Result`，MinHeight=100 |
| 38 | 卡片内容 TTS | 点击喇叭 | `TranslatePage.xaml:502-510` | `TTSCommand` 参数=`Data.Result` |
| 39 | 卡片内容-蛇形复制 | 点击按钮 | `TranslatePage.xaml:512-526` | `CopySnakeResultCommand` |
| 40 | 卡片内容-小驼峰复制 | 点击按钮 | `TranslatePage.xaml:528-542` | `CopySmallHumpResultCommand` |
| 41 | 卡片内容-大驼峰复制 | 点击按钮 | `TranslatePage.xaml:544-558` | `CopyLargeHumpResultCommand` |
| 42 | 卡片内容-普通复制 | 点击按钮 | `TranslatePage.xaml:560-568` | `CopyResultCommand` |
| 43 | 卡片内容-回译 | 点击按钮（可 Ctrl+点击） | `TranslatePage.xaml:572-590` + VM `TranslatePageViewModel.cs:484-492` | `TranslateBackCommand`；普通点=缓存优先，Ctrl+点击=强制（`dbFirst=""`，注释写"强制回译"）；`InputContent=结果` 后重译 |
| 44 | 输入框内滚轮滚动/缩放 | 滚动/ Ctrl+滚轮 | `TranslatePage.xaml:70,489` + `TranslatePage.xaml.cs:50-90` | 普通滚轮滚动 ±30；Ctrl+滚轮改字号（10~40，步长 2）；`FontSizeTextBox` 资源 |
| 45 | 语言列表滚轮冒泡 | 滚轮 | `TranslatePage.xaml:207,276` + `TranslatePage.xaml.cs:33-49` | 非 Ctrl 时把滚轮事件冒泡给外层 |
| 46 | 自动翻译（防抖 2s） | 输入变化自动 | VM `TranslatePageViewModel.cs:177-188` | `_throttledActionInvoker.ScheduleAction(..., 2000)`，先取消再翻译 |
| 47 | 输入变化清空识别语种 | 自动 | VM `TranslatePageViewModel.cs:159-160` | `IdentifyLanguage` 置空 |
| 48 | 翻译前置校验 | 点翻译自动 | VM `TranslatePageViewModel.cs:692-700` | 输入全空白 → 各服务 `Data=TranslationResult.Fail("请输入有效内容")` |
| 49 | 并行多服务翻译 | 自动 | VM `TranslatePageViewModel.cs:712-738` | 仅对 `IsEnabled && AutoExecute` 的服务 `Parallel.ForEachAsync` 翻译 |
| 50 | 语言自动识别 | 自动 | VM `TranslatePageViewModel.cs:765-779` | 源语言=auto 时 `LangDetectHelper.DetectAsync(content, Local, 0.8)`（**detectType 硬编码 Local**） |
| 51 | auto 目标语言推断 | 自动 | VM `TranslatePageViewModel.cs:781-791` | 识别为中文系→英文，否则→中文；源=auto 时回写 `SourceLang`；目标=auto 或=源时回写 `TargetLang` |
| 52 | 翻译异常处理与提示 | 自动 | VM `TranslatePageViewModel.cs:803-814,846-873` | 分 `TaskCanceledException`("请求取消"/"请求超时...")、`HttpRequestException`("请求出错")、其他("翻译出错")；`Data=TranslationResult.Fail(...)` |
| 53 | 单服务翻译命令 | 卡片重试/执行菜单 | VM `TranslatePageViewModel.cs:563-631` | 独立识别 + 翻译；异常文案同上 |
| 54 | 复制服务索引结果 | 自动 | VM `TranslatePageViewModel.cs:795-801` | 当 `currentServiceIndex == copyIndex`(=0) 时复制并 `Notification.Info("复制成功")`（**copyIndex 恒为 0，几乎不触发**） |
| 55 | 历史记录（当前未落库） | 自动 | VM `TranslatePageViewModel.cs:881-897,908-929` | `HandleHistoryAsync` 构造 `HistoryModel` 但**入库代码被注释**（`//await SqlHelper...`），不写任何库 |

#### 交互与状态
- 默认值：`SourceLang=LangEnum.auto`(0)、`TargetLang=LangEnum.auto`(0)、`DetectType=LangDetectType.Local`、`Placeholder="Enter 翻译/缓存\nCtrl+Enter 强制翻译\nShift+Enter 换行"`、`ShowCopyOnHeader=true`、`IsShowSmallHumpCopyBtn/IsShowSnakeCopyBtn/IsShowLargeHumpCopyBtn/IsShowTranslateBackBtn=true`、`IdentifyLanguage=""`、`OftenUsedLang=""`。
- 已注册翻译服务（构造顺序，VM:50-53）：`TranslatorApi`（自建，`https://googlet.deno.dev/translate`）、`TranslatorDeepL`（`https://www2.deepl.com/jsonrpc`）、`TranslatorBaidu`（`https://fanyi.baidu.com/ait/text/translate`）、`TranslatorBing`（`https://cn.bing.com/ttranslatev3`）。
- 提示原文（逐字）：`"复制成功"`(Info)、`"蛇形复制成功"`、`"小驼峰复制成功"`、`"大驼峰复制成功"`、`"移除换行"`、`"移除空格"`(Success)、`"至少保留一个服务"`(Warning)、`"请输入有效内容"`、`"请求取消"`、`"请求超时(请检查网络环境是否正常或服务是否可用)\n"`、`"请求出错"`、`"翻译出错"`、`"该服务不支持{语言}"`。
- `InputContent` setter：值变化即 `_hasDown=false`、清空识别语种、更新 `CanTranslate`，且当 `previousValue.Trim() != value.Trim()` 时触发自动翻译。
- "关闭服务"至少保留 1 个启用服务；服务开关与自动执行**不写配置文件**（`//Singleton<TranslatorViewModel>.Instance.SaveCommand` 被注释）。
- 回译的 Ctrl+点击语义：`(Keyboard.Modifiers & ModifierKeys.Control) <= 0 ? null : ""`（非 Ctrl 走缓存判断）。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | 无（`HandleHistoryAsync` 入库调用被注释，`TranslatePageViewModel.cs:896,926`） | 历史记录**当前未入库** | — |
| 配置文件 | 无（服务开关/自动执行保存调用被注释，`TranslatePageViewModel.cs:337,541,553`） | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | 无 | — | — |
| 网络服务 | 见"外部依赖"网络服务 | 翻译/语言识别 | HTTP JSON |
| AppData 目录 | 无 | — | — |

#### 外部依赖
- NuGet 包：`System.Speech` 8.0.0（TTS）；`Newtonsoft.Json`（经 `Yuandl.Extensions`）；`Microsoft.Extensions.Http` 9.0.2。UI 依赖 `Yuandl.ThemeUI` 2.0.7。
- 外部 CLI / 二进制：无。
- 硬件 / 设备：音频输出设备（TTS 播放）。
- 网络 / 第三方 API（逐字）：
  - 翻译服务：`https://googlet.deno.dev/translate`（TranslatorApi）、`https://www2.deepl.com/jsonrpc`（TranslatorDeepL）、`https://fanyi.baidu.com/ait/text/translate`（TranslatorBaidu）、`https://cn.bing.com/ttranslatev3` + 初始化 `https://cn.bing.com/translator/`（TranslatorBing）。
  - 语言识别（`LangDetectHelper`）：`https://fanyi.baidu.com/langdetect`、`https://fanyi.qq.com/api/translate`、`https://test.niutrans.com/NiuTransServer/language`、`https://edge.microsoft.com/translate/auth` + `https://api-edge.cognitive.microsofttranslator.com/detect`、`https://translate.google.com/translate_a/single`、`https://translate.yandex.net/api/v1/tr.json/detect`。
  - **是否需 Key**：DeepL 支持可选 `AppKey`（`DeepL-Auth-Key` 头）；Bing 用站点自带 token/IG；**TranslatorBaiduPay（未启用）内硬编码百度 AppID=`116648745`、AppKey=`1DMyBVWvtu16RgsI5Kzfjmo3`**（`TranslatorBaidu.cs:323-331`）。
  - `appsettings.json` 中的键为 `AiApiKeys.*`（GiteeAI/AliyunAI/Siliconflow），**与本页翻译服务无关**。

#### 实现要点与风险
- **未落库、未持久化配置**：历史记录与服务开关的保存调用均被注释，迁移时若"补全入库"属新增功能；若严格等价则保持不落库。
- `DetectType` 属性虽存在（默认 Local），但 `TranslateServiceHandlerAsync` 内**硬编码 `LangDetectType.Local`**（VM:774），"识别为"下拉选择的检测方式实际只用于单服务路径还是也失效需核对（`OnSingleTranslateAsync` 同样硬编码 Local，VM:582）。
- TTS 用 WPF `System.Speech`（仅 Windows，且依赖本机语音包），WebView2 端需宿主实现。
- 自动翻译走 2s 节流的 `IThrottledActionInvoker`（`Yuandl.Extensions/Interfaces/ThrottledActionInvoker.cs`）。
- `copyIndex` 恒为 0 且 `translatorCacheList` 恒为 null，`GetCache` 永远返回 false → 缓存逻辑**实际失效**（每次全量请求）。
- 多服务并发写 `service.Data` 与 `SourceLang/TargetLang` 回写存在竞态。
- `_throttledActionInvoker`、翻译服务集合均无持久化，重启即重置为 4 个默认服务。
- 复制按钮大量复用同一组命令，且命名转换（蛇形/驼峰）是**复制即转换**，非原样复制。
- XAML 引用了 `STranslate.Style` 字体（`/STranslate.Style;component/Fonts/#iconfont`，`TranslatePage.xaml:30`）——图标字体依赖，新端需替换。

#### 未决问题
- 历史记录是否应真正入库（旧实现注释掉了）。
- 服务开关/自动执行是否需要持久化。
- "识别为"检测方式下拉是否为死功能（VM 内硬编码 Local）。
- TTS、剪贴板、右键菜单在新端由宿主还是前端实现。

---

### 6. 文本转语音（TextToSpeechPage）—— 2026-10-10 **补账**（首轮审计漏登）

> ⚠️ **本卡是补账**：首轮审计用「旧 XAML 文案 → 新 Vue 全文查找」做删减核查、并用「待迁页面清单」
> 立账，但本页**两处都没覆盖**。2026-10-10 把旧工程 `Views/Pages/**/*Page.xaml` 实测的 **63 个页面**
> 与「已迁表 / 待迁表」做**集合差**时才暴露（63 − 已迁 48 = **待迁 15**，而当时两表只覆盖 14 个）。
> 至此 63 = 48 + 15，**无遗漏**（见 `docs/迁移总账.md` §1.2 的说明）。
> 归属：**String 组**（与 StringEscape / StringUtilitiesTool / RegexMatch / TextReplace 同组）。

- 旧路径：`Views/Pages/String/TextToSpeechPage.xaml`（XAML 103 行 + cs 24 行 + VM 420 行 = **547 行**）
- 页面定位：**纯在线**（Edge TTS）文本转语音——左栏选性别/语言/人物音色/音量/语速/保存位置，或对一整个文件夹做**批量 txt→音频**；右栏是输入区（播放/粘贴/打开文件/下载 + 多行文本框）。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 性别单选（女性 / 男性） | 单选按钮 | `TextToSpeechPage.xaml:29-34` + VM `:105-118` | `SexEnum` + `SexToBoolConverter` + `ConverterParameter`；**改性别会 `Locales.Clear()` 并重建** |
| 2 | 语言（Locale）下拉 | 选择 | `TextToSpeechPage.xaml:35-44` + VM `:128-141` | `SelectedValuePath="Value"` / `DisplayMemberPath="Text"`；**改语言会清空并重建 `VoiceComboBox`，且自动把 `ShortName` 置为第一项** |
| 3 | 人物（音色）下拉 | 选择 | `TextToSpeechPage.xaml:45-54` | `VoiceComboBox`，`DisplayMemberPath=ShortName`（即 `voice.Name` 为值、`ShortName` 为显示） |
| 4 | 音量 Slider | 拖动 | `TextToSpeechPage.xaml:55-57` + VM `:94-95` | `Minimum=1 Maximum=100`，默认 **80** |
| 5 | 语速 Slider | 拖动 | `TextToSpeechPage.xaml:58-60` + VM `:88-89` | `Minimum=-50 Maximum=50`，默认 **0**（⚠️ 注释写"范围通常为 -10 到 10"，**注释与 UI 不一致**） |
| 6 | 保存位置 文本框 + 「选择」 | 按钮 | `TextToSpeechPage.xaml:61-66` + VM `:309-336` | `OpenFolderDialog`，Title=`选择保存文件位置`，`InitialDirectory=我的文档` |
| 7 | 批量-文件夹 文本框 + 「选择」 | 按钮（Warning 外观） | `TextToSpeechPage.xaml:71-76` + VM `:309-336` | 同一命令 `OnSelectDirButton`，`CommandParameter="Batch"` → Title=`批量处理文件夹位置` |
| 8 | 「开始执行」/「停止执行」 | 按钮（Primary） | `TextToSpeechPage.xaml:77` + VM `:342-418` | 用 `Button.Tag` 0/1 切文案与图标（Play24 / Stop24） |
| 9 | 批量-执行进度 | 自动 | `TextToSpeechPage.xaml:78-80` + VM `:374-377,401-408` | 逐条 `正在处理：({i+1}/{total})`；出错 `处理{path}发生错误`；收尾 `全部处理完成，完成{compCount}个` |
| 10 | 批量说明文案（橙色） | 静态 | `TextToSpeechPage.xaml:81` | **逐字**（含错别字"本**文**"）：`说明：将需处理的本文放在一个文件夹，系统会根据文件夹下的本文转换为语音文件，音频文件名称会根据本文名称命名` |
| 11 | 右栏「输入」标题 | 静态 | `TextToSpeechPage.xaml:86` | — |
| 12 | 「播放」/「停止」 | 按钮（Primary，Play24/Stop24） | `TextToSpeechPage.xaml:88-95` + VM `:217-263` | `Button.Tag` 0/1 切换；未选语言/人物 → `Notification.Warning("友情提示","请先选择语言、人物")` |
| 13 | 「粘贴」 | 按钮（ClipboardPaste24） | `TextToSpeechPage.xaml:96` + VM `:177-181` | 写 `ClipboardHelper.GetClipBoardText()` 到 `InputValue` |
| 14 | 「打开文件」 | 按钮 | `TextToSpeechPage.xaml:97` + VM `:268-303` | `OpenFileDialog.Filter = "文本文件 (*.txt)"`（⚠️ **缺 `|*.txt` 模式段**）→ `File.ReadAllText` 到输入框；`IOException` / 其他分别弹错 |
| 15 | 「下载」 | 按钮 | `TextToSpeechPage.xaml:98` + VM `:186-211` | `SaveFileDialog`（见下）；成功 `Notification.Success("友情提示","保存成功")`；失败 `Notification.Warning("友情提示","请先试听或者选择保存地址直接播放即可保存")` |
| 16 | 输入文本框（多行） | 键盘输入 | `TextToSpeechPage.xaml:100` + VM `:64-65` | `AcceptsReturn/AcceptsTab`；默认值是一整段"小白兔"童话文本（含一处混入的英文 `topping`） |
| 17 | 构造即取音色清单 | 自动（构造函数） | VM `:43-59` | `_edgeTTS.GetVoiceInfos()` → `videoInfos`；`Gender=Female`；填 `VoiceComboBox`；**末行才 `Locale="zh-CN"`** |
| 18 | 合成调用（播放） | 播放时 | VM `:243-254` | `_edgeTTS.PalyAudioAsync(SpeechSettings{Text,Rate,Volume,SavePath,IsPlay,ShortName,Name,Locale,Codec})` |
| 19 | 合成调用（批量） | 批量时 | VM `:382-393` | 同上但 `IsPlay=false`、`SavePath=BatchDirPath\{文件名}.mp3` |
| 20 | 批量文件枚举 | 批量时 | VM `:366` | `Directory.GetFiles(BatchDirPath, "*.txt", SearchOption.AllDirectories)` —— **递归**子目录 |
| 21 | 批量错误容忍 | 批量时 | VM `:396-403` | 单条失败只写 `ProgressValue` 并继续，最后汇总完成数 |
| 22 | 取消（共用令牌） | 播放/批量按钮 | VM `:231-232,239,356,362` | **播放与批量共用同一个 `tokenSource`** → 一方取消会连带取消另一方 |
| 23 | `IsEncodeMode` 属性 | — | VM `:170-171` | 默认 `true`，但 **XAML 未做任何绑定** → 疑似**死属性** |

#### 交互与状态
- 默认值：`Volume=80`、`Rate=0`、`IsPlay=true`、`Gender=SexEnum.Female`、`Locale` 最终为 `"zh-CN"`、`ProgressValue/ShortName/BatchDirPath/SavePath` 初始为空。
- 三级联动：`Gender` → 重建 `Locales`；`Locale` → 重建 `VoiceComboBox` 并自动选中第一项（`ShortName`）。
- 「播放」与「开始执行」都用 `Button.Tag` 做 0/1 状态机，并在任务结束时**递归调用自身**复位按钮（旧写法）。
- 提示原文（逐字）：`"请先选择语言、人物"`(Warning)、`"保存成功"`(Success，标题 `友情提示`)、`"请先试听或者选择保存地址直接播放即可保存"`(Warning)、`"读取文件时出错: {ex.Message}"`、`"发生了一个错误: {ex.Message}"`(Error，标题 `友情提示`)。
- 音频保存对话框（逐字）：Filter = `All Audio Files|*.mp3;*.wav;*.flac;*.aac;*.ogg|MP3 Files (*.mp3)|*.mp3|WAV Files (*.wav)|*.wav|FLAC Files (*.flac)|*.flac|AAC Files (*.aac)|*.aac|OGG Files (*.ogg)|*.ogg`，Title = `保存音频文件`。
- ⚠️ **XAML `Title="HtmlEncoderDecoderPage"`** —— 复制粘贴遗留的**错误标题**（旧版怪癖，登记备查）。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | **无** | — | — |
| 配置文件 | 无 | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | 批处理文件夹（`*.txt` **递归**）、保存目录、`SaveFileDialog` 选择路径 | 读文本 / 写 mp3 | `.mp3` 输出，文件名 = 源 txt 文件名 |
| 网络服务 | **Edge TTS 在线服务**（经 `IEdgeTTSService`） | 语音合成 | 在线合成 + 音频流 |
| AppData 目录 | 无 | — | — |
| 硬件 / 设备 | 音频输出设备（播放） | 试听 | — |

#### 外部依赖
- NuGet 包：**`System.Speech` 8.0.0**（⚠️ 本 VM 内**全是注释**，实际合成走 `Yuandl.Extensions/Speech` 的 `IEdgeTTSService`；`System.Speech` 仍被 `SpeechHelper.cs` / `MainWindow.xaml.cs` 使用）；`Microsoft.Extensions.Http`（在线请求）。UI 依赖 `Yuandl.ThemeUI` 2.0.7（`Button/FormItem/Slider/ButtonGroup`）。
- 外部 CLI / 二进制：无。
- 硬件 / 设备：音频输出设备。
- 网络 / 第三方 API：**Edge TTS**（微软在线语音合成；实现位于 `Yuandl.Extensions/Speech`，本卡未展开到该目录，**待补读**）。
- 关键类型：`VoiceInfo`（`Yuandl.Entity/ExtModels`：`Gender/Locale/Country/Name/ShortName/SuggestedCodec`）、`SpeechSettings`、`TextItem`、`SexEnum`。

#### 实现要点与风险
- 🔴 **构造函数顺序缺陷（待判定是否照留）**：`VoiceComboBox.AddRange(... Where(a => a.Locale == Locale))` 执行在 `Locale = "zh-CN"` **之前** → 首次填充时 `Locale` 还是默认值（`null`）→ **初始音色列表大概率为空**，必须手动切换一次语言才有内容。
- 🔴 **`Volume` 量纲**：UI 是 1–100，传给 TTS 时 `Volume = (float)(Volume * 0.1)` → 0.1–10.0，需按 `IEdgeTTSService` 的实际语义核对。
- 「下载」依赖**已试听生成的临时音频**（`_edgeTTS.DownloadAudio(path)` 返回 false 时的提示即暗示这一点）→ 迁移时"下载"能力如何落地需重新设计。
- **在线依赖**：旧版已从 `System.Speech`（离线，需本机语音包）切到 **Edge TTS（在线）** → 断网即不可用；无任何离线兜底。
- 批量只认 `.txt` 且**递归**；同名不同目录的 txt 会**互相覆盖**输出 mp3。
- `IsEncodeMode` 未绑定（死属性）、`Rate` 注释范围与 UI 不符、`Title` 抄错、"本文"错别字 —— 迁移时逐条登记。
- 迁移后「打开文件 / 选择目录 / 保存音频」三类对话框、剪贴板、音频播放都在**宿主侧**（文件对话框与音频设备是进程级能力）。

#### 未决问题
- 前置待读：`Yuandl.Extensions/Speech/*`（`IEdgeTTSService` 的实现、`SpeechSettings` 字段语义、`SuggestedCodec` 用途）—— 本卡只覆盖页面层，**服务层需补读后再定链路分工**。
- 断网行为是否需要在 UI 上明确提示（旧版只有"请先选择语言、人物"这类与网络无关的文案）。
- 播放/批量共用 `tokenSource` 是否保留（正常使用下会互相干扰）。
- 构造函数顺序缺陷是"照留"还是"修正"（照留则页面首屏音色为空）。

**结案补记（2026-10-11）**：

- 落点：`Yuandl.Extensions/Speech/` 三件逐字（`EdgeTTSService`/`AudioPlayer`/`voices_list.json` 内嵌资源名照留）；
  `SpeechSettings` ObservableObject → **record + `with` 克隆**（等价改写）；编排转录
  `Services/Speech/TextToSpeechSession.cs`；桥接 `NativeBridge.Tts.cs` 6 方法 + `tts.state`；
  前端 `TextToSpeechView.vue`（`/string/texttospeech`，字形 `\uE720`）。
- 待读项裁决：共用 `tokenSource` **照留**（旧版播放/批量互扰行为一致）；构造顺序缺陷**修正**
  （直接 `locale.value='zh-CN'` 初始化，登记）；打开文件 Filter 补 `|*.txt`（修正，登记）；
  `topping` / "本文" 错别字照留。
- 验证：`tools/verify-tts.mjs` **47 项全过**（含**真实合成落盘 >1KB** 的实断言；不再显式跳过）。
- 🔴 **「点播放没朗读就停止了」根因（2026-10-11 追加；推翻本卡前一版「外因 / 网络被拒」的结论）**：
  ① 微软已改为**按 `User-Agent` 的 Chromium 品牌大版本校验来源**，旧实现裸 `ClientWebSocket` 不带 UA
  → 一律 `403`；② `PalyAudioAsync` 把异常只写 `ILogger` 后**静默返回**（`binary.Count==0` 即跳过播放），
  前端表现为「成功但瞬间结束」。受控对照（同秒同 GEC、同主机）：UA 大版本 **130 → 403**、
  **143 → 101**；`Sec-MS-GEC-Version` 与 `Accept-Encoding` 均无影响；无 query → **401**、
  只给 GEC 不给 token → **401**（证明是**参数校验**而非按来源 IP 封禁）。
  修法：`ChromiumFullVersion` 单一真源派生 UA 与 `Sec-MS-GEC-Version` + `ApplyHandshakeHeaders`
  补发握手头 + 空音频抛 `SpeechSynthesisUnavailableException`（桥接 `code="TtsSynthesisUnavailable"`）。
  旁证：`tools/probe-tts-cs` 跑新工程本体 → **27936 字节有效 MP3**；该文件同时从 BOM+CRLF 归一到 LF 无 BOM。
- 试听兜底（追加）：在线不可用时前端降级到本机语音 `Yuandl.Web/src/composables/useLocalSpeech.ts`
  （WebView2 `speechSynthesis`；本机 3 条 zh-CN 本地语音 `Huihui/Kangkang/Yaoyao` 已实测可发声）；
  **下载 / 批量不降级**（本机语音拿不到字节流、无法产出文件）。这也顺带回答了本卡「未决问题」里的
  **断网行为**：现在断网时试听仍出声，且会弹提示说明走的是本机语音。
- 人工验收清单：选音色 → **试听（有声）** → 保存 mp3 → 批量目录（txt → 同名 mp3）。

