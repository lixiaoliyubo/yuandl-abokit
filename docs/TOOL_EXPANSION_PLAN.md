# 工具扩充方案（62 项）

> 目标：在现有 138 个工具页面的基础上，再扩 62 个开发相关工具，其中 5 个使用内置 AI 能力。
>
> 本文档为**实施蓝本**：每项都给出「具体功能 / 前端文件 / 宿主文件 / 复用组件与工具 / 依赖（NuGet·npm·DLL·Win32）」，
> 新增页面时照表建文件即可，不需要再设计。

---

## 0. 约束（沿用项目既有规则，全部工具都必须满足）

1. **分层**：`Yuandl.DevTools`（壳）→ `Yuandl.Services.Desktop`（窗口型服务）→ `Yuandl.Services`（业务服务，无 WPF）→ `Yuandl.Platform`（系统/WPF 能力）→ `Yuandl.Common` / `Yuandl.Entity`。禁止反向引用。
2. **文案**：宿主只回 `code + messageKey + messageParams`；界面文案 100% 在前端 `src/locales/pages/<域>/<页面>.ts`（zh/en 同文件成对）。
3. **样式**：禁止裸色值，只能用 `--el-*` / `--ydl-*`；`el-main` 溢出遵守「超出可滚动、未超出自适应」。
4. **注释**：C# 的 `<summary>/<param>/<returns>/<remarks>` 独占一行；TS 的 JSDoc `/**` 后换行、`*/` 前换行。
5. **异常与日志**：方法需 try/catch；日志走 `AppLog`（NLog），**不得写入 Key / Token / 用户内容全文**。
6. **不做 diff / 对比类工具**（用户定案）：本方案内除「十六进制查看器」自带的二进制视图外，不再新增 diff 形态页面。

---

## 1. 分类与菜单

保持现有 12 个功能域；**新增第 13 组 `ai`** 承载 5 个 AI 工具。

| 域 | 目录 | 说明 |
| --- | --- | --- |
| common | `views/common` | 首页 / 设置 / 桥接 |
| encoding | `views/encoding` | 编码、编解码、哈希、证书 |
| string | `views/string` | 文本处理、正则 |
| dataformat | `views/dataformat` | JSON/YAML/XML/CSS/SQL/Markdown 等格式 |
| converters | `views/converters` | 格式互转、单位换算 |
| time | `views/time` | 时间、定时 |
| files | `views/files` | 文件与磁盘 |
| network | `views/network` | 网络诊断与调试 |
| database | `views/database` | 数据库 |
| media | `views/media` | 图片/音视频/录制 |
| system | `views/system` | 系统与进程 |
| utility | `views/utility` | 通用小工具 |
| **ai** | `views/ai` | **新增**：AI 代码审查 / 报错诊断 / SQL 优化 / 正则生成 / 代码解释 |

新增 `ai` 组需要同步改动：
`views/ai/`、`locales/pages/ai/`、`navigation/menu.ts`（新增组 + 5 项）、`locales/pages/routeTitles.ts`（`pages.routeTitles.group.ai`）、
`tools/check-taxonomy.cjs`（分类目录白名单）、`docs/UI_UX_OPTIMIZATION_PLAN.md` 附录 C。

---

## 2. 第一批：已选定 14 项

### 2.1 文件批量重命名 ✅

| 项 | 内容 |
| --- | --- |
| 具体功能 | 拖入文件/文件夹 → 规则链（正则捕获组、序号、日期/EXIF、大小写、非法字符替换）→ **干跑预览** `原名 → 新名` → 执行 → 支持撤销上一次 |
| 前端 | `views/files/BatchRenameView.vue`、`locales/pages/files/batchRename.ts` |
| 宿主 | `Yuandl.Services/FileSystem/BatchRenameService.cs`；`DevTools/Bridge/files/NativeBridge.BatchRename.cs`；域名沿用 `file` / 新增 `fileRename` |
| 复用 | `hostApi.file.pickFolder`、`el-table`（虚拟滚动）、`RowActionMenu` |
| 依赖 | 无（`System.IO`）；回滚清单写 `%LOCALAPPDATA%\Yuandl\rename-undo\*.json` |
| 复杂度 | M |

**关键设计**：两阶段改名（先 `原→__tmp_N`，再 `__tmp_N→目标`），否则 `a→b、b→a` 会互相覆盖；干跑必须检出重名、非法字符、Windows 保留名（CON/PRN/AUX…）、超长路径（>260）。

### 2.2 Windows 事件日志查看器 ✅

| 项 | 内容 |
| --- | --- |
| 具体功能 | 列出日志（Application/System/Security）→ 按级别/来源/时间/关键字筛选 → 分页加载 → 详情抽屉（含异常堆栈）→ 导出 CSV/JSON |
| 前端 | `views/system/EventLogView.vue`、`locales/pages/system/eventLog.ts` |
| 宿主 | `Yuandl.Services/System/EventLogService.cs`；`DevTools/Bridge/system/NativeBridge.EventLog.cs` |
| 复用 | `Platform/Interop/ElevationHelper.cs`（Security 日志需提权）、`PageSkeleton`、`usePageLoading` |
| 依赖 | NuGet **`System.Diagnostics.EventLog`**（.NET 8 已移出核心框架，需显式引用） |
| 复杂度 | M |

### 2.3 API Mock 数据生成

| 项 | 内容 |
| --- | --- |
| 具体功能 | 粘贴 JSON Schema 或 JSON 样本 → 推断字段类型 → 设置记录数/边界值/本地化（姓名/公司/地址）→ 预览表格 → 复制或导出，并可一键写入现有 Mock Server 规则 |
| 前端 | `views/network/MockDataView.vue`、`locales/pages/network/mockData.ts`、`utils/mockDataGen.ts` |
| 宿主 | 纯前端；如需写入规则，扩展 `DevTools/Bridge/network/NativeBridge.MockServer.cs` |
| 复用 | `utils/fakeData.ts`（已有假数据能力）、`MockServerView`、`utils/jsonSchema.ts` |
| 依赖 | 无 |
| 复杂度 | S |

### 2.4 剪贴板智能识别 ✅

| 项 | 内容 |
| --- | --- |
| 具体功能 | 一键读取剪贴板 → 识别器链（JWT / JSON / XML / SQL / URL / Base64 / Hex / 时间戳 / UUID / 颜色）→ 卡片列出命中类型 + 「用对应工具打开」跳转（带 query 预填） |
| 前端 | `views/utility/SmartPasteView.vue`、`locales/pages/utility/smartPaste.ts`、`utils/clipboardDetect.ts` |
| 宿主 | 复用 `native` 域的 `ReadClipboardText`（`Platform/Interop/ClipboardInterop.cs`），无需新增桥接方法 |
| 复用 | `utils/jwt.ts`、`utils/jsonParser.ts`、`utils/color.ts`、`utils/encoding.ts` |
| 依赖 | 无 |
| 复杂度 | S |

> 隐私：默认只在点击时读一次，不做后台监听。
>
> **落地回填（P11）**：识别器做了 **13 种**（比计划多 email / hash / IP，纯格式判定零依赖）。同一段内容天然歧义（32 位十六进制既是哈希又是 Hex），故返回**多个候选**按特异性分排序，不硬判一个。🔴 目标页都没有统一的预填入口，「用对应工具打开」改为**先复制到剪贴板再跳转**（提示语明说），零侵入且真实可用。

### 2.5 Docker Compose 片段生成 ✅

| 项 | 内容 |
| --- | --- |
| 具体功能 | 常用服务预设（mysql/redis/postgres/nginx/minio/rabbitmq/es）→ 表单编辑镜像、端口、卷、环境变量、健康检查、depends_on → 输出 `docker-compose.yml`；基础校验（重复端口、未定义卷、缺失 healthcheck） |
| 前端 | `views/utility/DockerComposeView.vue`、`locales/pages/utility/dockerCompose.ts`、`utils/composeTemplates.ts` |
| 宿主 | 纯前端 |
| 复用 | `CodeEditor`（只读输出）、`hostApi.file.pickSave` |
| 依赖 | 无（YAML 序列化可复用 `utils/jsonYaml.ts` 的思路或自写） |
| 复杂度 | S |

> **落地回填（P11）**：🔴 不写 `version:`（Compose v2 已弃用，写了只出警告）；端口一律加双引号（YAML 会把裸写的 `3306:3306` 当六十进制整数）；命名卷自动补到顶层 `volumes:`，绑定挂载不声明；MinIO 不给默认健康检查（镜像里没有 curl/mc，写了只会 unhealthy）。校验覆盖：端口冲突/格式、服务重名、依赖缺失、**依赖成环**（去重后只报一次）、开了 healthcheck 没写命令、配置 depends_on 却没开 healthcheck（warn）。

### 2.6 .gitignore / .editorconfig 生成器 ✅

| 项 | 内容 |
| --- | --- |
| 具体功能 | 多选技术栈（Node/Vue/.NET/Rider/VS Code/JetBrains/macOS/Windows）→ 模板合并去重并保留分节注释 → 生成 `.gitignore`；`.editorconfig` 走表单（缩进/换行/字符集/末尾空行） |
| 前端 | `views/utility/DevConfigGenView.vue`、`locales/pages/utility/devConfigGen.ts`、`utils/devConfigTemplates.ts` |
| 宿主 | 复用 `file` 域 `PickSave` / `WriteText` |
| 复用 | `CodeEditor`、`hostApi.file` |
| 依赖 | 无 |
| 复杂度 | S |

> **落地回填（P11）**：合并按**固定栈序**（与勾选顺序无关，同一勾选永远产出同一份文件）+ 归一化去重（尾部 `/` 视为等价）；例外规则校验用**简化 glob 匹配**（`*`/`?`/`**` + 字符类），`!keep.log` 能被前面的 `*.log` 正确放行，内置模板规则也计入「前面的规则」。`.editorconfig` 固定带 `[*.md]` 分节关掉行尾 trim（Markdown 硬换行依赖它）；输出区只读，杜绝「参数与内容不一致」。两个文件用分段按钮切换而非并排 —— 各占十几行并排可视高度不够。

### 2.7 Nginx / Caddy 配置生成与校验 ✅

| 项 | 内容 |
| --- | --- |
| 具体功能 | 表单（域名、上游、HTTPS、gzip、缓存、SPA fallback、反代头）→ 生成 `server {}` / `Caddyfile` 片段；本机装了 nginx/caddy 时执行 `nginx -t` / `caddy validate` 真校验，否则做结构校验（括号配对、指令白名单） |
| 前端 | `views/utility/WebServerConfigView.vue`、`locales/pages/utility/webServerConfig.ts` |
| 宿主 | `Yuandl.Services/Network/WebServerConfigService.cs`（子进程调用）；`DevTools/Bridge/network/NativeBridge.WebServerConfig.cs` |
| 复用 | `Yuandl.Services/Helpers/ProcessHelper.cs`（执行子进程）、`CodeEditor` |
| 依赖 | 无（可选外部二进制 nginx.exe / caddy.exe） |
| 复杂度 | M |

### 2.8 语义化版本 semver 工具

| 项 | 内容 |
| --- | --- |
| 具体功能 | 版本比较、范围匹配（`^ ~ >= <= *`）、`next` 计算（major/minor/patch/prerelease）、批量读取 `package.json` / `*.csproj` / `Directory.Packages.props` 列出可升级项 |
| 前端 | `views/utility/SemverView.vue`、`locales/pages/utility/semver.ts`、`utils/semver.ts` |
| 宿主 | 复用 `file` 域（`PickFolder` / `ReadText`）逐个读取工程文件；暂不新增批量扫描接口 |
| 复用 | `CodeEditor`、`hostApi.file` |
| 依赖 | 无（自实现 semver 解析，避免引入 node-semver） |
| 复杂度 | S |

### 2.9 Base32 / Base58 / Base85 ✅

| 项 | 内容 |
| --- | --- |
| 具体功能 | Base32（RFC4648，含无填充变体）、Base58（Bitcoin/Flickr 字母表）、Base85（Ascii85/Z85）编解码；支持文本与文件；非法输入给出精确位置 |
| 前端 | `views/encoding/BaseOtherView.vue`、`locales/pages/encoding/baseOther.ts`、`utils/baseX.ts` |
| 宿主 | 纯前端 |
| 复用 | `CodecWorkbench`（编解码页通用壳）、`CodeEditor` |
| 依赖 | 无 |
| 复杂度 | S |

> **落地回填（与计划的差异）**：实际落成 `views/encoding/BaseFamilyView.vue`，路由 `/encoding/base-family`（不是计划里的 `/encoding/base-other`），并**多做了一族 Base62**（短链 ID 常用）。四族共用一套「UTF-8 编码 → 字节 → Base 族」管线，解码走 `TextDecoder` 严格模式，避免半个汉字。计划里「支持文本与文件」只落了文本 —— 文件入口与 Base64 页一致（先转 Base64 再粘），不重复做二进制读盘。

### 2.10 十六进制查看器（含二进制视图） ✅

| 项 | 内容 |
| --- | --- |
| 具体功能 | 打开文件 → 十六进制 + ASCII 双栏视图，虚拟滚动；跳转偏移、搜索字节序列（支持通配）；可同时打开第二个文件做**字节级**差异高亮 |
| 前端 | `views/files/HexViewerView.vue`、`locales/pages/files/hexViewer.ts` |
| 宿主 | `Yuandl.Services/FileSystem/HexFileService.cs`（1MB 分块读取、按偏移返回）；`DevTools/Bridge/files/NativeBridge.HexFile.cs` |
| 复用 | 无重组件依赖；虚拟滚动自实现 |
| 依赖 | `System.IO`（`FileStream.Seek`） |
| 复杂度 | L |

### 2.11 AI SQL 优化（详见 §5） ✅

### 2.12 AI 正则生成（详见 §5） ✅

### 2.13 AI 代码审查（详见 §5） ✅

### 2.14 AI 报错诊断（详见 §5） ✅

---

## 3. 第二批：新增 24 项

### 3.1 前端 / Web 开发（12 项）

| # | 工具 | 具体功能 | 前端文件 | 宿主文件 | 复用 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 15 | **cURL ↔ 多语言代码互转** ✅ | 解析 cURL（`-H/-d/--data-raw/-F/--cookie/-u/-x`）→ 生成 JS fetch/axios、Python requests、C# HttpClient、Go、Java、PHP；反向粘贴代码不可行，只做单向生成 + 可编辑请求 | `views/network/CurlConvertView.vue`<br>`locales/pages/network/curlConvert.ts`<br>`utils/curlParser.ts` | 纯前端 | `CodeEditor`、`ApiRequestPanel`（跳转） | 无 | M |
| 16 | **Tailwind ↔ CSS 互转** ✅ | 类名 → CSS 声明；CSS → 最接近的 Tailwind 类（按映射表打分）；支持 `w-[12px]` 任意值 | `views/converters/TailwindView.vue`<br>`locales/pages/converters/tailwind.ts`<br>`utils/tailwindMap.ts` | 纯前端 | `CodeEditor` | 无（内置映射表） | M |
| 17 | **CSS Grid / Flexbox 可视化生成器** ✅ | 滑杆/下拉调容器与子项（行列、gap、对齐、换行）→ 实时预览 → 输出 CSS | `views/dataformat/CssLayoutView.vue`<br>`locales/pages/dataformat/cssLayout.ts` | 纯前端 | `CodeEditor` | 无 | M |
| 18 | **贝塞尔缓动编辑器** ✅ | 拖控制点 → `cubic-bezier()` + 速度曲线 + 一键试跑动画 | `views/dataformat/EasingView.vue`<br>`locales/pages/dataformat/easing.ts` | 纯前端 | 参考 `EnergyRing.vue` 的 SVG 用法 | 无 | S |
| 19 | **WCAG 无障碍配色检查** ✅ | 前景/背景对比度、AA/AAA 判定、三种色盲模拟 | `views/utility/A11yColorView.vue`<br>`locales/pages/utility/a11yColor.ts` | 纯前端 | `utils/color.ts`、`ColorPaletteEditor` | 无 | S |
| 20 | **响应式图片 srcset 生成器** ✅ | 上传大图 → 按宽度批量缩放 → 输出 `srcset`/`sizes` 与 `<picture>` 片段 | `views/media/SrcsetView.vue`<br>`locales/pages/media/srcset.ts` | 纯前端（Canvas 缩放） | `utils/imageCompress.ts`、`file` 域写盘 | 无 | M |
| 21 | **favicon / PWA 图标生成器** ✅ | 一张源图 → 16/32/180/192/512 PNG + 多尺寸 `.ico` + `manifest` 片段 + HTML 注入代码 | `views/media/FaviconView.vue`<br>`locales/pages/media/favicon.ts` | 纯前端 + `file` 域落盘 | `utils/ico.ts`（ICO 编码） | 无 | M |

> **#20/#21 落地回填（P11）**：#20 档位只列 ≤ 原图宽（不放大小图），JPEG 先铺白底防透明变黑，输出文件名 `{base}-{width}.{ext}` 与 srcset 里的 URL 一致（否则上线 404）；#21 新增 `utils/ico.ts` 的 `encodeIcoMulti` —— 多图 ICO 的**数据偏移必须回填真实值**（单图可留 0，多图留 0 会让第二张起全读成垃圾），maskable 靠留白档位（0/10/20%），留白 > 0 时 manifest 里 512 项声明 `purpose: any maskable`，manifest 片段只含 `icons` 数组、并入已有 site.webmanifest 即可。两页共用「拖拽 / file input / 宿主对话框」三路进图。
| 22 | **SVG 优化压缩** ✅ | svgo 去冗余属性/合并路径/精度裁剪，显示压缩前后字节数 | `views/media/SvgOptimizeView.vue`<br>`locales/pages/media/svgOptimize.ts` | 纯前端 | `CodeEditor`、`utils/treemap.ts`（体积占比） | npm **`svgo`** | S |
| 23 | **HTML → Markdown** ✅ | 粘贴/拖入 HTML → Markdown（表格、代码块、图片、嵌套列表规则） | `views/dataformat/HtmlToMdView.vue`<br>`locales/pages/dataformat/htmlToMd.ts` | 纯前端 | `CodeEditor`、跳转 `MarkdownEditorView` | npm **`turndown`** + **`turndown-plugin-gfm`** | S |
| 24 | **Markdown 目录（TOC）生成器** ✅ | 按标题层级生成锚点目录，可调深度/有序/是否含锚点链接 | `views/dataformat/MdTocView.vue`<br>`locales/pages/dataformat/mdToc.ts` | 纯前端 | `CodeEditor` | 无 | S |
| 25 | **媒体查询断点生成器** ✅ | 选断点方案（Tailwind/Bootstrap/自定义）→ 生成 `@media` 片段与断点变量表 | `views/dataformat/MediaQueryView.vue`<br>`locales/pages/dataformat/mediaQuery.ts` | 纯前端 | `CodeEditor` | 无 | S |
| 26 | **Bundle 体积分析器** | 拖入 `dist/` 或 vite/webpack `stats.json` → 模块树图 + 体积排序 + 占比 | `views/files/BundleAnalyzerView.vue`<br>`locales/pages/files/bundleAnalyzer.ts` | `Yuandl.Services/FileSystem/BundleStatsService.cs`（读目录并聚合大小）；`Bridge/files/NativeBridge.BundleStats.cs` | `utils/treemap.ts`、`hostApi.file.pickFolder` | `System.IO` | M | ✅

### 3.2 工程化 / 配置（6 项）

| # | 工具 | 具体功能 | 前端文件 | 宿主文件 | 复用 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 27 | **GitHub Actions workflow 生成器** ✅ | 模板（Node / .NET / Docker / 部署到服务器）→ 表单编辑 job/step/缓存矩阵 → 输出 YAML | `views/utility/GhActionsView.vue`<br>`locales/pages/utility/ghActions.ts`<br>`utils/ghActionsTemplates.ts` | 纯前端 | `CodeEditor`、`file` 域保存 | 无 | M |
| 28 | **Kubernetes YAML 生成器** ✅ | Deployment / Service / Ingress / ConfigMap 表单 → 多文档 YAML；基础规则校验（端口、selector 匹配） | `views/utility/K8sYamlView.vue`<br>`locales/pages/utility/k8sYaml.ts` | 纯前端 | `CodeEditor` | 无 | M |
| 29 | **SSH config 生成器** ✅ | Host 别名、跳板机、端口转发、密钥路径 → 生成 `~/.ssh/config`；可写入本地 | `views/network/SshConfigView.vue`<br>`locales/pages/network/sshConfig.ts` | `file` 域写盘；连线测试复用 `Services/Remote/SshSessionService.cs` | `SshView`（连通性测试） | SSH.NET（已在 Services） | S |
| 30 | **Git 命令构建器** ✅ | 选场景（rebase/stash/cherry-pick/reflog/reset/revert）→ 生成命令 + 危险操作红字警告 | `views/utility/GitCommandView.vue`<br>`locales/pages/utility/gitCommand.ts` | 纯前端 | `GitCheatView` 的数据表 | 无 | S |
| 31 | **Prettier / ESLint 配置生成器** ✅ | 按技术栈勾选 → `.prettierrc` / `eslint.config.js`（flat config） | `views/utility/LintConfigView.vue`<br>`locales/pages/utility/lintConfig.ts` | 纯前端 | `CodeEditor`、`file` 域保存 | 无 | S |
| 32 | **依赖许可证清单** | 扫 `node_modules` / `packages.lock.json` 的 LICENSE → 分组统计、GPL/AGPL 风险标识、导出 CSV | `views/files/LicenseListView.vue`<br>`locales/pages/files/licenseList.ts` | `Yuandl.Services/FileSystem/DependencyLicenseService.cs`；`Bridge/files/NativeBridge.LicenseList.cs` | `hostApi.file`、虚拟滚动表格 | `System.IO`、`System.Text.Json` | M | ✅

### 3.3 数据 / 协议（4 项）

| # | 工具 | 具体功能 | 前端文件 | 宿主文件 | 复用 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 33 | **TOML / INI 格式化与互转** ✅ | TOML ↔ JSON ↔ INI，格式化与注释保留策略 | `views/dataformat/TomlView.vue`<br>`locales/pages/dataformat/toml.ts` | 纯前端 | `CodeEditor`、`utils/jsonYaml.ts`（同族交互） | npm **`smol-toml`**、**`ini`** | S |
| 34 | **Excel ↔ JSON / CSV** ✅ | 读多 sheet、选表头行、类型推断 → JSON；导出 xlsx | `views/converters/ExcelView.vue`<br>`locales/pages/converters/excel.ts` | 纯前端（按需动态 import） | `CodeEditor`、`file` 域落盘 | npm **`xlsx`**（SheetJS） | M |
| 35 | **SQL IN / 参数化生成器** ✅ | 一列值 → `IN (...)`、`('a','b')`、`:p1,:p2`、MyBatis `<foreach>` | `views/database/SqlInView.vue`<br>`locales/pages/database/sqlIn.ts` | 纯前端 | `CodeEditor` | 无 | S |
| 36 | **RSA / ECDSA 签名验证** | 生成密钥对、签名、验签；支持 PEM / JWK | `views/encoding/SignatureView.vue`<br>`locales/pages/encoding/signature.ts` | `Yuandl.Services/Crypto/SignatureService.cs`；`Bridge/encoding/NativeBridge.Signature.cs` | `CryptoToolboxView`（同族交互） | `System.Security.Cryptography`（框架自带） | M | ✅

### 3.4 系统（2 项）

| # | 工具 | 具体功能 | 前端文件 | 宿主文件 | 复用 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 37 | **计划任务管理** | 列出 Task Scheduler 任务、启用/停用、立即运行、删除；需提权 | `views/system/TaskSchedulerView.vue`<br>`locales/pages/system/taskScheduler.ts` | `Yuandl.Services/System/TaskSchedulerService.cs`；`Bridge/system/NativeBridge.TaskScheduler.cs` | `Platform/Interop/ElevationHelper.cs`、`WinServicesView`（交互参考） | `schtasks.exe` 子进程（或 `taskschd.dll` COM） | M | ✅（宿主已有 COM 实现，新页面复用 TaskList/TaskAction）
| 38 | **文件占用解锁** | 定位占用某文件的进程（Restart Manager）→ 列出句柄 → 提示或结束进程 | `views/files/FileLockView.vue`<br>`locales/pages/files/fileLock.ts` | `Yuandl.Services/FileSystem/FileLockService.cs`；`Platform/Interop/RestartManagerInterop.cs`；`Bridge/files/NativeBridge.FileLock.cs` | `ProcessView`（进程详情跳转） | Win32 **`rstrtmgr.dll`**（`RmStartSession/RmRegisterResources/RmGetList`） | M | ✅

### 3.5 第三个批次补 1 个 AI 工具

| # | 工具 | 具体功能 | 前端文件 | 宿主文件 | 复杂度 |
| --- | --- | --- | --- | --- | --- |
| 39 | **AI 代码解释 / 注释生成** ✅ | 贴代码 → 逐段中文解释、复杂度与风险提示、按项目规范生成中文注释 | `views/ai/AiExplainView.vue`、`locales/pages/ai/aiExplain.ts` | 复用 §5 的 `AiToolService` | M |

### 3.6 第三批增补（已确认 5 项）

| # | 工具 | 具体功能 | 前端文件 | 宿主文件 | 复用 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 40 | **JWT 签发器** ✅ | 选算法（HS256/384/512、RS/ES）、填 header/payload/claims → 生成 Token；支持 `exp/kid`；一键送到验签页 | `views/encoding/JwtIssueView.vue`<br>`locales/pages/encoding/jwtIssue.ts` | HS* 走纯前端 `utils/jwt.ts`；RS/ES 用 `Yuandl.Services/Crypto/JwtSignService.cs` + `Bridge/encoding/NativeBridge.JwtSign.cs` | `JwtVerifyView`（互跳） | `System.Security.Cryptography`（自实现 HS/RS/ES 签名，不引额外包） | S |
| 41 | **SQL → ER 图（Mermaid 导出）** ✅ | 粘贴建表语句 → 解析表/字段/主外键 → 生成 `erDiagram` → 预览并导出 SVG/PNG | `views/database/SqlErView.vue`<br>`locales/pages/database/sqlEr.ts`<br>`utils/sqlToEr.ts` | 纯前端（可选：从 `DbBrowse` 拉真实表结构） | `CodeEditor`、`DbBrowseView` | npm **`mermaid`**（动态 import） | M |
| 42 | **.NET / Node 运行时版本管理器** ✅ | 列出已安装 .NET SDK/运行时与 Node 版本及路径；生成本仓库用 `global.json` / `.nvmrc`；检查 PATH 冲突 | `views/system/RuntimesView.vue`<br>`locales/pages/system/runtimes.ts` | `Yuandl.Services/System/RuntimeInfoService.cs`；`Bridge/system/NativeBridge.Runtimes.cs` | `Services/Helpers/ProcessHelper.cs`（`dotnet --list-sdks` / `node -v`）、注册表读取 | 子进程 + `Microsoft.Win32.Registry` | M |
| 43 | **GIF 拆帧 / 合成** ✅ | GIF → 按区间导出 PNG 帧；多张图 → 合成 GIF（延时/循环/缩放） | `views/media/GifFramesView.vue`<br>`locales/pages/media/gifFrames.ts` | 复用 `Yuandl.Services/Gif/`（`AnimatedGifCreator`、`GifHelper`、`GifFrame`）；`Bridge/media/NativeBridge.GifFrames.cs` | 现有 GIF 服务、`file` 域落盘 | `System.Drawing.Common`（已有） | M |
| 44 | **Redis 调试客户端** ✅ | 连接（主机/密码/DB）、`SCAN` 键列表、GET/SET/TTL/DEL、命令台、JSON 美化 | `views/database/RedisView.vue`<br>`locales/pages/database/redis.ts` | `Yuandl.Services/Network/RedisClientService.cs`；`Bridge/network/NativeBridge.Redis.cs` | `DbBrowseView`（交互参考）、`CodeEditor` | NuGet **`StackExchange.Redis`**（加到 `Yuandl.Services`） | L |

### 3.7 第四批增补（已确认 7 项，聚焦全栈开发痛点）

| # | 工具 | 解决什么实际问题 | 前端文件 | 宿主文件 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- |
| 45 | **Markdown → Word（docx）** ✅ | 接口文档/设计稿要交 Word，手抄一遍格式全丢 | `views/dataformat/MdToDocxView.vue`<br>`locales/pages/dataformat/mdToDocx.ts` | 纯前端（`docx` 动态 import + `file` 域保存） | npm **`docx`** | M |
| 46 | **文件时间戳批量修改** ✅ | 造测试数据、复现「按修改时间排序」类 bug 时改时间很麻烦 | `views/files/FileTimeView.vue`<br>`locales/pages/files/fileTime.ts` | `Yuandl.Services/FileSystem/FileTimeService.cs`；`Bridge/files/NativeBridge.FileTime.cs` | `System.IO`（`File.SetCreationTimeUtc` 等） | S |
| 47 | **AI 提示词模板库** ✅ | 每次用 AI 都重写提示词，团队之间无法复用 | `views/ai/AiPromptLibraryView.vue`<br>`locales/pages/ai/aiPromptLibrary.ts` | 复用 `data` 域（本地表 `ai_prompt`） | 无（走现有 `data` 接口） | S |
| 48 | **API 密钥保险箱** ✅ | AK/SK、Token 散落在记事本/聊天记录里，明文风险 | `views/utility/VaultView.vue`<br>`locales/pages/utility/vault.ts` | `Yuandl.Services/Security/SecretVaultService.cs`；`Bridge/utility/NativeBridge.Vault.cs` | `ProtectedData`（DPAPI，框架自带） | M |
| 49 | **窗口探测器（Spy++ 简版）** ✅ | 做桌面端/自动化时拿不到窗口句柄、类名、控件层级 | `views/system/WindowSpyView.vue`<br>`locales/pages/system/windowSpy.ts` | `Yuandl.Services/System/WindowInspectService.cs`；`Bridge/system/NativeBridge.WindowSpy.cs`；P/Invoke 扩展 `Platform/Windows/Win32Api.cs` | Win32（`EnumChildWindows` / `GetClassName` / `GetWindowRect`） | M |
| 50 | **Git 仓库体检** ✅ | 仓库越用越大、克隆越来越慢，不知道是谁塞了大文件 | `views/files/GitHealthView.vue`<br>`locales/pages/files/gitHealth.ts` | `Yuandl.Services/FileSystem/GitHealthService.cs`（只读解析 `.git`）；`Bridge/files/NativeBridge.GitHealth.cs` | `System.IO` + 现有 `.git` 结构解析 | M |
| 51 | **进程句柄查看** ✅ | 端口/文件被占用却定位不到具体进程与句柄 | `views/system/HandleViewerView.vue`<br>`locales/pages/system/handleViewer.ts` | `Yuandl.Services/System/HandleInspectService.cs`；`Platform/Interop/NtHandleInterop.cs`；`Bridge/system/NativeBridge.Handles.cs` | `ntdll.dll`（`NtQuerySystemInformation`）+ 提权分支 | L |

> 与已规划的 **#38 文件占用解锁** 合并实现：同一套句柄枚举能力，入口分别从「文件」和「进程」两侧进入，避免两套 P/Invoke。

### 3.8 第五批增补（已确认 5 项，全栈联调与协作）

| # | 工具 | 解决什么实际问题 | 前端文件 | 宿主文件 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- |
| 52 | **依赖树与锁文件审计** ✅ | "这个包是谁引入的、为什么装了两个版本"——前端依赖冲突排查 | `views/files/DepTreeView.vue`<br>`locales/pages/files/depTree.ts` | `Yuandl.Services/FileSystem/DependencyTreeService.cs`（解析 lock）；`Bridge/files/NativeBridge.DepTree.cs` | `System.Text.Json` / 行式 YAML 解析 | M |
| 53 | **OpenAPI → TS / axios 客户端** ✅ | 后端给 swagger，前端手写接口类型和请求函数 | `views/converters/OpenApiClientView.vue`<br>`locales/pages/converters/openApiClient.ts`<br>`utils/openApiClient.ts` | 纯前端 | 无（复用 `utils/openApi.ts` 解析） | M |
| 54 | **敏感信息扫描** ✅ | 代码/配置里混进 AK、密码、私钥，提交前没人发现 | `views/files/SecretScanView.vue`<br>`locales/pages/files/secretScan.ts`<br>`utils/secretRules.ts` | `Yuandl.Services/FileSystem/SecretScanService.cs`（扫目录 + 规则匹配/熵检测）；`Bridge/files/NativeBridge.SecretScan.cs` | `System.IO` + 正则（自带） | M |
| 55 | **日志时间线对齐** ✅ | 前端/后端/网关三份日志时间对不上，问题串不起来 | `views/files/LogTimelineView.vue`<br>`locales/pages/files/logTimeline.ts` | `Yuandl.Services/FileSystem/LogTimelineService.cs`（多文件按时间归并、traceId 提取）；`Bridge/files/NativeBridge.LogTimeline.cs` | `System.IO` + 流式读取（大文件） | M |
| 56 | **JSON Schema → Element Plus 表单配置** ✅ | 后端给 schema，Vue 表单要一项项手写 | `views/converters/SchemaFormView.vue`<br>`locales/pages/converters/schemaForm.ts`<br>`utils/schemaToForm.ts` | 纯前端（输出可编辑 JSON 配置 + 预览） | 无（复用 `utils/jsonSchema.ts`） | M |

### 3.9 第六批增补（已确认 4 项，前端工程化）

| # | 工具 | 具体功能 | 前端文件 | 宿主文件 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- |
| 57 | **CSS 单位换算** ✅ | 设计稿 px ↔ rem / em / vw / vh / % / pt；支持根字号、设计稿宽度、缩放比例联动换算，输出整表 | `views/converters/CssUnitsView.vue`<br>`locales/pages/converters/cssUnits.ts`<br>`utils/cssUnits.ts` | 纯前端 | 无 | S |
| 58 | **阴影 / 边框生成器** ✅ | 可视化调 `box-shadow`（多层、内阴影）、`border-radius`（八值/圆形胶囊）、`outline`，实时预览 + 复制 CSS | `views/dataformat/BoxShadowView.vue`<br>`locales/pages/dataformat/boxShadow.ts` | 纯前端 | 无 | S |
| 59 | **SVG 精灵图（sprite）生成** ✅ | 批量拖入 SVG → 去重合并为 symbol sprite（`<symbol>` + `<use>`），可裁剪 `fill` 继承、输出 Vue 组件或 HTML 片段 | `views/media/SvgSpriteView.vue`<br>`locales/pages/media/svgSprite.ts`<br>`utils/svgSprite.ts` | 纯前端 + `file` 域落盘 | 无（自写解析，不引 svg-sprite） | M |
| 60 | **Vite 项目一键搭建器** ✅ | 向导式：模板（Vue/React）→ TS/JS → CSS/SCSS/Less → `<script setup>` 语法糖 → 勾选 Element Plus / Pinia / Router / Axios / ESLint+Prettier / Vitest → 包管理器（npm/pnpm/yarn）→ 目录名 → 是否 `git init`、是否自动安装依赖、是否生成 `.env`/`.gitignore`/`.editorconfig` → 执行并实时显示日志 | `views/utility/ViteScaffoldView.vue`<br>`locales/pages/utility/viteScaffold.ts` | `Yuandl.Services/System/ViteScaffoldService.cs`；`Bridge/system/NativeBridge.ViteScaffold.cs` | `ProcessHelper`（`npm create vite` / 追加依赖 / `install`）+ `IBridgeEventPublisher`（实时日志）+ 需本机 Node（复用 #42 检测） | L |

> **#59 说明**：你的消息里「SVG 精灵图」写了两遍，这里只登记一次。
> **#60 与现有页面重叠**：`ScaffoldView`（脚手架文件生成）目前只做 `.gitignore` / `.env`，建议把它并入本工具的「配置文件」步骤，避免两个入口做同一件事。
> **执行安全**：只在**空目录或新建目录**下执行；失败时回滚删除本次创建的目录；已存在 `package.json` 的目录直接拒绝。
>
> **#60 实现差异（P8 落地回填）**：不跑交互式 `npm create vite` —— 它只能表达「框架 + 是否 TS」，CSS 预处理器 / `<script setup>` / 插件注册一个都接不住，跑完还得把生成物再改一遍。改为**直接写等价骨架**（`Yuandl.Services/System/ViteScaffoldTemplates.cs`，对齐 create-vite 的 `vue-ts` / `react-ts`），包管理器只负责 `install`。真跑验证：生成的 vue-ts 工程能 `vue-tsc --noEmit` + `vite build` + `vitest run` 全通过。
>
> **#60 pnpm 修复（2026-10-29）**：pnpm 11+ 默认 `strictDepBuilds` 开启，依赖里只要有未放行的 install 脚本就以 `ERR_PNPM_IGNORED_BUILDS` 退出 —— 此时依赖其实已装好，向导却只能回滚。选 pnpm 时额外落 `pnpm-workspace.yaml`（`allowBuilds: esbuild / '@parcel/watcher'` + `strictDepBuilds: false`；v11 起 `package.json` 的 `pnpm.onlyBuiltDependencies` 已不再被读取）。同时包管理器探测在 PATH 之外补查 `%APPDATA%\npm` 与 `%LOCALAPPDATA%\pnpm`（从快捷方式/启动器拉起时 PATH 常缺这两处，用户明明装了 pnpm 却显示不可选）。

### 3.10 第七批增补（已确认 2 项，前端工程配置）

| # | 工具 | 具体功能 | 前端文件 | 宿主文件 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- |
| 61 | **Vite 配置生成器** ✅ | 勾选式生成 `vite.config.ts`：`resolve.alias`（`@` → src）、dev proxy（多条规则表）、`build.target`、`manualChunks` 分包（vue / element-plus / vendor）、sourcemap、`envPrefix`、`server.port/host`、常用插件（`@vitejs/plugin-vue-jsx`、`unplugin-auto-import`、`unplugin-vue-components` 的 ElementPlusResolver）；输出可编辑 TS 并一键保存 | `views/utility/ViteConfigView.vue`<br>`locales/pages/utility/viteConfig.ts`<br>`utils/viteConfigTemplate.ts` | 纯前端（保存走 `file` 域 `PickSave` / `WriteText`） | 无 | M |
| 62 | **环境配置生成器** ✅ | 按环境（development / staging / production）生成 `.env.*`；校验必须 `VITE_` 前缀（避免变量注入不进前端）；同步生成 `src/env.d.ts`（`ImportMetaEnv` 类型声明）与 `vite define` 片段；支持从一份主配置勾选同步到各环境 | `views/utility/EnvConfigView.vue`<br>`locales/pages/utility/envConfig.ts`<br>`utils/envConfigTemplate.ts` | 纯前端（保存走 `file` 域） | 无 | S |

> 与 #60「Vite 一键搭建器」的分工：搭建器负责**从零建项目**，本批两个工具负责**已有项目的配置补全/规范化**，三者共享同一份模板常量，避免生成结果不一致。

### 3.11 第八批增补（已确认 9 项，现有页能力扩展 —— 不新增路由，全部在已有页面内做）

> 定位：不新建页面，给现有 138 页中「已有骨架但能力缺一块」的页面补齐。路由与菜单总表不变，改的是现有页面的能力。
> 评估过程中排除的候选（与现有页完全重复，不再立项）：端口占用速查（`PortManager` 已含一键释放）、WebSocket 调试（`WsDebug`）、网络连通性（`Ping`/`PortScan`/`SocketDebug`）、环境变量编辑（`EnvVars` 已带 PATH 体检）、自启动管理（`WinStartup`）、文件编码转换（`EncodingFix`/`EncodingDetect`）、哈希/重复文件（`HashGenerator`/`HashList`/`DuplicateFiles`）、SQL 格式化/方言/连接串（`SqlFormat`/`SqlDialect`/`ConnString`）、JSON→类型（`JsonToCode` 已含 7 语言 + SQL 转 SqlSugar 实体）、图片转 Base64（`Base64Image`）、录屏 GIF（`GifRecorder`）、代码截图（`CodeShot`）、截图钉桌面（`ScreenCut` 已覆盖）、SQLite 文件浏览（数据库管理已覆盖）、Cron 解析（`CronParser`）、Unicode 查找（`CharCode`）、OCR 取字（曾用 PaddleOCRSharp，已明确裁掉不再恢复）。

| # | 扩展点 | 增加什么能力 | 前端文件（改现有） | 宿主文件（改现有/新增） | 复用 | 依赖 | 复杂度 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 63 | **Mock Server 转发改写模式** ⏸ 评审稿已出（`docs/MOCK_FORWARD_SECURITY_REVIEW.md`，待用户拍板 3 项） | 现有规则只支持「本机假接口」；新增「**转发真实后端**」规则类型：命中后转发到真实后端并返回真实响应，可选窥视（记录请求/响应快照）与改写（替换请求头/体、响应头/体）——从造数据升级为联调中间人。🔴 仅绑 127.0.0.1，改写规则默认关闭需显式开启 | `views/network/MockServerView.vue`（规则表单加类型与转发字段、快照查看抽屉）<br>`locales/pages/network/mockServer.ts` | `Bridge/network/NativeBridge.MockServer.cs`；`Yuandl.Services` 内 Mock 服务改为 `HttpClient` 转发 + `IBridgeEventPublisher` 推快照 | 现有规则 CRUD/日志轮询/导入导出、`ApiHttpEngine`（发转发请求） | 无 | L |
| 64 | **API 客户端 cURL 导入与历史回放** ✅ | 粘贴 cURL 一键转成本页请求模型（复用 #15 的 `curlParser.ts`，**不写第二套解析器**）；当前请求可导出为 cURL；请求历史条目一键回放 | `views/network/ApiClientView.vue`（导入对话框 + 历史列表加回放按钮）<br>`utils/curlParser.ts`（#15 前置） | 无（纯前端组装请求模型） | 现有集合/页签/请求模型、#15 解析器 | 无 | S |
| 65 | **PATH 体检一键修复** ✅ | `EnvVars` 体检已能检出重复项与失效路径；补「一键修复」：清理失效项、去重保序，修复前**先备份当前 PATH 到剪贴板/文件**，需提权确认 | `views/system/EnvVarsView.vue`（体检结果加修复按钮 + 二次确认）<br>`locales/pages/system/envVars.ts` | `Bridge/system/NativeBridge.EnvVariable.cs` 加 `RepairPath` 方法 | 现有体检检测逻辑（`pathDuplicated` 等词条） | 注册表（提权走 `ElevationHelper`） | S |
| 66 | **进程列表补启动时间 / 父进程列** ✅ | `ProcessView` 现有命令行（`ProcessCommandLine.Read`）；补**启动时间、父进程 PID/名称**两列——排查「谁拉起了这个进程」「哪个是僵尸壳」必需（上周 DLL 占用/僵尸进程排查实际用到）。列默认隐藏，右键表头勾选开启 | `views/system/ProcessView.vue`（列 + 详情抽屉）<br>`locales/pages/system/process.ts` | `Bridge/common/NativeBridge.cs` 的 `ListProcesses` 补字段 | 现有进程枚举、`ProcessCommandLine` | `Process.GetProcesses()`（框架自带） | S |
| 67 | **端口管理按进程聚合** ✅ | 新增视图维度：按进程分组列出其占用的所有端口（现在是按端口列表）；行内跳转 `ProcessView` 定位进程 | `views/network/PortManagerView.vue`（分组视图切换 + 跳转）<br>`locales/pages/network/portManager.ts` | `Bridge/network/NativeBridge.PortManager.cs` 返回结构补进程侧聚合（前端也可自聚合，优先前端） | 现有 `PortManagerService` 数据、`PortInfoDto` | 无 | S |
| 68 | **编码修复补换行符统一** ✅ | `EncodingFix` 现只管字符编码；补 **CRLF / LF / CR 检测与批量统一**（可选保留原文混排报告），与转码同一流水线一次完成 | `views/encoding/EncodingFixView.vue`（检测结果区加换行符卡片）<br>`locales/pages/encoding/encodingFix.ts` | 宿主批量转码服务同流程补换行处理 | 现有批量转码 + 干跑预览链路 | `System.IO` | S |
| 69 | **hosts 方案分组切换** ✅（data 域 `HostsProfile_Info` 表，DDL：`docs/sql/2026-10-29-hosts-profile.sql`） | `HostsEditor` 已能编辑；补「方案」概念：dev / prod 多套 hosts 分组保存，一键切换（切换 = 原子重写 hosts 文件 + 刷新 DNS 缓存），需提权 | `views/network/HostsEditorView.vue`（方案下拉 + 保存当前为方案）<br>`locales/pages/network/hostsEditor.ts` | `Bridge/network/NativeBridge.Hosts.cs` 加方案存取与切换方法 | 现有 hosts 读写与提权逻辑、`data` 域存方案 | 无 | S |
| 70 | **自启动补计划任务登录触发聚合** ✅ | `WinStartup` 现覆盖 Run 键/启动文件夹；把 `WinServices` 已落地的计划任务 COM 枚举中**触发器含 Logon 的任务**聚合进来（只读 + 跳转「服务与计划任务」页操作，不重复造启停） | `views/system/WinStartupView.vue`（新增「计划任务」分组，只读列表）<br>`locales/pages/system/winStartup.ts` | 复用 `Bridge/system/NativeBridge.Services.cs` 的 `TaskList`（COM 枚举 + `Triggers` 字段） | 计划任务 COM 枚举、跳转 `WinServicesView` | 无 | S |
| 71 | **证书到期巡检** ✅ | `Certificate` 页加「巡检」标签：① 扫本机证书存储（CurrentUser/LocalMachine）按剩余天数排序；② 输入域名列表远程取证书（`SslStream` 握手）列到期时间；可设告警阈值（默认 30 天） | `views/encoding/CertificateView.vue`（新 Tab）<br>`locales/pages/encoding/certificate.ts` | `Yuandl.Services/Crypto/CertificateInspectService.cs`（新）；`Bridge/encoding/NativeBridge.Certificate.cs` | 现有证书页交互、`X509Store`（框架自带） | 无 | M |

> 第八批排序建议（按近期实际踩坑频率）：**65 PATH 修复 → 66 进程列 → 63 Mock 转发 → 64 cURL 导入 → 69 hosts 方案 → 68 换行符 → 67 端口聚合 → 70 自启动聚合 → 71 证书巡检**。

---


## 4. 路由与菜单总表

| 工具 | 路由 | 菜单分组 |
| --- | --- | --- |
| 文件批量重命名 ✅ | `/management/batch-rename` | files |
| Windows 事件日志查看器 ✅ | `/management/event-log` | system |
| API Mock 数据生成 | `/debugging/mock-data` | network |
| 剪贴板智能识别 ✅ | `/utility/smart-paste` | utility |
| Docker Compose 片段生成 ✅ | `/utility/docker-compose` | utility |
| .gitignore / .editorconfig 生成器 ✅ | `/utility/dev-config-gen` | utility |
| Nginx / Caddy 配置生成与校验 ✅ | `/utility/web-server-config` | utility |
| 语义化版本 semver | `/utility/semver` | utility |
| Base32 / Base58 / Base85 ✅ | `/encoding/base-family` | encoding |
| 十六进制查看器 ✅ | `/management/hex-viewer` | files |
| cURL ↔ 代码互转 ✅ | `/debugging/curl-convert` | network |
| Tailwind ↔ CSS ✅ | `/converters/tailwind` | converters |
| CSS Grid / Flexbox 生成器 ✅ | `/dataformat/css-layout` | dataformat |
| 贝塞尔缓动编辑器 ✅ | `/dataformat/easing` | dataformat |
| WCAG 无障碍配色检查 ✅ | `/utility/a11y-color` | utility |
| 响应式图片 srcset ✅ | `/mediaing/srcset` | media |
| favicon / PWA 图标 ✅ | `/mediaing/favicon` | media |
| SVG 优化压缩 ✅ | `/mediaing/svg-optimize` | media |
| HTML → Markdown ✅ | `/dataformat/html-to-md` | dataformat |
| Markdown TOC 生成器 ✅ | `/dataformat/md-toc` | dataformat |
| 媒体查询断点生成器 ✅ | `/dataformat/media-query` | dataformat |
| Bundle 体积分析器 ✅ | `/management/bundle-analyzer` | files |
| GitHub Actions 生成器 ✅ | `/utility/gh-actions` | utility |
| Kubernetes YAML 生成器 ✅ | `/utility/k8s-yaml` | utility |
| SSH config 生成器 ✅ | `/debugging/ssh-config` | network |
| Git 命令构建器 ✅ | `/utility/git-command` | utility |
| Prettier / ESLint 配置生成器 ✅ | `/utility/lint-config` | utility |
| 依赖许可证清单 ✅ | `/management/licenses` | files |
| TOML / INI ✅ | `/dataformat/toml` | dataformat |
| Excel ↔ JSON / CSV ✅ | `/converters/excel` | converters |
| SQL IN / 参数化生成器 ✅ | `/debugging/sql-in` | database |
| RSA / ECDSA 签名验证 ✅ | `/encoding/signature` | encoding |
| 计划任务管理 ✅ | `/management/task-scheduler` | system |
| 文件占用解锁 ✅ | `/management/file-lock` | files |
| AI 代码审查 ✅ | `/ai/code-review` | ai |
| AI 报错诊断 ✅ | `/ai/diagnose` | ai |
| AI SQL 优化 ✅ | `/ai/sql-optimize` | ai |
| AI 正则生成 ✅ | `/ai/regex` | ai |
| AI 代码解释 ✅ | `/ai/explain` | ai |
| JWT 签发器 ✅ | `/encoding/jwt-issue` | encoding |
| SQL → ER 图（Mermaid 导出） ✅ | `/debugging/sql-er` | database |
| .NET / Node 运行时版本管理器 ✅ | `/management/runtimes` | system |
| GIF 拆帧 / 合成 ✅ | `/mediaing/gif-frames` | media |
| Redis 调试客户端 ✅ | `/debugging/redis` | database |
| Markdown → Word（docx） ✅ | `/dataformat/md-to-docx` | dataformat |
| 文件时间戳批量修改 ✅ | `/management/file-time` | files |
| AI 提示词模板库 ✅ | `/ai/prompts` | ai |
| API 密钥保险箱 ✅ | `/utility/vault` | utility |
| 窗口探测器（Spy++ 简版） ✅ | `/management/window-spy` | system |
| Git 仓库体检 ✅ | `/management/git-health` | files |
| 进程句柄查看 ✅ | `/management/handles` | system |
| 依赖树与锁文件审计 ✅ | `/management/dep-tree` | files |
| OpenAPI → TS / axios 客户端 ✅ | `/converters/openapi-client` | converters |
| 敏感信息扫描 ✅ | `/management/secret-scan` | files |
| 日志时间线对齐 ✅ | `/management/log-timeline` | files |
| JSON Schema → Element Plus 表单配置 ✅ | `/converters/schema-form` | converters |
| CSS 单位换算 ✅ | `/converters/css-units` | converters |
| 阴影 / 边框生成器 ✅ | `/dataformat/box-shadow` | dataformat |
| SVG 精灵图（sprite）生成 ✅ | `/mediaing/svg-sprite` | media |
| Vite 项目一键搭建器 ✅ | `/utility/vite-scaffold` | utility |
| Vite 配置生成器 ✅ | `/utility/vite-config` | utility |
| 环境配置生成器 ✅ | `/utility/env-config` | utility |

---

## 5. AI 工具共用骨架（5 个工具只换提示词与输入面板）

### 5.1 宿主侧

| 文件 | 职责 |
| --- | --- |
| `Yuandl.Services/Ai/AiToolService.cs`（新建） | 统一入口：`CompleteAsync` / `StreamAsync` / `Cancel`；提示词模板管理；用量与耗时统计 |
| `Yuandl.Services/Ai/AiToolPrompts.cs` | 5 个工具的系统提示词与输出格式约束（JSON 输出用于结构化渲染） |
| `Yuandl.Services/Chat/ChatAiClient.cs`（复用） | 现有 HTTP 调用与多平台适配，不重复实现 |
| `Yuandl.Services/Chat/AiProviderRegistry.cs`（复用） | 平台/模型清单与 Key 来源 |
| `Yuandl.DevTools/Bridge/ai/NativeBridge.Ai.cs`（新建目录） | 桥接 partial：`AiStart` / `AiCancel`；流式增量走 `IBridgeEventPublisher` |
| `Yuandl.Common/Bridge/HostMessageNames.cs`（扩展） | 新增 `AiStream = "ai.stream"`、`AiDone = "ai.done"`、`AiFailed = "ai.failed"` |

**错误码（宿主只回 code + messageKey）**：`ai.notConfigured` / `ai.rateLimited` / `ai.contentTooLong` / `ai.canceled` / `ai.upstreamError`。

**安全**：Key 只从设置页读取；日志只记「模型、耗时、token 估算」，绝不落 Key 与用户全文。

### 5.2 前端侧

| 文件 | 职责 |
| --- | --- |
| `components/ai/AiPanel.vue` | 公共外壳：模型选择、温度、提示词模板、流式输出区、复制/停止/重试 |
| `composables/useAiTask.ts` | 发起/订阅/取消/错误降级（统一 `formatHostError`）；组件卸载时自动取消 |
| `utils/aiFormatters.ts` | 把模型返回的 JSON 转成结构化视图（问题列表、补丁块、用例表） |
| `views/ai/AiCodeReviewView.vue` 等 5 个页面 | 各自输入面板 + 结果渲染 |

### 5.3 5 个 AI 工具差异

| 工具 | 输入 | 输出形态 |
| --- | --- | --- |
| AI 代码审查 | 粘贴 diff / 选本地文件 | 按严重级别分组的问题列表 + 可直接复制的补丁块；**不直接改文件** |
| AI 报错诊断 | 异常栈 + 可选代码/日志 | 根因候选（按概率）+ 验证步骤 + 修复示例；支持多轮追问 |
| AI SQL 优化 | SQL + 表结构（可从 `DbBrowse` 取） | 问题清单 + 重写 SQL + 索引建议 + 风险提示 |
| AI 正则生成 | 自然语言需求 | 正则 + 用例表（应匹配/不应匹配）+ 逐段解释；「立即测试」送 `RegexMatchView` |
| AI 代码解释 | 代码片段 | 逐段解释 + 复杂度/风险 + 符合项目规范的中文注释 |

---

## 6. 宿主新增服务索引（按分层放置）

| 服务类 | 项目 | 依赖 |
| --- | --- | --- |
| `FileSystem/BatchRenameService.cs` | Yuandl.Services | `System.IO` |
| `FileSystem/HexFileService.cs` | Yuandl.Services | `System.IO`（分块读） |
| `FileSystem/BundleStatsService.cs` | Yuandl.Services | `System.IO`、`System.Text.Json` |
| `FileSystem/DependencyLicenseService.cs` | Yuandl.Services | `System.IO`、`System.Text.Json` |
| `FileSystem/FileLockService.cs` | Yuandl.Services | Win32 `rstrtmgr.dll`（P/Invoke 放 Platform） |
| `System/EventLogService.cs` | Yuandl.Services | NuGet `System.Diagnostics.EventLog` |
| `System/TaskSchedulerService.cs` | Yuandl.Services | `schtasks.exe` 子进程（或 `taskschd.dll` COM） |
| `Network/WebServerConfigService.cs` | Yuandl.Services | `ProcessHelper`（`nginx -t` / `caddy validate`） |
| `Crypto/SignatureService.cs` | Yuandl.Services | `System.Security.Cryptography` |
| `Crypto/JwtSignService.cs` | Yuandl.Services | `System.Security.Cryptography`（RS/ES 私钥签名） |
| `System/RuntimeInfoService.cs` | Yuandl.Services | 子进程（`dotnet --list-sdks` / `node -v`）+ 注册表 |
| `Network/RedisClientService.cs` | Yuandl.Services | NuGet `StackExchange.Redis` |
| `FileSystem/FileTimeService.cs` | Yuandl.Services | `System.IO`（`SetCreationTimeUtc` 等） |
| `FileSystem/GitHealthService.cs` | Yuandl.Services | `System.IO`（只读解析 `.git`） |
| `Security/SecretVaultService.cs` | Yuandl.Services | `ProtectedData`（DPAPI，框架自带） |
| `System/WindowInspectService.cs` | Yuandl.Services | Win32 窗口枚举（`Platform/Windows/Win32Api`） |
| `System/HandleInspectService.cs` | Yuandl.Services | `ntdll.dll` + 提权分支 |
| `Interop/NtHandleInterop.cs` | Yuandl.Platform | Win32 `ntdll.dll` |
| `FileSystem/DependencyTreeService.cs` | Yuandl.Services | `System.Text.Json`（+ 行式 YAML） |
| `FileSystem/SecretScanService.cs` | Yuandl.Services | `System.IO` + 正则/熵检测 |
| `FileSystem/LogTimelineService.cs` | Yuandl.Services | `System.IO`（流式读取多文件） |
| `System/ViteScaffoldService.cs` | Yuandl.Services | `ProcessHelper` 子进程（npm/pnpm）+ `IBridgeEventPublisher` 实时日志 |
| `Ai/AiToolService.cs` + `Ai/AiToolPrompts.cs` | Yuandl.Services | 复用 `Chat/AiChatClient`（`HttpClient`） |
| `Interop/RestartManagerInterop.cs` | Yuandl.Platform | Win32 `rstrtmgr.dll` |

> 分层红线：以上全部是**无窗口**服务，`Platform` 只放 P/Invoke；不新建 `Services.Desktop` 代码。

---

## 7. 前端新增文件索引

```
src/
├─ views/
│  ├─ ai/            AiCodeReviewView.vue  AiDiagnoseView.vue  AiSqlOptimizeView.vue
│  │                 AiRegexView.vue       AiExplainView.vue
│  ├─ files/         BatchRenameView.vue  HexViewerView.vue  BundleAnalyzerView.vue
│  │                 LicenseListView.vue   FileLockView.vue
│  ├─ system/        EventLogView.vue      TaskSchedulerView.vue
│  ├─ network/       MockDataView.vue      CurlConvertView.vue  SshConfigView.vue
│  ├─ utility/       SmartPasteView.vue    DockerComposeView.vue  DevConfigGenView.vue
│  │                 WebServerConfigView.vue  SemverView.vue      A11yColorView.vue
│  │                 GhActionsView.vue     K8sYamlView.vue      GitCommandView.vue
│  │                 LintConfigView.vue
│  ├─ encoding/      BaseOtherView.vue     SignatureView.vue
│  ├─ media/         SrcsetView.vue        FaviconView.vue       SvgOptimizeView.vue
│  ├─ dataformat/    CssLayoutView.vue     EasingView.vue        HtmlToMdView.vue
│  │                 MdTocView.vue         MediaQueryView.vue    TomlView.vue
│  ├─ converters/    TailwindView.vue      ExcelView.vue
│  └─ database/      SqlInView.vue
├─ locales/pages/<同一域>/<同名小驼峰>.ts      # zh/en 成对
├─ components/ai/    AiPanel.vue
├─ composables/      useAiTask.ts
└─ utils/            baseX.ts  semver.ts  clipboardDetect.ts  curlParser.ts
                      tailwindMap.ts  mockDataGen.ts  composeTemplates.ts
                      devConfigTemplates.ts  ghActionsTemplates.ts  k8sTemplates.ts
                      aiFormatters.ts
```

**复用现有组件**：`CodeEditor`（所有输出区）、`CodecWorkbench`（编解码类）、`PageSkeleton` + `usePageLoading`（首屏）、`RowActionMenu`（列表操作）、`ColorPaletteEditor`（配色类）、`utils/treemap.ts`（体积树图）。

---

## 8. 新增依赖清单

| 类型 | 名称 | 用于 | 落地位置 |
| --- | --- | --- | --- |
| NuGet | `System.Diagnostics.EventLog` | 事件日志查看器 | `Yuandl.Services.csproj` |
| npm | `svgo` | SVG 优化 | `Yuandl.Web/package.json` |
| npm | `turndown` + `turndown-plugin-gfm` | HTML → Markdown | 同上 |
| npm | `smol-toml`、`ini` | TOML / INI | 同上 |
| npm | `xlsx`（SheetJS，按需动态 import） | Excel ↔ JSON/CSV | 同上 |
| npm | `mermaid`（按需动态 import） | SQL → ER 图 | 同上 |
| npm | `docx`（按需动态 import） | Markdown → Word | 同上 |
| NuGet | `StackExchange.Redis` | Redis 调试客户端 | `Yuandl.Services.csproj` |
| Win32 | `ntdll.dll` | 进程句柄枚举 | `Yuandl.Platform/Interop` |
| Win32 | `rstrtmgr.dll` | Restart Manager（文件占用） | `Yuandl.Platform/Interop` |
| Win32 | `taskschd.dll` 或 `schtasks.exe` | 计划任务 | `Yuandl.Services/System` |
| 外部二进制 | `nginx.exe` / `caddy.exe`（可选） | 配置真校验 | 运行时探测，缺失则降级 |

> 新增 npm 包需评估体积：`xlsx` 较大，必须 `await import()` 动态加载，不进入首屏 chunk。

---

## 9. 实施批次

| 批次 | 内容 | 说明 |
| --- | --- | --- |
| **P0** | AI 骨架 + AI 正则生成 + AI 代码审查 | 先把 AI 交互标准（流式/取消/错误码/安全）定死 ✅ 3/3 已完成（`AiToolService` + `NativeBridge.Ai` + `ai.stream/done/failed`、`AiPanel` + `useAiTask` + `aiFormatters`） |
| **P1** | 纯前端、无新依赖的 8 项：贝塞尔、WCAG、TOC、媒体查询、Git 命令、lint 配置、SQL IN、SSH config | 只动 views/locales/menu/router，回归面最小 ✅ 8/8 已完成 |
| **P2** | 纯前端 + 新依赖的 9 项：cURL、Tailwind、布局生成器、HTML→MD、SVGO、TOML/INI、Excel、Actions、K8s | 需评审 npm 体积 ✅ 9/9 已完成（#22 `svgo` 560KB、#23 `turndown`+GFM、#33 `smol-toml`+`ini`、#34 `xlsx` 424KB，均动态 `import()` 不进首屏 chunk） |
| **P3** | 需要宿主服务的 9 项：批量重命名、事件日志、Hex 查看器、Bundle 分析、许可证、签名验签、计划任务、文件占用、Nginx/Caddy | 每个都要新增 Service + Bridge partial ✅ 9/9 已完成（§2.1 批量重命名、§2.2 事件日志、§2.10 Hex 查看器、#26 Bundle 分析、#32 许可证、#36 签名验签、#37 计划任务、#38 文件占用、§2.7 Nginx/Caddy） |
| **P4** | AI 剩余 3 项：报错诊断、SQL 优化、代码解释 | 复用 P0 骨架 ✅ 3/3 已完成（诊断带多轮追问历史；SQL 带 DDL 上下文；解释带注释版代码） |
| **P5** | 第三批增补 5 项：JWT 签发器、SQL→ER 图、运行时版本管理器、GIF 拆帧/合成、Redis 客户端 | JWT/ER/GIF 可先做（无新依赖或复用现有服务），Redis 最后做 ✅ 5/5 已完成（Redis 用 StackExchange.Redis 2.9.32；ER 用 mermaid 11 懒加载） |
| **P6** | 第四批增补 7 项：Markdown→Word、文件时间戳、AI 提示词库、密钥保险箱、窗口探测器、Git 体检、进程句柄 | 句柄查看与「文件占用解锁」合并实现；窗口探测器复用 `Win32Api` ✅ 7/7 已完成（#45 docx 动态 import；#46 干跑预览 + 偏移/绝对双模式；#47 走 data 域 `AiPrompt_Info`（DDL：`docs/sql/2026-10-29-ai-prompt.sql`）；#48 DPAPI 整包加密、明文不进前端；#49 `GW_CHILD` 逐层展开控件树；#50 只读解析 pack idx + 对象头；#51 `NtQuerySystemInformation` + `GetFinalPathNameByHandle`（避开 NtQueryObject 挂死）） |
| **P7** | 第五批增补 5 项：依赖树审计、OpenAPI→TS 客户端、敏感信息扫描、日志时间线、Schema→表单 | 两个纯前端（OpenAPI/Schema）可先做；三个文件扫描类共用一套目录遍历 ✅ 5/5 已完成（#52 npm 直接依赖按提升路径解析；#53 生成物注释与分组名不随界面语言漂；#54 规则 + 熵检测、输出只含掩码；#55 时间戳按「墙上时间 + 自身偏移」构造；#56 校验文案由页面注入 `FormMessages`） |
| **P8** | 第六批增补 4 项：CSS 单位换算、阴影/边框生成器、SVG 精灵图、Vite 一键搭建器 | 前三个纯前端可并批交付；搭建器需先做 Node 检测（#42） ✅ 4/4 已完成（#57 `utils/cssUnits.ts` 归一到 px 再分发；#58 预览与复制同一组 computed；#59 自写轻量解析 + 哈希去重 + 安全拒绝；#60 骨架自写（`ViteScaffoldTemplates`）+ 包管理器只负责 install，真跑验证：生成的 vue-ts 工程能 `vue-tsc` + `vite build` + `vitest` 全通过） |
| **P9** | 第七批增补 2 项：Vite 配置生成器、环境配置生成器 | 与 #60 共用模板常量，建议同批交付 ✅ 2/2 已完成（#61 `utils/viteConfigTemplate.ts` 行数组拼装（模板字符串插值转义必炸），rewrite 正则前缀转义、https 才写 `secure:false`、根前缀不写 rewrite，依赖清单与生成 import 同源；#62 `utils/envConfigTemplate.ts` 主配置 + 各环境覆盖、空串覆盖回退默认值，`env.d.ts` 走接口声明合并不加 export；纯函数 67 断言 + CDP UI 23 断言全绿） |
| **P10** | 第八批增补 9 项（现有页扩展）：PATH 修复、进程列、Mock 转发、cURL 导入、hosts 方案、换行符、端口聚合、自启动聚合、证书巡检 | 不新增路由，回归面 = 被扩展页面本身；65/66/67/69/70 复杂度 S 可先行，63（Mock 转发）单独评审安全边界 ✅ 8/9 已完成（#63 暂缓待安全评审） |
| **P11** | 收尾 5 项（全部纯前端 S/M）：剪贴板智能识别、Docker Compose、.gitignore/.editorconfig、srcset、favicon/PWA 图标 | 全部不依赖宿主新能力 ✅ 5/5 已完成（#2.4 `utils/clipboardDetect.ts` 13 种识别器多候选按分排序、打开工具先复制再跳转；#2.5 `utils/composeTemplates.ts` 端口强制引号 + 命名卷自动声明 + 依赖环检测，MinIO 不给跑不通的 healthcheck；#2.6 `utils/devConfigTemplates.ts` 固定栈序合并 + 归一化去重 + 例外规则 glob 校验；#20 档位不放大小图；#21 `encodeIcoMulti` 多图 ICO 偏移回填 + maskable 留白档。纯函数 44 断言 + CDP UI 31 断言 + 6 截图全绿，8 项门禁 + vue-tsc + build 通过） |

> **当前进度（2026-10-29）**：P0 ✅ 3/3、P1 ✅ 8/8、P2 ✅ 9/9、P3 ✅ 9/9、P4 ✅ 3/3、P5 ✅ 5/5、P6 ✅ 7/7、P7 ✅ 5/5、P8 ✅ 4/4、P9 ✅ 2/2、P10 ✅ 8/9（#63 暂缓）、**P11 ✅ 5/5**（#2.4 剪贴板智能识别、#2.5 Docker Compose、#2.6 .gitignore/.editorconfig、#20 srcset、#21 favicon；顺带回填 #2.9 Base 家族已完成标记）。**除 #63 外全部完成。**
> 明细标记见 §3 对应表格行与 §4 路由表。

每批完成即跑：`dotnet build` + `dotnet test` + 6 个前端门禁。

---

## 10. 风险与对策

| 风险 | 对策 |
| --- | --- |
| 批量改名造成数据损坏 | 强制干跑预览 + 两阶段改名 + 撤销清单 |
| 十六进制查看器大文件 OOM | 宿主 1MB 分块 + 前端虚拟滚动，禁止整文件入内存 |
| Security 事件日志 / 计划任务需提权 | 走 `ElevationHelper`，失败时回明确 `messageKey`，不静默降级 |
| Restart Manager 结束进程误伤 | 默认只展示、结束需二次确认，且排除系统关键进程 |
| AI 输出不可控 | 统一 JSON 输出契约 + 前端结构化渲染 + 失败降级为纯文本 |
| AI 成本/超长上下文 | 输入截断阈值 + token 估算提示 + 可取消 |
| 新增 npm 包影响体积 | 全部按需 `import()`；`vite build` 后核对 chunk 体积 |
| 新增 `ai` 分组破坏门禁 | 同步更新 `check-taxonomy.cjs` 白名单与 `routeTitles` 词条 |

---

## 11. 单项交付清单（DoD）

- [ ] `views/<域>/XxxView.vue` + `locales/pages/<域>/xxx.ts`（zh/en 同构）
- [ ] `router/index.ts` 路由 + `navigation/menu.ts` 菜单项 + `routeTitles.ts` 标题词条
- [ ] 若需宿主：`Yuandl.Services/<域>/XxxService.cs` + `DevTools/Bridge/<域>/NativeBridge.Xxx.cs` + `host.ts` 域名与方法
- [ ] 若需长任务：`HostMessageNames` 新增消息名 + `IBridgeEventPublisher` 回推 + 取消支持
- [ ] 方法中文注释 + try/catch + `AppLog` 记录（不落敏感值）
- [ ] 首屏加载用 `usePageLoading`；布局遵守「超出可滚、未超出自适应」
- [ ] 门禁通过：`check-taxonomy` / `check-host-message-keys` / `check-hardcoded-colors` / `check-editor-height` / `check-extension-boundary`
- [ ] 在本文档对应行标记 ✅

---

## 附录 A：与现有 138 个页面的去重说明

- 编码类已覆盖 Base64 / 进制换算 / JWT / 哈希 / 证书，故本次只补 **Base32/58/85** 与**签名验签**；
- 格式类已覆盖 JSON/YAML/XML/CSV/SQL/CSS/Markdown，故本次只补 **TOML/INI** 与 **Excel**；
- 网络类已覆盖 Ping/端口/Socket/MQTT/DNS/WHOIS/IP/压测/API 客户端/Mock Server，故本次只补 **cURL 互转 / Mock 数据 / SSH config / 服务端配置生成**；
- 系统类已覆盖服务/启动项/注册表/进程/优化，故本次只补 **事件日志 / 计划任务 / 文件占用**；
- 文件类已覆盖搜索/目录/磁盘/重复/清理/拆分/哈希清单，故本次只补 **批量重命名 / Hex 查看器 / Bundle 分析 / 许可证**。

### A.1 2026-10-29 增补评估结论（第八批的来由）

对全部 138 页逐一核对后的补充去重记录（第八批只保留「现有页扩展」，新页面候选几乎全部撞车）：

- 时间域已有 **Cron 解析**（`CronParser`）、时间戳（`TimestampTool`）、日期计算（`DateCalc`）、世界时钟；字符串域已有正则三件套（`RegexMatch`/`RegexViz`/`RegexCodegen`）、diff（`TextDiff`/`UnifiedDiff`/`DirectoryDiff`/`JsonDiff`）、批量替换（`TextReplace`）。
- **OCR 已被明确裁掉**（原 PaddleOCRSharp，router 有记录），相关候选不再恢复。
- 数据库管理已覆盖 **SQLite 文件浏览**；截图页已覆盖**贴图**场景。
- 由此得出第八批结论：真正缺口集中在「**现有页缺最后一块能力**」（PATH 只检不修、进程缺父进程/启动时间、Mock 只能造假数据不能转发改写等），而非新页面。

---

## 附录 B：工具候选池（2026-10-31 起）

> 记录方式：外部工具站（IT-Tools / DevToys / fly63）逐轮比对后的候选与结论。
> **否决的候选也保留**，附理由，避免后续重复评估。

### B.1 已否决：查询型小工具（第一批，2026-10-31）

比对 IT-Tools（30k+ star）与 DevToys 的热门榜后，筛出的 ULID/NanoID、Slugify、User-Agent 解析、按键码查询、Basic Auth 生成器、Emoji 选择器、NATO 字母表、WiFi 二维码、YAML↔TOML 等。

**否决理由**：项目已有 206 个工具页，这类「查一下就关」的工具边际价值接近零 —— 用户打开浏览器三秒就能解决，放进工具箱只增加菜单负担。**结论：除非有明确的宿主联动场景（如 Basic Auth 直接注入 ApiClient），否则不再考虑纯查询型新增。**

### B.2 候选池 A：省时型重工具（2026-10-31，待评估）

判断标准改为「**能省下一小时**」：跨语言、跨文件、跨格式的重复搬运劳动。

| # | 工具 | 现状核实 | 实现路径 | 复杂度 | 状态 |
| --- | --- | --- | --- | --- | --- |
| B-1 | **C# 源码 ↔ TypeScript 类型互转** | `JsonToCode` 只认 JSON→C# 单向；`SqlToEntity` 是 SQL DDL→实体。**C# 源码方向完全空白** | 纯前端轻量解析（class/record/属性/nullable/泛型/枚举 + `[JsonPropertyName]`）；反向出 POCO | M | 待评估 |
| B-2 | **截图 / 图片 OCR 取字** | 原 PaddleOCRSharp 链路已裁（`ScreenCutView.vue` 注释留存） | 改用 **`Windows.Media.Ocr`**（WinRT，系统自带语言包，零第三方依赖、离线、不增包体） | M | 待评估·**与 A.1 定案冲突，见 B.4** |
| B-3 | **PDF 加水印 / 导出图片** | `PdfToolbox` 仅合并/拆分/删页/旋转/重排 | 水印用 `pdf-lib` `drawText` + 旋转 + 透明度 + 平铺网格；导出图片用 `pdfjs-dist` 渲染 | M | 待评估 |
| B-4 | **跨文件批量查找替换** | `FileSearch` 只搜不改；`TextReplace` 仅单段文本 | 正则/字面量 → 全量命中列表 → diff 预览 → 执行 + 备份清单 → 可撤销 | M | 待评估 |
| B-5 | **图片批量水印 / 批处理** | `ImageSplice` 是长图拼接；`ImageConvert`/`ImageCompress` 均单张 | 宿主目录遍历 + Canvas 批量渲染（文字/图片水印、九宫格定位、透明度、缩放） | M | 待评估 |
| B-6 | **字幕工具箱**（SRT/VTT/ASS） | `FFConverter` 只做视频转码，**无任何字幕能力** | 纯前端解析器 + 时间轴平移/缩放/双语合并 | S-M | 待评估 |
| B-7 | **Excel ↔ 数据库双向** | 有 `Excel` 转换、有 `SqlIn`，**未打通** | 字段映射 + 自动建表 + 批量插入；反向导出带格式 Excel | L | 待评估 |

### B.3 候选池 B：宿主独占的调试运维面（2026-10-31，待评估）

在线工具站做不了、只有桌面端能吃的场景。

| # | 工具 | 现状核实 | 实现路径 | 复杂度 | 状态 |
| --- | --- | --- | --- | --- | --- |
| B-8 | **gRPC 调试器** | `gRPC` 仅在 ApiClient 的 content-type 文案出现，**无调试能力**；`protobuf` 0 命中 | `.proto` 导入（`protobufjs` 浏览器端解析）→ 动态构造请求 → 一元/流式调用；.NET 后端标配 | L | 待评估 |
| B-9 | **Docker 容器管理台** | 只有 Compose 模板生成，`docker ps/logs` 0 命中 | 宿主调 `docker` CLI（沿 `ProcessRunner` 范式）：列表/启停/日志流/exec/资源占用 | M-L | 待评估 |
| B-10 | **IIS 站点 / 应用池管理** | 仅在进程名与日志文案里出现，**无管理能力** | `Microsoft.Web.Administration`（官方 nupkg 解出 netstandard1.5，`libs/` 直引）；站点/应用池启停回收；未装 IIS 降级引导 | M | ✅ 已实施（`/management/iis`；本机未装 IIS，降级路径已验证） |
| B-11 | **.NET 依赖冲突分析** | `project.assets.json` / `deps.json` **0 命中** | 解析 assets 文件 → 版本树 + 冲突高亮（同一包多版本被提升到不同层级） | M | 待评估 |
| B-12 | **数据库执行计划可视化** | `explain` 只在 AI SQL 优化页的提示词里出现 | 宿主执行 `EXPLAIN` → 树形/图形化展示（MySQL/SQL Server/PG 三种格式归一） | M-L | 待评估 |

### B.3.1 候选池 C：工程环境与运行时（2026-10-31，第三轮）

判断标准：「**只有桌面端能做，且每天都用**」。在线工具站因沙箱边界无法提供同类能力。

| # | 工具 | 现状核实 | 实现路径 | 复杂度 | 状态 |
| --- | --- | --- | --- | --- | --- |
| B-13 | **本地开发证书颁发中心** | `Certificate` 只解析/巡检、`Signature` 只签验，**无签发能力** | `CertificateRequest` 自签根 CA + 签发多 SAN 服务器证书；`X509Store` 装信任；导出 PFX/CER/PEM | M | ✅ 已实施（`/encoding/dev-cert`） |
| B-14 | **Windows 防火墙规则管理** | 系统组有服务/计划任务/注册表/启动项，**无防火墙** | `HNetCfg.FwPolicy2` COM（dynamic IDispatch 晚绑定）：状态卡 + 规则筛选/启停/删除 + 新建端口规则；写需管理员 | M | ✅ 已实施（`/management/firewall`） |
| B-15 | **.NET 程序集查看器** | 完全没有 | 共享框架自带 `System.Reflection.Metadata`（PEReader + MetadataReader）直读元数据，不加载不执行；目标框架 + 引用 + 类型树 + 特性 | M | ✅ 已实施（`/management/assembly-inspect`） |

### B.4 ⚠️ 冲突项：OCR（需用户裁决）

附录 A.1 的定案是「**OCR 已被明确裁掉，相关候选不再恢复**」，原因是 PaddleOCRSharp 体积大（模型数百 MB）且随 OpenCV 摄像头链路一并删除。

但 B-2 提出的替代路径与之不同：**`Windows.Media.Ocr` 是系统自带 API**，无需任何第三方包或模型文件，随 Windows 语言包走，离线可用，宿主侧增量约几十 KB。

**因此不算「恢复老方案」，而是「换一条零依赖的实现路径」**。是否解除 A.1 的封禁，需用户明确表态；未表态前保持「待评估」不实施。
