# 已迁页面功能删减核查 · T1

> 核查方式：旧页面（WPF，行为基线）→ 新页面（Vue3）逐项比对。
> 旧工程：`E:/开发工具集/Yuandl.ToolsApp`（只读）；新工程：`E:/Yuandl.ToolsApp.Vue`（只读，本任务不改任何代码）。
> 机械扫描报出的「旧文案在新文件里找不到」，多数是**新页面换了文案/形态**（含空格、同义替换、组件属性化），并非能力丢失。
> 结论三选一：`等价存在` / `已登记差异` / `缺失（未登记）`。

## 结论：7 项全部为「等价存在」，无「缺失（未登记）」，无需展开小节

| # | 旧页面 | 缺失文案 | 旧能力（作用 + 文件:行） | 新页面是否有等价能力（位置） | 结论 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Views/Pages/Encoding/Base64Page.xaml` | `Base64转图片` | 「Base64转图片」按钮：把输入框文本当作 Base64 赋给图片预览 `BaseImage`。`Base64Page.xaml:31` → `OnBase64ToImage`（`ViewModels/Pages/Encoding/Base64PageViewModel.cs:75`） | 有：`Base64View.vue:206`「Base64 转图片」→ `doBase64ToImage`（`Base64View.vue:131`，做魔数嗅探后预览） | 等价存在 | 文案仅多一个空格 |
| 1 | `Views/Pages/Encoding/Base64Page.xaml` | `图片转Base64` | 「图片转Base64」按钮：`OpenFileDialog`（图片过滤）读文件字节 → `Convert.ToBase64String` 写入输入框。`Base64Page.xaml:32` → `OnImageToBase64`（`Base64PageViewModel.cs:87`，读字节在 `:98-100`） | 有：`Base64View.vue:213`「图片转 Base64」→ `doImageToBase64`（`Base64View.vue:147`，`file.pickOpen` + `file.readBase64`） | 等价存在 | 文案仅多一个空格；新走桥接 `file.ReadBase64`（README §6.9 已说明为此新增） |
| 2 | `Views/Pages/DataFormat/JsonFormatPage.xaml` | `全部收起` | 「全部收起」按钮：折叠树形视图所有节点。`JsonFormatPage.xaml:55` → `OnCollapseAll`（`ViewModels/Pages/DataFormat/JsonFormatPageViewModel.cs:119`，调 `SetAllTreeViewItemsExpanded(false)`） | 有：`JsonFormatView.vue:191`「全部折叠」→ `setExpandAll(false)`（`JsonFormatView.vue:72`，重建 `el-tree` 关闭 `default-expand-all`） | 等价存在 | 文案「收起」→「折叠」 |
| 3 | `Views/Pages/Encoding/JwtCheckPage.xaml` | `创建Toekn` | 「创建Toekn」按钮（旧文案拼写错）：按 头部/负载/密钥+算法 生成 JWT 令牌。`JwtCheckPage.xaml:30` → `OnCreateToken`（`ViewModels/Pages/Encoding/JwtCheckPageViewModel.cs:219`，签发在 `:381`） | 有：`JwtCheckView.vue:165`「创建Token」→ `onCreate`（`JwtCheckView.vue:108`，`createJwt`） | 等价存在 | 拼写纠正 Toekn→Token |
| 4 | `Views/Pages/Encoding/CertificatePage.xaml` | `选择一个证书文件 CER PFX PEM` | 文件选择按钮：`OpenFileDialog`（证书过滤）选证书 → 读入并解析。`CertificatePage.xaml:43` → `OnOpenFilesSelected`（`ViewModels/Pages/Encoding/CertificatePageViewModel.cs:143`，`OpenFileDialog` 在 `:145`） | 有：`CertificateView.vue:86`「打开证书文件」→ `onOpenFile`（`CertificateView.vue:45`，`file.pickOpen`）→ `file.parseCertificateFile` | 等价存在 | 新过滤更宽（含 `*.pfx;*.pem`）；**旧另有拖拽投放**（`CertificatePage.xaml:49-51` → `OnDropFilesRectangle`，`CertificatePageViewModel.cs:332`）新页未提供，但不属本轮扫描项，见下方「附加观察」 |
| 5 | `Views/Pages/Utility/MimeTypePage.xaml` | `清除` | 「清除」按钮：清空搜索框并恢复完整列表。`MimeTypePage.xaml:33` → `OnClearSearch`（`ViewModels/Pages/Utility/MimeTypePageViewModel.cs:116`，`SearchText=""` + `UpdateFilteredList()`） | 有：`el-input clearable` + `@clear="onClear"`（`MimeTypeView.vue:44`）→ `onClear`（`MimeTypeView.vue:35`，置空 `searchText`，`filtered` 计算属性即恢复全量） | 等价存在 | 独立按钮改为输入框内置清除按钮（同义形态） |
| 6 | `Views/Pages/Utility/AndroidKeytoolPage.xaml` | `选择Keytool` | 「选择Keytool」按钮：`OpenFileDialog`（`keytool.exe` 过滤）选 keytool 程序路径。`AndroidKeytoolPage.xaml:94` → `OnSelectKeytoolPath`（`ViewModels/Pages/Utility/AndroidKeytoolPageViewModel.cs:280`，`OpenFileDialog` 在 `:282-285`） | 有：keytool 路径输入框 +「选择」按钮（`AndroidKeytoolView.vue:139-144`）→ `selectKeytoolPath`（`AndroidKeytoolView.vue:60`，`file.pickOpen` 过滤 `keytool.exe`） | 等价存在 | 文案「选择Keytool」→「选择」（同行标签已写明「keytool 路径」）；另 `onMounted` 自动探测（`AndroidKeytoolView.vue:98-108`） |
| 7 | `Views/Pages/Debugging/PingPage.xaml` | `检 查`（含空格） | 「检 查」按钮：对主机执行 ping，结果实时回填。`PingPage.xaml:27` → `PingAsync`（`ViewModels/Pages/Debugging/PingPageViewModel.cs:74`，调 `PingHelper.LaunchPingAsync`） | 有：`PingView.vue:90`「开始 Ping」→ `onStart`（`PingView.vue:51`，`native.ping` + 事件订阅 `PingOutput/PingDone`） | 等价存在 | 文案「检 查」→「开始 Ping」 |

## 附加观察（不计入上表 7 项结论）

- 项 4 证书页：旧页除文件选择按钮外，还支持把文件**拖拽**到按钮上触发解析（`CertificatePage.xaml:49-51`，`OnDropFilesRectangle` 于 `CertificatePageViewModel.cs:332`）。新 `CertificateView.vue` 只有「打开证书文件」按钮，未见拖拽投放处理（已查 `CertificateView.vue` 全文，无 `dragover`/`drop` 相关绑定）。该交互项**不在本轮机械扫描的缺失文案清单内**，故不改变项 4 的结论；如需一并纳入，应另开核查项（README §6.27 未提及拖拽）。

## README 登记情况（供参考）

- §6.9 Base64（`README.md:347`）：登记为首个迁移样例，写明「图片转 Base64」新增桥接 `file.ReadBase64`、`Base64ToImageConverter` 改魔数嗅探。
- §6.14 JSON/XML（`README.md:507`）：登记 `JsonFormatPage` 形态为「输入 + 树形视图（展开/折叠）+ 格式化/压缩」。
- §6.20 JWT（`README.md:1167`）：登记两处**有意差异**（默认密钥过短、`exp` 超 int），均与本轮「创建Toekn」条目无关。
- §6.26 MIME（`README.md:1446`）：登记 623 条字典转录与搜索范围。
- §6.27 证书解析（`README.md:1468`）：登记核心解析走桥接、`CertificateHelper` 转录。
- §6.28 Ping（`README.md:1492`）：登记进程调用走桥接、输出经 `ping.output`/`ping.done` 回推。
- §6.40 Android keytool（`README.md:1721`）：登记 `native.FindKeytoolPath` / `native.GenerateKeystore`、路径选择复用 `file.PickSave`/`file.PickOpen`。

> 说明：以上小节均未把上表 7 项登记为「删减/移除」——因为这些能力在新页面都**存在**（仅文案/形态不同），本就无需登记为删减。
