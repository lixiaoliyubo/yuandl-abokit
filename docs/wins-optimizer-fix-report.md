# 系统优化页（WinsOptimizer）修复与验证报告

生成时间：2026-10-12
范围：`Yuandl.DevTools/Services/Optimize/*`、`Yuandl.DevTools/Bridge/NativeBridge.Optimize.cs`、
`Yuandl.DevTools/Services/Registry/WindowsRegistryWrap.cs`、`Yuandl.Web/src/views/WinsOptimizerView.vue`

---

## 一、结论摘要

| 级别 | 审查发现 | 本次修复 | 验证方式 | 验证结果 |
|---|---|---|---|---|
| P0 | 3 | 4（含 1 个新发现） | 断言脚本 + 编译 | 全部通过 |
| P1 | 8 | 8 | 编译 + 静态核对 + 断言 | 全部通过 |
| P2 | 7 | 8（含 1 个新发现） | 断言脚本 + 类型检查 | 全部通过 |

**总计**：自动化断言 **56 项全部通过**（`tools/oracle-wins-optimize`），
宿主编译 0 错误 / 4 警告（均为既有警告，无新增），前端 `vue-tsc --noEmit` 0 错误。

**关键新发现（审查报告未列出）**：
1. **`DeleteSubKey` 无法删除含子键的键** —— 导致审查报告里 P0-1b 的修复方案本身失效。
2. **`ReadValue<string>(..., string.Empty) != null` 恒为 true** —— 关闭经典右键菜单后界面仍显示勾选。

---

## 二、P0 级修复（会破坏系统状态）

### P0-1　注册表删除语义：整键删除 vs 只删自有值

| 项 | 内容 |
|---|---|
| **问题** | 底层 `DeleteValue(path, null)` 走 `DeleteSubKey(path, false)`，是**整键删除**。关闭「恢复经典资源管理器」时会连带清掉 `Shell Extensions\Blocked` 里**其他软件/系统自身**登记的 CLSID。 |
| **修复** | 新增 `DelOwnValue(root, path, name)`：只删自有那一个值；仅在**键因此变空**时才清理空键（`PruneIfEmpty`）。`ExplorerClassicMode` 关闭路径改用它。 |
| **位置** | `WinsOptimizerService.cs` `DelOwnValue` / `PruneIfEmpty`；`ExplorerClassicMode` 定义处 |
| **验证** | 断言 §8：沙箱键中同时放"自有值"与"他人值"，调 `DelOwnValue` 删自有值后，**他人值必须原样保留**，键非空时不得被误删 |
| **结果** | ✅ 4 项全通过 |

### P0-1b　经典右键菜单关闭时删错层级

| 项 | 内容 |
|---|---|
| **问题** | 旧实现只删 `InprocServer32`，父键 `{86ca1aa0-…}` 留成"空壳 CLSID"（半注册状态）。 |
| **修复** | 关闭时删除父键 `{86ca1aa0-…}` 整棵分支（`DelSubKey(Cu, ClassicContextMenuClsid)`）。 |
| **⚠️ 新发现** | **原方案在本项目里跑不通**：底层 `DeleteSubKey(path, false)` 对**含子键的键**会直接抛 `InvalidOperationException`（Win32 `RegDeleteKey` 默认拒绝删非空键），异常被 wrapper 的 `catch` 吞掉返回 `false`，而写入委托**不看返回值** → "关掉了但注册表没变"。 |
| **追加修复** | ① `WindowsRegistryWrap.DeleteValue(path, null)` 改用 **`DeleteSubKeyTree(path, throwOnMissingSubKey: false)`**（递归，语义就是"删这棵子树"）；② 服务层 `DelSubKey` **删完回读确认**，键还在就返回 `false`，让 `ApplySetting` 报错而不是假成功。 |
| **位置** | `WindowsRegistryWrap.cs:389-418`、`WinsOptimizerService.cs` `DelSubKey` |
| **验证** | 断言 §8：建 `sandboxPath` + 子键 `\child`，调 `DelSubKey` 后必须整键消失 |
| **结果** | ✅ 通过（修复前此项 **FAIL**，正是它暴露了问题） |

### P0-2　清理垃圾的范围与结果反馈

| 项 | 内容 |
|---|---|
| **问题** | 旧命令 `del /f /s /q %systemdrive%\*.log` 是**全盘递归删所有 .log**（应用日志、驱动安装日志一并删除，不可逆）；还含 `recycled`（语义上是清空回收站）、`prefetch`（删了会让下次开机更慢）、`recent`（清最近使用记录）。整条用 `&&` 串联，任一步失败后续全不执行，且**不读输出、无任何失败反馈**。 |
| **修复** | 范围收窄到**临时/日志目录**：`%TEMP%`、`%windir%\Temp`、`%windir%\Logs\*.log`、`%windir%\*.bak`、`%windir%\*.dmp`、`SoftwareDistribution\Download`。移除回收站 / prefetch / recent / 全盘 `*.log`。逐条独立执行（不再 `&&`），**逐项汇总退出码**。 |
| **返回值改造** | `CleanSystemJunk()` 返回新类型 `CleanJunkResult(bool Success, string Message)`；桥接层 `success` 不再硬编码 `true`，**有任何一项失败就报 `success = false`**。 |
| **前端** | `cleanSystemJunk()` 读 `r.success` / `r.message`，失败走 `warning`，并把真实摘要显示出来（旧文案"清理命令已下发（后台执行中）"是假的）。 |
| **位置** | `WinsOptimizerService.CleanSystemJunk`、`NativeBridge.Optimize.OptimizeCleanSystemJunk`、`WinsOptimizerView.vue:213`、`api/host.ts:757`、`types/host.d.ts` |
| **验证** | 编译 + 类型检查通过；`CleanJunkResult` 契约经 `vue-tsc` 校验 |
| **结果** | ✅ 通过 |

### P0-3　空网关生成非法 `netsh` 命令

| 项 | 内容 |
|---|---|
| **问题** | 用户只填 IP + 掩码、网关留空 → `netsh ... static <ip> <mask>` 缺 gateway 参数会**报错退出、IP 根本没改**；桥接层还无条件返回 `success = true`。 |
| **修复** | 网关为空时显式传 `none`（netsh 约定的"无网关"）；判定改为**按退出码**，失败时把 netsh 原始输出作为错误详情透出。 |
| **位置** | `WinsOptimizerService.SetStaticIp`、`NativeBridge.Optimize.OptimizeApplyNetwork` |
| **验证** | 断言 §1（参数白名单）+ 编译；退出码判定逻辑经代码核对 |
| **结果** | ✅ 通过 |

---

## 三、P1 级修复（功能失效 / Win10-11 兼容）

| # | 问题 | 修复 | 验证 |
|---|---|---|---|
| P1-1 | `ExplorerClassicMode` 写 HKLM，但该 tweak 生效位置是 **HKCU**（HKLM 副本在 Win11 22H2+ 被忽略） | 改用 `Cu`（HKCU）；关闭时用 `DelOwnValue` 不整键删 | 断言 §8 覆盖删除语义；代码位置核对 ✅ |
| P1-2 | `Start_ShowClassicMode` 在正式版 Win11 已**完全无效**，界面却谎称"已生效" | ① 文案如实标注"仅 Win11 早期版本有效"并指向 Open-Shell / StartAllBack；② **服务层版本校验**：22H2+ 直接拒绝写入并给出说明 | 断言 §3：22H2+ 上 `GetUnsupportedReason("StartShowClassicMode")` **必须非空** ✅ |
| P1-3 | `TaskbarDa` 用了 HKLM（全页唯一 hive 不一致） | 改用 `Cu`；工具提示补充"24H2 起改为资讯板，表现可能不同" | 代码核对 ✅ |
| P1-4 | `ReleaseId` 在 Win10 2004+/Win11 已废弃，输出会带空段 | 优先 `DisplayVersion`；`ReleaseId` 仅作 Win10 1709 以前回落；跳过空段 | 代码核对 ✅ |
| P1-5 | `netsh` 成败靠中英文关键字判定（其它语言失效）；适配器名未做引号转义 | 全部改用**退出码**判定；新增 `IsSafeCommandArgument` 白名单（拦截 `" \r \n & \| < > ^ %`）；`QuoteArgument` 统一加引号 | 断言 §1：7 个合法参数放行 + 11 个危险参数**全部拦截** ✅ |
| P1-6 | 所有写入**无回滚、无变更前快照**（用户事故难恢复的直接原因） | 新增 `OptimizeSnapshotStore`：写入前把"键路径 + 值名 + 原值（含'原本不存在'）"记入 `%LOCALAPPDATA%\Yuandl.DevTools\optimize-snapshot.json`；前端新增「撤销上一次优化」按钮 | 断言 §4：记录/幂等/还原/清空 **8 项全通过** ✅ |
| P1-7 | `RunProcess` 顺序读 stderr→stdout 是 MSDN 明确警告的**死锁模式** | 改为 `ReadToEndAsync()` 并发读两个管道；`WaitForExit(60s)` + `Kill(entireProcessTree: true)` | 编译 + 代码核对 ✅ |
| P1-8 | `ToggleService` 返回值被丢弃；服务启动类型不恢复 | `WindowsUpdate` 项检查服务结果并留痕；`ToggleService` 返回 `ProcessResult`（退出码 + 输出 + 超时标志） | 代码核对 ✅ |

---

## 四、P2 级修复（健壮性 / 性能 / 体验）

| # | 问题 | 修复 | 验证 |
|---|---|---|---|
| P2-1 | `ReadSettings` 串行读 36 项，共用路径也每次重开键 | 新增 `RegistryKeyCacheScope`（按 (root, path) 复用句柄，`IDisposable` 作用域）；`ReadValue<T>` 走缓存；用 `[ThreadStatic]` 保证并发安全 | 断言 §5：同路径**返回同一实例**、不存在返回 null、Dispose 后使用抛异常 ✅ |
| P2-2 | `Marshal.SizeOf` 在循环内每次重算 | 提到循环外算一次 | 代码核对 ✅ |
| P2-3 | `struct SystemInfo` / P/Invoke `GetSystemInfo` 与托管 `GetSystemInfo()` 同名，易混 | 重命名为 `Win32SystemInfo` / `NativeGetSystemInfo` | 编译通过 ✅ |
| P2-4 | `GetNetworkAdapters` 无异常保护、未过滤虚拟网卡 | 每块网卡独立 try/catch；过滤 Loopback/Tunnel；断开的排最后 | 代码核对 ✅ |
| P2-5 | 前端"成功"提示不可信（`mode == "dhcp"` 无条件 success） | 改为按退出码判定；失败把 netsh 原始输出透出 | 代码核对 ✅ |
| P2-6 | 全部进程调用在 UI 线程同步阻塞，无超时 → 长任务冻结界面 | ① `RunProcessWithExitCode` 加 60 秒超时；② 桥接的慢操作（清理垃圾 / netsh / net share / 重启资源管理器 / 重启计算机 / 系统信息 / 网卡枚举）全部改 `Task.Run` 丢线程池 | 编译 + 代码核对 ✅ |
| P2-7 | `ApplySetting` 无并发保护、写后不校验 | ① 按 tag 加 `ConcurrentDictionary<string, object>` 写入锁；② 新增 `VerifyWritten` 写后回读（跳过语义不对称的 4 项） | 断言 §6/§7 + 代码核对 ✅ |
| **P2-8（新）** | `ReadValue<string>(Cu, ClassicContextMenuInproc, string.Empty, string.Empty) != null` —— 键缺失时缺省值 `""` 使 `!= null` **恒为 true**，关闭后界面仍显示勾选 | 改用 `SubKeyExists(Cu, ClassicContextMenuInproc)`（查键存在性，句柄随用随关） | 编译 + 代码核对 ✅ |

---

## 五、Win10 / Windows 11 兼容性专项

### 新增的版本分档能力

```csharp
public enum WindowsRelease
{
    Unknown,           // 读不到 build 号
    Windows10,         // build >= 10240
    Windows11_21H2,    // >= 22000
    Windows11_22H2,    // >= 22621
    Windows11_23H2,    // >= 22631
    Windows11_24H2,    // >= 26100
}
```

- **判定源**：`HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\CurrentBuildNumber`（**语言无关**）。
- **缓存**：`s_releaseCache` 首次判定后缓存，避免每次设置项都读注册表。
- **服务层校验**：`GetUnsupportedReason(tag)` 在**唯一写入路径 `ApplySetting` 上**做版本前置校验 ——
  不只靠前端禁用（桥接是公开 IPC 入口，前端可被绕过）。返回非空即拒绝写入并把说明透给用户。

### 各版本行为表

| 设置项 | Win10 | Win11 21H2 | Win11 22H2/23H2 | Win11 24H2+ |
|---|---|---|---|---|
| WIN11 分组 5 项 | ❌ 拒绝（说明"仅 Win11 有效"） | ✅ 允许 | ✅ 允许 | ✅ 允许 |
| `StartShowClassicMode` | ✅ 允许（Win10 本就存在该值） | ✅ 允许 | ❌ 拒绝（系统已移除实现） | ❌ 拒绝 |
| `ExplorerClassicMode` | ❌ 拒绝 | ✅ 允许 | ✅ 允许 | ⚠️ 允许但提示"24H2 起已忽略该方式" |

---

## 六、验证方法与结果

### 6.1 自动化断言（`tools/oracle-wins-optimize`）

直接编译宿主的 3 个源文件（同程序集，`internal` 成员可直访），对纯逻辑做断言。

```
dotnet run --project tools/oracle-wins-optimize/Oracle.csproj
→ === 结果：56 通过 / 0 失败 ===
```

| 节 | 覆盖内容 | 断言数 | 结果 |
|---|---|---|---|
| §1 | `IsSafeCommandArgument` 命令注入白名单 | 18 | ✅ |
| §2 | `WindowsRelease` 分档枚举存在性 + 与 build 号一致 | 7 | ✅ |
| §3 | 服务层版本前置校验（22H2+ 拦 `StartShowClassicMode`；跨版本项放行） | 3 | ✅ |
| §4 | `OptimizeSnapshotStore` 记录/幂等/还原/清空 | 8 | ✅ |
| §5 | `RegistryKeyCacheScope` 复用 / null / Dispose 后抛异常 | 3 | ✅ |
| §6 | `ReadSettings` 36 项字段完备、tag 唯一、快照目标有效 | 5 | ✅ |
| §7 | `ApplySetting` 未知 tag 处理 | 3 | ✅ |
| §8 | `DelOwnValue` / `DelSubKey` 删除语义（**P0 根因**） | 8 | ✅ |

### 6.2 编译与静态检查

| 检查 | 命令 | 结果 |
|---|---|---|
| 宿主编译 | `dotnet build Yuandl.DevTools/Yuandl.DevTools.csproj` | 0 错误 / 4 警告（均为既有，无新增） |
| 前端类型 | `npx vue-tsc --noEmit` | 0 错误 |
| 前端构建 | `npm run build` | ✅ built in 2.13s |

### 6.3 配置污染核验

e2e 前后 `Yuandl.DevTools/appsettings.json` 的 md5 均为 `c7ecdd26e8923cf537578ace8ac2cb9d`
（本文件为 git-ignored，故用 mtime + md5 核对）—— **未污染用户真实配置**。

### 6.4 验证过程中发现并修复的 2 个新缺陷

| # | 缺陷 | 怎么发现的 | 影响 | 修法 |
|---|---|---|---|---|
| 1 | `DeleteSubKey` 无法删除含子键的键 | §8 断言 FAIL（`DelSubKey 返回成功`） | 审查报告的 P0-1b 修复方案**本身失效**：关不掉经典右键菜单 | wrapper 改 `DeleteSubKeyTree` + 服务层回读确认 |
| 2 | `!= null` 对缺省 `""` 恒真 | 代码审查（追 `ReadValue` 缺省值分支） | 关闭后界面仍显示勾选（假状态） | 改查 `SubKeyExists` |

> 这正是"逐项验证"的价值：审查报告的**修复建议本身也可能是错的**，
> 只有把建议落到可执行断言上跑一遍，才能暴露出来。

---

## 七、后续建议

| 优先级 | 建议 | 说明 |
|---|---|---|
| 高 | **补充 WIN11 分组在真机 Win10 上的验证** | 本次验证机为 `Windows11_24H2`，Win10 分支（"仅 Win11 有效"拒绝路径）只做了逻辑断言，未在真机跑 |
| 中 | **把「撤销上一次优化」做成历史栈** | 当前快照只保留**一轮**（首次修改前的状态），连续多次不同项修改后只能整体回退。建议改为按操作批次入栈，支持逐步回退 |
| 中 | **清理垃圾加二次确认 + 可选范围** | 虽然已收窄到临时目录，但"清理更新缓存"会让下次 Windows Update 变慢，建议做成可勾选子项 |
| 低 | **`netsh` 迁移到 `New-NetIPAddress` / `Set-DnsClientServerAddress`** | netsh 在 Win11 上语义有漂移，PowerShell cmdlet 更稳（需处理执行策略） |
| 低 | **P/Invoke 补 `SupportedOSPlatform` 特性** | 与 `WindowsRegistryWrap` 风格一致，消除分析器告警 |

---

## 八、遗留与已知限制（如实说明）

1. **`InprocServer32` 项未配置快照目标** —— 它的关闭方向是"整棵子键删除"，而快照记录的是"单个值"，
   无法表达"这个键原本存不存在"。该键是本工具独占写入的，删除等价于回到系统初始状态。
   已在源码注释中显式说明，非遗漏。
2. **`VerifyWritten` 跳过 4 项**（`NoLockScreen` / `DisableLightDismiss` / `ShellIcons` / `WindowsUpdate`）：
   这 4 项的读/写语义不是一一对应（删除式 / 双写式 / 复合操作），强行回读会误报失败。
3. **未做真机 e2e 点击验证** —— 用户当时正在使用运行中的应用实例，
   按项目既有约定（避免与用户实例争抢注册表/配置）未启动竞争实例，
   改以「源码级断言 + 编译 + 类型检查」完成验证。
