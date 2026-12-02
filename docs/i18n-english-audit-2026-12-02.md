# 英文翻译巡检报告

- 巡检时刻：2026-12-02 21:15 GMT+8
- 范围：`Yuandl.Web/src/locales/`（241 个文件，其中 233 个标准 `{zh,en}` 词条 + 3 个特殊结构 + `en-US.ts` shell 文案）
- 方法：acorn 解析词条对象 → 确定性扫描（中文残留 / 占位符错配 / 空值 / 缺键）→ 6 批逐条语义审查 → 逐条回源核验
- 覆盖：13764 对词条全量纳入语义审查；`en-US.ts` shell 文案、`subtitleTts.ts`、`videoLink.ts`、`regexMatch.ts` 单独人工核对
- 验证程度：每条均回到源文件核对过中英原文与行号；标注"存疑"者为语义边界情况，建议人工定夺

## 修复状态（2026-12-02 21:30 更新）

**已修复 55 处**（严重 3 + 中等 18 + 轻微确凿 34），改动 39 个词条文件。本地验证：`npm run gate:all` 八道门禁通过、`npm run build`（vue-tsc + vite）通过。发版待 git 提交/推送授权后执行（发版脚本要求工作区干净 + tag 指向 HEAD + HEAD 已推 Gitee）。

**更正两处初版误报（已回源核实，不作修改）**：
- `utility/color.ts` L59 `labelName = "WPF name"`：实为「中文名称 / WPF 名称」栏的有意设计——`ColorView.vue:104-110` 让标签与取值随语言一起切换，中文态显示中文名、英文态显示 WPF 名，译法正确。
- `time/calendar.ts` L127 `weekdayChars = 日一二三四五六`：是内部索引键，经 `weekdayKey()` 映射到 `pages.calendarLunar.weekday.*`，英文态已正确译为 Sunday/Monday，不直接上屏，无需翻译。

## 结论

整体上英文质量良好，无系统性拼写/语法崩坏。共发现 **约 55 处**问题，其中 **3 处严重**（会造成功能误导或文案错位）、**18 处中等**（Chinglish、漏译、明显语法错误），其余为轻微风格/一致性问题。严重与中等项均已修复并通过本地验证。

## 严重（必须修）

| 位置 | 英文原文 | 问题 | 建议 |
|---|---|---|---|
| `pages/utility/color.ts` L59 `labelName` | `WPF name` | **误译**：中文是「中文名称」，却译成 WPF name；同文件 `labelColorName` 才是「颜色名称」。两者概念对调，英文用户看到错误标签 | `Chinese name` |
| `pages/utility/devConfigGen.ts` L104 `noteNegate` | `...ignoring then re-including does nothing` | **逻辑颠倒**：中文「先放行后忽略」= 先 re-include 后 ignore；英文写成先 ignore 后 re-include，技术含义相反 | `A negation only affects rules above it; re-including before an ignore rule has no effect` |
| `pages/time/calendar.ts` L127 `weekdayChars` | `日一二三四五六` | **未翻译且上屏**：英文态表头直接显示汉字（`CalendarView.vue:126` 按索引取字） | `Sun Mon Tue Wed Thu Fri Sat`（注意代码按字符索引取字，改三字母缩写需同步改 `CalendarView.vue` 的取字逻辑） |
| `pages/utility/bookmark.ts` L105 `importConfirm` | `This will import the {p0} ... Continue?` | **文案错位 + 占位符裸露**：该键实际用作「导入」按钮文字（`BookmarkView.vue:677`），英文却是一整段确认句；且 `{p0}` 无传值会原样上屏。真正的确认句在 `importBatchConfirm`（L172，正确） | 与中文对齐改为 `Import to My bookmarks` |
| `pages/media/htmlVideo.ts` L209 `autoFitHint` | `Enter the page's record mode and scale the stage to fill the viewport` | **漏译**：中文「同时隐藏录屏提示条」整句未译，英文用户不知道会隐藏提示条 | `Enter the page's record mode, scale the stage to fill the viewport, and hide the recording hint bar.` |

## 中等（Chinglish / 漏译 / 明显语法）

| 位置 | 英文原文 | 问题 | 建议 |
|---|---|---|---|
| `pages/encoding/hashList.ts` L64 `tip` | `hashes are computed streamingly` | 生造副词 `streamingly` | `hashes are computed as a stream` |
| `pages/encoding/devCertCenter.ts` L167 `exportCerHint` | `hand it over to import into Trusted Root` | 不定式悬空、语义不清 | `hand it over for the other party to import into the Trusted Root store` |
| `pages/converters/unitConvert.ts` L344 `case.capitalize` | `Capitalize Each Word` | 与中文「句首大写」语义不符（实为每词首字母大写）；建议修中文而非英文 | 中文改为「每词首字母大写」，或英文改 `Capitalize First Letter`（若功能确为句首） |
| `pages/dataformat/mdTable.ts` L127 `leadingPipe` | `Leading pipes` | 漏译「首尾」，只剩 leading | `Leading and trailing pipes` |
| `pages/dataformat/glass.ts` L58 `previewHint` | `over a colorful backdrop` | 中文「动态背景」误译为 colorful | `over an animated backdrop` |
| `pages/dataformat/xmlJson.ts` L123 `notInHost` | `Not running in the host, the native file dialog cannot be called` | Chinglish；「调用对话框」不说 be called；逗号粘连 | `Not running in the host, so the native file dialog is unavailable` |
| `pages/dataformat/csvJson.ts` L99 `hintJsonToCsv` | `Columns are every key that appears` | 主谓不一致 | `Columns include every key that appears` |
| `pages/apiClientVariable.ts` L115 `warnNoOwnerNode` | `environments and cookies hang on the node` | Chinglish「挂在节点上」 | `environments and cookies are attached to the node` |
| `pages/encoding/jwtIssue.ts` L130 `rsaKeyTooSmall` | `JWA requires at least {min}` | 漏单位 | `JWA requires at least {min} bits` |
| `pages/common/settings.ts` L537 `about.siteLink` | `yuandl.cn (Powered by Yuandl)` | 与 L528 `authorName` 的 `Yuandl Tech Stack` 术语不一致，且中文是「源动力技术栈」 | `yuandl.cn (Yuandl Tech Stack)` |
| `pages/host.ts` L511 `HotkeysUnavailable` | `record hotkeys are not registered` | record 作定语不当 | `recording hotkeys are not registered` |
| `pages/network/mqttDebug.ts` L168,169,174,185,186,188,191,203 | `Executed starting the MQTT server - success` 等 8 条 | Chinglish「执行了开启…成功」逐字直译；同文件 `Failed to start the MQTT server: {detail}` 又是自然写法，前后不一 | `MQTT server started successfully` / `MQTT server failed to start` 等（参照同文件 detail 条写法） |
| `pages/system/eventLog.ts` L124 `noteSecurity` | `The Security log requires administrator` | 缺宾语 | `...requires administrator privileges` |
| `pages/utility/linuxCheat.ts` L291 `desc.net.wget` | `Resume a interrupted download` | 冠词错误 | `Resume an interrupted download` |
| `pages/utility/webServerConfig.ts` L69 `braceMismatch` | `Unbalanced braces ({expected} closing missing)` | 语法残缺 | `Unbalanced braces ({expected} closing brace missing)` |
| `pages/utility/adb.ts` L658 `msg.installCancelRequested` | `Cancelling the installation was requested` | 生硬被动直译 | `Installation cancellation requested` |
| `pages/media/idPhoto.ts` L93 `bgGradient` | `Gradient` | 漏译「蓝」 | `Gradient blue` |
| `pages/media/htmlVideo.ts` L294 `vp9Unavailable` | `This ffmpeg lacks libvpx-vp9, WebM is unavailable` | 逗号粘连 | `This ffmpeg lacks libvpx-vp9, so WebM is unavailable` |

## 轻微（拼写变体 / 连字符 / 标点 / 大小写 / 空格）

- **英式/美式拼写混用**（项目整体美式）：`jsonFormat.ts` L215 `Unrecognised` → `Unrecognized`；`sqlDialect.ts` L170 `parenthesised` → `parenthesized`；`databaseSync.ts` L293 `cancelled` → `canceled`（同文件他处用 canceled）；`encodingFix.ts` L187 `codepage` → `code page`（同文件他处两词）
- **英文文案里混入中文直角引号「」**：`portScan.ts` L295 `tipClosed`、`dateCalc.ts` L285 `workdaysHint`、`pinyinConvert.ts` L48/L56（示例引号建议统一为英文双引号）
- **复合词作定语缺连字符**：`hostBridge.ts` L222 `system wide` → `system-wide`、L200 `process level` → `process-level`
- **逗号粘连（comma splice）**：`imageCompress.ts` L83、`gifRecorder.ts` L159、`screenCut.ts` L44、`idPhoto.ts` L94、`music.ts` L362/364/366/368、`junkCleaner.ts` L719、`favicon.ts` L130、`jwtVerify.ts` L267、`qrBatch.ts` L54、`unicodeConvert.ts` L89、`xmlJson.ts` L116、`certificate.ts` L112 —— 建议逗号后加 `so` / 改分号
- **大小写不一致**：`textShadow.ts` L81 `text-shadow Generator` → `Text-shadow Generator`；`numberBase.ts` L83 `Base64 Url` → `Base64URL`；`jsonYaml.ts` L61 `Result → input` → `Result → Input`；`gitHealth.ts` L81 `(detached head)` → `(detached HEAD)`（同文件 L19/L79 用大写）；`htmlVideo.ts` L194 `Playback end` → `Playback ends`（同文件他处用 ends）；`openApi.ts` L107/L142 `API client` / `API Client` 二选一
- **双空格**：`bookmark.ts` L118、`idPhoto.ts` L78（`removed,  so`）
- **冠词/单复数**：`gitReview.ts` L108 `showing first {max}` → `showing the first {max}`；`htmlVideo.ts` L295 `lacks encoder` → `lacks the encoder`；`svgTool.ts` L96/97 `Replace all fill/stroke` → `fills/strokes`；`databaseSync.ts` L176 `No sync task yet` → `No sync tasks yet`
- **所有格**：`cssUnits.ts` L92 `the element own font-size` → `the element's own font-size`；`logTimeline.ts` L61 `each file time offset` → `each file's time offset`
- **其他**：`settings.ts` L361 `hides the app to the notification area` → `minimizes the app to...`；`csvJson.ts` L98 `converted to number` → `converted to a number`；`jwtVerify.ts` L200 `Partly passed` → `Partially passed`；`fileLock.ts` L49 `Window app` → `Windowed app`；`fileTime.ts` L118 `After apply` → `After applying`；`duplicateFiles.ts` L186 `really are the copies` → `really are duplicates`

## 已排除（不是错误，无需修改）

- `\{\{变量\}\}` / `\{date:格式\}` 转义示例占位符：英文侧改为 `\{\{variable\}\}` / `\{date:format\}` 合理（涉及 `aiPromptLibrary.ts`、`apiClientRequest.ts`、`batchRename.ts`、`apiClient.ts` 等 9 处）
- 故意保留的中文示例：`encodingDetect.ts` 乱码特征字（锛/銆/浣）、`pinyinConvert.ts` 多音字/转换示例、「阿波技术栈」公众号名、`jsonToCode.ts` 的「张三」→ John
- 占位拼接片段：`duplicateFiles.ts` L121 `scannedFilesBefore: ""` 与 `scannedFilesAfter: " files scanned"` 拼成完整句
- `unitConvert.ts` L344 `capitalize`：功能实现（`utils/unitConvert.ts:349`）确为每词首字母大写，英文表述准确，问题在中文词条

## 限制与未覆盖

- 侧边栏菜单文案来自宿主 DTO（数据驱动），不在 i18n 词条内，本次未覆盖。
- `docs/i18n-manifest/*.json` 与 Vditor 第三方 i18n 资源为清单/上游文件，非本项目界面文案，未纳入审查。
- "存疑"边界项（如黄历术语 `calendarLunar.ts` 占大、五行 `Na Yin`、播放器模式 `Single loop`/`Order loop`）未计入上述统计，建议懂业务者定夺。
