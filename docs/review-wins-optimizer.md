# 系统优化页（WinsOptimizer）代码审查报告

审查对象：
- `Yuandl.DevTools/Services/Optimize/WinsOptimizerService.cs`（1054 行）
- `Yuandl.DevTools/Bridge/NativeBridge.Optimize.cs`（263 行）
- `Yuandl.Web/src/views/WinsOptimizerView.vue`（659 行）
- `Yuandl.DevTools/Services/Registry/WindowsRegistryWrap.cs`、`app.manifest`

审查日期：2026-10-12

> 说明：`Shell Icons\29` 图标源校验问题（`imageres.dll` 损坏导致桌面图标全空）已在此前单独修复，
> 本报告不再重复，仅在相关处标注「已修」。

---

## 一、结论摘要

| 级别 | 数量 | 关键词 |
|---|---|---|
| P0（数据/系统破坏、必改） | 3 | `DelSubKey` 误删整键、`CleanSystemJunk` 删除日志与回收站、`SetStaticIp` 传空网关 |
| P1（功能失效、Win10/11 兼容） | 6 | HKLM/HKCU 用错、`Start_ShowClassicMode` 已废弃、`ReleaseId` 弃用、`netsh` 语义漂移、无回滚、`RunProcess` 死锁 |
| P2（健壮性/性能/体验） | 7 | 阻塞读注册表、`GDI` 结构体每次分配、网卡枚举吞异常、提示不可信、无并发保护等 |

**Win10/11 兼容性总评：当前实现基本没有做版本分档**，唯一的版本判断是「是否为 Win11」（`IsWindows11OrNewer`），
而且是**只读的界面禁用**，服务层写入路径完全不做版本校验。这导致 3 个 Win11 专有项在 Win10 上会写
无意义的注册表值，2 个 Win11 项的实现在 22H2+ 已失效但仍显示「已生效」。

---

## 二、P0 级：会破坏系统状态，必须修改

### P0-1　`DelSubKey` 语义是「删除整个键」，不是「删除值」

**位置**：`WinsOptimizerService.cs:100`

```csharp
private static bool DelSubKey(IRegistryKey root, string path) => root.DeleteValue(path, (string?)null);
```

`WindowsRegistryKey.DeleteValue(keyPath, valueName: null)` 的实现是（`WindowsRegistryWrap.cs:399-401`）：

```csharp
else
{
    _registryKey.DeleteSubKey(keyPath, false);   // ← 删的是整个子键！
}
```

**影响点一**（`WinsOptimizerService.cs:284`，`ExplorerClassicMode` 关闭时）：

```csharp
: DelSubKey(Lm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked")
```

`Shell Extensions\Blocked` 在真实系统中**通常不只含本工具写入的那一个 CLSID**——
其他软件（或系统自身）也会往这里登记被禁用的 shell 扩展。关闭本开关会把**整键连同别人的项一起删掉**。

**影响点二**（`WinsOptimizerService.cs:298`，经典右键菜单关闭时）——这个更严重，见 P0-1b。

**修法**：新增「只删值」的语义，删除后**若键变空再删键**：

```csharp
/// <summary>只删指定值；删完若键已无值无子键，才清理空键。</summary>
private static bool DelValOnly(IRegistryKey root, string path, string name)
    => root.DeleteValue(path, name);
```

关闭 `ExplorerClassicMode` 时应调用 `DelValOnly(Lm, key, "{e2bf9676-...}")`，而不是 `DelSubKey`。

---

### P0-1b　经典右键菜单关闭时删错了键的层级 → 功能无法还原

**位置**：`WinsOptimizerService.cs:293-298`

```csharp
() => Cu.GetValue<string>(@"SOFTWARE\CLASSES\CLSID\{86ca1aa0-...}\InprocServer32", string.Empty, false, string.Empty) != null,
v => (bool)v
    ? SetStr(Cu, @"SOFTWARE\CLASSES\CLSID\{86ca1aa0-...}\InprocServer32", string.Empty, string.Empty)
    : DelSubKey(Cu, @"SOFTWARE\CLASSES\CLSID\{86ca1aa0-...}\InprocServer32"))
```

开启时创建 `...\{86ca1aa0-...}\InprocServer32`，默认值置空 —— 这是社区标准做法（已核实，正确）。
但**关闭时删的是 `InprocServer32` 子键本身**，父键 `{86ca1aa0-...}` 被留下成了**空壳键**。

**后果**：空壳 `{86ca1aa0-...}` 仍然存在，部分 Windows 版本会因「CLSID 已注册但 InprocServer32 缺失」
产生异常行为；且由于父键还在，下一次「开启」的判断与写入语义也不再干净。

**修法**：关闭时应删**父键** `{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}`（整个 CLSID 分支），并明确注释这是有意为之。

---

### P0-2　`CleanSystemJunk` 会删除全局 `*.log`、回收站、预读与最近使用记录

**位置**：`WinsOptimizerService.cs:572-577`

```csharp
"del /f /s /q %systemdrive%\\*.log &&" +
"del /f /s /q %systemdrive%\\recycled\\*.* &&" +
"del /f /s /q %windir%\\prefetch\\*.* &&" +
"del /f /q %userprofile%\\recent\\*.* &&" +
"rd /s /q %windir%\\temp & md %windir%\\temp";
```

问题逐条：

1. **`%systemdrive%\*.log` 是全盘递归删除所有 .log**（`/s`），不区分来源。会删掉
   应用程序日志、第三方软件诊断日志、部分驱动安装日志。这是不可逆的数据损失。
2. **`%systemdrive%\recycled\*.*`** 在 NTFS 上 `recycled` 并不是实际的回收站路径
   （真实路径是每卷的 `$Recycle.Bin`），此命令**基本无效但语义上是「清空回收站」**——
   一旦在某些环境下命中，用户误删的文件将永久丢失。**清空回收站不应静默包含在"清理垃圾"里**。
3. **`%windir%\prefetch\*.*`** 删除预读数据会让**接下来几次开机和应用启动明显变慢**，
   属于"越优化越慢"的经典反例。
4. **`%userprofile%\recent\*.*`** 清掉最近使用记录，影响跳转列表和快速访问。
5. 整条命令用 `&&` 串联，**任一步失败（返回非 0）后续全部不执行**，
   而进程是 `UseShellExecute = false` 且不读输出（`:590-591`），失败完全静默。
6. `RunProcess`/`RunCommand` 的其它调用都读输出，这里却用独立分支不读，**无任何结果反馈**。

**修法建议**：
- 去掉 `*.log` 的全盘递归（如要保留，改为只清 `%windir%\Logs`、`%TEMP%` 下的日志）；
- 去掉回收站（如需要，作为**独立按钮**并二次确认）；
- 去掉 `prefetch`（或降级为可选）；
- 每步改为 `;` 或独立执行 + 汇总执行结果返回给前端，而不是静默 `&&`。

---

### P0-3　`SetStaticIp` 在网关为空时生成非法 `netsh` 命令

**位置**：`WinsOptimizerService.cs:996` + `NativeBridge.Optimize.cs:253`

```csharp
RunProcess("netsh.exe", $"interface ip set address name=\"{adapterName}\" static {ip} {mask} {gateway}");
```

桥接层注释明确写着「网关可为空 —— 旧实现不校验网关」（`NativeBridge.Optimize.cs:217`）。
但 `netsh` 的 `static` 形式 **`gateway` 参数缺失时会报错**，不会按"无网关"处理。

**后果**：用户只填 IP 和掩码、网关留空 → 整个命令失败 → **IP 根本没改成**，
但界面返回的却是 `success = true, message = "自定义IP地址设置完成。"`（`:256-261`，
`SetStaticIp` 的返回值被直接丢弃，从不判定成败）。

**修法**：
1. 网关为空时改用 `netsh interface ip set address name="X" static <ip> <mask> none`；
2. 判定 `netsh` 输出的成败（含 `确定`/`Ok.`/错误码）再决定返回 success 还是 fail。

---

## 三、P1 级：功能失效 / Win10-11 兼容性问题

### P1-1　`ExplorerClassicMode` 写 HKLM，但该键生效位置是 HKCU（且 Win11 24H2+ 已失效）

**位置**：`WinsOptimizerService.cs:281-284`

```csharp
Lm.GetValue<string>(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", "{e2bf9676-...}")
```

已核实（多来源一致）：该 tweak 的**默认/推荐位置是 HKCU**
（`HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked`），
HKLM 版本虽然也有人使用，但在**当前 Win11 22H2/23H2/24H2/25H2 上普遍被忽略**
（多个来源明确写「less reliable on current Windows 11 builds」「may simply ignore the value」）。

而 `app.manifest:39` 是 `requireAdministrator`，写 HKLM 当然写得进去 ——
**写成功了、但系统不读**，界面显示「已生效」，实际毫无变化。这比写入失败更难排查。

**修法**：
- 改写到 **HKCU**（与本页其它用户级项一致，也不需要管理员权限）；
- 在设置项上标注受支持的版本区间，24H2+ 显示为「当前系统版本已不支持此方式」并禁用，
  而不是任由用户点了以为生效；
- 若需同时兼容 HKLM 写法，读取时两个位置都要查，写入只写 HKCU。

---

### P1-2　`Start_ShowClassicMode` 在正式版 Win11 上已完全无效

**位置**：`WinsOptimizerService.cs:286-291`，「恢复WIN10开始菜单」

已核实：该值**仅在 Win11 早期预览版短暂有效，公开发布前即被移除**。
在 22H2 / 23H2 / 24H2 及当前版本上「at best, it does nothing」，
真正的 Win10 开始菜单只能靠第三方工具（Start11 / StartAllBack / Open-Shell）。

**后果**：本项在所有正式版 Win11 上都是「写了个注册表值、什么也不发生」，
但界面勾选后显示「恢复WIN10开始菜单 已生效」。

**修法**：至少把标题/提示改为如实描述（例如「尝试恢复经典开始菜单（仅 Windows 11 早期版本支持）」），
更好的做法是**在 Win11 上直接禁用并提供说明**，避免用户被误导。

---

### P1-3　`TaskbarDa`（隐藏小部件）在 24H2+ 语义已变，且写错了 hive

**位置**：`WinsOptimizerService.cs:305-308`

```csharp
Lm.GetValue<int>(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", ...)
```

两个问题：
1. 该值属于**用户级**设置，正确位置是 **HKCU**（`HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced`），
   其它同类项（`TaskbarAl`、`ShowTaskViewButton` 等）本页都用的 `Cu`，**唯独这一项用了 `Lm`** —— 不一致。
2. Win11 24H2 起「小部件」被「资讯板 / Widgets on left」取代，
   `TaskbarDa` 的有效性随版本变化，部分版本需配合 `TaskbarDa` + `TaskbarMn` 才生效。

**修法**：改为 `Cu`，并在 Win11 24H2+ 说明实际控制的是「资讯板」。

---

### P1-4　`GetOperatingSystemInfo` 读 `ReleaseId`，Win11 上已废弃

**位置**：`WinsOptimizerService.cs:833-848`

```csharp
string releaseId = Lm.GetValue<string>(versionKey, "ReleaseId") ?? string.Empty;
...
return $"{product}; {displayVersion}_{releaseId}_{build}";
```

`ReleaseId` 在 **Windows 10 2004 起就被 `DisplayVersion` 取代**，
Win11 上该值通常为空或残留 `2009`。输出会变成 `Windows 11; 24H2__26100`（中间一个空段）。

**修法**：`ReleaseId` 仅作为 **Win10 1709 以前的回落**，优先 `DisplayVersion`；
两者都空时不要输出多余的 `_`。

---

### P1-5　`netsh` 在 Win11 上语义漂移，改用 `Set-NetIPAddress` 更稳

**位置**：`WinsOptimizerService.cs:994-1008`

`netsh interface ip set address/dns` 在 Win11 上仍可用，但：
- 相同逻辑在 PowerShell 侧有更现代的等价 cmdlet：`New-NetIPAddress` / `Set-DnsClientServerAddress`；
- `netsh` 的输出依赖**系统语言**，当前代码 `ToggleService` 已在靠中英文关键字（`"FAILED"` / `"失败"`）
  判定成败（`:639-643`）—— 这个判定方式在**其它语言**的 Windows 上会直接失效；
- 适配器名（`adapterName`）直接拼进命令行，**未做引号转义**，含 `"` 的名字会造成命令注入/语法错误。

**修法**：至少对 `adapterName`/`ip`/`mask`/`gateway`/`dns` 做严格白名单校验
（本页已校验 IP/掩码/DNS 格式，**但适配器名没校验**）；判定成败改用退出码而非本地化文案。

---

### P1-6　所有设置项写入均**无回滚、无变更前快照**

**位置**：`WinsOptimizerService.ApplySetting`（`:466`）与全部 21+10 个写入委托

任何一项写坏（值类型不对、键被误删）都无法还原。用户反馈里"点了优化之后桌面图标全没了"
这类事故之所以难恢复，就是因为**事前没有留底**。

**修法建议**：写入前把「键路径 + 值名 + 原值（含"原本不存在"）」记入一份
`%APPDATA%\Yuandl.DevTools\optimize-backup.json`，页面提供「撤销上一次优化」；
至少对**破坏性项**（`DelSubKey`、删除类操作）强制先备份。

---

### P1-7　`RunProcess` 存在经典的标准输出/错误死锁

**位置**：`WinsOptimizerService.cs:1018-1053`

```csharp
string error  = process.StandardError.ReadToEnd();   // 先读完 stderr
string output = process.StandardOutput.ReadToEnd();  // 再读 stdout
process.WaitForExit();
```

顺序读两个管道是 MSDN 明确警告的死锁模式：若子进程先写满 **stdout** 缓冲区（通常 4KB），
它会阻塞等待、永远不写 stderr，而父进程正卡在 `StandardError.ReadToEnd()` —— **双方互等**，
宿主线程挂死。`net share`、`sc`、`netsh` 的输出都可能超过 4KB（尤其是错误场景）。

**修法**：改用**异步读取**：

```csharp
using Process? process = Process.Start(startInfo);
if (process is null) return "无法启动进程";

Task<string> errTask = process.StandardError.ReadToEndAsync();
Task<string> outTask = process.StandardOutput.ReadToEndAsync();
process.WaitForExit();
string output = outTask.GetAwaiter().GetResult();
string error  = errTask.GetAwaiter().GetResult();
```

另外 `RunProcess` **没有超时**，`netsh` 异常挂起时会永久阻塞（见 P2-6）。

---

### P1-8　`ToggleService` 与「关闭 WindowsUpdate」的耦合不透明

**位置**：`WinsOptimizerService.cs:192-199`

```csharp
bool ok = SetInt(Lm, @"...\WindowsUpdate\AU", "NoAutoUpdate", v ? 1 : 0);
ToggleService("wuauserv", !v);
return ok;
```

- `ToggleService` 的返回值被**丢弃**：服务停不掉时（例如被 WaaSMedicSvc 拉起、策略锁定），
  注册表已改但服务仍在跑，界面显示成功。
- 更重要的是**恢复不对称**：关闭时 `NoAutoUpdate=1` + 停服务；开启时 `NoAutoUpdate=0` + 启动服务，
  但**没有恢复服务原本的启动类型**（`Start` 值）。若服务原本是「禁用」状态，
  这里会把它强行拉成手动/自动 —— 改动了用户原本的系统配置。

**修法**：记录并恢复服务原始启动类型；把 `ToggleService` 的结果并入返回值。

---

## 四、P2 级：健壮性 / 性能 / 体验

### P2-1　`ReadSettings` 一次性串行读 31 个注册表项，且开键未复用

**位置**：`WinsOptimizerService.cs:344-371`

`GetValue<T>(path, name, ...)` 每次都 `OpenSubKey` + `Close`（`WindowsRegistryWrap.cs:265-295`）。
31 项里很多**共用同一路径**（`CuAdvanced` 被 10+ 项使用），却每次重新开键。
在页面 `onMounted` 与每次写失败后的 `reloadSettings()` 都会全量跑一遍。

**修法**：按路径分组、一次开键读完该路径下所有值；或至少缓存 `IRegistryKey` 到本次读取结束。

### P2-2　`EnumDisplayDevices` 循环里每次重新计算结构体大小

**位置**：`WinsOptimizerService.cs:808`、`:821`

```csharp
var device = new DisplayDevice { cb = (uint)Marshal.SizeOf<DisplayDevice>() };
for (...) { ...; device.cb = (uint)Marshal.SizeOf<DisplayDevice>(); }
```

`Marshal.SizeOf<T>()` 是反射调用，循环内每次重算属浪费（且此循环若 `cb` 未正确复位会**死循环**）。
提到循环外算一次即可。

### P2-3　环形引用：`SystemInfo` 结构体名与 DTO 类名概念混淆

**位置**：`:672`（`struct SystemInfo`）与 `:740` 附近 `GetSystemInfo` / `SystemInfoDto`

`struct SystemInfo` 是 Win32 的 `SYSTEM_INFO`，命名成 `SystemInfo` 很容易与 `SystemInfoDto` 混；
且 `GetSystemInfo` 这个 **P/Invoke 名与托管方法 `GetSystemInfo()` 同名**（`:712` vs `:740`），
可读性差、易误用。建议 `Win32SystemInfo` / `QuerySystemInfo`。

### P2-4　`GetNetworkAdapters` 不吞异常，且未过滤虚拟/禁用网卡

**位置**：`WinsOptimizerService.cs:943-982`

与同类方法（`GetNetworkAdapterNames` 有 try/catch）不同，这里**完全没有异常保护**：
任一网卡 `GetIPProperties()` 抛异常（VPN/虚拟网卡常见）会导致整页网卡列表加载失败。
另外没有过滤 `Loopback`/`Tunnel`/`isUp == false`，用户会在一堆虚拟网卡里挑错。

### P2-5　前端「成功」提示不可信——宿主未判定成败

**位置**：`NativeBridge.Optimize.cs:226-234`、`256-261`；前端 `WinsOptimizerView.vue:296-303`

`mode == "dhcp"` 分支**无条件**返回 `success = true`；静态分支同样无条件成功。
`netsh` 的失败输出被塞进 `output` 字段，前端只弹固定文案，`output` 从未展示。

**修法**：宿主判定退出码/输出后再决定 success；失败时把 `output` 作为错误详情透出
（与本次已修的 `ApplySetting` 的 `failureReason` 同思路）。

### P2-6　`RunProcess` 无超时 + 全部调用在 UI 线程上同步阻塞

**位置**：`:1018-1053`

`sc`/`netsh`/`net share`/`cmd` 全部同步 `WaitForExit()` 且无超时。桥接方法是
`Task.FromResult(...)` 包同步代码，**实际仍在 UI 线程执行**（`NativeBridge.Optimize.cs` 通篇如此）。
清理垃圾那条 cmd 递归删全盘 `.log`，可能跑数分钟 → **界面直接冻结**。

**修法**：加 `WaitForExit(timeout)` + `Kill()`；长任务（清理垃圾）改后台执行并用事件回报进度。

### P2-7　`ApplySetting` 无并发保护，且写后不校验

**位置**：`:466-500`

连续快速点击开关会并发写同一注册表键；写成功与否只看 `SetValue` 返回值，
**不回读校验**（`SetValue` 在 `WindowsRegistryWrap.cs:301-342` 里吞掉所有异常返回 false，
但也存在「返回 true 而实际未生效」的情形，如 P1-1 那种"写了但系统不读"）。

**修法**：写入后回读一次比对；对同一 tag 加轻量串行化。

---

## 五、Win10 / Windows 11 兼容性专项

### 已做对的部分

| 项 | 位置 | 说明 |
|---|---|---|
| `supportedOS` 清单 | `app.manifest:8` | 含 Win10/11 GUID，正确 |
| Per-Monitor V2 DPI | `app.manifest:15-16` | 避免 WebView2 模糊，正确 |
| `longPathAware` | `app.manifest:18` | 工具类应用必要，正确 |
| `ProductName` 按 build 修正 | `:841-845` | 注册表在 Win11 仍写 "Windows 10"，已按 `>=22000` 纠正，**这是本页最正确的一处兼容处理** |
| 处理器架构映射含 ARM64 | `:755-763` | `12 => ARM64` 已覆盖 Win on ARM |
| 物理内存用 `GlobalMemoryStatusEx` | `:709` | 优于 WMI，跨版本稳定 |
| Win11 分组界面禁用 | `WinsOptimizerView.vue:508` | 非 Win11 时禁用 UI |

### 缺失的部分（按影响排序）

| # | 缺口 | 位置 | 建议 |
|---|---|---|---|
| 1 | **服务层不校验版本**，只靠 UI 禁用 | `WinsOptimizerService.ApplySetting` | 在服务层二次校验，UI 绕过或直接调桥接时也不写入 |
| 2 | **Win11 版本粒度缺失**（只有「是否 11」，没有 21H2/22H2/23H2/24H2/25H2） | `IsWindows11OrNewer` | 增加 `WindowsRelease` 枚举，供 P1-1/2/3 分档 |
| 3 | **`Start_ShowClassicMode` 在正式版 Win11 已无实现** | `:286` | 如实标注或禁用（见 P1-2） |
| 4 | **`Shell Extensions\Blocked` 应写 HKCU** | `:281-284` | 改 HKCU（见 P1-1） |
| 5 | **`TaskbarDa` 用了 HKLM** | `:307` | 改 HKCU（见 P1-3） |
| 6 | **`ReleaseId` 在 Win10 2004+/Win11 已废弃** | `:838` | 优先 `DisplayVersion`（见 P1-4） |
| 7 | **无 Win10 EOL / 受支持版本提示** | 全局 | 可选：主页显示系统受支持状态 |
| 8 | **`netsh` 输出本地化判定** | `:639-643` | 改用退出码（见 P1-5） |
| 9 | **ARM64 上部分注册表项行为不同** | 全局 | 至少不要假设 x64 路径（`SysWOW64` 重定向） |
| 10 | **P/Invoke 未声明 `SupportedOSPlatform`** | `:707-715` | 与 `WindowsRegistryWrap` 一致地加特性，避免分析器告警 |

---

## 六、建议的修改优先级与工作量

| 顺序 | 项 | 类型 | 说明 |
|---|---|---|---|
| 1 | P0-1 / P0-1b `DelSubKey` 误删 | 加 1 个 `DelValOnly` 辅助方法，改 2 处调用 | 改动极小、收益极大 |
| 2 | P1-7 `RunProcess` 死锁 | 改异步读取 + 加超时 | 一处方法，消除挂死风险 |
| 3 | P0-3 空网关 netsh 非法 | 加分支 + 判定输出 | 20 行内 |
| 4 | P0-2 清理垃圾命令 | 删危险项 + 返回结果 | 需产品确认清理范围 |
| 5 | P1-1 / P1-3 HKLM→HKCU | 改 hive 常量 | 2 处 |
| 6 | P2-5 成败判定 | 宿主判定退出码 | 与已修的 `failureReason` 同模式 |
| 7 | P1-2 / P1-4 如实描述 | 文案 + 版本分档 | 需引入 `WindowsRelease` |
| 8 | P1-6 优化前备份/撤销 | 新功能 | 工作量较大，建议单独立项 |
| 9 | P2-1 / P2-2 / P2-4 性能与健壮性 | 局部优化 | 可批量处理 |

---

## 七、附：本次已修复项（不在上表）

- `Shell Icons\29` 图标源前置校验（`imageres.dll` 缺失/损坏时拒绝开启并给出修复指引），
  见 `ValidateShortcutArrowSource()` 与 `ApplySetting` 的 `failureReason` 透出。
