# 纯前端化改造方案（Web-First）

> 状态：**能力层已落地，web 化暂停（2026-10-30 口径修正）**。
>
> 🔴 **本项目当前形态是桌面应用（WPF + WebView2），不追求浏览器兼容**。已做的改造（能力层 `@/api/web`、菜单 `hostOnly` 分级、降级提示）保留，因为桌面里它们**宿主优先、行为与改造前一致**（`api/web/fs.ts` 每个入口首行 `if (isHostAvailable())` 即走 `hostApi.file.*`）；但**不再为「浏览器能跑」追加投入**——A 档剩余 10 页（Exif / ImageSplice / IcoConverter / PdfToolbox / SqlEr / Favicon / Srcset / HexViewer / CronParser / Bookmark）**明确不迁**：桌面里它们本来就是宿主 IO、工作正常，迁了也只是把同一件事换个入口，收益为零。等将来真的转「全部 web 服务」时再启动。
>
> 结论口径：**78 页里 66 页已走能力层、12 页保持宿主直连**（其中 ColorView / CurlConvert 是门禁误判，实际已可用）；`hostOnly` 标记在桌面环境不生效（`getWebView()` 非空时不折叠），用户无感。
> 目标（修订）：把「核心逻辑本就在前端、只是 IO 借了宿主」的页面收敛到统一 IO 抽象，**为将来的 web 服务预留通道**；当下不改变桌面应用的运行方式与体验。原目标「最终形成可独立部署的 web 版工具集」降级为远期可选。
> 数据来源：`Yuandl.Web/src` 全量扫描，2026-10-29 首扫（190 页 / 394 个宿主方法）；**2026-10-30 复扫**，覆盖 P0~P11 新增页面（全站约 200 页，A 档 53 → 78，其中 Vault 复扫后移入 C 档）。
> 复扫口径：候选页逐一统计 `hostApi.*` 调用 + `@/api/host` 具名域导入（GitReview 用独立 `gitReview` 域、VideoLink 用 `video` 域，第一遍只扫 `hostApi.` 前缀会漏，已补）；存疑方法逐一核对宿主实现（SignatureService / WebServerConfigService / GitHealthService / SecretVaultService 等）。

## 1. 判断口径

只有同时满足三条才算「无损」：

| 维度 | 要求 |
| --- | --- |
| 功能等价 | 核心算法本来就在前端，宿主只承担 IO；纯前端实现不丢任何能力 |
| 性能不降 | 单文件中等到大（数百 MB 文本）走 `FileReader` 与宿主读盘同量级；不涉及整盘递归 |
| 体验不降 | 保存走 `showSaveFilePicker`（原生「另存为」对话框，与现在一致，不是静默下载）；打开支持按钮 + 拖拽；复制走 `navigator.clipboard` |

**硬前提**：WebView2 需放行一次 File System Access 权限（`PermissionRequested` → `COREWEBVIEW2_PERMISSION_KIND_FILE_READ_WRITE`，约 10 行）。宿主前端本身跑在 `https://app.yuandl` 虚拟主机下，已满足安全上下文，`navigator.clipboard`、`showSaveFilePicker`、`showDirectoryPicker` 均可用。这是宿主配置，不是桥接。

## 2. A 档：可无损纯前端化（78 页）

| 组 | 页面 | 现在状态 | 纯前端后状态 |
| --- | --- | --- | --- |
| 格式化 / 编解码（21） | CssFormat、JsFormat、JsonFormat、JsonYaml、JsonPath、JsonSchema、JsonToCode、CsvJson、YamlFormat、XmlFormat、XmlJson、SqlFormat、SqlDialect、MdTable、OpenApi、Base64、CharCode、EncodingDetect、EncodingFix、GzipCodec、HashGenerator | 算法在前端；`file.pickOpen` + `readText` 灌入，`file.pickSave` + `writeText` 导出 | `<input type="file">` / 拖拽 → `File.text()`；`showSaveFilePicker` → `createWritable()`。算法与 UI 零改动，只换 IO 层 |
| 文本 / 字符串（6） | FancyText、RegexCodegen、StringUtilities、TextDiff、TextSort、UnifiedDiff | 同上 + `native.copyText` / `readClipboardText` | `navigator.clipboard.writeText` / `readText`（安全上下文已满足），同耗时 |
| 生成 / 导出（8） | OpenApiClient、SchemaForm、GhActions、K8sYaml、Scaffold、SvgOptimize、SvgSprite、MdToDocx | 生成在前端；保存走宿主 | `Blob` + `showSaveFilePicker`。MdToDocx 的 docx 字节已在 P8 验证正确 |
| 图片 / 单文件（3） | Base64Image、Exif、ImageSplice | `file.readBase64` / `writeBase64` | `File.arrayBuffer()` → `Blob` 保存，等价 |
| 表格 / 文档（3） | Excel、IcoConverter、PdfToolbox | 解析在前端，读写走宿主 | SheetJS 与自写解析本就在前端；IO 换浏览器。IcoConverter 的「输出是否已存在」检查改为直接覆盖 |
| SQL / ER（1） | SqlEr | 只差导出文件 | 同上 |
| 小工具（6） | NumberBase、HttpHeaders、HttpMessage、CronParser、DateCalc、UrlParser | 只有剪贴板 | `navigator.clipboard`，无差异 |
| 本地存储（3） | AiPromptLibrary、Bookmark、ColorView | `data.*` 走宿主 SQLite | IndexedDB：省掉跨进程 IPC，读写更快，数据仍在本机。🔴 原稿此组写 4 个但漏列名字（指 Vault）；复扫确认 Vault 走宿主 DPAPI 加密（`CryptProtectData`），安全边界不可等价 → **移入 C 档** |
| 验签（1） | JwtVerify | 验签逻辑本就在前端，只用剪贴板 | 仅换剪贴板实现 |
| **CSS / 前端生成器（15，2026-10-30 复扫新增，零宿主依赖）** | CssUnits、Tailwind、BoxShadow、CssLayout、Easing、HtmlToMd、MdToc、MediaQuery、Toml、CurlConvert、SshConfig、GitCommand、LintConfig、A11yColor、SqlIn | **已经是纯前端**（全文件无 `hostApi` 调用） | 无需改造，仅需纳入能力层切换的回归范围 |
| **配置 / 文本生成（8，复扫新增，仅文件 IO / 剪贴板）** | DevConfigGen、DockerCompose、EnvConfig、ViteConfig、HtmlFormat、Favicon、Srcset、SmartPaste | 生成 / 解析在前端；只有 `pickSave`+`writeText`、`readBase64`/`writeBase64`、剪贴板 | 同上 IO 等价替换。Favicon 的「打开输出目录」（`native.openPath`）改为逐文件 `<a download>` |
| **单文件二进制（1，复扫新增）** | HexViewer | 宿主 `FileStream` 分块读 + 分块搜索 | `File.slice()` 逐块读完全等价（同量级 IO），搜索逻辑已在前端 |
| **签名 / JWT 签发（2，复扫新增）** | Signature、JwtIssue | 宿主 `RSA.Create` / `ECDsa.Create` 生成密钥对与签名（PKCS#8 / SPKI 导出） | WebCrypto `subtle`（RS256/PS256/ES256）完全等价；密钥格式用 `exportKey('pkcs8'/'spki')` 对齐，需一轮格式回归 |

**共同特征**：宿主对它们只提供「文件对话框 + 剪贴板 + 一张表」，没有任何原生算法。

## 3. B 档：能纯前端，但存在轻微退化（12 页）

| 页面 | 现在状态 | 纯前端后 | 退化点 |
| --- | --- | --- | --- |
| ImageConvert（批量转格式） | 选目录 → 逐个写盘 | `showDirectoryPicker` 一次授权 → 批量写 | 不能输入 UNC / 网络路径；重开会话需重新授权 |
| ImageCompress（批量压缩） | 同上 | 同上 | 同上 |
| NineSlice（九宫格导出） | 选目录 → 写 9 张 | 同上 | 同上 |
| MarkdownEditor（图片落盘） | `getSpecialFolder('pictures')` 自动定位图片夹 | 用户选一次目录，或存 IndexedDB | 失去默认目录便利 |
| ClipboardManager（剪贴板历史） | 宿主静默读剪贴板（含图片） | `navigator.clipboard.read()` | 必须用户点击授权，无法后台静默采集 |
| HashList（目录哈希） | 宿主递归扫目录 | 选目录后前端遍历 | 选不了盘根；大目录遍历更慢 |
| ViteScaffold（一键搭建） | 宿主写骨架 + 跑 install | 前端写骨架（`showDirectoryPicker`）/ zip 兜底；install 生成 `setup.cmd` | 不能自动装依赖，需双击脚本一次 |
| **BundleAnalyzer（复扫新增）** | 宿主递归统计 node_modules 体积 | 选目录后前端 `showDirectoryPicker` 递归 `File` 遍历 | 选不了盘根；万级文件遍历明显更慢（主线程需分批） |
| **DepTree（复扫新增）** | 宿主读 node_modules 构建依赖树 | 同上，读 package.json 递归组装 | 同上 |
| **LicenseList（复扫新增）** | 宿主递归扫目录读 LICENSE | 同上 | 同上 |
| **SecretScan（复扫新增）** | 宿主递归扫目录匹配密钥模式 | 同上，流式分块读文本 | 同上；敏感内容不建议过浏览器内存，需评估 |
| **LogTimeline（复扫新增）** | 解析器（ISO/log4j/CLF/syslog/epoch/IIS 多格式）在宿主 C# | 需把解析器**移植**为前端 utils（纯文本算法，可等价） | 不是「只换 IO」——要重写解析器；数百 MB 日志 JS 解析更慢 |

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
| **AI 助手（复扫新增）** | AiCodeReview、AiDiagnose、AiExplain、AiRegex、AiSqlOptimize | LLM 走 `hostApi.ai` 宿主代理（Key 管理 + 本地模型探测）；主流 LLM API 不允许浏览器 CORS 直连，同 ApiClient 理由 |
| **系统探测（复扫新增）** | EventLog（Win32 事件日志）、Runtimes（运行时/PATH 探测）、WebServerConfig（探测本机 nginx + `nginx -t` 子进程校验） | 无 Win32、无进程/环境探测；WebServerConfig 的配置**生成**部分虽可纯前端，但校验能力是页面核心 |
| **Git 深度工具（复扫新增）** | GitReview（git 命令 + 仓库就地写）、GitHealth（.git packfile/zlib 自解析，不用 git 命令） | 前端无法跑 git；GitHealth 的 packfile 解析移植成本不成比例 |
| **密码库（复扫新增）** | Vault | 宿主 DPAPI 加密存储（`CryptProtectData`），换 WebCrypto 后密钥生命周期与保护边界完全不同，非无损 |
| **媒体（复扫新增）** | GifFrames（OpenCvSharp 原生解码/合成）、VideoLink（yt-dlp 子进程解析直链） | 同 FFConverter / 外部进程理由 |

## 5. Web 端形态与能力分级（2026-10-30 补）

### 5.1 部署形态

- 产物即 `dist`（hash 路由 + `base:'./'`），任意静态托管直发，无服务端、无构建差异；上线前用 `vite preview` 直开做全站走查。
- **不需要 rewrite 规则**：路由在 `#` 之后，服务端永远只发 `index.html`；根路径 / 子路径（如 `/tools/`）都能跑，已实测（见 §6 第五批）。
- 缓存建议：`assets/*`（文件名带内容哈希）可长缓存（`Cache-Control: max-age=31536000, immutable`），`index.html` 必须 `no-cache`，否则发新版后用户仍拿旧索引。
- 参考（nginx，子路径形态）：

```nginx
location /tools/ {
    alias /var/www/yuandl-tools/;
    index index.html;
    location /tools/assets/ { expires 1y; add_header Cache-Control "public, immutable"; }
    location = /tools/index.html { add_header Cache-Control "no-cache"; }
}
```

### 5.2 菜单能力分级（上线前必须）

- 依据 `isHostAvailable()` 在菜单层分级：web 端把 B/C 档（约 110 页）折叠进「桌面专属」分组（默认收起，点击提示「该工具需桌面版」），**不直接隐藏**——保留可见性，引导用户装桌面版。
- 数据源：`menu.ts` 每项补 `hostOnly?: boolean`（B/C 档页面登记）；配门禁 `check-menu-hostonly`：hostOnly 页面必须能在 B/C 档清单找到出处，防止新页面漏登记。
- A 档页面在 web 端正常显示，走能力层浏览器实现。

### 5.3 数据边界

- web 端存储 = IndexedDB，数据在各设备浏览器本地，**不跨设备漫游**；第一版接受此边界，云同步（服务端 + 账号体系）是独立后续项目，不进本方案。
- 宿主 SQLite → IndexedDB 一次性迁移只在宿主环境触发；web 端用户从空库开始。

### 5.4 AI 助手页 web 策略（可选，不阻塞主线）

- C 档 AI 页（AiCodeReview 等 5 页）web 端默认归入「桌面专属」；可选增强：做「自带 Key」模式——用户自填 Key 走浏览器直连（OpenAI 系 API 支持 CORS），独立小项目，不进本方案批次。

## 6. 实施方案

### 第一批：能力层 + 78 页（✅ 能力层与 3 样板页已完成，2026-10-30）

**已落地**：

- `Yuandl.Web/src/api/web/fs.ts`：`pickOpen / readText / readBase64 / readBinary / pickSave / writeText / writeBase64 / downloadBlob` + `parseWin32Filter`（Win32 过滤器串 → FSA types）。采用 **token 形态**：`pickSave` 返回 `FsFileRef`（宿主=路径 / 浏览器=句柄 / 无 FSA=仅文件名），write* 收同一引用 —— 页面调用点只换 import，两步式形态不变；`path` 字段宿主给绝对路径、浏览器给文件名，页面里取文件名的代码不用改。
- `Yuandl.Web/src/api/web/clipboard.ts`：`copyText / readClipboardText / readClipboardImage / writeClipboardImage`。🔴 **宿主优先**（原稿写"浏览器优先、宿主兜底"）：`navigator.clipboard.readText` 在 WebView2 里可能弹权限提示，桌面应用不允许出现。
- `Yuandl.Web/src/api/web/store.ts`：`dataStore.list / insert / insertMany / update / remove / removeMany`，签名与 `hostApi.data` 逐一相同；浏览器侧 IndexedDB（库 `YuandlWebTools`，store 名 = 表名，主键 `id` 自增，缺表时升版本补建）。
- 宿主 `MainWindow.ConfigureCoreWebView2`：`PermissionRequested` 只对 `https://app.yuandl` 与本地回环放行 `FileReadWrite`，其余维持默认拒绝。
- 样板页迁移：JsonFormat（文本）/ Excel（二进制）/ Bookmark（存储，`openBookmark` 补 `window.open` 兜底）。
- 验证：vue-tsc 0 错；门禁全绿；CDP 真机 13/13（宿主模式：`store.insert` 落宿主库自增主键、597 行与 `hostApi.data` 双向一致；浏览器模式：IndexedDB 往返 + FSA 探测 + 过滤器解析全过；剪贴板一项 headless 无焦点无法测，属环境限制）。

后续页面迁移规则：统一从 `@/api/web` 出口引（`clipboard.ts` / `fs.ts` / `dataStore`），页面侧只替换 import 与调用点，算法、模板、UI 一行不动；剩余 75 页按组批量推，其中复扫新增的 15 页「天然零依赖」页面只需回归确认，无改造量；Signature/JwtIssue 是唯一换算法实现（WebCrypto）的，单独一批做格式回归。

### 第二批：Vite 搭建器纯前端化（⛔ 不做 —— 2026-10-30 定案「桌面优先」，web 化不为浏览器追加投入）

> 结论：**不实施**。这条的唯一收益是「浏览器直开也能搭工程」，桌面里宿主写骨架本来更快更稳；把 700 行模板搬到前端反而多一份要同步的副本。`utils/viteScaffoldTemplates.ts` 不存在是**有意为之**，不是漏做。

原始方案（留档，若要重启再看）：

- 模板从 `Yuandl.Services/System/ViteScaffoldTemplates.cs` 搬到 `utils/viteScaffoldTemplates.ts`，作为**单一事实源**；
- 落盘：`showDirectoryPicker` 逐文件写；不可用时打 zip 下载（自写 store 模式 zip，零依赖）；
- 安装：生成 `setup.cmd` / `setup.sh`（`git init && npm install && npm run dev`）；
- 宿主只保留可选的「执行 install」调用，服务侧代码从约 700 行降到几十行。

**不做**：B 档其余 11 页（批量目录写、剪贴板后台采集、目录递归哈希/扫描、日志解析器移植）保持宿主；C 档全部不动。

### 第三批（上线前）：Web 端收口

**已完成（2026-10-30，第四批）**：

- **能力分级改为「实测定级」而非人工清单**：`tools/check-menu-hostonly.cjs` 按路由解析组件、3 层 BFS 追 import，命中 `@/api/host` / `@/api/drop` / `@/api/appData` 或 `hostApi` / `window.host` / `getWebView(` 即判为依赖宿主；`@/api/web/**` 是降级边界，引它不算依赖。结论：**198 个菜单项 → 101 项浏览器可跑、97 项桌面专属**。
- `menu.ts` 逐项登记 `hostOnly: true`（97 条），门禁接入 `npm run build`（`gate:hostonly` 可单跑），双向校验：漏标 / 错标都拦下（已做阳性对照）。
- `App.vue`：无宿主时把 `hostOnly` 项从原分组摘出，收进末尾「桌面专属」分组（`DESKTOP_ONLY_GROUP`，默认收起、项置灰、点击弹「需要桌面版」提示）。🔴 提示必须挂 `@click.capture`：`el-menu-item` 声明了 `click` emit，普通 `@click` 会被当成组件事件，而 disabled 时不 emit，提示永远出不来。
- 首页卡片墙 web 端改为**按前端菜单常量生成**（`buildWebCards`），不再依赖宿主 `NavigationCard` 表 —— 原来浏览器直开会掉进「连不上数据库」空态。
- 设置页 web 端隐藏 6 张桌面能力卡片（启动/功能/外部工具/AI/云/数据库），保留外观与关于。
- 清理 7 个页面的**陈旧宿主门**（DevConfigGen / DockerCompose / EnvConfig / ViteConfig / SvgSprite / MdToDocx / OpenApiClient）：这些页早已改走能力层，却还按 `isHostAvailable()` 拦「宿主不可用」，浏览器里点保存直接弹错。
- `api/web` 补 `refsFromDrop` / `readDroppedText` / `readDroppedBase64`，`v-drop-load` 指令与拖拽页只引能力层（宿主取路径、浏览器直接用 `File`）。

**验证**：`vite preview` 无宿主全站走查 **101 页 0 异常**（无「宿主不可用」文案、无路由错误页、无未捕获异常）；宿主模式用 `window.host` mock 回归，菜单 198 项、无「桌面专属」分组、无置灰项；宿主 `--selftest` 全程未崩溃。

**第五批：降级提示 + 托管就绪（2026-10-30 完成）**

降级提示（原则：说「和桌面版有什么不同」，不说「失败」——降级是既定设计）：

- **能力层保存兜底**：`api/web/fs.ts` 的 `downloadBlob`（无 File System Access 时的最终兜底）首次触发时提示「当前浏览器不支持选择保存位置，文件已存到默认下载目录：{name}」。只提示一次 —— 批量导出会连续走十几次兜底，每次都弹会刷满界面。
- **标题栏**：最小化 / 最大化 / 关闭三个窗口按钮与原生拖窗、双击最大化都是宿主能力，浏览器直开时**不渲染**（假控件比缺控件更糟），也不再发 `GetWindowState` 桥接调用。
- **侧栏状态**：浏览器直开显示「浏览器版」，不再显示「未连接宿主」；「重试连接宿主」按钮只在真有 WebView2 壳时渲染。🔴 判定用 `getWebView()`（有没有壳），不是 `isHostAvailable()`（桥接通不通）—— 浏览器里桥接当然不通，但那不是故障。
- **设置页关于卡**：浏览器直开隐藏 .NET / WebView2 / 操作系统三行（只会显示「—」），换成 在线版 / 运行环境（UA 解析成 Chrome / Edge / Firefox / Safari）/ 数据范围（仅本机浏览器，不跨设备同步，对应 §5.3）。

静态托管就绪（`dist` 直发）：

- 产物零服务端依赖：hash 路由 + `base:'./'`，**不需要任何 rewrite 规则**；
- 已把 `dist` 挂到**子路径** `/tools/` 下用独立静态服务器实测：首屏 0 个 404、卡片墙正常、`#/dataformat/json` 与 `#/encoding/base64` 懒加载 chunk 全部取到并渲染 —— 反向代理指向子目录即可上线；
- 校验口径：`performance.getEntriesByType('resource')` 里 `responseStatus >= 400` 必须为 0（能直接抓出写死根路径的资源）。

**验证**：无宿主全站走查 101/101 页 0 异常；浏览器 / 宿主（`chrome.webview` + `window.host` mock）双形态断言 11/11 通过（窗口按钮数、关于卡行、状态文案、桌面专属分组、置灰项数）；子路径托管 4/4 通过；12 个门禁全绿。

### 第六批：二维码 / 条码纯前端化（2026-10-30 完成）

改造前：出图与识别都要「前端画好 → `saveToFile` 存临时文件 → 宿主 `readImage` 读路径 → 宿主出图/解码 → 前端读回」。两个页面被 `check-menu-hostonly` 判为**依赖宿主**（web 端归「桌面专属」），实际业务逻辑本可以全在前端。

**三条链路分工**（不是一刀切纯前端，按数据归属定）：

| 链路 | 桌面端（有宿主） | 浏览器端 | 理由 |
| --- | --- | --- | --- |
| 出图 `barcodeGenerate` | **纯前端**（bwip-js） | 纯前端 | 格式零缩水、尺寸语义可对齐；不再产生临时文件 |
| 识别 `barcodeDecode` | **纯前端**（zxing-wasm）；仅传 `path` 时回落宿主 | 纯前端 | 识别率实测 20/20，不低于宿主 |
| 图片仓库 `store/read/deleteImage` | **宿主优先** | IndexedDB（库 `YuandlBarcodeImages`） | 历史行的 `BarCode_Info` 记录关联宿主库文件，切前端会丢关联 |
| 摄像头 | 宿主优先 | `getUserMedia` 兜底 | 桌面端设备枚举与权限更稳 |

**选型**：

- 出图换 `bwip-js`（+4.11.4，约 500KB）：覆盖 ZXing 全部 **16 种**符号系统映射，仅 `PLESSEY` / `UPC_EAN_EXTENSION` 无对应（回落宿主）。格式清单最终 15 项（排除 `QR_CODE` 走二维码页专属流程）。
- 识别换 `zxing-wasm`（+3.1.6）：`@zxing/library`（纯 JS）对 `UPC_E` / `ITF` 识别力不足 —— 同一张图 `zxing-cpp` 能读、zxing-js 读不出；换 wasm 构建后识别率 **17/20 → 20/20**。
- 🔴 **wasm 必须本地加载**：zxing-wasm 默认从 jsDelivr CDN 取 `zxing_reader.wasm`，桌面应用离线场景会整页失效。用 `import zxingWasmUrl from 'zxing-wasm/reader/zxing_reader.wasm?url'` + `prepareZXingModule({ overrides: { locateFile } })`，Vite 会把 wasm 复制进 `dist/assets`（构建产物已确认含 `assets/zxing_reader-*.wasm`）。
- 依赖净变化：`+bwip-js +zxing-wasm`，`-qrcode -jsbarcode -@types/qrcode -@zxing/library`。

**踩坑（都已固化在 `api/web/barcode.ts` 里，后续加格式别踩回去）**：

- 🔴 **bwip-js 8 位十六进制颜色解析有 bug**：传 `backgroundcolor: 'FFFFFFFF'`（不透明白）会整张渲染成**不透明黑**（实测暗像素占比 `1.000`），6 位 `FFFFFF` 才正常。→ 改为「bwip 出**黑前景 + 透明背景**的掩膜，再用 canvas `destination-in` 着色」，顺带把 alpha 支持做全。
- 🔴 **`CODE_93` 必须显式写校验位**（`includecheck: true`）：bwip 默认不写，出来的图**任何阅读器都读不出**（用 `zxing-cpp` 交叉验证确认）。ZXing 的 `Code93Writer` 默认写 → 向其对齐。
- 🔴 **`CODABAR` 起止符**：bwip 不自动补 `A/B/C/D`，少一个就抛 `rationalizedCodabarBadStartStop`。`normalizeContent()` 补齐，与 ZXing 行为一致。
- **格式名映射不可省**：zxing-cpp 回 `QRCode` / `EAN13` / `UPCE`，而 `BarCode_Info.barcodeType` 列与页面下拉用 .NET 的 `QR_CODE` / `EAN_13` / `UPC_E` → 维护 `FORMAT_NAME_BY_ZXING` 映射表。
- **识别三轮重试**：白底合成 → 白底 + 12% 静区 → 原图；小图（< 800px）再加一轮 2× 最近邻放大。透明背景在灰度化后等价纯黑，宿主那版「全透明二维码识别不出」就是这么来的。
- **出图尺寸语义对齐宿主**：先按 bwip 模块出图，再 `drawImage` 拉伸到 `width × height`（ZXing `BitmapRenderer` 同口径）；一维码的 `height` 要按 `input.height / scale` 反比给 —— bwip 的 `height` 是 pt，实际像素 = `height × scale`。

**顺带补的目录能力**（`api/web/fs.ts`）：`pickFolder()` / `writeIntoFolder()`，批量导出可直写用户选定目录，无选择器时降级 zip（`QrBatchView` 就是这条路径）。

**收益**：`/encoding/qrcode` 与 `/encoding/qr-batch` 去掉 `hostOnly`，**web 可跑 101 → 103 项、桌面专属 97 → 95 项**；二维码出图/识别不再产生任何临时文件，桌面端与 web 端行为一致。

**验证**：

1. 能力层（无宿主 / headless Chrome）：**20/20** —— 15 个格式往返、纠错级别顺序 `M,L,H,Q`、透明底 QR、图片仓库存取删、`EmptyContent` 与 `UnknownFormat` 拒绝分支；
2. 页面级（生产构建 `vite preview`）：**7/7、0 异常** —— 三页签渲染、格式下拉取前端清单 **15 项**、生成预览 4790B PNG、识别页签 5 张卡片、批量缩略图；
3. 宿主实机（`--webview2-debug-port=9355` + 隔离 profile）：**0 失败** —— 桥接存在、格式下拉 **14 项**（宿主 `BarcodeFormat` 枚举去掉 `QR_CODE`）、生成二维码 4950B PNG。

> 注：两端清单不完全重合 —— 宿主 `BarcodeFormat` 里有 `PLESSEY`（bwip 无对应，web 端回落宿主），bwip 侧则把 `EAN5/EAN2` 归到 `UPC_EAN_EXTENSION` 下。因此 `barcodeFormats()` 是「宿主优先、失败回落前端清单」，而不是两边求并集：下拉里出现哪些格式，取决于当前跑在哪个壳里。

## 7. 风险与对策

| 风险 | 对策 |
| --- | --- |
| `showSaveFilePicker` 在 WebView2 中被权限事件拦住 | 宿主加 `PermissionRequested` 放行；前端能力探测失败即回退宿主 |
| 纯浏览器环境（非 WebView2）无 File System Access | 降级为 `<a download>`，并在 UI 提示「已下载到默认下载目录」 |
| IndexedDB 与宿主 SQLite 数据不互通 | 首次读取时若宿主可用则一次性迁移；两套 ID 生成规则保持一致 |
| 78 页同时改动回归面大 | 分批合并，每批跑门禁 + vue-tsc + 构建 + 抽页 UI 验证 |
| 拖拽路径依赖宿主（`CoreWebView2File.Path`） | 纯前端只取 `File` 对象，不依赖绝对路径 |

## 8. 验收口径

1. 目标页在**无宿主**环境（`vite preview` 直开）可完成完整闭环：打开 → 处理 → 保存 / 复制；
2. 有宿主环境下行为与改造前一致（保存对话框、剪贴板、拖拽）；
3. 门禁全绿：`check-taxonomy` / `check-extension-boundary` / `check-hardcoded-colors` / `check-host-message-keys` / `check-route-titles` / `check-menu-consistency` / `check-editor-height` / i18n 专项；
4. `vue-tsc --noEmit` + `vite build` 通过；
5. 抽样页面做热语言切换，词条不得因快照而滞留在旧语言。
