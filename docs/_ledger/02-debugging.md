# 02 - Debugging 组未迁移页面需求卡

> 本文件覆盖 Debugging 组尚未迁移的旧页面：**ColorPickerPage / DotNetInstallPage / FrontEnvDevPage**。
> ~~ApiClientPage~~ 已结案迁出（不再是待迁页面），原始需求卡**保留**作为历史记录 —— 见下方 §1。
> 旧工程（行为基线，只读）：`E:/开发工具集/Yuandl.ToolsApp`。
> 所有 `文件:行` 均为旧工程行号，可逐条核对。功能点按"逐条"登记，不做概括合并。
>
> 编号约定：本文件内按任务给定顺序 1~4 编号（README 尚未给这些页面分配 §6.x 全局编号）。
> 🔴 **编号已冻结**：已结案的条目只加盖状态，不删行、不重排（重排会让外部引用集体失效）。

---

### 1. Http 模拟请求（ApiClientPage）—— ✅ 已结案（2026-10-10）

> **结论：不是平移，是重做。** 旧版定位是"简化 HTTP 模拟请求"，本轮按
> `实现功能清单.txt` 重做成 Postman / Bruno 量级工具。实现与差异登记见 **README §6.50**。
>
> **为什么不能按旧卡逐点对账**：本卡记的是旧版的 85 个功能点，而新页面的验收口径是**新清单**
> （四层资源树 / 变量作用域与环境继承 / 六语言代码生成 / 历史 / 五视图响应 / 多协议同批）。
> 旧版那 4 个视图（`Text` / `Html` / `Cookie` / `Response` 四个 `RadioButton`）在新页面里
> **都有对应实现**（响应面板的 正文 / 预览 / Cookie / 响应头 四视图，另加时间线），
> 唯一被有意去掉的是**旧版写死的 9 个 baidu 专用请求头**。
>
> **本卡 §"未决问题"四项的结案答复**（原文见文件末尾保留段）：
> 1. **请求名 `OneWay` 是 bug 还是有意** → 判定为**缺陷**，未搬运。新实现里节点/请求改名是
>    TwoWay（`ApiTreePanel` 的行内改名直接写模型 + `emit('dirty')`）；旧版"历史请求不允许改名"
>    从未在别处被依赖，也没有任何文案提示，属实现遗漏。
> 2. **`MethodToBackgroundConverter` 缺失是否让旧页打不开** → **不影响迁移**（已结案）。新工程
>    没有 WPF 表现层，这个概念不存在；对旧版而言它是"XAML 引用了一个未注册的资源"，属旧工程
>    自身的技术债，不需要在新工程复现。
> 3. **Raw 发送语义以哪个为准** → 采用**显式的 `Protocol` 列**：`Request_info.Protocol`
>    (`ApiProtocolEnum`) 承载"怎么组装请求"，`Raw` 只作**原始文本体**（`DataFormatEnum.Raw`）。
>    旧版"拿响应体再发一次"的隐式用法没有做成隐藏行为，改为代码/响应面板里的显式复制。
> 4. **远程 DB 是否为正式依赖** → **✅ 是**。按 D2 决策复用旧表（`RequestGroup_info` /
>    `Request_info`），并做**最小 DDL 加列**（旧版 `Raw` / `Url` 只有 `varchar(255)`，放不下
>    请求体）：`tools/migrate-apiclient-ddl.py`，幂等 + 默认 dry-run + 执行前备份。
>    基线已重新生成：`docs/_ledger/07-remote-baseline.md`（25 张表对齐）。
>
> 另外**新登记的两处旧版缺陷**（迁移时修正，属"未登记的功能删减"的反向）：
> ① 每次保存都写 `createTime`（`ApiClientPageViewModel.cs:481`）→ 创建时间被覆盖；
> ② 生成的 JS 代码 `headers` 与 `body` 之间漏逗号 → 是语法错误。
> ③ `FileHelper.FormatSize` 的 `0.##` 去尾零 + 单位只到 GB —— 新实现**逐字复刻**该口径。
>
> **本轮后续（同日晚）**：用户发 **Bruno 工作区参考图**（"这是页面布局"）→ 页面**按 Bruno 布局重排**
> （请求多页签 / 变量·代码·历史改抽屉 / 请求-响应可拖分隔 / 子页签序 `Params→Body→Headers→Auth` /
> 响应指标内联在页签行 / 正文行号槽 + JSON 着色 / 底部状态栏），并**新增认证编辑能力**
> （`ApiAuthModel` 落 `Request_info.authJson`；旧版没有认证编辑入口，认证只能手写请求头）——
> 见 README §6.50 的「Bruno 式布局」表与差异登记 **#10**。布局重构**未删减任何既有功能**
> （e2e 关键类名全部保留），页面段验证 136 → **153 项**、全绿。

- 旧路径：`Views/Pages/Debugging/ApiClientPage.xaml`（XAML 596 行 + cs 25 行 + VM 720 行）
- 页面定位：一个带左侧"请求分组/示例"树 + 右侧"URL/Params/Headers/Body + 响应区"的 Postman 式 HTTP 请求模拟器，分组与请求示例持久化到远程数据库。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 构造时初始化 HTTP 方法字典（GET/POST/PUT/DELETE/PATCH/HEAD/OPTIONS + 各自颜色） | 自动（构造函数） | `ApiClientPageViewModel.cs:127-136` | 颜色：GET `#61AFFE`、POST `#49CC90`、PUT `#FCA130`、DELETE `#F93E3E`、PATCH `#50E3C2`、HEAD/OPTIONS `#909399` |
| 2 | 构造函数末尾立即异步加载数据 `_ = OnLoadData()` | 自动（构造函数） | `ApiClientPageViewModel.cs:137` | fire-and-forget，不 await；异常会被吞 |
| 3 | 从 DB 加载分组与请求，构建 `GroupItems` 树 | 自动（构造）/ "ReLoad" 按钮 | `ApiClientPageViewModel.cs:143-175`；XAML `ApiClientPage.xaml:52` | 每次先 `IsEdit=false`、`GroupItems.Clear()`；按 `GroupId` 归组 |
| 4 | "Add Group" 新增分组 | 按钮 | `ApiClientPageViewModel.cs:580-598`；XAML `ApiClientPage.xaml:51` | 默认名"新建目录"，插入 DB 后加进树；新组 Id 回填 |
| 5 | "ReLoad" 重载数据 | 按钮（命令 `LoadDataCommand`） | 同 #3；XAML `ApiClientPage.xaml:52` | 命令名是 `LoadDataCommand`（`On` 前缀被 MVVM Toolkit 去掉） |
| 6 | 分组右键菜单 "Delete Group" | 分组节点 ContextMenu | `ApiClientPage.xaml:81`；VM `624-654` | 弹 ContentDialog 二次确认 |
| 7 | 分组右键菜单 "Edit Group" | 分组节点 ContextMenu | `ApiClientPage.xaml:82`；VM `655-659` | 置 `IsEditing=true`，文本变输入框 |
| 8 | 分组右键菜单 "New Request" | 分组节点 ContextMenu | `ApiClientPage.xaml:83`；VM `693-719` | 新建请求并预置 9 个默认 Header |
| 9 | 分组名内联编辑：回车提交 | TextBox KeyDown | `ApiClientPage.xaml:119-122`；VM `600-623` | 仅 Enter 生效；LostFocus 也绑同一命令但命令只认 Enter |
| 10 | 分组名内联编辑并保存 | 同上（Updateable RequestGroup_info） | `ApiClientPageViewModel.cs:601-623` | 仅当 `group.Id>0` 才更新；不改名则无副作用 |
| 11 | 分组行悬停显示 "…" 按钮，弹出上下文菜单 | 按钮（悬停可见） | `ApiClientPage.xaml:130-146`；VM `566-579` | `ShowContextMenuCommand` 手工 `contextMenu.IsOpen=true`，Placement=Bottom |
| 12 | 请求项显示 HTTP 方法徽标（背景色） | 自动（模板绑定） | `ApiClientPage.xaml:160-167` | 背景用 `MethodToBackgroundConverter`，**该转换器未在页面/应用级注册**（见"实现要点与风险"） |
| 13 | 请求项方法文字颜色 | 自动（模板绑定） | `ApiClientPage.xaml:165` | `MethodToColorConverter`（页面资源已声明 `:30`） |
| 14 | 点击请求名加载该请求到编辑区 | 鼠标左键（MouseBinding LeftClick） | `ApiClientPage.xaml:170-177`；VM `441-448` | 若点的是当前已加载请求（`model.Id==ApiModel.Id`）直接 return；加载时清空 `JsonResponse` 并 `IsEdit=true` |
| 15 | 请求项删除按钮（悬停可见） | 按钮 | `ApiClientPage.xaml:180-194`；VM `660-691` | 弹 ContentDialog 二次确认 |
| 16 | 方法下拉框（URL 栏）切换 HTTP 方法 | ComboBox | `ApiClientPage.xaml:219-225` | `SelectedValue` 双向绑 `ApiModel.Method`，`SelectedValuePath=Name` |
| 17 | URL 输入框 | 文本输入 | `ApiClientPage.xaml:226` | 双向绑 `ApiModel.Url` |
| 18 | "Send" 发送请求 | 按钮 | `ApiClientPage.xaml:228-230`；VM `221-426` | 见 #19~#30 分解 |
| 19 | Params 表格（勾选/键/值/描述，可加行） | DataGrid | `ApiClientPage.xaml:245-295` | 表头 CheckBox 全选/反选该表 |
| 20 | Headers 表格（勾选/键/值/描述，可加行） | DataGrid | `ApiClientPage.xaml:308-350` | 同上 |
| 21 | 表头全选 CheckBox（Params） | 表头 CheckBox | `ApiClientPage.xaml:260`；VM `181-203` | `Tag="ParamsItems"` 决定操作哪个集合 |
| 22 | 表头全选 CheckBox（Headers） | 表头 CheckBox | `ApiClientPage.xaml:323` | `Tag="HeadersItems"` |
| 23 | 表头全选 CheckBox（FormData） | 表头 CheckBox | `ApiClientPage.xaml:394` | `Tag="FormDataItems"` |
| 24 | 表头全选 CheckBox（XFormData） | 表头 CheckBox | `ApiClientPage.xaml:463` | `Tag="XFormDataItems"` |
| 25 | Body 数据格式单选：none | RadioButton | `ApiClientPage.xaml:364` | 写 `DataFormatEnum.None` |
| 26 | Body 数据格式单选：form-data | RadioButton | `ApiClientPage.xaml:365` | 写 `DataFormatEnum.FormData` |
| 27 | Body 数据格式单选：x-www-form-urlencoded | RadioButton | `ApiClientPage.xaml:366` | 写 `DataFormatEnum.XWwwFormUrlencoded` |
| 28 | Body 数据格式单选：raw | RadioButton | `ApiClientPage.xaml:367` | 写 `DataFormatEnum.Raw` |
| 29 | Body 数据格式单选：binary | RadioButton | `ApiClientPage.xaml:368` | 写 `DataFormatEnum.Binary` |
| 30 | none 占位文案 | 自动（可见性切换） | `ApiClientPage.xaml:373-375` | 文案 "This request does not have a body" |
| 31 | form-data 表格（Key + 类型下拉 文本/文件 + Value + 描述） | DataGrid 模板列 | `ApiClientPage.xaml:379-444` | Key 列含"文本/文件"ComboBox（`ValueTypeEnum`） |
| 32 | form-data 类型下拉：Text/File | ComboBox | `ApiClientPage.xaml:408-415` | `SelectedIndex="0"` 硬编码默认 Text；绑定 `ValueType` |
| 33 | form-data Value 为 Text 时显示普通输入框 | 自动（可见性切换） | `ApiClientPage.xaml:425-427` | `ValueTypeEnumToVisibilityConverter` |
| 34 | form-data Value 为 File 时显示"..."选文件按钮 | 按钮 | `ApiClientPage.xaml:430-437`；VM `504-517` | 命令 `SelectFileCommand`，参数为该行 model |
| 35 | x-www-form-urlencoded 表格（勾选/键/值/描述） | DataGrid | `ApiClientPage.xaml:449-476` | 绑 `ApiModel.XFormData` |
| 36 | raw 文本框（Consolas、可换行） | 文本框 | `ApiClientPage.xaml:480` | 双向绑 `ApiModel.Raw` |
| 37 | binary 拖拽区（DragDrop） | 拖放文件到边框 | `ApiClientPage.xaml:483-497`；VM `540-559` | 命令 `FileDropCommand`，取第一个文件，>3500KB 报错 |
| 38 | binary 区域点击选择本地文件 | 透明大按钮叠加 | `ApiClientPage.xaml:535-539`；VM `519-538` | 命令 `SelectLocalFileCommand`，>3500KB 报错 |
| 39 | binary 文件名显示（占位文案） | 自动 | `ApiClientPage.xaml:511-518` | 占位："将文件拖到此处，或点击上传"；`TargetNullValue` |
| 40 | binary 清除按钮（有文件时可见） | 按钮 | `ApiClientPage.xaml:519-526`；VM `561-565` | 命令 `ClearBinaryFileCommand` |
| 41 | binary 提示文案 | 静态文本 | `ApiClientPage.xaml:528-533` | 原文 "文件大小不能超过3500kb" |
| 42 | 响应状态码文本+颜色 | 自动（Send 后） | `ApiClientPage.xaml:557`；VM `395-396` | 成功 `#2E7D32`，失败 `#D32F2F` |
| 43 | 响应耗时文本 | 自动（Send 后） | `ApiClientPage.xaml:558`；VM `397` | 格式 `{n}ms`；异常时 `-` |
| 44 | 响应大小文本 | 自动（Send 后） | `ApiClientPage.xaml:559`；VM `406` | 用 `FileHelper.FormatSize` |
| 45 | 请求名称输入框 | 文本输入 | `ApiClientPage.xaml:562-566` | **`Mode=OneWay`**，用户键入不会写回 `ApiModel.Name`（保存行为见怪癖） |
| 46 | "Save Request" 保存示例 | 按钮 | `ApiClientPage.xaml:567-570`；VM `454-503` | 校验→组装 `Request_info`→Insert 或 Update |
| 47 | 结果显示模式：Text | RadioButton | `ApiClientPage.xaml:580` | `ResultModeEnum.Text` |
| 48 | 结果显示模式：Html | RadioButton | `ApiClientPage.xaml:581`；VM `428-435` | 切到 Html 时 `WebBrowser.NavigateToString(JsonResponse)` |
| 49 | 结果显示模式：Cookie | RadioButton | `ApiClientPage.xaml:582` | 显示 `Cookies` |
| 50 | 结果显示模式：Response | RadioButton | `ApiClientPage.xaml:583` | 显示响应头文本 `ResponseContent` |
| 51 | Text 模式用代码编辑器展示 | 自动（可见性切换） | `ApiClientPage.xaml:586` | `controls:CodeEditor`，`OpenDevTools="False"` |
| 52 | Html 模式用内嵌 WebBrowser 渲染 | 自动（可见性切换） | `ApiClientPage.xaml:587` | WPF `WebBrowser`（IE 内核） |
| 53 | Cookie 模式文本框 | 自动（可见性切换） | `ApiClientPage.xaml:588` | 绑 `Cookies` |
| 54 | Response 模式文本框（响应头） | 自动（可见性切换） | `ApiClientPage.xaml:589` | 绑 `ResponseContent` |
| 55 | Send：创建 HttpClient、按方法建请求 | Send | `ApiClientPageViewModel.cs:228-229` | `new HttpClient()`（每次新建，未复用） |
| 56 | Send：仅添加勾选的 Headers | Send | `ApiClientPageViewModel.cs:232-235` | `TryAddWithoutValidation` |
| 57 | Send：仅拼接勾选的 Query 参数到 URL | Send | `ApiClientPageViewModel.cs:238-244` | 覆盖式 `uriBuilder.Query` |
| 58 | Send：form-data 组装（文件/文本分流） | Send | `ApiClientPageViewModel.cs:249-264` | 文件用 `StreamContent` + 文件名 |
| 59 | Send：x-www-form-urlencoded 组装 | Send | `ApiClientPageViewModel.cs:266-271` | `FormUrlEncodedContent` |
| 60 | Send：raw 组装 | Send | `ApiClientPageViewModel.cs:273-275` | **用 `JsonResponse` 作为 body，而非 `ApiModel.Raw`**（见怪癖） |
| 61 | Send：binary 组装 + 扩展名→MIME 映射 | Send | `ApiClientPageViewModel.cs:277-388` | 内置近 80 个扩展名到 Content-Type 的映射；无文件时弹错误 |
| 62 | Send：读取并解码响应（按 charset，默认 utf-8） | Send | `ApiClientPageViewModel.cs:404-406` | `Encoding.GetEncoding(charset ?? "utf-8")` |
| 63 | Send：提取 Set-Cookie | Send | `ApiClientPageViewModel.cs:410-413` | 多个 cookie 用 `; ` 连接 |
| 64 | Send：异常处理（状态 Error） | Send | `ApiClientPageViewModel.cs:417-425` | 日志；`RequestStatus="Error"`，`JsonResponse="Error: {msg}"` |
| 65 | 错误提示：binary 未选文件 | Send | `ApiClientPageViewModel.cs:384` | `Notification.Error("错误", "请选择要上传的文件")` |
| 66 | 错误提示：示例名为空 | Save | `ApiClientPageViewModel.cs:459` | `Notification.Error("错误提示", "请输入示例名称")` |
| 67 | 错误提示：URL 为空或非 http(s) | Save | `ApiClientPageViewModel.cs:464` | `Notification.Error("错误提示", "请求地址不能为空")` |
| 68 | 错误提示：未建请求组（GroupId==0） | Save | `ApiClientPageViewModel.cs:470` | `Notification.Error("错误提示", "请先新建请求组")` |
| 69 | 错误提示：请求组不存在 | Save | `ApiClientPageViewModel.cs:476` | `Notification.Error("错误提示", "请求组不存在")` |
| 70 | 保存成功提示 | Save | `ApiClientPageViewModel.cs:502` | `Notification.Success("成功", "示例已保存到请求组")` |
| 71 | 错误提示：文件 >3500KB（选本地文件） | SelectLocalFile | `ApiClientPageViewModel.cs:533` | `Notification.Error("错误", "文件大小超过3500KB限制")` |
| 72 | 错误提示：文件 >3500KB（拖拽） | FileDrop | `ApiClientPageViewModel.cs:552` | 同上 |
| 73 | 分组改名成功提示 | 分组名回车 | `ApiClientPageViewModel.cs:620` | `Notification.Success("友情提示", "修改成功")` |
| 74 | 删除分组二次确认对话框 | Delete Group | `ApiClientPageViewModel.cs:629-637` | 标题"友情提示"，内容"您确定删除吗？包括所有请求"，主"确定删除"，关"取消删除" |
| 75 | 删除分组成功提示 | 确认后 | `ApiClientPageViewModel.cs:651` | `Notification.Success("友情提示", "删除成功")` |
| 76 | 删除请求二次确认对话框 | Delete Request | `ApiClientPageViewModel.cs:663-671` | 标题"友情提示"，内容"您确定删除吗？"，主"确定删除"，关"取消删除" |
| 77 | 删除请求成功提示 | 确认后 | `ApiClientPageViewModel.cs:686` | `Notification.Success("友情提示", "删除成功")` |
| 78 | 删除分组时若当前编辑项在被删组内则退出编辑 | 确认删除后 | `ApiClientPageViewModel.cs:644-648` | 置 `IsEdit=false` 并清空 `JsonResponse` |
| 79 | 删除请求时若删除的是当前编辑项则退出编辑 | 确认删除后 | `ApiClientPageViewModel.cs:680-683` | 仅置 `IsEdit=false`（不清空 JsonResponse） |
| 80 | 新建请求默认值（URL/方法/格式/名称） | New Request | `ApiClientPageViewModel.cs:710-714` | Url=`https://www.baidu.com`，Method=GET，DataFormat=None，Name=`New Request` |
| 81 | 新建请求预置 9 个 Header | New Request | `ApiClientPageViewModel.cs:698-709` | Host/User-Agent/Accept-Encoding/Accept-Language/Connection/Accept/referer/Content-Type/X-Requested-With；部分默认不勾选 |
| 82 | 主编辑区整块启用受 `IsEdit` 控制 | 自动 | `ApiClientPage.xaml:205` | 未加载/未新建时右侧整体禁用 |
| 83 | `OnSelectFileTextBoxMouseDown`（Popup 打开逻辑） | 命令（**未在 XAML 中绑定**） | `ApiClientPageViewModel.cs:209-216` | 死代码：无任何 XAML 引用，属残留 |
| 84 | `OnDataGridChecked` 批量设置勾选 | 命令 | `ApiClientPageViewModel.cs:181-203` | 由 #21~#24 表头 CheckBox 触发 |
| 85 | `Page_Loaded` 事件处理器 | 页面 Loaded | `ApiClientPage.xaml.cs:21-23`；XAML `:15` | 空实现 |

#### 交互与状态

- 初始状态：`ApiModel` 默认 `Url="https://www.baidu.com/"`（`ApiClientPageViewModel.cs:48`）；`JsonResponse` 预置一段示例 JSON（`:27-42`）；`IsEdit=false`（`:97`）；`ResultMode=Text`（`:55`）。
- 主编辑区整块由 `IsEdit` 驱动启用/禁用（`ApiClientPage.xaml:205`）；未加载任何请求时右侧不可用。
- 编辑模式进入：点击树中请求（`OnLoadRequest`）或点 "New Request"（`OnAddRequest`）。
- 请求名输入框 `Mode=OneWay`（`ApiClientPage.xaml:564`）：界面显示 `ApiModel.Name`，但用户键入不会回写模型 → "Save Request" 实际保存的仍是加载/新建时的名字（怪癖，需迁移时确认是否保留）。
- Raw 模式发送的 body 取 `JsonResponse`（响应区内容）而非 raw 输入框（`Raw` 属性）→ raw 输入框在发送时被忽略（怪癖）。
- 全选 CheckBox 的 `Tag` 字符串（`ParamsItems`/`HeadersItems`/`FormDataItems`/`XFormDataItems`）决定批量勾选的目标集合；未知 Tag 落到空集合。
- 发送后状态行：状态码文本 `"{code} {reason}"`，成功色 `#2E7D32`、失败色 `#D32F2F`；耗时 `{ms}ms`；异常时状态 `Error`、耗时与大小均为 `-`。
- 无输入校验的发送路径：URL 非法时会落入 `catch`（HttpClient 抛异常）并显示 `Error: {msg}`。
- 对话框标题/按钮文案逐字：删除分组对话框 `Title="友情提示" / Content="您确定删除吗？包括所有请求" / PrimaryButtonText="确定删除" / CloseButtonText="取消删除"`；删除请求 `Content="您确定删除吗？"`，其余相同（`ApiClientPageViewModel.cs:629-671`）。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | `RequestGroup_info`（分组）、`Request_info`（请求） | 分组/请求示例的增删改查 | SqlSugar；`Request_info.Headers/Params/FormData/XFormData` 以 `IsJson` 存储 JSON；Method/DataFormat 存枚举 |
| DB 连接 | MySQL/TiDB：`server=gateway01.ap-southeast-1.prod.aws.tidbcloud.com;Port=4000;Database=test`（`SqlSugarSetup.cs:16`） | 上述两表的宿主库 | 远程 MySQL 协议；ConfigId=`MainDb` |
| 文件目录 | 用户通过 OpenFileDialog / 拖拽选择的任意本地文件 | binary/form-data(File) 上传源 | 绝对路径字符串，存进 `ApiModel.BinaryFile`/`HeaderParamsModel.Value` |
| 网络服务 | 用户任意填写的 `http://` / `https://` URL | 实际被请求的目标 | 运行期发起，结果渲染到 Text/Html/Cookie/Response 视图 |
| AppData 目录 | 无 | — | — |

#### 外部依赖

- NuGet 包：`Yuandl.ThemeUI` 2.0.7（`Notification`、`ContentDialog`/`IContentDialogService`、`ui:DataGrid/Button/TabControl` 等样式）；`SqlSugarCore`（经 `ISqlSugarClient`）；`CommunityToolkit.Mvvm`（`[ObservableProperty]/[RelayCommand]`）；`Microsoft.Extensions.Logging`。
- 外部 CLI / 二进制：无。
- 硬件 / 设备：无。
- 网络 / 第三方 API：任意用户目标 URL；DB 端点 `gateway01.ap-southeast-1.prod.aws.tidbcloud.com:4000`（TiDB Cloud，含明文账号/密码，见风险）；Html 结果用 WPF `WebBrowser`（IE 内核）渲染，无 API Key。

#### 实现要点与风险

- **`MethodToBackgroundConverter` 未注册**：XAML `ApiClientPage.xaml:161` 使用 `{StaticResource MethodToBackgroundConverter}`，但全仓库仅在 `Converters/MethodToBackgroundConverter.cs:11` 有类定义，页面资源（`:21-31`）与 `Resources/Styles.xaml` 均无对应 `x:Key` 注册 → 该请求项模板实例化时会因找不到资源抛异常/背景缺失。迁移时必须补注册或改为直接给方法徽标着色。
- **Raw 发送用错字段**：`ApiClientPageViewModel.cs:274` 把 `JsonResponse`（响应区）当作 raw body，忽略 `ApiModel.Raw`（XAML `:480` 绑定的字段）。
- **请求名 OneWay 绑定**：`ApiClientPage.xaml:564` 导致"改名字"无效，保存的是旧名/默认名。
- **`WebBrowser` 内核为 IE**：`ApiClientPage.xaml:587`；Vue/WebView2 侧可用 iframe/WebView2，但渲染同源/脚本行为与 IE 不同。
- **HttpClient 每请求 new**：`ApiClientPageViewModel.cs:228`，无连接复用。
- **异步构造函数 `_ = OnLoadData()`**：`:137` fire-and-forget，DB 失败时无 UI 反馈。
- **`OnSelectFileTextBoxMouseDown` 为死代码**：`:209-216`，无 XAML 绑定。
- **DB 端点硬编码远程 TiDB 且含明文口令**（`SqlSugarSetup.cs:16`）——迁移后是否继续用远程库、还是改本地库需人工确认；且 `Database=test`。
- 空行/空 `GroupNameKeyDown` 的 LostFocus 行为：XAML `:123-125` 绑了 `GroupNameKeyDownCommand`，但命令只在 `Key==Enter` 时处理，LostFocus 触发的调用是空操作。

#### 未决问题

> ✅ **四项均已结案**，逐条答复见本文件 §1 标题下的结案段。以下原文保留，供核对"当时到底在问什么"。

- 请求名输入框 OneWay 是 bug 还是有意（历史请求不允许改名）？迁移时是否改为 TwoWay？
- `MethodToBackgroundConverter` 缺失是否意味着旧工程此页在"有请求项"时其实打不开/抛错？需在有数据环境实测。
- Raw 发送语义以哪个为准：`ApiModel.Raw` 还是当前 `JsonResponse`（保留"用响应体再发一次"的隐式用法）？
- 远程 DB（TiDB Cloud `test` 库）是否为正式依赖？是否需改为本地存储。

---

### 2. 取色工具（ColorPickerPage）—— ✅ 已结案（2026-10-10）

> **结论：宿主承接系统边界 + 前端承接纯逻辑（本工程最彻底的一次分层）。**
> 40 个功能点全部落地：取色引擎（`WH_MOUSE_LL` 全局钩子 + 纯 GDI 采样 + HUD 浮窗 + 放大镜）
> 归宿主 C#；颜色格式引擎 / 历史色板 / 导出 / 调色板编辑器全部前端化，参考预言机
> `tools/oracle-colorformats`（编译旧 5 个源文件 + 真 `Yuandl.ThemeUI.dll`）逐字节钉死，
> 单测 18,927 条断言。实现与差异登记见 **README §6.52**。
> 下面这张功能点表保留原文（含已被证伪的 #7 —— 剪贴板写的不是英文色名，是
> `System.Drawing.Color.Name` = ARGB 十六进制小写串，以预言机 `nameProbe` 为准）。
>
> **结案后追加的性能修正（同日）**：用户反馈"取色窗口移动时有点卡"，量化后发现瓶颈是
> **读屏的固定代价（本机 16.667ms/次 = 一个显示刷新周期）落在了错误的位置上** ——
> 旧实现把它放在 `WH_MOUSE_LL` 回调里，于是系统鼠标输入有 ~95% 的时间被挂起。
> 已改为「钩子只记位置 → 专用采样线程独占读屏 → UI 线程只挪浮窗」，
> 钩子回调 p50 **12,663µs → 2µs**。三条铁律、实测数据与未消除的残余见 **README §6.52「性能」**。

- 旧路径：`Views/Pages/Debugging/ColorPickerPage.xaml`（XAML 187 行 + cs 44 行 + VM 433 行）
- 页面定位：从屏幕任意位置取色、把颜色加入历史色板，并以 HEX/RGB/HSL 等 14 种格式展示与一键复制、导出。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 构造时订阅 ZoomWindow 三个事件 | 自动（构造函数） | `ColorPickerPageViewModel.cs:37-45` | 依赖注入 `ZoomWindow`（一个 Window）；构造函数即 `InitializeViewModel()` |
| 2 | 初始化视图模型（清空+灌两条示例色+构建格式） | 自动 | `ColorPickerPageViewModel.cs:205-223` | 见 #3/#13/#14 |
| 3 | 注入两条历史色示例 | 初始化 | `ColorPickerPageViewModel.cs:207-219` | 数据 `"254|254|254|1"`、`"204|254|204|1"`（A|R|G|B 顺序，注意不是常见 RGBA） |
| 4 | "取色" 按钮启动屏幕取色 | 按钮 | `ColorPickerPage.xaml:23-30`；VM `128-136` | 命令 `OpenColorPickerCommand`；点击后 `IsEnabledButton=false` 防重复点击 |
| 5 | 取色按钮禁/启控制 | 自动 | `ColorPickerPageViewModel.cs:78-79,133,113,145` | 取色中禁用；取到色 / 取消后恢复 |
| 6 | 屏幕取到颜色（ZoomWindow 事件） | 自动（鼠标取色） | `ColorPickerPageViewModel.cs:107-114` | 设 SelectedColor、复制 HEX 到剪贴板、加入历史、恢复按钮 |
| 7 | 取色时把颜色名复制到剪贴板 | 自动（取色） | `ColorPickerPageViewModel.cs:111` | `ClipboardHelper.CopyToClipboard(e.Name)`（`System.Drawing.Color.Name`，英文名） |
| 8 | 取色取消 | 自动（右键/取消） | `ColorPickerPageViewModel.cs:143-146` | `IsEnabledButton=true` |
| 9 | 鼠标位置变更处理（空） | 自动 | `ColorPickerPageViewModel.cs:98-100` | 空方法，无副作用 |
| 10 | 历史色板（横向 ListView，多选） | 自动/交互 | `ColorPickerPage.xaml:31-128` | `SelectionMode="Extended"`；`SelectedIndex` 双向绑 `SelectedColorIndex` |
| 11 | 命中选中色索引变更→切换当前色 | 自动 | `ColorPickerPageViewModel.cs:56-73` | `SelectedColorIndex>=0` 时 `SelectedColor = ColorsHistory[index]` |
| 12 | 历史色板随新增颜色自动滚到可见 | 自动（PropertyChanged 监听） | `ColorPickerPage.xaml.cs:23-26,32-42` | 当 `SelectedColorIndex<=0` 时 `HistoryColors.ScrollIntoView` |
| 13 | 构建全部颜色格式模型（14 种） | 初始化 | `ColorPickerPageViewModel.cs:298-391` | HEX/RGB/HSL/HSV/CMYK/HSB/HSI/HWB/NCol/CIELAB/CIEXYZ/VEC4/Decimal/HEX Int |
| 14 | 构建可展示格式集合（默认格式字符串） | 初始化 | `ColorPickerPageViewModel.cs:393-398` | 用 `ColorFormatHelper.GetDefaultFormat` 填 `FormatString`，`Convert=null` |
| 15 | 每行格式控件一键复制 | 按钮（`ColorFormatControl`） | `ColorFormatControl.xaml.cs:42-47` | `ClipboardHelper.CopyToClipboard(文本)` + `Notification.Success("友情提示","复制成功")` |
| 16 | 格式行随当前色刷新文本 | 自动（依赖属性变更） | `ColorFormatControl.xaml.cs:49-55` | 文本与 ToolTip 同步 |
| 17 | 格式行名称展示 | 自动 | `ColorFormatControl.xaml.cs:57-61` | `FormatNameTextBlock.Text`+ToolTip |
| 18 | 色板右键菜单：删除所选颜色 | 右键菜单项 | `ColorPickerPage.xaml:39-46`；VM `168-180` | 参数为 `PlacementTarget.SelectedItems` |
| 19 | 删除后自动选中相邻色 | 自动（删除后） | `ColorPickerPageViewModel.cs:256-296` | 就近选择（先向右后向左） |
| 20 | 色板右键菜单：导出→按颜色分组 | 右键菜单项 | `ColorPickerPage.xaml:52-59`；VM `186-190` | 调 `ExportColors(..., GroupExportedColorsBy.Color)` |
| 21 | 色板右键菜单：导出→按格式分组 | 右键菜单项 | `ColorPickerPage.xaml:60-68`；VM `196-200` | 调 `ExportColors(..., GroupExportedColorsBy.Format)` |
| 22 | 导出保存对话框（txt/json） | 导出 | `ColorPickerPageViewModel.cs:234-253` | Filter `Text Files (*.txt)|*.txt|Json Files (*.json)|*.json`；标题 "Save selected colors to" |
| 23 | 导出内容按扩展名写文件 | 导出 | `ColorPickerPageViewModel.cs:242-251` | `.TXT`→`ToTxt(';')`；`.JSON`→`ToJson()`；其他→空串 |
| 24 | 右键菜单可见性随历史数量 | 自动 | `ColorPickerPage.xaml:38` | `numberToVisibilityConverter`（数量>0 显示） |
| 25 | 设置按钮（当前为空实现） | 按钮 | `ColorPickerPage.xaml:129-133`；VM `119-123` | `OnOpenSettings` 空方法 → 无任何行为 |
| 26 | 颜色细节选择控件（ColorPickerControl） | 自动/交互 | `ColorPickerPage.xaml:147-156` | `SelectedColor` 双向、`SelectedColorChangedCommand` |
| 27 | 渐变颜色微调按钮（4 个色块） | 按钮 | `ColorPickerControl.xaml:36-37,201-202`；cs `248-253` | 点色块即 `SelectedColorChangedCommand.Execute(该色)` |
| 28 | 当前色按钮→弹出细节 Flyout | 按钮 | `ColorPickerControl.xaml:38`；cs `183-205` | 打开前禁用自身，`DetailsFlyout.IsOpen=true` |
| 29 | H/S/V 三个滑块调色 | Slider | `ColorPickerControl.xaml:72-130`；cs `255-287` | 三个 `ValueChanged` 各自重算颜色并刷新 |
| 30 | RGB 三个 NumberBox 调色 | NumberBox 文本变更 | `ColorPickerControl.xaml:140-167`；cs `336-350` | `IGetValueFromNumberBox` 取未提交值即时生效 |
| 31 | HEX 输入框调色 | 文本变更 | `ColorPickerControl.xaml:177-187`；cs `289-313` | 正则 `^#?([0-9A-Fa-f]{3}){1,2}$`；支持 3/6 位、可选 # |
| 32 | HEX 输入框获焦全选 | 键盘焦点 | `ColorPickerControl.xaml.cs:331-334` | `SelectAll()` |
| 33 | Flyout "选择" 按钮确认取色 | 按钮 | `ColorPickerControl.xaml:189-197`；cs `225-229` | 执行 `SelectedColorChangedCommand.Execute(_currentColor)` 并关闭 |
| 34 | Flyout 关闭回滚到原色 | 自动 | `ColorPickerControl.xaml.cs:231-241` | 关闭时恢复 `_originalColor` 及 HEX 文本 |
| 35 | SelectedColor 变更→同步内部所有控件 | 自动（依赖属性） | `ColorPickerControl.xaml.cs:60-87` | 更新 HEX/RGB/渐变/4 个色块 |
| 36 | 空历史占位视图 | 自动（数量=0 显示） | `ColorPickerPage.xaml:181-184` | 文案 "还没有颜色" + 取色图标 |
| 37 | 当前色变更→把该色提到历史最前并选中 | 命令 | `ColorPickerPageViewModel.cs:152-162` | 去重后 Insert(0)，`SelectedColorIndex=0` |
| 38 | 屏幕快照（GetScreenSnapshot） | 取色时调用 | `ColorPickerPageViewModel.cs:404-431` | **整段逻辑被注释**，实际为空操作 |
| 39 | `MyImage` 属性 | 自动 | `ColorPickerPageViewModel.cs:400-401` | 仅在有（被注释）截图时用，响应区图像占位现为空 |
| 40 | 无障碍：颜色选择器控件类型名 | 自动 | `ColorPickerControl.xaml.cs:35-38,393-405` | `GetLocalizedControlTypeCore()` 返回 "颜色选择器控件" |

#### 交互与状态

- 默认值：无历史时显示"还没有颜色"占位；初始化会灌两条灰/绿示例色，因此**初始即非空**（`ColorPickerPageViewModel.cs:208`），与占位视图实际上不会出现——除非被删空。
- `SelectedColor` 初值 `Color.FromArgb(0,0,0,1)`（几乎透明的黑，`:51`）。
- 取色流程：点"取色"→ 按钮禁用 → ZoomWindow 全屏取色 → 左键取色（触发 `MouseColorChanged`）/ 右键取消（触发 `CancelColorChanged`）→ 按钮恢复。
- 取色成功副作用三连：`SelectedColor=取到色` + 剪贴板写入英文色名 + `ColorsHistory.Add`（`:109-113`）。
- 历史色去重规则：任何来源（取色、控件确认）设置当前色，都会把该色移到历史最前（`:152-162`）。
- 删除颜色时按"就近右、再左"重选（`:276-295`）；全部删完返回 `-1`（不选中）。
- HEX 输入非法（不匹配正则）时直接 return，不改变颜色（`:296-299`）。
- 复制按钮固定提示 `Notification.Success("友情提示", "复制成功")`（`ColorFormatControl.xaml.cs:46`）。
- `OpenSettingsCommand` 无任何实现（`:119-123`）——设置按钮是空壳。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | 无 | — | — |
| 配置文件 | 无 | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | 导出时用户选定路径的 `.txt` / `.json` | 历史色导出 | `.txt` 用 `;` 分隔；`.json` 缩进 JSON `Dictionary<string,Dictionary<string,string>>` |
| 网络服务 | 无 | — | — |
| AppData 目录 | 无 | — | — |

#### 外部依赖

- NuGet 包：`Yuandl.ThemeUI` 2.0.7（控件与 `Notification`）；`CommunityToolkit.Mvvm`；`System.Drawing.Common`（`System.Drawing.Color`，WinForms/GDI 依赖）。
- 外部 CLI / 二进制：无。
- 硬件 / 设备：屏幕 + 鼠标（屏幕取色依赖全局鼠标钩子 `MouseInfoProvider`、多显示器 DPI 处理 `MonitorResolutionHelper`）。
- 网络 / 第三方 API：无（无需 Key）。

#### 实现要点与风险

- **依赖 `ZoomWindow`（WPF Window）**：`ColorPickerPageViewModel` 构造入参是 `ZoomWindow`（`ColorPickerPageViewModel.cs:37`），取色本质是全屏取色窗口 + 全局鼠标钩子（`ZoomWindow.xaml.cs:25-27,163-217`）。Vue/WebView2 无法直接复用，需要新方案（如浏览器 eyeDropper API 或系统级取色器/原生桥）。
- 取色会**自动写剪贴板**英文色名（`:111`），迁移时注意剪贴板权限与用户预期。
- `GetScreenSnapshot`/`MyImage` 是**整段注释掉的死代码**（`:404-431`），XAML 中对应图像区域也是注释（`ColorPickerPage.xaml:171-179`）——迁移可判定为"不实现"。
- 颜色格式集 14 种，依赖 `ColorFormatHelper.GetDefaultFormat`/`ColorRepresentationHelper`（`Yuandl.Extensions`），逐格式的默认字符串需原样带过去（`ColorFormatHelper.cs:644-664`）。
- 历史色去重 + 置顶语义（`:152-162`）与删除后重选算法（`:256-296`）是易错点，需逐字对齐。
- `[ObservableProperty] private bool _IsEnabledButton`（首字母大写，`:79`）——生成的属性名/绑定写法特殊（XAML 绑 `IsEnabledButton`），迁移时别按常规小写推断。
- 初始化灌示例色的 A|R|G|B 顺序易与常见 RGBA 混淆（`:208-217`）。

#### 未决问题

- "设置"按钮（`OnOpenSettings`）未来计划做什么？现为空，迁移是否保留空壳按钮。
- 屏幕取色在 Vue/WebView2 里用什么替代（浏览器 EyeDropper / 原生取色器）？是否需要跨多显示器与 DPI 支持。
- 取色自动复制到剪贴板是否要保留（浏览器环境剪贴板需用户手势）。
- 导出文件编码（`File.WriteAllText` 默认 UTF-8 无 BOM）是否需要与旧一致。

---

### 3. DotNet 版本管理（DotNetInstallPage）

- 旧路径：`Views/Pages/Debugging/DotNetInstallPage.xaml`（XAML 148 行 + cs 29 行 + VM 212 行）
- 页面定位：拉取 .NET 各版本（含已装/可装）列表，可安装 SDK/运行时、卸载，并实时输出日志。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 构造时 `Initialize()`：注册事件 + 刷新版本 | 自动（构造函数） | `DotNetInstallPageViewModel.cs:50-57,86-91` | 构造即 `await OnRefreshVersions()` |
| 2 | 注册卸载进度事件 | 自动（初始化） | `DotNetInstallPageViewModel.cs:88` | `EventName.UninstallChanged` |
| 3 | "刷新版本列表" | 按钮 | `DotNetInstallPage.xaml:33-36`；VM `136-148` | 命令 `RefreshVersionsCommand` |
| 4 | 版本列表 DataGrid（版本/最后发布/是否已装/开始/结束/路径） | 自动 | `DotNetInstallPage.xaml:43-107` | 绑 `Items`，选中绑 `SelectedVersion`，`CanUserAddRows=False` |
| 5 | "是否已安装"列 Tag 徽标（已安装/可安装） | 自动（DataTrigger） | `DotNetInstallPage.xaml:70-93` | True→"已安装"/Primary；False→"可安装"/Error |
| 6 | "路径"列：已安装显示目录，否则显示下载状态 | 自动（可见性切换） | `DotNetInstallPage.xaml:96-105` | 绑 `Directory` / `DownLoading` |
| 7 | 右键菜单：复制地址 | 菜单项 | `DotNetInstallPage.xaml:57`；VM `153-168` | 命令 `CopyCommand` |
| 8 | 右键菜单：卸载（仅已安装可见） | 菜单项 | `DotNetInstallPage.xaml:58`；VM `198-211` | 命令 `UninstallCommand`；可见性绑 `SelectedVersion.IsInstalled` |
| 9 | 右键菜单：安装（仅未安装可见，含 4 子项） | 子菜单 | `DotNetInstallPage.xaml:59-64`；VM `174-193` | 命令 `InstallCommand`，参数为 `DotNetVersionType` |
| 10 | 安装子项：SDK | 菜单项 | `DotNetInstallPage.xaml:60` | `DotNetVersionType.Sdk` |
| 11 | 安装子项：.NET 运行时 | 菜单项 | `DotNetInstallPage.xaml:61` | `DotNetVersionType.NETRuntime` |
| 12 | 安装子项：ASP.NET Core 运行时 | 菜单项 | `DotNetInstallPage.xaml:62` | `DotNetVersionType.ASPNETCoreRuntime` |
| 13 | 安装子项：.NET 桌面运行时 | 菜单项 | `DotNetInstallPage.xaml:63` | `DotNetVersionType.NETDesktopRuntime` |
| 14 | 刷新逻辑：清空→GetVersionsAsync→填充 | 刷新/初始化 | `DotNetInstallPageViewModel.cs:136-148` | 刷新前后 `IsOperationInProgress` 开关；日志追加 |
| 15 | 进度条（不确定态，操作中可见） | 自动 | `DotNetInstallPage.xaml:112-114` | 绑 `IsOperationInProgress` |
| 16 | 输出日志文本框（只读样式但 `IsReadOnly=False`） | 自动 | `DotNetInstallPage.xaml:117-129` | 绑 `OutputLog`，`Mode=OneWay`；Consolas，高150 |
| 17 | 日志文本变更→自动滚到底部 | TextChanged | `DotNetInstallPage.xaml:124-128`；VM `125-131` | 命令 `TextChangedCommand` → `TextBox.ScrollToEnd()` |
| 18 | 卸载进度事件→追加日志 | 自动（事件） | `DotNetInstallPageViewModel.cs:98-109` | 非 `UninstallEventArgs` 则记 error 日志 |
| 19 | 页面卸载→`Destroy()`：注销事件+清空 | Unloaded | `DotNetInstallPage.xaml.cs:25-28` | XAML `:15` Unloaded；清空 `Items` |
| 20 | `Page_Loaded` 事件处理器 | Loaded | `DotNetInstallPage.xaml.cs:21-23` | 空实现 |
| 21 | 复制地址：有 Directory 复制目录 | Copy | `DotNetInstallPageViewModel.cs:164-167` | `Notification.Success("复制成功", SelectedVersion.Directory)` |
| 22 | 复制地址：无 Directory 复制下载地址字典 | Copy | `DotNetInstallPageViewModel.cs:158-163` | 拼接 `key=value`；无则 `Notification.Error("友情提示","无下载地址可用")` |
| 23 | 安装：未选版本报错 | Install | `DotNetInstallPageViewModel.cs:177-181` | `Notification.Error("友情提示", "请选择要安装的版本")` |
| 24 | 安装：该类型无下载地址报错 | Install | `DotNetInstallPageViewModel.cs:182-186` | `Notification.Error("友情提示", "{类型描述}{版本}不存在")` |
| 25 | 安装：调用管理器安装并刷新 | Install | `DotNetInstallPageViewModel.cs:188-192` | `InstallVersionAsync` 后 `await OnRefreshVersions()` |
| 26 | 卸载：未选版本仅写日志 | Uninstall | `DotNetInstallPageViewModel.cs:201-205` | `OutputLog += "请选择要卸载的版本\n"`（注意：**不是**弹窗） |
| 27 | 卸载：调用管理器卸载并刷新 | Uninstall | `DotNetInstallPageViewModel.cs:207-210` | 同上模式 |
| 28 | 复制成功提示 | Copy | `DotNetInstallPageViewModel.cs:166` | `Notification.Success("复制成功", Directory)` |
| 29 | 管理器：查询已装 SDK（`dotnet --list-sdks`） | 内部（GetVersionsAsync） | `DotNetVersionManager.cs:77-88` | 解析 `版本 [目录]` |
| 30 | 管理器：按缓存策略取版本（1 天内用缓存） | 内部 | `DotNetVersionManager.cs:92-110` | `IsModifyTimeGreaterThanOneDay()` 判定 |
| 31 | 管理器：远程抓取版本表 + 并行取下载链接 | 内部 | `DotNetVersionManager.cs:185-317` | 解析 dotnet.microsoft.com 表格 |
| 32 | 管理器：安装（下载安装包+提权静默安装） | 内部 | `DotNetVersionManager.cs:447-471` | `RunWithElevation(tempPath, "/S /v/qn")` |
| 33 | 管理器：下载安装包（流式，30min 超时） | 内部 | `DotNetVersionManager.cs:485-523` | 保存到 `%TEMP%` |
| 34 | 管理器：卸载（读注册表→删除项→清残留） | 内部 | `DotNetVersionManager.cs:536-572` | `reg delete` + `Program Files\dotnet` 清理 |
| 35 | 管理器：发布卸载/安装进度事件 | 内部 | `DotNetVersionManager.cs:724-731` | 事件 `UninstallChanged`，驱动页面日志 |

#### 交互与状态

- 进入页面即自动刷新版本列表（`Initialize` → `OnRefreshVersions`）。
- `IsOperationInProgress` 控制进度条显示与（隐含）操作态；刷新/安装/卸载均会在首尾开关。
- 安装/卸载是否可用由 `SelectedVersion.IsInstalled` 决定：已装→显示"卸载"，未装→显示"安装"子菜单（`DotNetInstallPage.xaml:58-59`）。
- 日志区绑定 `OutputLog`（`Mode=OneWay`）；文本框 `IsReadOnly="False"`（可编辑但内容不回写）。
- 未选版本时：安装走弹窗纠错，卸载只写一行日志（两种不一致的处理，迁移需保留）。
- 卸载触发系统级操作（需管理员）；安装通过 `RunWithElevation` 提权运行安装包。
- 页面离开时 `Destroy()` 注销事件，避免旧 VM 继续收进度。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | `DotNet_Version` | 缓存各 .NET 版本信息（安装状态/下载地址/发布日期） | SqlSugar；`DownLoad` 以 `IsJson` 存储；`Version` 为 double |
| DB 连接 | MySQL/TiDB：`gateway01.ap-southeast-1.prod.aws.tidbcloud.com:4000 / Database=test`（`SqlSugarSetup.cs:16`） | 上表宿主库 | 远程 MySQL 协议 |
| 注册表 | HKLM 卸载信息（`PeekAppListFromRegistry` 扫描的 .NET 组件项）＋ `reg delete "{BaseKeyName}" /f` | 卸载时定位与删除 .NET 组件注册项 | 由 `PeekAppListService` 读，`DotNetVersionManager.cs:541,603` 删 |
| 文件目录 | `%TEMP%\dotnet-*.exe`（安装包）、`%ProgramFiles%\dotnet`（残留清理）、`app.InstallSource` 目录 | 下载/安装/卸载清理 | 路径来自下载 URL 文件名与注册表 InstallSource |
| 网络服务 | `https://dotnet.microsoft.com` 及下载 `thank-you`/安装包 URL | 抓取版本表、下载安装包 | 需 User-Agent 伪装（`DotNetVersionManager.cs:47,190,384`） |
| AppData 目录 | 无 | — | — |

#### 外部依赖

- NuGet 包：`HtmlAgilityPack`（解析官方下载页，`DotNetVersionManager.cs:1,196-202`）；`SqlSugarCore`；`Yuandl.ThemeUI` 2.0.7（`Notification`、`ui:DataGrid/Tag`）；`CommunityToolkit.Mvvm`。
- 外部 CLI / 二进制：`dotnet` CLI（`dotnet --list-sdks`，`DotNetVersionManager.cs:77`）；`reg`（`reg delete ... /f`，`:603`）；下载得到的 .NET 安装程序（`.exe`，静默参数 `/S /v/qn`）。
- 硬件 / 设备：无。
- 网络 / 第三方 API：Microsoft 官方下载站（`dotnet.microsoft.com`、`download.visualstudio.microsoft.com` 等重定向下载地址），**无需 API Key**。

#### 实现要点与风险

- **需要管理员权限**：安装靠 `RunWithElevation`（触发 UAC），卸载靠写注册表/删 `Program Files`；旧 `app.manifest` 现为 `asInvoker`（README §"app.manifest" 记录），受限时安装/卸载会失败。
- 版本抓取是**爬 HTML**（依赖页面结构），微软改版即失效（`DotNetVersionManager.cs:202,397,414`）。
- 缓存策略"1 天内不联网"（`:97`），迁移要决定前端是否沿用。
- 卸载用 `reg delete` + 目录清理，破坏性强，属高危操作；Vue 侧多半需改为调用本地服务/脚本。
- 页面日志"未选版本只写日志不弹窗"（`:201-205`）与安装的弹窗纠错不一致，迁移需原样保留。
- `Version` 是 `double`（`DotNet_Version.cs:20`），`10.0.305`→`10.0` 会被截断（`FormatVersionNumber` 只取 major.minor，`DotNetVersionManager.cs:354-357`）。
- 进度条为不确定态（`IsIndeterminate`），真实进度只在日志文本中体现。

#### 未决问题

- 迁移后安装/卸载如何落地（本地服务/脚本/直接调用 is 权限）？是否仍依赖爬取 MS 官网。
- 是否继续使用远程 TiDB `test` 库缓存版本，还是本地缓存。
- 卸载的注册表/文件清理范围是否要在新版保留（危险操作）。

---

### 4. 环境部署（FrontEnvDevPage）

- 旧路径：`Views/Pages/Debugging/FrontEnvDevPage.xaml`（XAML 73 行 + cs 38 行 + VM 762 行）
- 页面定位：一键部署 Node.js/前端（pnpm/npm 淘宝源、全局目录）+ Android（Java/Android SDK）开发环境：建目录、装 pnpm、写系统环境变量与 Path，并输出日志。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 构造时初始化可用磁盘列表 | 自动（构造函数） | `FrontEnvDevPageViewModel.cs:105-115,251-284` | 只收集 `DriveType.Fixed`；失败退化为 `C:\`、`D:\` |
| 2 | 构造时初始化 7 个部署步骤 | 自动 | `FrontEnvDevPageViewModel.cs:114,120-245` | 见 #8~#15 |
| 3 | 部署根目录下拉框（盘符） | ComboBox | `FrontEnvDevPage.xaml:28` | `ItemsSource=AvailableDrives`，`SelectedItem=RootDir` |
| 4 | 默认根目录 | 自动 | `FrontEnvDevPageViewModel.cs:91,269-272,279-282` | 属性默认 `"D:\\"`；若有盘且为空取第一个固定盘 |
| 5 | 进度条（百分比） | 自动 | `FrontEnvDevPage.xaml:37` | 绑 `ProgressValue`，样式 `ProgressBarPrimary` |
| 6 | 进度文本（居中粗体） | 自动 | `FrontEnvDevPage.xaml:38` | 绑 `ProgressText`；初值"准备就绪" |
| 7 | "开始部署" | 按钮 | `FrontEnvDevPage.xaml:41`；VM `310-454` | 命令 `ExecuteDeploymentCommand`，参数为 `LogTextBox` |
| 8 | 步骤1：创建目录结构 | 部署步骤 | `FrontEnvDevPageViewModel.cs:124-146` | 建 `{Root}pnpm\{storeDir,globalDir,globalBinDir,state,cache}`、`{Root}npm\{prefix,cache}` |
| 9 | 步骤2：全局安装 pnpm | 部署步骤 | `FrontEnvDevPageViewModel.cs:147-154` | `cmd.exe /c npm i -g pnpm` |
| 10 | 步骤3：设置 npm/pnpm 淘宝源 | 部署步骤 | `FrontEnvDevPageViewModel.cs:155-164` | registry 设为 `http://registry.npm.taobao.org` |
| 11 | 步骤4：配置 npm/pnpm 全局目录 | 部署步骤 | `FrontEnvDevPageViewModel.cs:165-185` | pnpm store/global/global-bin/state/cache-dir、npm prefix/cache |
| 12 | 步骤5：设置 JAVA_HOME | 部署步骤 | `FrontEnvDevPageViewModel.cs:186-194` | `{Root}Android\Java\jdk-17` |
| 13 | 步骤6：设置 Android 相关环境变量 | 部署步骤 | `FrontEnvDevPageViewModel.cs:195-219` | ANDROID_HOME / ANDROID_SDK_ROOT / ANDROID_SDK_HOME / ANDROID_AVD_HOME |
| 14 | 步骤7：配置系统 Path | 部署步骤 | `FrontEnvDevPageViewModel.cs:220-243` | `%JAVA_HOME%\bin`、platform-tools、emulator、scrcpy、pnpm\globalBinDir |
| 15 | 步骤勾选框（可自由勾选） | CheckBox | `FrontEnvDevPage.xaml:51-57` | 绑 `DeploymentSteps`，`IsChecked=IsSelected`，ToolTip=Arguments |
| 16 | 权限提示卡文案 | 静态 | `FrontEnvDevPage.xaml:50,58` | "部署步骤（可自由勾选）："；红字提示需管理员+重启命令行 |
| 17 | 日志输出框（可换行/制表） | 自动 | `FrontEnvDevPage.xaml:64-70` | 绑 `LogText`，`AcceptsReturn/Tab` |
| 18 | "取消" 按钮 | 按钮 | `FrontEnvDevPage.xaml:42`；VM `460-491` | 命令 `CancelDeploymentCommand`，`IsEnabled=CanCancel` |
| 19 | 执行前重置状态 | 自动 | `FrontEnvDevPageViewModel.cs:290-298` | `IsExecuting=true`、`CanCancel=true`、清空日志、进度归零 |
| 20 | 重入保护 | 自动 | `FrontEnvDevPageViewModel.cs:313-314` | `IsExecuting` 为真则 no-op |
| 21 | 管理员权限检查 + 继续确认对话框 | 部署开始 | `FrontEnvDevPageViewModel.cs:322-342,502-514` | 非管理员弹 `MessageBox` 询问是否继续 |
| 22 | 根目录不存在校验 | 部署开始 | `FrontEnvDevPageViewModel.cs:344-355` | 不存在则写日志并终止 |
| 23 | 逐步执行（跳过未勾选、更新进度、异常中止） | 部署执行 | `FrontEnvDevPageViewModel.cs:365-421` | 每步后 `await Task.Delay(2000)` |
| 24 | 单步失败处理 | 执行中 | `FrontEnvDevPageViewModel.cs:388-411` | 未取消则中止后续步骤并写日志 |
| 25 | 取消处理（杀进程 + 取消令牌） | Cancel | `FrontEnvDevPageViewModel.cs:462-490` | `Kill()` + `CancellationTokenSource.Cancel()` |
| 26 | 执行命令（异步捕获 stdout/stderr） | 内部 | `FrontEnvDevPageViewModel.cs:658-721` | `UseShellExecute=false`；每行经 `FixEncodingIssues` |
| 27 | 创建目录（含权限错误处理） | 内部 | `FrontEnvDevPageViewModel.cs:522-549` | 已存在则记"目录已存在" |
| 28 | 设置机器级环境变量并回读校验 | 内部 | `FrontEnvDevPageViewModel.cs:558-593` | `Environment.SetEnvironmentVariable(..., Machine)` + 回读比对 |
| 29 | 追加系统 Path（去重） | 内部 | `FrontEnvDevPageViewModel.cs:601-649` | `currentPath.Contains(pathToAdd)` 已存在则跳过 |
| 30 | 日志线程安全追加 | 内部 | `FrontEnvDevPageViewModel.cs:728-736` | `_textBox.Dispatcher.Invoke` |
| 31 | 命令输出编码修正 | 内部 | `FrontEnvDevPageViewModel.cs:744-759` | `Encoding.Default`→UTF8 重解码 |
| 32 | 部署完成提示 | 部署完成 | `FrontEnvDevPageViewModel.cs:437` | `Notification.Success("部署完成", "环境部署已完成！\n\n注意：环境变量设置需要重新启动命令行窗口才能生效。")` |
| 33 | 部署失败提示 | 异常 | `FrontEnvDevPageViewModel.cs:447` | `Notification.Error("部署失败", "环境部署过程中发生错误: {msg}")` |
| 34 | 部署完成汇总日志 | 完成 | `FrontEnvDevPageViewModel.cs:424-432` | 逐行写结果总结 |
| 35 | `Page_Loaded` 事件处理器 | Loaded | `FrontEnvDevPage.xaml.cs:34-37`；XAML `:10` | 空实现（注释说明可扩展） |

#### 交互与状态

- 初始：`RootDir="D:\\"`（`:91`），`ProgressText="准备就绪"`（`:55`），`CurrentStep="未开始"`（`:61`），`CanCancel=false`（`:79`）。
- 部署流程状态机：`IsExecuting` 为真时"开始部署"直接 return（重入保护）；执行结束 `finally` 里 `IsExecuting=false` 且 **`CanCancel=true`**（即部署完成后"取消"按钮仍可点 ⇒ 怪癖，`:449-453`）。
- 进度：`ProgressValue = (int)((i+1.0)/steps.Count*100)`（`:378`）——按"步骤序号/总步数"，**忽略 `DeploymentStep.ProgressWeight`**。
- 每一步执行后固定 `await Task.Delay(2000)`（`:420`）。
- 未勾选步骤会写"⏭️ 跳过: {描述}"并 continue（`:370-374`）。
- 非管理员时：先写警告日志，再弹 `MessageBox` 询问"是否继续执行部署？"；选非 Primary 则记"❌ 部署操作已由用户取消"并终止（`:329-341`）。
- 取消：置 `_isCancellationRequested=true`，杀当前进程（`WaitForExit(500)`），取消令牌；当前步骤结束后跳出循环并写"⏹️ 部署操作已被用户取消。"（`:414-418`）。
- 所有日志用 emoji 前缀（🚀/📁/✅/❌/⚠️/⏭️/🔄/🎉/💡/🔴），迁移需逐字保留。
- 环境变量写入 `EnvironmentVariableTarget.Machine`（写 HKLM 系统环境，需管理员）。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | 无 | — | — |
| 配置文件 | 无 | — | — |
| 注册表 | HKLM 系统环境变量：`HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment`（经 `Environment.SetEnvironmentVariable(Machine)` 写入） | JAVA_HOME / ANDROID_* / Path | 写入后回读校验 |
| 文件目录 | `{RootDir}pnpm\{storeDir,globalDir,globalBinDir,state,cache}`、`{RootDir}npm\{prefix,cache}`、`{RootDir}Android\Java\jdk-17`、`{RootDir}Android\android-sdk`、`{RootDir}Android\scrcpy` | 创建/配置开发环境目录 | 目录路径拼接（注意拼接用 `RootDir + "pnpm"` 依赖 RootDir 带尾分隔符，如 `D:\`） |
| 网络服务 | `http://registry.npm.taobao.org`（npm/pnpm registry） | 设置镜像源 | 由 `pnpm/npm config set registry` 写入用户级配置 |
| AppData 目录 | 无（环境变量与目录由上面各项覆盖） | — | — |

#### 外部依赖

- NuGet 包：`Yuandl.ThemeUI` 2.0.7（`MessageBox`/`Notification`/`ui:Card`）；`Microsoft.Extensions.Logging`（未用 CommunityToolkit 命令生成器以外的东西）。（本页 VM 无 SqlSugar、无 HtmlAgilityPack）
- 外部 CLI / 二进制：`cmd.exe`、`npm`、`pnpm`（需系统已装 Node.js/npm，否则步骤2会失败）。
- 硬件 / 设备：无。
- 网络 / 第三方 API：淘宝 npm 镜像 `http://registry.npm.taobao.org`（无需 Key，注意是 http 明文且该域名现代已迁移至 `registry.npmmirror.com`）。

#### 实现要点与风险

- **需要管理员权限**：写 `EnvironmentVariableTarget.Machine` 与改系统 Path，非管理员会失败（代码会写警告但继续）。
- **路径拼接脆弱**：`$"{RootDir}pnpm"` 等直接字符串拼接（`:132-142`），要求 `RootDir` 以分隔符结尾（下拉框来源 `DriveInfo.Name` 恰好是 `D:\`），若根目录变成无尾斜杠则拼错。
- **只支持固定盘**：`DriveType.Fixed` 过滤（`:262`），可移动盘/U 盘不可作为根目录。
- **取消按钮状态 bug**：`finally` 里把 `CanCancel` 又设回 `true`（`:452`），部署完成后"取消"仍可点。
- **进度权重未用**：`ProgressWeight` 定义了但计算只按步骤序号（`:378`）。
- 每步固定等 2 秒（`:420`），无真实进度，纯"表演式"进度条。
- `FixEncodingIssues` 用 `Encoding.Default`→UTF8 重解码（`:750-752`），在纯 ASCII 输出下可能反而损坏；`StandardOutputEncoding` 被注释掉（`:672-673`），中文可能乱码。
- 命令输出实时性依赖 `OutputDataReceived` 的 `tcs.SetResult`（收到 null 即视为完成，`:678-682`）。
- 环境变量/Path 修改**不可撤销**（没有回滚），属高影响操作。
- 淘宝源用 http 且为旧域名（`:155-162`），迁移时是否更新需确认。

#### 未决问题

- 新版是否仍要直接写系统级环境变量（Vue/WebView2 无权限），还是改为生成脚本/调本地服务？
- 是否更新 registry 到 `registry.npmmirror.com` 并改 https。
- 步骤权重 `ProgressWeight` 是否有意保留（当前被忽略）。
- "取消完成后仍可点"是否需要修正（保留旧行为还是修复）。
- 是否需要支持非固定盘/自定义路径。

---

## 附：被依赖的服务 / Helper 清单（供新工程对照实现）

| 依赖 | 命名空间 / 位置 | 涉及页面 | 说明 |
| --- | --- | --- | --- |
| `Notification`（`Error/Success`） | `Yuandl.ThemeUI.Controls`（全局 using `Usings.cs:12`） | 1/2/3/4 | 第三方 UI 库的 toast 通知 |
| `ContentDialog` / `IContentDialogService` | `Yuandl.ThemeUI.*` | 1 | 删除分组/请求二次确认 |
| `MessageBox`（`ShowDialogAsync`） | `Yuandl.ThemeUI.Controls`（`FrontEnvDevPageViewModel.cs:6`） | 4 | 非管理员继续确认 |
| `ClipboardHelper.CopyToClipboard` | `Yuandl.Extensions.Helpers/ClipboardHelper.cs:42` | 2/3 | 剪贴板写入（含重试与 Win32 回退） |
| `FileHelper.FormatSize` | `Yuandl.Common/Helper/FileHelper.cs:516` | 1 | 响应大小格式化 `0.## B/KB/MB/GB` |
| `ColorFormatHelper`（HSV/默认格式等） | `Yuandl.Extensions/Helpers/ColorFormatHelper.cs` | 2 | 14 种格式的默认串与换算 |
| `ColorRepresentationHelper` | `Yuandl.Extensions/Helpers/ColorRepresentationHelper.cs` | 2 | MediaColor→字符串、色名本地化 |
| `SerializationHelper`（`ConvertToDesiredColorFormats/ToTxt/ToJson`） | `Yuandl.Extensions/Helpers/SerializationHelper.cs:47,121,152` | 2 | 导出分组与序列化 |
| `ColorFormatModel` / `GroupExportedColorsBy` | `Yuandl.Extensions/Models/ColorFormatModel.cs`、`SerializationHelper.cs:13` | 2 | 格式模型与分组枚举 |
| `ZoomWindow` / `ZoomWindowViewModel` / `ZoomViewHelper` / `MouseInfoProvider` | `Yuandl.ToolsApp/Views/ZoomWindow.xaml.cs` 等 | 2 | 屏幕取色窗口与全局鼠标钩子 |
| `IDotNetVersionManager` / `DotNetVersionManager` | `Yuandl.Extensions/Services/` | 3 | .NET 版本查询/安装/卸载（爬官网 + 提权安装） |
| `DotNetVersion`（VMModel）/ `DotNet_Version`（DB 实体） | `Yuandl.Entity/VMModel/InstallItem.cs`、`Yuandl.Entity/Models/DotNet_Version.cs` | 3 | 版本信息模型与持久化实体 |
| `EventService` / `EventName.UninstallChanged` / `UninstallEventArgs` | `Yuandl.Extensions/Common/EventService.cs`、`Events/UninstallEventArgs.cs` | 3 | 安装/卸载进度事件总线 |
| `DeploymentStep` | `Yuandl.Entity/ExtModels/DeploymentStep.cs` | 4 | 部署步骤定义（含 `Action` 委托、`ProgressWeight`） |
| `CommandParameters` | `Yuandl.ToolsApp/Models/CommandParameters.cs` | 1 | `OnSelectFileTextBoxMouseDown`（死代码）参数类型 |
| `ISqlSugarClient`（SqlSugarScope，ConfigId=`MainDb`） | `Yuandl.Extensions/ServiceExtensions/SqlSugarSetup.cs:11-43` | 1/3 | 主库为 **远程 MySQL/TiDB**（`SqlSugarSetup.cs:16`） |
| ApiClient/DB 实体 | `ApiHttpRequest`/`ApiGroupModel`/`HeaderParamsModel`/`HttpMethodModel`、`Request_info`/`RequestGroup_info` | 1 | 树模型与持久化实体 |
| 相关枚举 | `HttpMethodEnum`/`DataFormatEnum`/`ValueTypeEnum`/`ResultModeEnum`/`DotNetVersionType` | 1/3 | 见 `Yuandl.Entity/Enums/` |
| 转换器 | `MethodToBackgroundConverter`（**未注册**）、`MethodToColorConverter`、`ValueToSizeConverter`、`number(Inverted)ToVisibilityConverter`、`Boolean(Inverted)ToVisibilityConverter`、各枚举转换器 | 1/2/3 | `Resources/Styles.xaml:8-20` 注册大部分；`MethodToBackgroundConverter` 缺注册 |
