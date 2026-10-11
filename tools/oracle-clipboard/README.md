# 剪贴板写入语义 · 参考实验台

## 它回答什么问题

宿主桥接 `CopyText` 曾经稳定返回：

```json
{"ok":false,"code":"ClipboardFailed","message":"OpenClipboard 失败 (0x800401D0 (CLIPBRD_E_CANT_OPEN))"}
```

而紧接着 `ReadClipboardText` 又能读回内容 —— 看起来像"报错但写成功"。
当时手上有两种修法（改 WPF 重载 / 补 Win32 兜底），**两种都是猜的**。
本实验台用来把"猜"换成"量"：在**独立进程**里逐条对比 4 条写入路径，
并记录异常、耗时、跨进程读回结果。

结论推翻了最初的判断，见下。

## 运行

```bash
# 默认跑 3 轮（每轮覆盖 A~F 全部用例）
dotnet run --project tools/oracle-clipboard

# 指定轮数
dotnet run --project tools/oracle-clipboard -- 1
```

⚠️ 会覆盖系统剪贴板内容。结束时剪贴板里留的是实验写入的标记文本。

## 用例

| 用例 | 路径 | 说明 |
| --- | --- | --- |
| A | `Clipboard.SetText(text)` | 现实现主路径（`copy:true` → 会走 `OleFlushClipboard`） |
| B | `Clipboard.SetDataObject(text)` | 旧 `ClipboardHelper` 用的重载（`copy:false`，延迟渲染） |
| C | `Clipboard.SetDataObject(text, true)` | 显式 flush |
| D | 裸 Win32 `EmptyClipboard` + `SetClipboardData` | 旧代码的"兜底"路径 |
| E | 裸 Win32 持久重试（上限 5s） | 量"等一等"是否有效 |
| F | **子进程** `--read` 读回 | 判断内容是否真进了系统剪贴板（排除延迟渲染的假象） |
| 前置 | 可用性采样（20ms × 200） | 量化占用是"持续"还是"突发" |
| 附加 | **可控争用**（`--hold N` 子进程持有剪贴板） | 量"被困住的写入"到底多慢 |

## 实测结论（本机：Windows，宿主 STA）

### 1. 根因是第三方软件占用，不是本工程缺陷

失败瞬间查 `GetOpenClipboardWindow()`，**每次都指向同一个第三方远控进程**：

```
失败瞬间持有者: hwnd=1049588 pid=22168 进程=AweSun 标题=""
OPENCLIPBOARD 失败 GetLastError=5   （ERROR_ACCESS_DENIED）
```

`AweSun.exe` 即向日葵远控（本机还挂着 `awesun_guard.exe`）。剪贴板是全局独占资源，
它持有期间谁都打不开 —— **WPF 与裸 Win32 会一起失败**。

### 2. 占用是「突发」的，且可能持续 5 秒以上

- 同一段代码连续调用：前一次失败、下一次可能立刻成功（B 用例在不同轮次里一败一成）。
- 也有极端情况：连续 **163 次尝试 / 5 秒全部失败**。
- 写入前的可用性采样却曾是 **200/200 全可打开** —— 所以"探测一次可用"并不能保证下一秒可写。

### 3. 跨进程读回证明：报错时内容**确实没写进去**

早期"报错但读回成功"是**同进程**读回的假象（WPF 的 `SetText` 会先经
`OleSetClipboard` 注册数据、再 `OleFlushClipboard` 落盘，抛错点常在后者）。
用子进程 `--read` 复核：内容为空 → 真的没落盘。

### 4. 🔴 WPF 的失败路径固定要 ~1 秒，这决定了重试策略

5 次独立样本：

| 场景 | 耗时 |
| --- | --- |
| `Clipboard.SetText` 被挡 | **1024ms**（可控争用） |
| `Clipboard.SetText` 被挡 | **980ms**（A 用例） |
| `SetDataObject(x, true)` 被挡 | **969ms**（C 用例） |
| `Clipboard.SetText` 被挡 | **1008ms**（可控争用"释放后"） |
| 裸 `OpenClipboard` 失败 | **0ms** |

⇒ 按"次数"放大重试是**危险方向**：本工程曾把重试上限从 10 提到 30，
实测单次复制耗时 **27,950ms**（≈ 30 × 930ms）。

### 5. 由此定下的实现（`NativeBridge.CopyText`）

1. 先用 **0ms** 的 `ClipboardInterop.IsAvailable()` 探测：打不开就**跳过** WPF，
   不去付那 1 秒的代价。
2. 可用则走 WPF（格式最完整，与旧主路径一致）。
3. 失败则退化到**裸 Win32 + 短重试**（每次失败 0ms，因此 ~400ms 内能试二十次，
   命中"占用间隙"的概率远高于反复调用 1 秒级的接口）。
4. 仍失败则**读回校验**一次，据实回报（避免"其实写进去了"被误报成失败）。
5. 真失败时把**占用者名字**放进错误消息（迁移自旧实现 `GetOpenClipboardWindow`
   + `GetWindowText` 的诊断，旧版只写日志，用户只看到 HRESULT 无从判断）。

效果：`CopyText` 从 **27,950ms → 928ms**（占用场景），正常场景 ~5ms。

## 与旧实现的差异（均已登记）

| 差异 | 原因 |
| --- | --- |
| 兜底写入用 `CF_UNICODETEXT`，旧实现用 `CF_TEXT` + `StringToCoTaskMemAnsi` | 旧写法非 ASCII 会变问号；能力只增不减 |
| 旧 `SetClipBoardText` 成功分支 `return false`（写完却报失败） | 旧代码笔误，未搬运 |
| 重试间隔/次数不再照抄 10×10ms | 实测 100ms 窗口对"持续数秒的占用"完全不够，且 WPF 单次失败要 1 秒，必须区分"重试谁" |
| 失败消息带占用者进程名 | 旧实现只写日志，前端拿不到归因信息 |

## 相关文件

- `Yuandl.DevTools/Interop/ClipboardInterop.cs` —— Win32 路径 + 占用者诊断
- `Yuandl.DevTools/Bridge/NativeBridge.cs` —— `CopyText` / `ReadClipboardText`
- `tools/probe-clipboard.mjs` —— 从宿主进程外量耗时（默认 CDP 超时 15s 不够，探针放宽到 60s）
- `tools/verify-clipboard.mjs` —— e2e；遇到"外部进程占用"会**跳过并说明**，不误报为失败
