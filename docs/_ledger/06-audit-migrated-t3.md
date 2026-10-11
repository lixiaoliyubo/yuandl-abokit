# 已迁页面功能删减核查 · T3

> 基线（只读）：旧工程 `E:/开发工具集/Yuandl.ToolsApp`
> 受检（只读）：新工程 `E:/Yuandl.ToolsApp.Vue`
> 判定口径：`等价存在`（能力以别的文案/形态存在）/ `已登记差异`（README 对应小节已写明裁剪）/ `缺失（未登记）`（旧能力确实没了且 README 未登记）

| # | 旧页面 | 缺失文案 | 旧能力（作用 + 文件:行） | 新页面是否有等价能力（位置） | 结论 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Views/Pages/Management/SoftManagePage.xaml` | `全选`、`反选`、`删除选中项` | **仅存在于「卸载后残留清理」对话框**（不是主表格工具栏）的批量选择/删除：`全选`= `OnSelectAll`（`SoftManagePageViewModel.cs:207`，把 `ResidualItem.FileGroup/RegistryGroup.Items` 全部 `IsSelected=true`）；`反选`= `OnDeselectAll`（`:231`，全部 `IsSelected=false`）；`删除选中项`= `OnDeleteSelected`（`:255`，对各自 `IsSelected` 项 `item.Delete()`）。XAML：残留文件 Tab `SoftManagePage.xaml:41-43`、注册表 Tab `:129-131`（`Tag=File`/`Registry` 区分）；对话框内容资源 `DialogContent`（`SoftManagePage.xaml:20-183`），由卸载流程 `SoftManagePageViewModel.cs:156-160` 在 `_uninstallPlugin.ScanAsync` 成功时 `OnShowDialog` 弹出 | 无。新页 `SoftManageView.vue` 只保留「刷新 + 搜索 + 排序 + 显示系统组件 + 行内卸载 + 打开位置」（`:97-124`），无残留扫描、无残留对话框、无多选表格 | 已登记差异 | README §6.35:1627-1628 已登记「**简化**：…跳过…残留扫描（`IResidualScanner` / `FileScanner`）」——三项仅属于该被裁掉的对话框。**怪癖**：文案「反选」实际执行的是 `DeselectAllCommand`（=取消全选），并非真正取反 |
| 2 | `Views/Pages/Management/FileSearchPage.xaml` | `删除` | 「过滤目录」列表项内的删除按钮，作用=从过滤目录清单移除一条：XAML `FileSearchPage.xaml:106-113`（`Content="删除"`，`RemoveFilterDirectoryCommand`，`CommandParameter={Binding}` 传当前目录模型）；VM `RemoveFilterDirectory`（`FileSearchPageViewModel.cs:344-347`，`FilterDirectories.Remove(checkedModel)`） | **有等价能力**。过滤目录改为 `el-tag` 的 `closable` 关闭图标：`FileSearchView.vue:226`（`@close="removeFilterDir(d)"`），实现 `removeFilterDir` 在 `FileSearchView.vue:74-77`（删除并同步写回 localStorage） | 等价存在 | 形态由「独立删除按钮」变为「标签可关闭」，语义一致（移除过滤目录项） |
| 3 | `Views/Pages/Management/BookmarkPage.xaml` | `刷新` | 工具栏「刷新」按钮 → 重新加载分类树并重跑书签查询：XAML `BookmarkPage.xaml:106`（`Content="刷新"`，Icon=ArrowClockwise24，`ReloadCommand`）；VM `OnReload`（`BookmarkPageViewModel.cs:127-131`，`await LoadCategories()` + `SearchCommand`，从 SqlSugar 远端 TiDB 重查 `BookmarkCategory_Info` / `Bookmark_Info`） | 无。`BookmarkView.vue` 无「刷新/重新加载」动作；数据只 `onMounted(loadData)` 读一次 localStorage（`BookmarkView.vue:241`、`48-58`），此后由响应式 `ref`/`computed` 承载（`tree`:69、`filteredBookmarks`:71-86），CRUD/导入直接改状态（`:129-131`、`:196-198`、`:232-234`） | **缺失（未登记）** | README §6.38:1685-1693 只登记「localStorage 替代 SqlSugar」「Firefox 暂不支持」，**未登记删除「刷新」**。影响小：新数据层为纯前端内存态，列表随状态自动刷新，旧「刷新」的重查语义在新架构下无外部写入者（详见下方展开 3.2） |
| 4 | `Views/Pages/Utility/HashGeneratorPage.xaml` | `粘贴`（×2）、`打开文件`（×2） | 「输入」框与「密钥」框**各一组**，共 4 个按钮，分别写回对应字段（字段由 `CommandParameter` 决定）：<br>• 粘贴 `OnPasteButton`（`HashGeneratorPageViewModel.cs:261-274`，`ClipboardHelper.GetClipBoardText()` → 按 tag 写 `Input`/`SecretKey`）<br>• 打开文件 `OnOpenFileButton`（`:278-319`，弹 `OpenFileDialog`（过滤器 `:285`）→ `File.ReadAllText(filePath)`（`:299`）→ 按 tag 写 `Input`/`SecretKey`）<br>XAML：输入组 `HashGeneratorPage.xaml:122-123`（参数 `Input`）、密钥组 `:131-132`（参数 `SecretKey`，密钥区默认 `Collapsed`，仅 HMAC 模式可见，`:128` + `HashGeneratorPage.xaml.cs:33-49`）。写入后经 setter 触发 `QueueHashCalculation` 立即重算（`:100-103` / `:113-115`） | 无。`HashGeneratorView.vue` 只有 **5 个「复制」按钮**（`:76`，每个算法一个），输入/密钥是两个纯 `el-input` 文本域（`:67-68`），无粘贴、无打开文件 | **缺失（未登记）** | README §6.26:1446-1466 只讲算法/HMAC/Base64/大小写与 SHA384↔512 颠倒 bug，**未提及**这 4 个按钮。参照实现见 `Yuandl.Web/src/components/CodecWorkbench.vue`（详见下方展开 4.2）。（注：任务书写的 `OpenFileCommand` 实为 `OpenFileButtonCommand`） |

---

## 3.2 【展开】书签管理「刷新」缺失（未登记）

### 旧行为
工具栏「刷新」按钮（`BookmarkPage.xaml:106`）绑定 `ReloadCommand` → `OnReload`（`BookmarkPageViewModel.cs:127-131`）：
先 `await LoadCategories()` 重新从远端 TiDB 查询 `BookmarkCategory_Info` 并重建分类树，再 `SearchCommand` 按当前「关键字 + 选中分类」重查 `Bookmark_Info`。作用是**从数据库重新拉取最新分类与书签并刷新列表**。

### 影响
- 新页 `BookmarkView.vue` 内没有任何「重新加载 / 刷新」入口（通读整文件确认：工具栏仅「新增 / 分类管理 / 导入下拉 / 搜索框」，`BookmarkView.vue:268-282`）。
- 但新页数据源是浏览器 `localStorage`，且分类/书签都是 Vue 响应式状态：进入页面 `onMounted(loadData)` 读一次（`:241`），此后任何增删改（`:129-131` / `:196-198` / `:232-234`）都立即反映到 `tree`（`:69`）与 `filteredBookmarks`（`:71-86`）。旧版「刷新」的「重查数据库」语义在新架构下**没有对应的外部写入者**。
- 结论：**用户观察不到数据过期，实际影响可忽略**。这是一处交互项消失，而非功能回归。

### 建议补法（只写做什么，不写代码）
二选一即可：
- (a) 在工具栏补一个「刷新」按钮，点击时重新执行 `loadData()` 重读 localStorage（语义等价于旧版重查）；或
- (b) 在 README §6.38 明确登记「刷新按钮未迁移——数据为本地响应式状态，无需手动刷新」，把此项定为**有意删减**。
推荐 (b)：新数据层无外部写入者，补按钮价值不大，登记即可闭环。

---

## 4.2 【展开】哈希生成器「粘贴 / 打开文件」（4 按钮）缺失（未登记）

### 旧行为（确切行为 + 文件:行）
- **输入区**：`HashGeneratorPage.xaml:122`「粘贴」（`CommandParameter="Input"`）、`:123`「打开文件」（`CommandParameter="Input"`）。
- **密钥区**：`HashGeneratorPage.xaml:131`「粘贴」、`:132`「打开文件」（`CommandParameter="SecretKey"`）。密钥区 `x:Name="SecretKeyInput"` 默认 `Visibility="Collapsed"`（`:128`），仅在「HMAC 模式」打开时由 `IsUsingHmacToggleSwitch_Checked` 置为可见（`HashGeneratorPage.xaml.cs:33-49`）。
- **粘贴** `OnPasteButton(string tag)`（`HashGeneratorPageViewModel.cs:261-274`）：取 `ClipboardHelper.GetClipBoardText()`，按 tag 写入 `SecretKey`（tag=`SecretKey`）或 `Input`（tag=`Input`）。
- **打开文件** `OnOpenFileButton(string tag)`（`HashGeneratorPageViewModel.cs:278-319`）：弹 `OpenFileDialog`，过滤器见 `:285`（所有文件 / txt / js / ts / cs / java / xml / json / md / sql）；用户确认后 `File.ReadAllText(filePath)`（`:299`）读全文，按 tag 写入 `Input` 或 `SecretKey`；读失败抛 `IOException` → 提示「读取文件时出错: …」，其他异常 → 提示「发生了一个错误: …」。
  - **写入字段**：由按钮的 `CommandParameter` 决定 —— `Input` → 写 `Input`；`SecretKey` → 写 `SecretKey`。
  - **编码处理**：`File.ReadAllText(path)` **未指定编码**，即 .NET 默认 **UTF-8 + 自动识别 BOM**（`StreamReader` 默认 `detectEncodingFromByteOrderMarks=true`）。**并非 GBK/系统 ANSI**：若打开 GBK 等非 UTF-8 文本，旧版也会按 UTF-8 误读（可能乱码），这是旧版既有行为。
- 写入后经 `Input`/`SecretKey` 的 setter 触发 `QueueHashCalculation`（`HashGeneratorPageViewModel.cs:100-103` / `:113-115`），5 个哈希立即重算。

### 影响
- 新页**完全没有**这 4 个按钮（`HashGeneratorView.vue` 通读确认：输入/密钥为纯文本框 `:67-68`，全页只有 5 个「复制」按钮 `:76`）。
- 用户仍可在文本框里 Ctrl+V 手动粘贴剪贴板文本（WebView2 原生能力），**但「打开文件」没有任何替代路径** —— 无法把整个文件内容当作哈希输入（如做文件摘要校验）或当作 HMAC 密钥。对「文件哈希 / HMAC 密钥」这类常用场景是**可感知的能力缺失**。

### 建议补法（只写做什么，不写代码）
参照新工程已有组件 `Yuandl.Web/src/components/CodecWorkbench.vue` 的实现（**粘贴** `pasteInput` :78-89、**打开文件** `openFile` :91-114；模板按钮分别位于 :155「粘贴」与 :156-163「打开文件」），它已封装好走宿主桥接的写法：
- `hostApi.native.readClipboardText()` 读剪贴板、`hostApi.file.pickOpen({...})` 选文件、`hostApi.file.readText(path)` 读文本。
- **要做的**：在 `HashGeneratorView.vue` 的「输入」区和「密钥」区**各加一组**「粘贴」「打开文件」按钮，分别把结果写入 `input` / `secretKey`（对齐旧版 `CommandParameter` 的字段区分）；打开文件的过滤器对齐旧版清单（所有文件 / txt / js / ts / cs / java / xml / json / md / sql）。密钥区按钮同样只在 `isHmac` 为真（对应旧版密钥区可见性）时出现即可。
- 编码沿用既有 `hostApi.file.readText`（UTF-8/BOM）即可，与旧版 `File.ReadAllText` 默认行为一致，无需额外处理。

---

## 复核说明（未确认项 / 已查位置）
- 第 1 项：已确认「全选/反选/删除选中项」**只**出现在残留清理对话框内（`SoftManagePage.xaml:41-43`、`:129-131`；触发点 `SoftManagePageViewModel.cs:156-160`），主页面/主表格无同名或等价操作；新页 `SoftManageView.vue` 整文件无残留相关逻辑。判为「已登记差异」是按 README §6.35 把「残留扫描」整体登记为简化，颗粒度到功能而非到按钮——**若要求逐按钮登记，则该三项属于「登记颗粒度偏粗」**。
- 第 4 项：`HashGeneratorView.vue` 通读整文件（含 `<script setup>`）确认无粘贴/打开文件；`HashGeneratorPage.xaml` 与 `HashGeneratorPageViewModel.cs` 已逐一对照四处按钮定义。`CodecWorkbench.vue` 仅对**单一输入面板**实现了粘贴/打开文件（未含第二输入框），故补法是「复用其写法」而非直接复用该组件。
- README 全库检索 `粘贴|打开文件|全选|反选|刷新|删除选中` 命中的均为无关页面（`§6.26` 无、Clibpoard/垃圾清理等），确认第 3、4 项**均未登记**。
