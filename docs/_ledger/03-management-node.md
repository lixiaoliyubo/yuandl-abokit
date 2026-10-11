# 03 · Management / Node 页面迁移需求卡

> 来源：旧工程 `E:/开发工具集/Yuandl.ToolsApp`（只读基线），逐页通读 XAML + code-behind + ViewModel 后立账。
> 目标：新工程 `E:/Yuandl.ToolsApp.Vue`（WPF 宿主 + Vue3/WebView2）功能等价迁移，**绝不删减旧功能**。
>
> 说明：旧工程数据库为**远端 TiDB（MySQL 协议）**，由 `Yuandl.Extensions/ServiceExtensions/SqlSugarSetup.cs:16` 硬编码连接串（`server=gateway01.ap-southeast-1.prod.aws.tidbcloud.com:4000;Database=test`）。所有 `_sql.Queryable<Xxx>()` 均为该库中的表。以下各页"DB 表"均指此处。

---

### 1. AI 助手（ChatPage）—— ✅ 已结案（2026-10-10）

- 旧路径：`Views/Pages/Management/ChatPage.xaml`（XAML 176 行 + cs 18 行 + VM 370 行）
- 页面定位：多会话 AI 聊天页，左侧会话列表 + 右侧消息流，支持多 AI 平台/模型切换、流式回复、消息持久化到数据库。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 左侧"新建会话"按钮 | 点击按钮 | `ChatPage.xaml:39-44` + VM `ChatPageViewModel.cs:160-179` | Icon=Add24；`CreateSessionCommand` |
| 2 | 会话列表展示（名称加粗 + 内容摘要省略号） | 数据绑定 | `ChatPage.xaml:46-67` | ListView，`ItemsSource=Sessions`，ItemTemplate 两个 Run/TextBlock |
| 3 | 会话切换（SelectionChanged） | 选中会话 | `ChatPage.xaml:50-54` + VM `ChatPageViewModel.cs:317-322` | 事件触发器调 `SelectedSessionChangedCommand`（经 BindingProxy），再 `LoadMessages` |
| 4 | 消息列表渲染（按角色左右对齐） | 数据绑定 | `ChatPage.xaml:78-114` | `ItemsControl ItemsSource=Messages`；`HorizontalAlignment` 走 `ChatRoleAlignmentConverter` |
| 5 | 消息角色名本地化显示 | 数据绑定 | `ChatPage.xaml:96` + `Converters/ChatRoleNameConverter.cs:22-28` | user→"我"、assistant→"AI 助手"、system→"系统"、其他→"未知" |
| 6 | 消息右键"复制"菜单项 | 右键 Card → 复制 | `ChatPage.xaml:83-90` + VM `ChatPageViewModel.cs:340-348` | Icon=SelectAllOff24；`CommandParameter={Binding Content}` |
| 7 | 复制前做蛇形命名转换 | 复制命令内部 | VM `ChatPageViewModel.cs:344-345` | **怪癖**：先 `StringHelper.GenSnakeString(str)` 再写剪贴板，非原样复制 |
| 8 | 复制成功通知 | 复制后自动 | VM `ChatPageViewModel.cs:347` | `Notification.Success("复制成功")`（无副标题） |
| 9 | AI 平台下拉框 | 选择平台 | `ChatPage.xaml:127-134` + VM `ChatPageViewModel.cs:80-88` | ItemsSource=`AIPlatformType` 枚举（DeepSeek/GiteeAI/AliyunAI/Siliconflow），DisplayMemberPath=Description，SelectedValuePath=Value；默认 `GiteeAI`（VM:79） |
| 10 | 平台变更 → 重载模型列表 | 属性 setter 自动 | VM `ChatPageViewModel.cs:80-88` | setter 内 `_ = LoadChatAiModels()` |
| 11 | AI 模型下拉框 | 选择模型 | `ChatPage.xaml:135-140` | `ItemsSource=ChatAiModels`，`SelectedItem=SelectedChatAiModel`，SelectedIndex=0，宽 250 |
| 12 | 输入框（多行、实时回写） | 键盘输入 | `ChatPage.xaml:142-149` | `InputMessage` TwoWay、`UpdateSourceTrigger=PropertyChanged`，高度 100 |
| 13 | 回车发送 | 文本框按 Enter | `ChatPage.xaml:151` | KeyBinding → `SendMessageCommand`，参数=MessageScroller |
| 14 | Ctrl+回车发送 | 文本框按 Ctrl+Enter | `ChatPage.xaml:152-156` | 同上；**注意**与 #13 同时存在，回车也会触发 |
| 15 | 加载指示环 | `IsLoading` 自动 | `ChatPage.xaml:160-163` | `ProgressRing`，`Visibility` 经 `BooleanToVisibilityConverter` |
| 16 | "发送"按钮 | 点击 | `ChatPage.xaml:164-171` + VM `ChatPageViewModel.cs:186-311` | 命名 `SubmitBtn`，Appearance=Primary，Icon=Send24，参数=MessageScroller |
| 17 | 发送中按钮变为"停止"（取消生成） | 再次点击发送按钮 | VM `ChatPageViewModel.cs:190-199` | 通过 `button.Tag==1` 判定：停止时 `cancellationToken.Cancel()` 并复位 |
| 18 | 发送前置校验 | 自动 | VM `ChatPageViewModel.cs:202-203` | `InputMessage` 空 或 `SelectedSession` 空 或 `SelectedChatAiModel` 空 → 直接 return（无提示） |
| 19 | 保存用户消息入库 | 发送时 | VM `ChatPageViewModel.cs:219-231` | 写 `ChatMessageInfo`（Role=user），再 `Messages.Add` |
| 20 | 拉取历史消息上下文 | 发送时 | VM `ChatPageViewModel.cs:234-238` | 同会话 `OrderByDescending(Sort).Take(100)`，再按 CreateTime 升序（VM:243） |
| 21 | 构建 AI 请求参数 | 发送时 | VM `ChatPageViewModel.cs:241-253` | MaxTokens=2000、Temperature=0.7、TopP=0.7、Stream=true、`ResponseFormat.Type=JsonObject`（**怪癖**：聊天却强制 JSON 对象格式） |
| 22 | 更新会话信息入库 | 发送时 | VM `ChatPageViewModel.cs:255-264` | **Bug/怪癖**：`sessionInfo.Provider = request.Model`（把 Model 写进了 Provider），ModifyBy="admin" |
| 23 | 追加 AI 占位消息 | 发送时 | VM `ChatPageViewModel.cs:271-274` | 新增 assistant 消息后清空输入框 |
| 24 | 流式接收 AI 回复 | 异步 | VM `ChatPageViewModel.cs:277-290` | `ChatStreamAsync` 逐条 `aiModel.Content += choice.Delta?.Content`，每片 `ScrollToEnd` |
| 25 | AI 错误信息回填 | 流式出错 | VM `ChatPageViewModel.cs:286-289` | `_aiProvider.ErrorMsg` 非空 → 覆盖为消息内容 |
| 26 | 保存 AI 回复入库 | finally 自动 | VM `ChatPageViewModel.cs:305-309` | 无论成功失败都写 `ChatMessageInfo` |
| 27 | 发送异常处理 | 自动 | VM `ChatPageViewModel.cs:292-296` | 捕获后 `aiModel.Role="system"`，仅记日志（无 UI 提示） |
| 28 | 滚动到底部 | 发送/流式/切换时 | VM `ChatPageViewModel.cs:329-333` | `ScrollViewer.ScrollToEnd()` 走 Dispatcher |
| 29 | 加载模型列表失败通知 | 自动（构造/换平台） | VM `ChatPageViewModel.cs:151-152` | `Notification.Error("友情提示", $"获取模型列表失败：{_aiProvider.ErrorMsg}")` |
| 30 | 默认模型优先选择 | 自动 | VM `ChatPageViewModel.cs:147` | 优先含 "Coder" 且 "Instruct" 的模型，否则空串 |
| 31 | 会话列表初始化加载 | 构造时自动 | VM `ChatPageViewModel.cs:104-130` | 构造调用 `LoadSessions()`（先 `LoadChatAiModels`，再按 CreateTime 倒序查 `ChatSessionInfo`） |
| 32 | 新建会话默认值 | 新建时 | VM `ChatPageViewModel.cs:163-178` | SessionId=Guid("N")，Name=新会话+时间戳，**Provider 硬编码 "DeepSeek"、Model 硬编码 "deepseek-chat"**，插入后置顶并选中 |
| 33 | 切换会话加载消息 | 自动 | VM `ChatPageViewModel.cs:355-369` | 按 SessionId 查 `ChatMessageInfo`，`OrderBy(Sort)` 后填充 |

#### 交互与状态
- 平台枚举默认 `AIPlatformType.GiteeAI`（VM:79），切换平台即触发模型列表重载。
- `IsLoading` 控制加载环显隐；发送期间按钮文字在"发送"/"停止"间切换（靠 `Button.Tag` 整型旗标，非绑定）。
- 校验规则（静默）：输入为空 / 未选会话 / 未选模型 → 直接 return，无任何提示。
- 错误提示原文（逐字）：`"获取模型列表失败：{ErrorMsg}"`（Error，标题"友情提示"）；`"复制成功"`（Success，无副标题）。
- 会话切换走 `SelectedSessionChangedCommand`；`SelectedSession==null` 时不做任何事。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | `ChatSessionInfo` | 会话主表（Id/SessionId/Name/Provider/Model/Content/CreateTime/ModifyTime/ModifyBy） | 远端 TiDB（MySQL），SqlSugar |
| DB 表 | `ChatMessageInfo` | 消息表（SessionId/Role/Content/Sort/CreateTime） | 同上 |
| 配置文件 | `appsettings.json` | 存放 AI 平台 API Key | 读取键 `AiApiKeys.GiteeAI` / `AiApiKeys.AliyunAI` / `AiApiKeys.Siliconflow`（`ServiceCollectionExtension.cs:163-181`）；DeepSeek 无 Key |
| 网络服务 | `https://ai.gitee.com/api/v1/`、`https://dashscope.aliyuncs.com/compatible-mode/v1/`、`https://api.siliconflow.cn/v1/`、`https://api.deepseek.com/v1/` | 模型列表 / 流式对话 | GET `models`、POST `chat/completions`（`ServiceCollectionExtension.cs:116-139`） |
| 注册表 | 无 | — | — |
| 文件目录 | 无 | — | — |

#### 外部依赖
- NuGet 包：`Microsoft.Extensions.Http` 9.0.2（HttpClient）；UI 依赖 `Yuandl.ThemeUI` 2.0.7；`SqlSugar` 由 `Yuandl.Extensions` 提供。
- 外部 CLI / 二进制：无。
- 硬件 / 设备：无。
- 网络 / 第三方 API：Gitee AI、阿里云通义（DashScope 兼容模式）、SiliconFlow、DeepSeek；**需 API Key**，键名逐字为 `AiApiKeys.GiteeAI`、`AiApiKeys.AliyunAI`、`AiApiKeys.Siliconflow`。

#### 实现要点与风险
- `appsettings.json` 中三把 Key 为**明文硬编码**（`appsettings.json:3-5`），迁移到 Web 端需改为宿主注入，禁止把密钥打进前端。
- 复制功能会做蛇形命名转换（`GenSnakeString`），并非原样复制，前端易漏。
- 会话更新把 `Provider` 写成 `Model`（VM:260），是既有 Bug，迁移须**等价保留**还是修正需人工确认。
- `ResponseFormat=JsonObject` 对聊天场景异常，需确认是否继续下发。
- 取消依赖 `ThemeUI.Button.Tag` 与 `FindName("SubmitBtn")`（VM:190），前端需重做取消机制。
- 回车与 Ctrl+回车都绑定发送；用户可能期望"回车换行"，迁移时需确认。

#### 未决问题
- 会话 Provider/Model 的 Bug 行为是否原样保留。
- `GenSnakeString` 复制转换是否为新需求所需，还是应当改为原样复制。
- 消息列表是否需要在流式期间节流渲染（旧实现每片都 ScrollToEnd）。

> **结案答复**（2026-10-10，迁移完成，实现细节见 README §6.53）：
>
> 1. **`Provider` 写成 `Model` 的 Bug → 原样保留**。该列在本页只读不显，保留即可与旧库既有行同形；
>    改掉反而让"同一会话在旧版与新版留下的行不一样"。已在实体与页面两处注释登记。
> 2. **`GenSnakeString` → 原样保留**（"复制"菜单项在旧版就是这个行为，用户可能已在依赖它）。
>    前端自带一份逐行移植（`utils/chat.ts` 的 `genSnakeString`），**不复用** `stringUtils.snakeCase`
>    （后者按大小写分词，语义不同）。想原样复制应新增入口，而不是悄悄改掉旧入口。
> 3. **流式期间不做额外节流**。旧版每片 `Dispatcher.Invoke(ScrollToEnd)`，新版每片调 `scrollToEnd()`，
>    但用 `nextTick` 把同一批次内的多次请求合并成一次滚动赋值 —— 观感等价、少做重复赋值。
>    7 类"非内容帧"已由宿主过滤，前端收到的 payload 都是非空正文，不会出现空气泡重绘。
> 4. **新增两处必须澄清的旧版行为**（原卡未列，实测才发现）：
>    - **取消不一定把角色变 `system`**：`while (!reader.EndOfStream && !token.IsCancellationRequested)`
>      在两次读取之间看到取消就直接退出（不抛异常），角色保持 `assistant`；只有令牌落在
>      令牌感知读取期间才抛 `OperationCanceledException`。**取消是常态路径、异常才是例外**。
>    - **`[DONE]` 不终止循环**（只是 `continue`），靠连接关闭才结束 —— 故 `[DONE]` 之后的帧
>      仍会被当正文收下（预言机场景 1 已取证，两边一致）。
> 5. **密钥不进前端**：旧版把三把 Key 明文放在 exe 同目录 `appsettings.json`，新版沿用该文件位置
>    （迁就既有部署），但**整条 AI 请求链路在宿主**，前端只知道"平台名 + 模型名"。
>    该文件同时含远程 TiDB 明文口令 —— 已在本卡与 README §6.53 两处写明**建议轮换**。

---

### 2. 鼠标键盘录制（MouseKeyPage）

- 旧路径：`Views/Pages/Management/MouseKeyPage.xaml`（XAML 139 行 + cs 36 行 + VM 485 行）
- 页面定位：全局录制鼠标/键盘操作生成脚本，保存到数据库，并可按脚本回放（可倒计时/循环），支持开始/停止全局快捷键。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 页面 Loaded/Unloaded 生命周期 | 进入/离开页面 | `MouseKeyPage.xaml:12` + `MouseKeyPage.xaml.cs:20-35` | Loaded 订阅 `MainWindow.Closed`；Unloaded 调 `ViewModel.Close()` |
| 2 | 关闭主窗口时清理 | 主窗口 Closed | `MouseKeyPage.xaml.cs:26-30` | `ViewModel.Close()` + `ViewModel.Items.Clear()` |
| 3 | "录制键盘"复选框 | 勾选 | `MouseKeyPage.xaml:30` → `RecordKeyboard`（默认 true，VM:58） | — |
| 4 | "录制鼠标"复选框 | 勾选 | `MouseKeyPage.xaml:31` → `RecordMouse`（默认 true，VM:64） | — |
| 5 | "隐藏当前窗口"复选框 | 勾选 | `MouseKeyPage.xaml:32` → `HideWin`（默认 true，VM:76） | 录制时最小化并隐藏主窗口 |
| 6 | "立即开始/停止执行"按钮 | 点击 | `MouseKeyPage.xaml:33-46` + VM `MouseKeyPageViewModel.cs:353-379` | 内容随 `IsStart` 切换；`StartBtnCommand` |
| 7 | 开始录制逻辑 | 开始按钮/快捷键 | VM `MouseKeyPageViewModel.cs:354-379` | 置 `SelectedItem=new ObMockActtion()`、`IsStart=true`；若隐藏则隐藏主窗口；若录制鼠标则挂 `_mouseHook.OnMouseEvent` |
| 8 | 停止录制逻辑 | 再次点按钮 | VM `MouseKeyPageViewModel.cs:356-368` | 恢复主窗口（Show/Normal），`Close()` |
| 9 | "开始快捷键" ShortcutControl | 点击弹出快捷键对话框 | `MouseKeyPage.xaml:59` + 控件 `Controls/ShortcutControl/ShortcutControl.cs` | `HotkeySettings={Binding StartShortcut,TwoWay}` |
| 10 | "停止快捷键" ShortcutControl | 同上 | `MouseKeyPage.xaml:63` | 绑定 `StopShortcut` |
| 11 | 快捷键对话框：保存 | 对话框主按钮 | `ShortcutControl.cs:214-237` | PrimaryText="保存"，仅当组合有效才写入 |
| 12 | 快捷键对话框：重置 | 对话框次按钮 | `ShortcutControl.cs:238-243` | SecondaryText="重置"，回退到上次有效值 |
| 13 | 快捷键对话框：取消 | 关闭按钮 | `ShortcutControl.cs:244-246` | CloseText="取消" |
| 14 | 快捷键校验/错误提示 | 组合无效时 | `ShortcutDialogContentControl.xaml:53-58` | InfoBar "无效快捷键"（Error） |
| 15 | Alt Gr 干扰警告 | 组合含 Alt+Ctrl 无 Win | `ShortcutDialogContentControl.xaml:60-65` + `ShortcutControl.cs:192,273` | InfoBar "Alt Gr 可能干扰快捷键"（Warning） |
| 16 | 快捷键对话框说明文案 | 常驻 | `ShortcutDialogContentControl.xaml:67-77` | "只有以 Windows 键、Ctrl、Alt 或 Shift 开头的快捷键才有效." |
| 17 | 脚本列表 | 数据绑定 | `MouseKeyPage.xaml:69-81` | ListBox，`DisplayMemberPath=ActionName`，Placeholder"脚本列表"，`ItemsSource=Items` |
| 18 | 选中脚本（SelectionChanged） | 选中列表项 | `MouseKeyPage.xaml:76-80` + VM `MouseKeyPageViewModel.cs:214-228` | 调 `ListBoxChangedCommand`，拷贝为可编辑的 `ObMockActtion` |
| 19 | "添加/修改"面板运行中禁用 | `IsRun` 自动 | `MouseKeyPage.xaml:85-96` | 运行脚本时整块 StackPanel `IsEnabled=False` |
| 20 | 当前脚本文本框 | 编辑/查看 | `MouseKeyPage.xaml:97` → `SelectedItem.CurrentScript` | 高 200，Placeholder"当前脚本" |
| 21 | 脚本命名文本框 | 编辑 | `MouseKeyPage.xaml:100` → `SelectedItem.ActionName` | Placeholder"脚本名称"，宽 240 |
| 22 | "循环执行"复选框 | 勾选 | `MouseKeyPage.xaml:103`（`x:Name=LoopExecution`） | **注意**：勾选状态未绑定 VM 的 `LoopExecution`，仅作 Count 输入框的启用开关 |
| 23 | 循环次数输入框 | 编辑 | `MouseKeyPage.xaml:105` → `SelectedItem.Count`，`IsEnabled` 绑 `LoopExecution.IsChecked` | 未勾选则禁用 |
| 24 | "倒计时"复选框 | 勾选 | `MouseKeyPage.xaml:108`（`x:Name=DelayExecution`） | 同上，未绑定 VM，仅控制 StartTime 输入启用 |
| 25 | 执行时间输入框 | 编辑 | `MouseKeyPage.xaml:110` → `SelectedItem.StartTime` | 单位秒；未勾选"倒计时"则禁用 |
| 26 | "重置"按钮 | 点击 | `MouseKeyPage.xaml:114` + VM `MouseKeyPageViewModel.cs:233-238` | `ResetBtnCommand`：清空选中并 `Init()` 刷新列表 |
| 27 | "删除"按钮 | 点击 | `MouseKeyPage.xaml:115` + VM `MouseKeyPageViewModel.cs:192-208` | `DeleteBtnCommand`，Appearance=Error |
| 28 | "保存"按钮 | 点击 | `MouseKeyPage.xaml:116` + VM `MouseKeyPageViewModel.cs:157-187` | `SaveBtnCommand`，Appearance=Success |
| 29 | "执行/停止"按钮 | 点击 | `MouseKeyPage.xaml:117-130` + VM `MouseKeyPageViewModel.cs:243-348` | 内容随 `IsRun` 切换；`RunCommand`，ToolTip"执行脚本" |
| 30 | 剩余时间显示 | `IsRun` 时自动 | `MouseKeyPage.xaml:132-135` | 显示 `LoopDown`，`Visibility` 绑 `IsRun` |
| 31 | 保存校验（无选中/无脚本/无名称） | 保存时 | VM `MouseKeyPageViewModel.cs:161-175` | 三条 Warning，均标题"友情提示" |
| 32 | 保存成功通知 | 保存后 | VM `MouseKeyPageViewModel.cs:186` | `Notification.Success("友情提示","保存成功")` |
| 33 | 脚本入库（新增/更新） | 保存时 | VM `MouseKeyPageViewModel.cs:176-183` | Id>0 更新，否则插入取回标识 |
| 34 | 删除校验（未选中） | 删除时 | VM `MouseKeyPageViewModel.cs:195-199` | Warning "请先选中一行" |
| 35 | 删除成功/失败通知 | 删除后 | VM `MouseKeyPageViewModel.cs:201-207` | Success"删除成功" / Error"删除失败" |
| 36 | 执行脚本（含倒计时/循环） | 点击执行 | VM `MouseKeyPageViewModel.cs:257-347` | 外层循环 `SelectedItem.Count`，内层逐秒 `LoopDown--`；解析脚本行 |
| 37 | 脚本行解析：鼠标动作回放 | 执行时 | VM `MouseKeyPageViewModel.cs:276-328` | 按 `MockTypeEnum.Mouse` + `MouseButtonEnum` 分派左/右/中/滚轮/侧键按下抬起双击 |
| 38 | 脚本行解析：键盘动作回放 | 执行时 | VM `MouseKeyPageViewModel.cs:329-335` | `KeyboardMockHelper.KeyDown/KeyUp`，中间 `Thread.Sleep(100)` |
| 39 | 执行完成通知 | 执行结束 | VM `MouseKeyPageViewModel.cs:340-347` | Success "执行完成"（Dispatcher.Invoke） |
| 40 | 取消执行 | 再次点执行 | VM `MouseKeyPageViewModel.cs:246-251` | 取消 `tokenSource` |
| 41 | 执行校验（未选中） | 执行时 | VM `MouseKeyPageViewModel.cs:252-256` | Warning "请先选中一行" |
| 42 | 鼠标钩子录制 | 录制中鼠标事件 | VM `MouseKeyPageViewModel.cs:386-399` | 忽略 Node/Move；脚本行格式 `Mouse,{Button},{Delta},{X},{Y}\n` |
| 43 | 键盘钩子录制 | 录制中键盘事件 | VM `MouseKeyPageViewModel.cs:456-475` | 命中开始/停止快捷键则触发按钮；否则记录 `Keyboard,{keys}\n` |
| 44 | 快捷键初始化（种子数据） | 构造时 | VM `MouseKeyPageViewModel.cs:404-424` | 查 `Keyboard_Info`（PageType="MouseKeyPage"、KeyType=Page）；无则插入默认：start=Alt+Win+Code60，stop=Alt+Win+Code64 |
| 45 | 快捷键持久化 | 快捷键变更 | VM `MouseKeyPageViewModel.cs:431-440` | `UpdateableData` 更新 `Keyboard_Info.Value` |
| 46 | 快捷键全局匹配 | 全局键盘钩子 | VM `MouseKeyPageViewModel.cs:456-475` | `HotkeyCode.TryParseFromCmd` 比对 start/stop |
| 47 | 停止录制清理 | 离开页面/关闭窗口 | VM `MouseKeyPageViewModel.cs:480-484` | `IsStart=false`，解绑鼠标钩子 |
| 48 | 脚本列表初始化 | 构造/保存/删除后 | VM `MouseKeyPageViewModel.cs:445-449` | 查 `Mock_Acttion` 全表填充 `Items` |

#### 交互与状态
- 关键状态：`IsStart`（录制中）、`IsRun`（回放中）、`LoopDown`（剩余倒计时秒）。
- 默认值：`RecordKeyboard=true`、`RecordMouse=true`、`HideWin=true`、`LoopDown=0`、`Count=1`、`StartTime=0`。
- 联动：`IsRun=true` 时"添加/修改"面板整体禁用；`LoopExecution`/`DelayExecution` 复选框仅控制各自输入框 `IsEnabled`（**不写回 VM**）；`IsRun` 控制"剩余时间"行显隐与执行按钮文字。
- 错误/提示原文（逐字，标题均"友情提示"）：`"没有可保存的脚本"`（×2）、`"保存名称不能为空"`、`"保存成功"`、`"请先选中一行"`（删除与执行各一处）、`"删除成功"`、`"删除失败"`、`"执行完成"`。
- 记录格式：鼠标 `Mouse,{按钮},{Delta},{X},{Y}\n`；键盘 `Keyboard,{Key1+Key2}\n`。
- 快捷键默认种子：start=Alt+Win+虚码60，stop=Alt+Win+虚码64。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | `Mock_Acttion` | 录制脚本表（ActionName/CurrentScript/StartTime/Count） | 远端 TiDB（MySQL） |
| DB 表 | `Keyboard_Info` | 页面快捷键表（PageType/ActionType/Value/KeyType=Page） | 同上，Value 为 `HotkeyCode` 的 JSON |
| 配置文件 | 无 | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | 无 | — | — |
| 网络服务 | 无 | — | — |

#### 外部依赖
- NuGet 包：`Yuandl.ThemeUI` 2.0.7（UI + ContentDialog）；DB 用 SqlSugar（由 `Yuandl.Extensions` 提供）。
- 外部 CLI / 二进制：无。
- 硬件 / 设备：**全局鼠标钩子**（`Yuandl.Extensions.Mouse.MouseHook` / `MouseMockHelper`）、**全局键盘钩子**（`KeyboardMonitor` / `KeyboardMockHelper` / `GlobalKeyboardHookEventArgs`）——依赖 Win32 低级钩子。
- 网络 / 第三方 API：无。

#### 实现要点与风险
- 全局键鼠钩子是纯 Win32 能力（WH_MOUSE_LL / WH_KEYBOARD_LL），WebView2 前端**无法直接实现**，须由宿主 C# 侧继续提供，Vue 通过消息桥调用。
- "循环执行""倒计时"两个 CheckBox **未绑定 VM 属性**（仅作输入框开关），VM 里 `LoopExecution` 属性实际未被 UI 使用——迁移时不要误以为是完整功能。
- 执行回放每次按键 `Thread.Sleep(100)`、每行 `Task.Delay(200)`，是硬编码节流。
- `StartShortcut`/`StopShortcut` setter 的 `nameof` 写错（StopShortcut 里写 `nameof(StartShortcut)`，VM:126），属既有小瑕疵。
- 快捷键种子数据写入是**副作用**（首次进页面可能写库），迁移需保留"首次自动初始化"语义。
- 录制脚本不含鼠标移动轨迹（Node/Move 被忽略），回放鼠标为绝对坐标点击。

#### 未决问题
- 全局钩子在新架构下由宿主承担，需确认宿主与 Vue 的通信协议。
- "循环执行/倒计时"复选框状态不落库也不落 VM，是否应补齐。
- 快捷键对话框（保存/重置/取消 + 校验提示）在新前端是沿用 WPF 弹窗还是重做，需确认。

---

### 3. 视频管理（VideoManagePage）

- 旧路径：`Views/Pages/Management/VideoManagePage.xaml`（XAML 138 行 + **cs 506 行** + VM 94 行）
- 页面定位：批量导入本地视频（文件/文件夹），用 OpenCV 抽帧生成缩略图，写入数据库并按关键词/目录/格式/时间条件分页检索，双击播放。
- **重要**：本页业务逻辑几乎全在 code-behind（`VideoManagePage.xaml.cs`），VM 近乎空壳。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 页面加载初始化 | 页面 Loaded 自动 | `VideoManagePage.xaml:12` + `VideoManagePage.xaml.cs:38-51` | 加载 `video_names` 去重填 `VideoFolder`；`VideoFormat` 填扩展名；调 `KeyItemsLoad` |
| 2 | 搜索框 | 输入 | `VideoManagePage.xaml:28` | `AutoSuggestBox` 命名 `videoName`，Placeholder"Search..."，无自动联想逻辑 |
| 3 | "搜索"按钮 | 点击 | `VideoManagePage.xaml:30` + cs `156-186` | `Search_Click`，Appearance=Primary |
| 4 | "条件筛选"按钮 | 点击 | `VideoManagePage.xaml:31` + VM `VideoManagePageViewModel.cs:63-69` | `ButtonClickCommand`，仅把 `IsFlyoutOpen=true` |
| 5 | "添加文件"按钮 | 点击 | `VideoManagePage.xaml:32` + cs `239-271` | `AddVideoFile_Click`，Appearance=Warning |
| 6 | "添加文件夹"按钮 | 点击 | `VideoManagePage.xaml:33` + cs `277-329` | `AddVideoFolder_Click`，Appearance=Warning |
| 7 | "打开设置"（齿轮）按钮 | 点击 | `VideoManagePage.xaml:34-38` + cs `336-348` | Icon=Settings20，打开 `KeywordManage` 关键词窗口 |
| 8 | 条件筛选 Flyout | `IsFlyoutOpen` | `VideoManagePage.xaml:39-79` | Placement=Center |
| 9 | 创建时间起止 DatePicker | 选择 | `VideoManagePage.xaml:53-54` | `CreateStartTime` / `CreateEndTime` |
| 10 | 访问(修改)时间起止 DatePicker | 选择 | `VideoManagePage.xaml:58-59` | `ModifyStartTime` / `ModifyEndTime` |
| 11 | 所在目录下拉 | 选择 | `VideoManagePage.xaml:63-69` | `VideoFolder` 集合，ItemTemplate 宽 160 |
| 12 | 视频格式下拉 | 选择 | `VideoManagePage.xaml:71-77` | `VideoFormat` 集合 |
| 13 | 关键词 Toggle 列表 | 勾选/取消 | `VideoManagePage.xaml:83-94` + cs `217-232` | `ItemsSource=KeyItems`；Checked/Unchecked 分别增删 `KeyItems.Value`（私有 `KeyItems` 字段），含 `Console.WriteLine` 调试输出 |
| 14 | 右键菜单"删除" | 列表项右键 | `VideoManagePage.xaml:103-107` + cs `61-75` | Icon=Delete24；删文件 + `video_info` + `video_names` + `video_keywords` |
| 15 | 右键菜单"打开" | 列表项右键 | `VideoManagePage.xaml:108-112` + cs `77-94` | 打开 `MediaPlayer` 窗口（屏幕居中） |
| 16 | 右键菜单"打开所在文件夹" | 列表项右键 | `VideoManagePage.xaml:113-117` + cs `96-104` | `Process.Start("explorer.exe", /select,...)` |
| 17 | 无限滚动分页加载 | 垂直滚动到底部 | `VideoManagePage.xaml:99` + cs `109-144` | 每次 +1 页、每页 100；返回不足 100 视为加载完；加载完再滚动弹 Snackbar |
| 18 | 视频卡片点击 | 点击卡片 | `VideoManagePage.xaml:127` + cs `146-149` | `CardButtons_Click` **空实现**（仅注释） |
| 19 | 视频卡片双击播放 | 双击卡片 | `VideoManagePage.xaml:127` + cs `502-505` | `CardButtons_MouseDoubleClick` → 转调 `OpenFile_Click` |
| 20 | 搜索结果渲染 | 数据绑定 | `VideoManagePage.xaml:100` | ListBox `ItemsSource=Videos`，WrapPanel 布局 |
| 21 | 搜索执行（分页重置） | 点击搜索 | cs `156-186` | `Videos.Clear()`、`PagrIndex=1`，异步查询后 `AddRange` |
| 22 | 组合查询（多条件+关键词计数） | 搜索/翻页 | cs `188-216` | 多表 LeftJoin + MergeTable + GroupBy + `Count==KeyItems.Count`（关键词需全含）+ `ToPageListAsync(页,100)` |
| 23 | 非空条件生效 | 查询时 | cs `197-211` | `WhereIF`：目录 Contains、格式相等、名称 Contains、创建/修改时间 Between |
| 24 | 添加文件对话框 | 点击添加文件 | cs `241-269` | `OpenFileDialog`，过滤 `videoExtensions`，多选 |
| 25 | 添加文件夹对话框 | 点击添加文件夹 | cs `279-329` | `OpenFolderDialog` 多选，初始目录=我的文档，递归搜视频文件 |
| 26 | 目录不存在异常 | 添加文件夹 | cs `308-311` | `throw new Exception("目录不存在.")` |
| 27 | 打开关键词管理窗口 | 点击齿轮 | cs `336-348` | `KeywordManage(db)`，无边框、居中、ShowDialog；关闭后 `KeyItemsLoad()` |
| 28 | 关键词列表加载 | 加载/设置返回 | cs `52-57` | 查 `keywords_info`，取 `SelectedValue=true` |
| 29 | 文件数据入库（并发+抽帧） | 添加文件/文件夹 | cs `355-500` | 分组 100、多 Task 并发；`video_info` 去重按 videoPath |
| 30 | 视频抽帧生成缩略图 | 入库时 | cs `386-431` | OpenCV `VideoCapture` 读帧；路径含 `\Av\` 时随机取一帧；`Cv2.ImWrite` 写 jpg |
| 31 | 缩略图输出目录 | 入库时 | cs `386` | `{AppContext.BaseDirectory}\thumbnail\{目录名}\{文件名}.jpg` |
| 32 | 目录名拆分入库（video_names） | 入库时 | cs `456-467` | 按 `-` 拆分 folder 生成 `video_names` 记录 |
| 33 | 关键词关联入库（video_keywords） | 入库时 | cs `469-480` | 路径含关键词 Value 则建立 `video_keywords` |
| 34 | 批量写库（关键字/名称） | 全部任务完成 | cs `485-498` | 补插 Id==0 记录；Snackbar 显示耗时 |
| 35 | 关键词设置窗口：新增 | 关键词窗口"添加" | `Controls/KeywordManage.xaml.cs:37-69` | MessageBox 输入，按 `-/ ,|` 拆分，写入 `keywords_info` |
| 36 | 关键词设置窗口：删除 | 关键词窗口"删除" | `KeywordManage.xaml.cs:77-95` | 删除选中行 |
| 37 | 关键词设置窗口：确定/取消 | 关键词窗口 | `KeywordManage.xaml.cs:97-107` | 确定收集 `SelectedValue=true`；取消回滚 |
| 38 | 无法打开视频文件提示 | 抽帧失败 | cs `391-395` | `Notification.Error("提示消息","无法打开视频文件!")` |
| 39 | 无法读取视频帧提示 | 读取空帧 | cs `416-420` | `Notification.Error("提示消息","无法读取视频帧!")` |
| 40 | 搜索异常提示 | 查询异常 | cs `178-184` | `Notification.Error("错误消息",$"出现异常: {ex.Message}")` |
| 41 | 添加文件/文件夹异常弹窗 | 导入异常 | cs `262-268` / `321-327` | `MessageBox` 标题"错误消息"，内容 `"出现异常: {ex.Message}"` |
| 42 | 加载完成提示 | 滚动到底且已完 | cs `134` | Snackbar `"友情提示"/"已加载完成"`（Success） |
| 43 | 全部导入完成提示 | 导入结束 | cs `497` | Snackbar `"提示消息"/"全部线程已完成,耗时：{秒}秒"`（Success） |
| 44 | VM 删除视频（未接线） | 无（未被 XAML 调用） | VM `VideoManagePageViewModel.cs:76-79` | `DeleteVideoCommand` 仅从集合移除 |
| 45 | VM 打开设置（空实现） | 无 | VM `VideoManagePageViewModel.cs:54-56` | `OnOpenSettingsClick` 空体 |
| 46 | VM 页面导航回调（空实现） | 导航 | VM `VideoManagePageViewModel.cs:84-93` | `OnNavigatedTo/From` 空体 |

#### 交互与状态
- 分页状态：`PagrIndex`（页面级 int）+ `isComplete` 布尔（cs:107-108）。
- 查询分页大小固定 100（cs:214）。
- 导入按钮处理期间 `IsEnabled=false`（搜索、添加文件、添加文件夹）。
- 关键词为"与"语义：需同时命中全部选中关键词才返回（cs:211 `a.Count == KeyItems.Count`）。
- 错误/提示原文（逐字）：`"无法打开视频文件!"`、`"无法读取视频帧!"`、`"出现异常: {ex.Message}"`、`"已加载完成"`、`"全部线程已完成,耗时：{秒}秒"`、`throw "目录不存在."`。
- 视频扩展名过滤集（cs:23）：`.mp4 .avi .mkv .mov .wmv .flv .mpeg .mpg rm rmvb m4v`（**注意** `rm`、`rmvb` 缺前导点，为既有 Bug）。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | `video_info` | 视频主表（videoName/videoPath/videoFolder/videoImg/videoType/Width/Height/CreateTime/ModifyTime） | 远端 TiDB（MySQL） |
| DB 表 | `keywords_info` | 关键词表（Value/SelectedValue） | 同上 |
| DB 表 | `video_names` | 目录名表（videoId/videoName） | 同上 |
| DB 表 | `video_keywords` | 视频-关键词多对多（VideoId/KeywordId） | 同上 |
| 文件目录 | `{AppContext.BaseDirectory}\thumbnail\{目录}\{文件}.jpg` | 缩略图输出 | 本地磁盘，OpenCV 写图 |
| 文件目录 | 用户选择的视频文件/文件夹 | 导入来源 | `OpenFileDialog` / `OpenFolderDialog` |
| 外部程序 | `explorer.exe` | "打开所在文件夹" | `Process.Start("/select, 路径")` |
| 网络服务 | 无 | — | — |
| 注册表 | 无 | — | — |
| 配置文件 | 无 | — | — |

#### 外部依赖
- NuGet 包：`OpenCvSharp4` 4.10.0.20241108、`OpenCvSharp4.Extensions` 4.10.0.20241108、`OpenCvSharp4.runtime.win` 4.10.0.20241108、`OpenCvSharp4.WpfExtensions` 4.10.0.20241108（抽帧/写图）；`Yuandl.ThemeUI` 2.0.7（UI）；`SqlSugar`（由 `Yuandl.Extensions` 提供）。
- 外部 CLI / 二进制：`explorer.exe`（系统自带）；OpenCvSharp 运行时原生库（`OpenCvSharp4.runtime.win`）。
- 硬件 / 设备：无（依赖本地磁盘文件系统）。
- 网络 / 第三方 API：无。

#### 实现要点与风险
- **业务逻辑集中在 code-behind（506 行）**，VM 基本空壳（仅集合属性 + 两个空命令），迁移时不要只按 VM 预算工作量。
- 无 `INavigableView` 数据之外的 MVVM；大量 `x:Name` 直接引用（`videoName`、`CreateStartTime` 等），前端需重建为状态对象。
- OpenCV 抽帧 + 缩略图落盘是 WPF 宿主能力，Vue 端无法直接做，须由宿主暴露接口。
- 视频播放用 WPF `MediaElement`（`Controls/MediaPlayer`），浏览器/WebView2 的 `<video>` 编解码支持范围不同（如 `.rm/.rmvb/.wmv/.flv` 大概率不支持），需评估。
- `videoExtensions` 中 `rm`/`rmvb` 无点号，导致过滤匹配不生效（既有 Bug）。
- 导入用多线程 + 三把锁（lockObj1/2/3），抽帧写入顺序、去重并发需谨慎。
- 搜索 `WhereIF` 依赖控件 `.Text`（`VideoFormat.Text` 等），前端需以选中值为准。
- `CardButtons_Click` 为空，单击无行为，仅双击播放。

#### 未决问题
- 浏览器无法播放的格式（rm/rmvb/wmv/flv）如何处理。
- 含 `\Av\` 路径随机帧的特殊逻辑是否需要保留。
- `KeywordManage` 关键词管理整套弹窗（增删/确定取消）是否一并迁移。
- 缩略图目录 `{BaseDirectory}\thumbnail` 在新架构下的落点。

---

### 4. 首页（HomePage）

- 旧路径：`Views/Pages/Node/HomePage.xaml`（XAML 120 行 + cs 36 行 + VM 162 行）
- 页面定位：收藏/快捷导航卡片墙，每张卡片展示图标/标题/描述/快捷键，可点击导航或设置全局快捷键。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | 卡片墙渲染 | 数据绑定 | `HomePage.xaml:24-118` | `ItemsControl ItemsSource=ItemsSource`，WrapPanel 固定 ItemWidth=310/ItemHeight=130 |
| 2 | 卡片图标 | 数据绑定 | `HomePage.xaml:57` | `SymbolIcon Symbol={Binding Icon}` |
| 3 | 卡片标题 | 数据绑定 | `HomePage.xaml:59-65` | `Mode=OneTime` |
| 4 | 卡片描述 | 数据绑定 | `HomePage.xaml:69-78` | 自动换行 + 省略号 |
| 5 | 卡片快捷键控件（可设置） | 点击卡片上的 ShortcutControl | `HomePage.xaml:66` + `ShortcutControl.cs` | `ShowSet=True`，`HotkeySettings={Binding Shortcut}`，`HotkeyChangedCommand` 指向 VM |
| 6 | 卡片底部快捷键可视化 | 数据绑定 | `HomePage.xaml:94-105` | 经 `HotkeyCodeToListConverter` 转列表，`KeyVisual`（TextOnly、禁用态显示） |
| 7 | 点击卡片导航 | 左键按下 | `HomePage.xaml:29-34` + VM `HomePageViewModel.cs:92-107` | `PreviewMouseLeftButtonDown` → `NavigateButtonCommand`（经 BindingProxy） |
| 8 | 导航逻辑 | 命令内部 | VM `HomePageViewModel.cs:93-107` | 若源为 ShortcutControl 则忽略；否则取 `DataContext` 的 `NavigationCard`，`_window.Navigate(navigation.Name)` |
| 9 | 快捷键设置保存 | 卡片快捷键对话框保存 | VM `HomePageViewModel.cs:113-138` | 命令 `OnHotkeyChanged` |
| 10 | 快捷键重复校验 | 设置时 | VM `HomePageViewModel.cs:123-127` | 与他人 `KeyboardValue` 相同 → `Notification.Error("友情提示","快捷键设置重复")` |
| 11 | 快捷键保存成功提示 | 设置后 | VM `HomePageViewModel.cs:137` | `Notification.Success("成功","快捷键设置已保存")` |
| 12 | 卡片数据加载 | 导航进入页面 | VM `HomePageViewModel.cs:82-86,144-161` | `OnNavigatedTo` → `OnLoadData`，查 `NavigationCard`（`Status=true`） |
| 13 | Shortcut JSON 反序列化 | 加载时 | VM `HomePageViewModel.cs:149-157` | 空则 new；非空 `item.Shortcut.ToJson().ToObject<HotkeyCode>()`（**怪癖**：先 ToJson 再 ToObject，冗余） |
| 14 | 全局快捷键导航 | 全局键盘钩子 | `Views/MainWindow.xaml.cs:67-84` | **不在本页**：主窗口监听全局键盘，命中 `NavigationCard.KeyboardValue` 即 `Navigate(Name)` |
| 15 | 页面 Loaded（空） | 页面加载 | `HomePage.xaml:14` + `HomePage.xaml.cs:32-35` | 空实现 |
| 16 | 导航离开回调 | 导航 | VM `HomePageViewModel.cs:74-77` | 仅 `Debug.WriteLine` |
| 17 | VM 冗余属性（未在 XAML 使用） | — | VM `HomePageViewModel.cs:40,46` | `KeyVisual=92`、`enumValues` 未被本页 XAML 引用 |

#### 交互与状态
- 卡片集合仅取 `Status=true` 的 `NavigationCard`（VM:146）。
- 快捷键占用判定：以 `HotkeyCode.ToString()` 文本为唯一键，排除自身 Id（VM:123）。
- 导航行为：卡片任意非 ShortcutControl 区域左键按下即导航（描述/图标/标题都可点）。
- 提示原文（逐字）：`"快捷键设置重复"`（Error，标题"友情提示"）；`"快捷键设置已保存"`（Success，标题"成功"）。
- 保存后 `OnLoadData()` 重新拉取（VM:136）。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | `NavigationCard` | 导航卡片配置（Name/Icon/Title/Description/Status/Shortcut/KeyboardValue/ModifyTime） | 远端 TiDB（MySQL）；`Shortcut` 为 IsJson 列 |
| 配置文件 | 无 | — | — |
| 注册表 | 无 | — | — |
| 文件目录 | 无 | — | — |
| 网络服务 | 无 | — | — |

#### 外部依赖
- NuGet 包：`Yuandl.ThemeUI` 2.0.7（UI/ContentDialog）；`SqlSugar`（由 `Yuandl.Extensions` 提供）。
- 外部 CLI / 二进制：无。
- 硬件 / 设备：**全局键盘钩子**（`KeyboardMonitor`，用于触发卡片快捷键导航，实现在 MainWindow）。
- 网络 / 第三方 API：无。

#### 实现要点与风险
- 卡片快捷键的**真正生效点在 MainWindow 的全局键盘钩子**（`MainWindow.xaml.cs:67-84`），HomePage 只负责展示与保存；迁移时不可遗漏全局注册逻辑。
- `ShortcutControl` 是自绘控件 + ContentDialog，WebView2 前端需等价重做（含"保存/重置/取消 + 无效快捷键/Alt Gr 警告"）。
- 卡片快捷键占用校验为全局唯一（跨卡片），需与数据库联动。
- 导航依赖 `IWindow.Navigate(Name)` 与卡片 `Name` 字段对应，需确认 Vue 路由命名映射。

#### 未决问题
- 全局快捷键的注册/注销时机（页面级 vs 应用级）在新架构如何管理。
- `HeadPage.Loaded` 为空、`OnNavigatedFrom` 仅 Debug 输出：是否保留占位。
- VM 中 `KeyVisual`/`enumValues` 未被本页使用，是否为其他页复用，待确认。

---

### 5. 系统设置（SettingsPage）

- 旧路径：`Views/Pages/Node/SettingsPage.xaml`（XAML 106 行 + cs 27 行 + VM 189 行）
- 页面定位：应用级设置页——开机启动开关、明暗主题切换、版本信息与检查更新。

#### 功能点清单

| # | 功能 | 触发点（按钮/菜单/快捷键/自动） | 旧实现位置（文件:行） | 说明与怪癖 |
| --- | --- | --- | --- | --- |
| 1 | "开机启动"开关 | 切换 ToggleSwitch | `SettingsPage.xaml:40-46` + VM `SettingsPageViewModel.cs:74-75,97-99` | 绑定 `IsPowerOn`（TwoWay），OnContent=打开/OffContent=关闭 |
| 2 | 开机启动变更处理 | 切换时 | VM `SettingsPageViewModel.cs:97-99` | **空实现**：`OnIsPowerOnChanged` 方法体为空，且初始化未读取真实开机启动状态 → 开关**实际无功能** |
| 3 | "App theme" 主题下拉 | 选择 Light/Dark | `SettingsPage.xaml:71-77` + VM `SettingsPageViewModel.cs:88-91` | `SelectedIndex` 经 `ThemeToIndexConverter`（Light=0/Dark=1）双向绑定 |
| 4 | 主题应用 | 主题变更 | VM `SettingsPageViewModel.cs:88-91` | `ApplicationThemeManager.Apply(newValue)` |
| 5 | 主题多选值显示 | 数据绑定 | `SettingsPage.xaml:75-76` | ComboBoxItem "Light" / "Dark" |
| 6 | 版本号显示 | 数据绑定 | `SettingsPage.xaml:86` + VM `SettingsPageViewModel.cs:121` | 格式 `"源动力开发者工具箱 - {0}"`，值=`updater.GetVersionInfo()?.SysVersion` |
| 7 | "检查更新/取消检查"按钮 | 点击 | `SettingsPage.xaml:89-102` + VM `SettingsPageViewModel.cs:144-188` | 文字随 `IsChecking` 切换；`CheckUpdateCommand`（含取消命令） |
| 8 | 发现新版本 → 弹更新窗口 | 检查到可更新 | VM `SettingsPageViewModel.cs:153-162` | `UpdaterWindow` 模态；确认后 `_window.Close()` 关闭主程序 |
| 9 | 已是最新版提示 | 检查无可更新 | VM `SettingsPageViewModel.cs:163-170` | MessageBox 标题"友情提示"，内容 `"恭喜您, 当前为最新版本!"` |
| 10 | 更新出错提示 | 检查异常 | VM `SettingsPageViewModel.cs:175-183` | MessageBox 标题"友情提示"，内容 `"更新出现错误, 请稍后再试"` |
| 11 | 重复检查拦截 | 检查进行中再点 | VM `SettingsPageViewModel.cs:147` | `if (IsChecking) return;` |
| 12 | 初始化视图模型 | 首次导航进入 | VM `SettingsPageViewModel.cs:104-108,118-124` | `OnNavigatedTo` → 仅首次 `InitializeViewModel` |
| 13 | 外部主题变更同步 | 外部改主题 | VM `SettingsPageViewModel.cs:131-138` | `OnThemeChanged` 方法存在但**未被订阅** |
| 14 | 页面标题属性 | — | VM `SettingsPageViewModel.cs:23-24` | `PageTitle="系统设置"`（XAML 未绑定） |
| 15 | 导航离开回调 | 导航 | VM `SettingsPageViewModel.cs:113` | 空实现 |

#### 交互与状态
- 初始化仅执行一次（`_isInitialized` 守卫，VM:106-107,123）。
- 初始主题从 `ApplicationThemeManager.GetAppTheme()` 读取（VM:120），版本取 `GetVersionInfo()?.SysVersion`（未检查更新前可能为空）。
- `IsChecking` 同时控制按钮文字与重复点击拦截。
- 提示原文（逐字）：`"恭喜您, 当前为最新版本!"`、`"更新出现错误, 请稍后再试"`（均标题"友情提示"）。
- **空功能确证**：`IsPowerOn` 仅做双向绑定，`OnIsPowerOnChanged`（VM:97-99）方法体为空，且无初始化读取逻辑 → 开机启动开关无任何实际效果。

#### 数据依赖

| 类型 | 具体（表名/文件/注册表键/目录） | 用途 | 落点或格式 |
| --- | --- | --- | --- |
| DB 表 | 无 | — | — |
| 配置文件 | 无（本页不读 appsettings.json；AI Key 属 ChatPage） | — | — |
| 注册表 | 无（本页未读写注册表；开机启动相关服务 `StartupRegistryService` 未被本页调用） | — | — |
| 文件目录 | `{BaseDirectory}\Updater.exe`、`{AppName}.exe` | 更新完整性校验（`CheckDllIntegrity`） | 本地磁盘 |
| 网络服务 | `http://api.yuandl.cn/api/releases/checkVersion`（YuandlRelease）、`https://api.github.com/repos/lixiaoliyubo/Yuandl.ToolsApp/releases/latest`（GithubRelease） | 检查更新 | `UpdaterService.cs:89-115`，逐 Provider 尝试 |

#### 外部依赖
- NuGet 包：`Yuandl.ThemeUI` 2.0.7（UI/MessageBox）。
- 外部 CLI / 二进制：`Updater.exe`（更新器，`UpdaterService.RunCmd` 提权运行）。
- 硬件 / 设备：无。
- 网络 / 第三方 API：自建发布服务 `api.yuandl.cn`（`http://api.yuandl.cn/api/releases/checkVersion`）与 GitHub Releases；**无需 API Key**（HTTP，非加密，注意 `http://`）。

#### 实现要点与风险
- "开机启动"开关是**假的**（无实现、无持久化），迁移时不要凭空补全业务；若需求要求真功能需另立卡。
- 更新走外部 `Updater.exe`（提权进程替换程序目录），Web/WebView2 架构下需重新设计更新链路。
- 检查更新为 HTTP 明文地址，迁移时建议升级为 HTTPS（属安全加固，需确认是否改变等价性）。
- 主题切换直接调用 UI 框架 `ApplicationThemeManager`，Vue 端需映射到自身主题系统。
- `OnThemeChanged` 未订阅，外部主题同步实际不生效。

#### 未决问题
- "开机启动"是否需要真正落地（当前为空壳）。
- 检查更新在 Web 形态下的替代方案（是否保留 `Updater.exe` 桌面更新）。
- 版本号 `SysVersion` 在未检查更新时为空，是否需要有本地 Assembly 版本兜底。

---

## 汇总备注（跨页）
- **数据库统一为远端 TiDB（MySQL 协议）**，连接串明文硬编码于 `Yuandl.Extensions/ServiceExtensions/SqlSugarSetup.cs:16`，涉及表：`ChatSessionInfo`、`ChatMessageInfo`、`Mock_Acttion`、`Keyboard_Info`、`video_info`、`keywords_info`、`video_names`、`video_keywords`、`NavigationCard`。
- **AI Key 明文**存放于 `appsettings.json`（`AiApiKeys.GiteeAI/AliyunAI/Siliconflow`），仅 ChatPage 使用。
- **平台能力缺口**（WebView2 前端不可直接实现，须宿主侧提供）：全局键鼠钩子（MouseKeyPage）、OpenCV 抽帧与本地视频播放（VideoManagePage）、全局快捷键导航（HomePage/MainWindow）、外部 `Updater.exe` 更新（SettingsPage）。
- **空壳/未接线功能需如实保留或明确裁剪**：SettingsPage 的 `IsPowerOn`（空）、VideoManagePage 的 VM（仅集合）、HomePage 的 `OnNavigatedFrom`（仅 Debug）、SettingsPage 的 `OnThemeChanged`（未订阅）。
