# 已迁页面功能删减核查 · T2

> 目标：判定「旧页面的交互项在新页面是否真的没了」。
> 旧工程（行为基线，只读）：`E:/开发工具集/Yuandl.ToolsApp`
> 新工程（只读核查，本任务只产出报告）：`E:/Yuandl.ToolsApp.Vue`；新页面目录 `Yuandl.Web/src/views/`
> 方法：逐项在旧 XAML 定位触发点 → 旧 code-behind/ViewModel 追出命令实现 → 通读新 `.vue`（含 script）确认是否有等价形态（换文案/收进下拉/行操作按钮/输入框过滤等）→ 在 README 对应小节查是否显式登记。
> README 小节：§6.30 启动项管理（README.md:1527）、§6.31 注册表扫描（:1546）、§6.32 进程管理（:1563）、§6.33 远程桌面（:1579）、§6.34 常用颜色（:1595）。

## 结论汇总表

| # | 旧页面 | 缺失文案 | 旧能力（作用 + 文件:行） | 新页面是否有等价能力（位置） | 结论 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | WinStartupPage | `浏览...` | 打开文件对话框选程序，回填「程序文件路径」与「启动项名称」（用于添加/修改启动项对话框）。`WinStartupPage.xaml:72`；`WinStartupPageViewModel.cs:166-184`（`OnBrowseFileButton`，`OpenFileDialog`） | 无。新添加对话框只有「命令」纯文本框，没有文件选择。`WinStartupView.vue:104-120` | **缺失（未登记）** | README §6.30 只登记「跳过启动文件夹/任务计划/耗时」，未提此项 |
| 2 | WinStartupPage | `编辑` | 右键「修改启动项」：弹出对话框改 名称/路径/命令行/用户范围/启停，落库。`WinStartupPage.xaml:133`；`WinStartupPageViewModel.cs:190-246`（`OnModifyStartupItem`） | 无。新页只有逐行「删除」+「启用」开关，无编辑入口。`WinStartupView.vue:97-101` | **缺失（未登记）** | 桥接只有 List/Add/Delete/SetEnabled，无 Modify（README.md:1533-1534），但未显式写「不支持编辑」 |
| 3 | WinStartupPage | `打开所在注册表` | 写 regedit 的 `LastKey` 后启动 `regedit`，定位到该项注册表路径。`WinStartupPage.xaml:135`；`WinStartupPageViewModel.cs:327-350`（`OnOpenRegistry`） | 无。新页无任何右键菜单。`WinStartupView.vue` 全文件 | **缺失（未登记）** | |
| 4 | WinStartupPage | `打开所在文件位置` | `explorer.exe /select,"路径"` 打开文件所在目录并选中。`WinStartupPage.xaml:136`；`WinStartupPageViewModel.cs:357-378`（`OnOpenFileLocation`） | 无。`WinStartupView.vue` 全文件 | **缺失（未登记）** | |
| 5 | WinStartupPage | `打开文件属性` | Shell.Application COM 调 `Properties` 动词，弹出系统文件属性窗。`WinStartupPage.xaml:137`；`WinStartupPageViewModel.cs:385-427`（`OnOpenFileProperties`） | 无。`WinStartupView.vue` 全文件 | **缺失（未登记）** | |
| 6 | WinStartupPage | `文件详细信息` | 弹「启动项详细信息」对话框，展示 `FileVersionInfo`（文件类型/产品名/版权/描述/语言/大小/文件版本/产品版本/原始文件名/位置/创建·修改·访问时间/是否只读）。`WinStartupPage.xaml:139`（对话框内容模板 `InfoContent` 定义于 `WinStartupPage.xaml:18-63`）；`WinStartupPageViewModel.cs:434-451`（`OnShowDetails`）+ 数据装配 `:453-492`（`OnSelectedItemChanged`） | 无。`WinStartupView.vue` 全文件 | **缺失（未登记）** | |
| 7 | RegistryScanPage | `删除选中` | 批量删除「勾选」的扫描结果（复选框列 + 表头全选），仅删注册表值。`RegistryScanPage.xaml:40`；`RegistryScanPageViewModel.cs:279-297`（`OnDeleteSelectedEntries`）+ 全选 `:226-235` | 部分：新页只有逐行「删除」按钮，无勾选列/全选/批量。`RegistryScanView.vue:118-122` | **缺失（未登记）** | 单值删除等价；批量删除缺失。README §6.31 只写 `DeleteRegistryValue`「删除单个」（README.md:1554） |
| 8 | RegistryScanPage | `定位位置` | regedit 打开并定位到该注册表项（写 `LastKey` + 启动 `regedit`）。`RegistryScanPage.xaml:83`；`RegistryScanPageViewModel.cs:242-255`（`OnOpen`） | 无。新页无右键菜单，地址列仅只读文本。`RegistryScanView.vue:114-123` | **缺失（未登记）** | |
| 9 | RegistryScanPage | `复制地址` | 复制该注册表完整路径（`RegAddress`）到剪贴板 + 提示。`RegistryScanPage.xaml:84`；`RegistryScanPageViewModel.cs:304-317`（`OnCopyButton`） | 无。`RegistryScanView.vue` 全文件 | **缺失（未登记）** | |
| 10 | ProcessPage | `查看明细` | **无（旧条目为注释死代码）**：旧 XAML 该 `HyperlinkButton` 整行被 `<!-- -->` 注释；VM 中无对应命令（仅有 `OnButtonClick` 结束进程）。`ProcessPage.xaml:34`；`ProcessPageViewModel.cs:31-62` | 无（新页也只有结束进程）。`ProcessView.vue` 全文件 | **等价存在** | 旧页此交互从未生效，属机械扫描把注释文案误报；非功能删减（两页均无） |
| 11 | RemoteDesktopPage | `上移` | 分组顺序上移一位（交换 `Rank` 落库）。`RemoteDesktopPage.xaml:84`；`RemoteDesktopPageViewModel.cs:653-671`（`OnUpGroup`） | 无。新页连「分组」概念都没有（无 `Groups`）。`RemoteDesktopView.vue` 全文件 | **缺失（未登记）** | |
| 12 | RemoteDesktopPage | `下移` | 分组顺序下移一位（交换 `Rank` 落库）。`RemoteDesktopPage.xaml:85`；`RemoteDesktopPageViewModel.cs:677-695`（`OnDownGroup`） | 无。`RemoteDesktopView.vue` 全文件 | **缺失（未登记）** | |
| 13 | RemoteDesktopPage | `搜索` | 按关键字（名称/主机/备注/用户名）+ 分组筛选连接列表。`RemoteDesktopPage.xaml:96`；`RemoteDesktopPageViewModel.cs:139-160`（`OnSearch`） | 无。新页没有搜索框。`RemoteDesktopView.vue:99-119` | **缺失（未登记）** | |
| 14 | RemoteDesktopPage | `批量删除` | 批量删除选中的多条连接（扩展选择 + 确认框）。`RemoteDesktopPage.xaml:100`；`RemoteDesktopPageViewModel.cs:365-404`（`OnDelete`） | 部分：新页只有逐行「删除」。`RemoteDesktopView.vue:116` | **缺失（未登记）** | |
| 15 | RemoteDesktopPage | `导入` | 从 JSON 文件导入连接配置（去 ID 冲突后入库）。`RemoteDesktopPage.xaml:101`；`RemoteDesktopPageViewModel.cs:455-502`（`OnImport`） | 无。`RemoteDesktopView.vue` 全文件 | **缺失（未登记）** | |
| 16 | RemoteDesktopPage | `导出` | 将选中连接导出为 JSON 文件（SaveFileDialog）。`RemoteDesktopPage.xaml:102`；`RemoteDesktopPageViewModel.cs:411-449`（`OnExport`） | 无。`RemoteDesktopView.vue` 全文件 | **缺失（未登记）** | |
| 17 | ColorPage | `导出颜色` | 把「收藏颜色」导出为 txt/json（SaveFileDialog；txt 用 `键: 值` + `\r\n-------------\r\n` 分隔，json 保键序）。`ColorPage.xaml:105`；`ColorPageViewModel.cs:96-131`（`OnExportColor`） | 有。收藏区「导出 ▾」下拉 → 「导出为 TXT / 导出为 JSON」（浏览器下载，键序一致）。`ColorView.vue:170-178`（下拉）+ `:116-136`（`exportFavorites`） | **等价存在** | §6.34 亦已显式登记导出（README.md:1598、1606）；形态由右键菜单改为下拉按钮 |

**计数：等价存在 2 项（#10、#17）；已登记差异 0 项；缺失（未登记）15 项。**

---

## 缺失（未登记）逐项展开

### 1. WinStartupPage —`浏览...`

- **旧实现完整行为**：`WinStartupPage.xaml:72` 的 `<Button Content="浏览...">`（`BrowseFileButtonCommand`）→ `WinStartupPageViewModel.cs:166-184`。点击弹出 `OpenFileDialog`（过滤 `.exe/.dll/.bat/.cmd/.lnk/*`），选中后把 `ModelItem.Path` 设为文件全路径、`ModelItem.Name` 设为去扩展名的文件名。这是「添加启动项/修改启动项」对话框里唯一的选文件入口。
- **可观察影响**：新页添加启动项时只能手打完整命令行（`WinStartupView.vue:109-111`），无法浏览选择程序文件，也不能自动带出名称；对不熟悉路径的用户易输错。
- **建议补法**：在添加/编辑对话框的「命令」旁增加一个「浏览」按钮，借助桥接的文件选择能力（或后续若接入 Tauri/WebView2 的对话框桥）选本地程序文件，选完回填路径与名称。README §6.30 需补一条「省略：浏览选文件」。

### 2. WinStartupPage —`编辑`

- **旧实现完整行为**：`WinStartupPage.xaml:133` 右键菜单「编辑」→ `WinStartupPageViewModel.cs:190-246`。把选中项字段搬进 `EditContent` 对话框，用户改名称/路径/命令行/用户范围/启停，确认后走 `StartupManager.ModifyStartupItem` + `BoostStartupByGuid` 落库并刷新。
- **可观察影响**：新页只能「删除后重加」，无法修改既有启动项的路径、参数或作用范围；误建条目只能删掉重来。
- **建议补法**：在行操作里加「编辑」，弹出与添加同款表单并预填当前值，保存走桥接的新增删除组合或补一个 `ModifyStartupItem` 桥接方法。README §6.30 桥接清单缺 Modify，应显式登记「不支持编辑」。

### 3. WinStartupPage —`打开所在注册表`

- **旧实现完整行为**：`WinStartupPage.xaml:135` 右键菜单 → `WinStartupPageViewModel.cs:327-350`。把 `HKEY_CURRENT_USER\...\Applets\Regedit` 的 `LastKey` 值写成 `HKEY_LOCAL_MACHINE|HKEY_CURRENT_USER + \ + 注册表路径`，再 `Process.Start("regedit")`，让 regedit 打开即定位到该项。
- **可观察影响**：新页无法一键跳到该启动项对应的注册表键，排查/核对时需手工在 regedit 里找。
- **建议补法**：行操作加「打开所在注册表」，走桥接执行同样「写 LastKey + 启动 regedit」逻辑。

### 4. WinStartupPage —`打开所在文件位置`

- **旧实现完整行为**：`WinStartupPage.xaml:136` → `WinStartupPageViewModel.cs:357-378`。校验文件存在后 `Process.Start("explorer.exe", "/select,\"路径\"")`，打开资源管理器并选中该文件。
- **可观察影响**：新页无法一键定位程序文件，需自行复制路径去资源管理器。
- **建议补法**：行操作加「打开所在文件位置」，走桥接 `explorer /select`。

### 5. WinStartupPage —`打开文件属性`

- **旧实现完整行为**：`WinStartupPage.xaml:137` → `WinStartupPageViewModel.cs:385-427`。用 `Shell.Application` COM 的 `NameSpace/ParseName/InvokeVerb("Properties")` 弹出系统「文件属性」窗；COM 失败时降级为 `explorer /select`。
- **可观察影响**：新页无法一键查看系统文件属性（只读、安全、数字签名等）。
- **建议补法**：行操作加「打开文件属性」，走桥接调 Shell Properties 动词。

### 6. WinStartupPage —`文件详细信息`

- **旧实现完整行为**：`WinStartupPage.xaml:139` → `WinStartupPageViewModel.cs:434-451`（`OnShowDetails`）配合 `:453-492` 在选中项变化时用 `FileVersionInfo`/`FileInfo` 填充 `FileDetailInfo`。对话框（模板 `WinStartupPage.xaml:18-63`）展示：文件类型、产品名称、版权、描述、语言、大小、文件版本、产品版本、原始文件名、位置、创建/修改/访问时间、是否只读。
- **可观察影响**：新页丢失程序文件的版本/厂商/时间等元信息展示，排查可疑启动项时信息明显不足。
- **建议补法**：行操作加「文件详细信息」，弹只读详情面板；数据由桥接读取 `FileVersionInfo`（含大小、各时间戳、只读）。

### 7. RegistryScanPage —`删除选中`

- **旧实现完整行为**：`RegistryScanPage.xaml:40` 按钮「删除选中」→ `RegistryScanPageViewModel.cs:279-297`（`OnDeleteSelectedEntries`）：取所有 `IsCheck` 为真的行批量 `DeleteValue`；配合表头全选（`:226-235` `OnToggleSelectAll`）。结果表首列为复选框列（`RegistryScanPage.xaml:61-73`）。
- **可观察影响**：新页结果表没有勾选列，只能一行一行删；命中项多（如批量清 `dotnet-runtime` 残留）时效率显著下降，且无法「全选删除」。
- **建议补法**：结果表增加多选列 + 工具栏「删除选中」，一次调用桥接批量删除。README §6.31 需区分「单值删除 / 批量删除」。

### 8. RegistryScanPage —`定位位置`

- **旧实现完整行为**：`RegistryScanPage.xaml:83` 地址列右键「定位位置」→ `RegistryScanPageViewModel.cs:242-255`（`OnOpen`）：写 regedit `LastKey` 为该项 `RegAddress` 后启动 `regedit`。
- **可观察影响**：新页看到命中地址后无法一键跳到 regedit 对应位置，只能手工复制地址再找。
- **建议补法**：行操作加「定位位置」，走桥接执行同类 regedit 定位。

### 9. RegistryScanPage —`复制地址`

- **旧实现完整行为**：`RegistryScanPage.xaml:84` 地址列右键「复制地址」→ `RegistryScanPageViewModel.cs:304-317`（`OnCopyButton`）：把 `RegAddress` 写剪贴板并提示「复制成功」。
- **可观察影响**：新页地址虽展示，但没有显式复制入口（仅靠文本选中），粘贴出去还需手工选取。
- **建议补法**：行操作加「复制地址」，调用浏览器剪贴板写完整注册表路径。

### 11. RemoteDesktopPage —`上移`

- **旧实现完整行为**：`RemoteDesktopPage.xaml:84`（分组管理对话框内）→ `RemoteDesktopPageViewModel.cs:653-671`（`OnUpGroup`）：把当前分组与其上一个分组交换 `Rank` 落库并重载，实现分组显示顺序上移。
- **可观察影响**：新页没有「分组」功能，自然也没有顺序调整。
- **建议补法**：补齐分组能力（见 #11/#12 共同前提）后再提供上/下移。README §6.33 需登记「分组管理整体省略」。

### 12. RemoteDesktopPage —`下移`

- **旧实现完整行为**：`RemoteDesktopPage.xaml:85` → `RemoteDesktopPageViewModel.cs:677-695`（`OnDownGroup`）：与下一个分组交换 `Rank` 落库并重载。
- **可观察影响**：同 #11，新页无分组、无排序。
- **建议补法**：同 #11。

### 13. RemoteDesktopPage —`搜索`

- **旧实现完整行为**：`RemoteDesktopPage.xaml:96` 顶部「搜索」按钮 + 关键字框（`:95`）→ `RemoteDesktopPageViewModel.cs:139-160`（`OnSearch`）：`WhereIF` 按 `Name/Host/Remark/UserName` 含关键字、且按选中分组过滤，命中后解密字段填列表；分组下拉变更（`:52-55`）也会触发搜索。
- **可观察影响**：新页连接一多就难以筛选，只能肉眼找；也没有按主机/用户名过滤的入口。
- **建议补法**：表格上方加关键字输入 +（可选）分组下拉，前端过滤 `connections`。

### 14. RemoteDesktopPage —`批量删除`

- **旧实现完整行为**：`RemoteDesktopPage.xaml:100`「批量删除」→ `RemoteDesktopPageViewModel.cs:365-404`（`OnDelete`）：取 `DataGrid.SelectedItems`（表头复选框支持多选，`RemoteDesktopPage.xaml:127-131`），确认后按 ID 集合批量删除并刷新。
- **可观察影响**：新页只能一行行删（`RemoteDesktopView.vue:116`），清理多条连接时繁琐。
- **建议补法**：表格加多选列 +「批量删除」按钮，一次删多条并二次确认。

### 15. RemoteDesktopPage —`导入`

- **旧实现完整行为**：`RemoteDesktopPage.xaml:101`「导入」→ `RemoteDesktopPageViewModel.cs:455-502`（`OnImport`）：`OpenFileDialog` 选 JSON，反序列化 `List<RdpConnection_Info>`，清 ID/时间后批量入库并刷新，提示导入条数。
- **可观察影响**：新页无法从文件批量引入连接配置，换机/共享配置只能逐条手录（且新页用 localStorage，缺迁移手段）。
- **建议补法**：工具栏加「导入」，读取用户选择的 JSON 并合并进 localStorage 连接列表。

### 16. RemoteDesktopPage —`导出`

- **旧实现完整行为**：`RemoteDesktopPage.xaml:102`「导出」→ `RemoteDesktopPageViewModel.cs:411-449`（`OnExport`）：取选中连接，`SaveFileDialog`（默认 `rdp_connections.json`）导出为缩进 JSON。
- **可观察影响**：新页无法把连接配置导出备份/共享；配合 #15 缺失，配置完全没有进出通道。
- **建议补法**：工具栏加「导出」，把（选中或全部）连接序列化为 JSON 供下载。

---

## 附：已核但判为「等价存在」的说明

- **ProcessPage `查看明细`（#10）**：旧 XAML `ProcessPage.xaml:34` 该 `HyperlinkButton` 处于注释块 `<!-- ... -->` 内，旧 VM（`ProcessPageViewModel.cs`）也只有结束进程一个命令，**旧页从未提供该交互**。新页同样没有，不构成功能删减。属机械扫描按字面命中注释文本的误报。已查位置：`ProcessPage.xaml:34`、`ProcessPageViewModel.cs:31-62`、`ProcessView.vue` 全文件。
- **ColorPage `导出颜色`（#17）**：能力存在于新页，形态由「ListView 右键菜单项」改为「收藏区下拉按钮 `导出 ▾`」，并保留 TXT/JSON 双格式与键序。已查位置：`ColorView.vue:116-136`、`:170-178`；README §6.34 亦有登记（README.md:1598、1606）。
