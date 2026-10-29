# 纯前端化改造方案（Web-First）

> 状态：**方案已定稿，暂不执行**（先完成 `TOOL_EXPANSION_PLAN.md` 剩余项）。
> 目标：把「核心逻辑本就在前端、只是 IO 借了宿主」的页面解耦出来，使这些工具能在浏览器独立运行，业务改动不再依赖 exe 重发。
> 数据来源：`Yuandl.Web/src` 全量扫描（190 个页面 / 394 个宿主方法），2026-10-29。

## 1. 判断口径

只有同时满足三条才算「无损」：

| 维度 | 要求 |
| --- | --- |
| 功能等价 | 核心算法本来就在前端，宿主只承担 IO；纯前端实现不丢任何能力 |
| 性能不降 | 单文件中等到大（数百 MB 文本）走 `FileReader` 与宿主读盘同量级；不涉及整盘递归 |
| 体验不降 | 保存走 `showSaveFilePicker`（原生「另存为」对话框，与现在一致，不是静默下载）；打开支持按钮 + 拖拽；复制走 `navigator.clipboard` |

**硬前提**：WebView2 需放行一次 File System Access 权限（`PermissionRequested` → `COREWEBVIEW2_PERMISSION_KIND_FILE_READ_WRITE`，约 10 行）。宿主前端本身跑在 `https://app.yuandl` 虚拟主机下，已满足安全上下文，`navigator.clipboard`、`showSaveFilePicker`、`showDirectoryPicker` 均可用。这是宿主配置，不是桥接。

## 2. A 档：可无损纯前端化（53 页）

| 组 | 页面 | 现在状态 | 纯前端后状态 |
| --- | --- | --- | --- |
| 格式化 / 编解码（21） | CssFormat、JsFormat、JsonFormat、JsonYaml、JsonPath、JsonSchema、JsonToCode、CsvJson、YamlFormat、XmlFormat、XmlJson、SqlFormat、SqlDialect、MdTable、OpenApi、Base64、CharCode、EncodingDetect、EncodingFix、GzipCodec、HashGenerator | 算法在前端；`file.pickOpen` + `readText` 灌入，`file.pickSave` + `writeText` 导出 | `<input type="file">` / 拖拽 → `File.text()`；`showSaveFilePicker` → `createWritable()`。算法与 UI 零改动，只换 IO 层 |
| 文本 / 字符串（6） | FancyText、RegexCodegen、StringUtilities、TextDiff、TextSort、UnifiedDiff | 同上 + `native.copyText` / `readClipboardText` | `navigator.clipboard.writeText` / `readText`（安全上下文已满足），同耗时 |
| 生成 / 导出（8） | OpenApiClient、SchemaForm、GhActions、K8sYaml、Scaffold、SvgOptimize、SvgSprite、MdToDocx | 生成在前端；保存走宿主 | `Blob` + `showSaveFilePicker`。MdToDocx 的 docx 字节已在 P8 验证正确 |
| 图片 / 单文件（3） | Base64Image、Exif、ImageSplice | `file.readBase64` / `writeBase64` | `File.arrayBuffer()` → `Blob` 保存，等价 |
| 表格 / 文档（3） | Excel、IcoConverter、PdfToolbox | 解析在前端，读写走宿主 | SheetJS 与自写解析本就在前端；IO 换浏览器。IcoConverter 的「输出是否已存在」检查改为直接覆盖 |
| SQL / ER（1） | SqlEr | 只差导出文件 | 同上 |
| 小工具（6） | NumberBase、HttpHeaders、HttpMessage、CronParser、DateCalc、UrlParser | 只有剪贴板 | `navigator.clipboard`，无差异 |
| 本地存储（4） | AiPromptLibrary、Bookmark、ColorView | `data.*` 走宿主 SQLite | IndexedDB：省掉跨进程 IPC，读写更快，数据仍在本机 |
| 验签（1） | JwtVerify | 验签逻辑本就在前端，只用剪贴板 | 仅换剪贴板实现 |

**共同特征**：宿主对它们只提供「文件对话框 + 剪贴板 + 一张表」，没有任何原生算法。

## 3. B 档：能纯前端，但存在轻微退化（7 页）

| 页面 | 现在状态 | 纯前端后 | 退化点 |
| --- | --- | --- | --- |
| ImageConvert（批量转格式） | 选目录 → 逐个写盘 | `showDirectoryPicker` 一次授权 → 批量写 | 不能输入 UNC / 网络路径；重开会话需重新授权 |
| ImageCompress（批量压缩） | 同上 | 同上 | 同上 |
| NineSlice（九宫格导出） | 选目录 → 写 9 张 | 同上 | 同上 |
| MarkdownEditor（图片落盘） | `getSpecialFolder('pictures')` 自动定位图片夹 | 用户选一次目录，或存 IndexedDB | 失去默认目录便利 |
| ClipboardManager（剪贴板历史） | 宿主静默读剪贴板（含图片） | `navigator.clipboard.read()` | 必须用户点击授权，无法后台静默采集 |
| HashList（目录哈希） | 宿主递归扫目录 | 选目录后前端遍历 | 选不了盘根；大目录遍历更慢 |
| ViteScaffold（一键搭建） | 宿主写骨架 + 跑 install | 前端写骨架（`showDirectoryPicker`）/ zip 兜底；install 生成 `setup.cmd` | 不能自动装依赖，需双击脚本一次 |

## 4. C 档：不建议改

| 类别 | 代表页面 | 不改的理由 |
| --- | --- | --- |
| HTTP / WS 调试 | ApiClient | 浏览器受 CORS 限制，宿主可发任意请求，这是宿主核心价值 |
| 媒体转码 | FFConverter | ffmpeg.wasm 首屏 30MB+，转码慢 3~10 倍 |
| 录制 / 截屏 | Recorder、GifRecorder、ScreenCut | `getDisplayMedia` 的画质、帧率、系统音频、全局快捷键均不如原生 |
| 音乐 / TTS | Music、TextToSpeech | 格式支持（flac / ape）、后台播放、媒体键、离线语音质量 |
| 系统 / 网络 / 数据库 | 进程、服务、注册表、句柄、窗口、计划任务、启动项、优化、ADB、SSH、串口、Socket 服务端、MQTT、端口、Redis、DB 直连、Hosts | 无 Win32、无原始 socket、无进程 |
| 整盘文件操作 | DiskUsage、DuplicateFiles、JunkCleaner、FileLock、FileSearch、FileTime、BatchRename | 只能读用户手选目录，不能写 / 改属性 |
| 证书解析 | Certificate（PEM / DER） | ASN.1 解析器工作量大，且扫系统证书库不可替代，收益不成比例 |

## 5. 实施方案

### 第一批：能力层 + 53 页（收益最大）

新增 `Yuandl.Web/src/api/web/`：

| 文件 | 职责 | 规则 |
| --- | --- | --- |
| `clipboard.ts` | `copyText` / `readText` / `readImage` / `writeImage` | 优先 `navigator.clipboard`；失败回退宿主 |
| `fs.ts` | `pickOpen` / `pickSave` / `pickFolder` / `readText` / `writeText` / `readBinary` / `writeBinary` | `isHostAvailable() && 需要深路径（UNC、整盘、递归）` → 宿主，否则浏览器 |
| `store.ts` | `list` / `insert` / `update` / `remove` / `removeMany` | 宿主可用 → `data` 域；否则 IndexedDB（库名、表名与 `AppTableRegistry` 对齐） |

页面侧只替换 import 与调用点，算法、模板、UI 一行不动。

**收益**：
- 53 页（28%）可在浏览器独立运行，可做在线版试用；
- `file` 域 12 个方法、`data` 域 6 个方法、剪贴板 4 个方法在**页面侧全部退役**；
- 业务逻辑改动不再依赖 exe 重发。

**代价**：WebView2 放行一次权限；53 页逐页回归。

**推进方式**：先落能力层 + 3 个样板页（JsonFormat 文本类 / Excel 二进制类 / Bookmark 存储类），验证通过后批量推剩余 50 页。

### 第二批：Vite 搭建器纯前端化（1 页）

- 模板从 `Yuandl.Services/System/ViteScaffoldTemplates.cs` 搬到 `utils/viteScaffoldTemplates.ts`，作为**单一事实源**；
- 落盘：`showDirectoryPicker` 逐文件写；不可用时打 zip 下载（自写 store 模式 zip，零依赖）；
- 安装：生成 `setup.cmd` / `setup.sh`（`git init && npm install && npm run dev`）；
- 宿主只保留可选的「执行 install」调用，服务侧代码从约 700 行降到几十行。

**不做**：B 档其余 6 页（批量目录写、剪贴板后台采集、目录递归哈希）保持宿主；C 档全部不动。

## 6. 风险与对策

| 风险 | 对策 |
| --- | --- |
| `showSaveFilePicker` 在 WebView2 中被权限事件拦住 | 宿主加 `PermissionRequested` 放行；前端能力探测失败即回退宿主 |
| 纯浏览器环境（非 WebView2）无 File System Access | 降级为 `<a download>`，并在 UI 提示「已下载到默认下载目录」 |
| IndexedDB 与宿主 SQLite 数据不互通 | 首次读取时若宿主可用则一次性迁移；两套 ID 生成规则保持一致 |
| 53 页同时改动回归面大 | 分批合并，每批跑门禁 + vue-tsc + 构建 + 抽页 UI 验证 |
| 拖拽路径依赖宿主（`CoreWebView2File.Path`） | 纯前端只取 `File` 对象，不依赖绝对路径 |

## 7. 验收口径

1. 目标页在**无宿主**环境（`vite preview` 直开）可完成完整闭环：打开 → 处理 → 保存 / 复制；
2. 有宿主环境下行为与改造前一致（保存对话框、剪贴板、拖拽）；
3. 门禁全绿：`check-taxonomy` / `check-extension-boundary` / `check-hardcoded-colors` / `check-host-message-keys` / `check-route-titles` / `check-menu-consistency` / `check-editor-height` / i18n 专项；
4. `vue-tsc --noEmit` + `vite build` 通过；
5. 抽样页面做热语言切换，词条不得因快照而滞留在旧语言。
