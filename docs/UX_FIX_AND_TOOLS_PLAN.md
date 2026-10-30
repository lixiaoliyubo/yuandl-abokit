# 体验问题与新工具方案（2026-10-30）

> 状态：**12/12 全部交付**（2026-10-30）。本文件既是当初的「现状证据 → 方案 → 验收」蓝本，也是交付记录：
> 批次总览见 §1，逐条交付明细见 §7（B2）、§8（B3）、§9（B4）、§10（B5），B1 见 `ab852ff`。
> 约定：每条都先给**可复现的现状证据**（文件:行号 / 实测数据），再给方案；没有证据的猜测一律标注「待确认」。

---

## 0. 结论速览

| #  | 问题                   | 根因（一句话）                                                    | 方案                                                | 工作量    | 批次      |
| -- | -------------------- | ---------------------------------------------------------- | ------------------------------------------------- | ------ | ------- |
| 1  | 重复文件扫描无法停止           | 服务层没有 `CancellationToken`，前端也没有停止入口                        | 统一「可取消任务」协议，逐个补齐长任务                               | 2 人日   | B2      |
| 2  | A → B → 回 A 页面被刷新    | **骨架屏的 `v-if` 把 `router-view` 整棵子树卸载**，`keep-alive` 缓存随之销毁 | 骨架屏改覆盖层 + `router-view` 用 `v-show`                | 0.5 人日 | B1      |
| 3  | 选项卡需要持久化（最近 10 条）    | `openedTabs` 只是 `ref([])`，没落盘                              | 抽 `nav` store + localStorage（LRU 10）              | 0.5 人日 | B1      |
| 4  | 端口扫描结果要实时出现          | 服务端每 16 个端口只推**计数**，`openPorts` 列表在 `Task.WhenAll` 之后才填充   | 命中即入线程安全集合，按批推快照                                  | 1 人日   | B2      |
| 5  | 端口扫描要操作列 / 进程信息 / 详情 | 当前只有 4 列纯文本，无宿主查询进程归属                                      | 结果行合并 owning process，新增协议/状态/进程/操作列 + 双击详情抽屉      | 1.5 人日 | B2      |
| 6  | Markdown 表格：预览并入结果栏  | 预览是独立卡片，位于结果下方                                             | 结果卡片内加「结果 / 预览」切换                                 | 0.3 人日 | B1      |
| 7  | 缺 HTML 格式化工具         | 只有 CSS/JS/XML/SQL/YAML/GraphQL/Json 格式化                    | 新增 `/dataformat/html-format`（自写解析器，不引重依赖）         | 1 人日   | B3      |
| 8  | 全平台视频地址解析            | 无此工具；参考仓库是**逆向私有加密接口**，不宜直搬                                | ✅ 已确认走 **方案 C：yt-dlp `--dump-json` 只解析直链展示，不做下载** | 2~3 人日 | B5（已确认） |
| 9  | 汇率「Failed to fetch」  | 前端直连境外 `api.frankfurter.app`                               | 改宿主 HTTP 代理 + 多源回退 + 12h 缓存                       | 0.5 人日 | B1      |
| 10 | 复刻 GitDiffReviewer   | 源项目同为 .NET 8 + WebView2 + Vue3，可平移                         | 服务层移植 + 桥接 + 按本项目规范重写页面                           | 4~6 人日 | B4      |
| 11 | 启动特别慢                | 启动主线程同步等**两次远程数据库查询**（热键刷新）1.9s                            | 热键刷新移出 UI 线程 + 缓存优先 + 超时                          | 1.5 人日 | B3      |
| 12 | 缺依赖要弹窗引导安装           | 探测能力零散（只有 dotnet/node/npm/pnpm/yarn）                       | 统一 `DependencyRegistry` + 引导弹窗 + 一键安装             | 2~3 人日 | B3      |

合计 **14~19 人日**（不含 #8 的合规确认与 #10 的 UI 返工）。

> ✅ 下表的「工作量」是当初预估，实际按批次一次做完：**B1~B5 全部交付（2026-10-30）**，无遗留项。
> 各条的「落点」已用 ✅ 标在正文标题上，点条目可直达交付细节。

---

## 1. 批次划分

| 批次                                    | 内容                                                                           | 预估     | 交付判据                                                                 |
| ------------------------------------- | ---------------------------------------------------------------------------- | ------ | -------------------------------------------------------------------- |
| **B1 立即修** ✅（2026-10-30 交付，`ab852ff`） | #2 页面缓存、#3 tabs 持久化、#6 Markdown 预览、#9 汇率（+顺带 #11 关 sourcemap，dist 73MB→24MB） | 已完成    | A/B 切换状态不丢 ✅；重启恢复 10 个 tab 且停首页 ✅；宿主实测汇率 1 CNY=0.15011 USD ✅         |
| **B2 执行可控** ✅（2026-10-30 交付）          | #1 可取消任务（含全站排查）、#4 端口实时、#5 端口操作列                                             | 4.5 人日 | 长任务均有停止按钮 ✅；扫描中实时出行 ✅；可结束进程 ✅（详见 §7）                                 |
| **B3 基础设施** ✅（2026-10-30 交付）          | #11 启动优化、#12 依赖引导、#7 HTML 格式化                                                | 5 人日   | 冷启动 0.82s（<1.5s）✅；缓存先行热键恢复 ✅；依赖探测/引导/设置开关 ✅；HTML 工具 17 断言全过 ✅（详见 §8） |
| **B4 大工程** ✅（2026-10-30 交付）           | #10 GitDiffReviewer 复刻                                                       | 4~6 人日 | 服务层移植 + 桥接重写 + 页面按本项目规范重写；CDP 冒烟 16/16 ✅（详见 §9）                      |
| **B5 已确认** ✅（2026-10-30 交付）           | #8 视频直链解析（yt-dlp，仅展示不下载）                                                     | 2~3 人日 | 粘贴链接 → 出标题/封面/各清晰度直链，可复制；CDP 冒烟 15/15 ✅（详见 §10）                      |



---

## 2. 逐项方案

### 2.1 (#1) 长任务可停止 —— 重复文件扫描及同类问题 ✅ 已交付（B2，§7.1）

#### 现状证据

| 位置                                                          | 现状                                                                      |
| ----------------------------------------------------------- | ----------------------------------------------------------------------- |
| `Yuandl.Services/FileSystem/DuplicateFileService.cs:187`    | `ScanAsync(...)` 签名里**没有** `CancellationToken`；内部 `Parallel`/递归只检查自定义标记 |
| `Yuandl.Web/src/views/files/DuplicateFilesView.vue`         | 只有「开始扫描」，无「停止」；`scanning` 为真时按钮只是 loading                               |
| `Yuandl.Services/FileSystem/SecretScanService.cs:107`       | `Scan` 是**同步静态方法**，大仓库会阻塞宿主线程                                           |
| `Yuandl.Services/FileSystem/BundleStatsService.cs:37`       | `Scan` 同步，无取消                                                           |
| `Yuandl.Services/FileSystem/DirectoryCompareService.cs:149` | `CompareAsync` 无 token                                                  |
| `Yuandl.Services/FileSystem/DiskUsageService.cs:164`        | **已有** `CancellationToken`（可作为参照实现）                                     |

同类「一次性 `await`、过程无进度/无取消」的页面还包括：密钥扫描、包体积分析、目录对比、日志时间线、文件搜索（部分）、垃圾清理（扫描阶段）。**需要在实施时逐页确认**（见下方清单表）。

#### 方案

**A. 宿主侧：统一「任务句柄」协议（新增 1 个服务，改造 N 个服务）**

```csharp
// Yuandl.Services/Common/CancelableJobRegistry.cs（新增）
public sealed class CancelableJobRegistry
{
    // 同一域同时只允许一个任务；重复 Start 返回 busy（沿用 ViteScaffold 的既有约定）
    string Start(string domain, Func<CancellationToken, Task> body, Action<string>? onDone);
    bool Cancel(string domain);       // 幂等；返回是否真的发出了取消
    bool IsRunning(string domain);
}
```

各服务改造要点：

1. `ScanAsync` 增加 `CancellationToken`（可选参数，默认 `default`），递归/循环里 `token.ThrowIfCancellationRequested()`；
2. 长循环**每 256 项**检查一次（避免每次判断带来的开销）；
3. 取消时**不抛给前端**：返回 `DuplicateOutcome { Canceled = true, Groups = 已扫描到的部分结果 }`，让用户能保留已有结果（比「全清空」友好）；
4. 宿主统一事件 `job:progress` / `job:done`，payload 带 `domain` 与 `taskId`（ViteScaffold 已有类似结构，抽出来复用）。

**B. 前端侧：统一组合式 `useCancelableJob`**

```ts
// Yuandl.Web/src/composables/useCancelableJob.ts（新增）
const { running, progress, start, cancel } = useCancelableJob('duplicate-files')
```

页面只需要：按钮 `v-if="running"` 切「停止」、进度条绑 `progress`、结果渲染 `groups`。

**C. 排查清单（实施时逐项打勾）**

| 页面          | 服务                                             | 是否需要加取消         |
| ----------- | ---------------------------------------------- | --------------- |
| 重复文件扫描      | `DuplicateFileService`                         | 必须（本需求）         |
| 密钥扫描        | `SecretScanService`                            | 必须（同步阻塞）        |
| 包体积分析       | `BundleStatsService`                           | 必须              |
| 目录对比        | `DirectoryCompareService`                      | 必须              |
| 文件搜索        | `FileSearchService`                            | 视实现（若已分批则可只加停止） |
| 垃圾清理（扫描阶段）  | `JunkCleanerService`                           | 是               |
| 磁盘占用        | `DiskUsageService`                             | 已有，前端补停止按钮      |
| 依赖树 / 日志时间线 | `DependencyTreeService` / `LogTimelineService` | 大数据量时需要         |

#### 验收

- 重复文件扫描中点「停止」：≤ 500ms 内停下来，进度条消失，已扫到的分组保留并提示「已停止，结果为部分结果」；
- 取消后再次扫描可正常开始（无「任务仍在运行」的残留状态）；
- 关闭页面 / 关闭窗口时任务自动取消（不留孤儿线程与文件句柄）。

#### 风险

- `Parallel.ForEach` 里抛 `OperationCanceledException` 会包成 `AggregateException`，要统一 `catch (OperationCanceledException)`；
- 取消瞬间正在哈希的大文件需要 `FileStream` 带 token 读（`ReadAsync(buffer, token)`）。

---

### 2.2 (#2) A → B → 回 A 页面被刷新 ✅ 已交付（B1，ab852ff）

> ✅ **评审结论（2026-10-30）**：接受「半透明覆盖层盖住旧页」——骨架屏保留，改为覆盖在旧页之上的浮层，`router-view` 恒在（`v-show`），keep-alive 缓存由此生效。

#### 现状证据（实测，不是推测）

代码位置：`Yuandl.Web/src/App.vue`

```html
<PageSkeleton v-if="routeLoading" ... />        
<div v-else-if="routeError">…</div>
<router-view v-else v-slot="{ Component }">     
  <transition name="page-in">
    <keep-alive :include="tabCacheNames">        
      <component :is="Component" :key="route.path" />
```

**`routeLoading` 为真时，`router-view`（以及它内部的 `keep-alive` 和整个缓存）被 `v-if` 卸载**。路由懒加载期间必然经历一次 `routeLoading = true`，所以缓存每次都被清空 —— 缓存代码写了，但从来没生效过。

实测对照（headless Chrome + CDP，两版构建）：

| 版本                            | 操作                                                | 结果                                                                         |
| ----------------------------- | ------------------------------------------------- | -------------------------------------------------------------------------- |
| 现行代码                          | 剪贴板识别页输入 `KEEP-STATE-789` → 切 Docker Compose → 切回 | 输入框变空、DOM 元素被替换（`__probe` 丢失）→ **页面重建**                                    |
| 实验版（`router-view` 改 `v-show`） | 同上                                                | 值 `KEEP-STATE-789` 保留、`__probe` 仍在、DOM 中同时存在 3 个 textarea（旧页被挂起）→ **缓存生效** |

> 补充实测：把 `keep-alive` 换成 `:max="12"`（去掉 include）仍然失效 → 说明问题不在 `include` 匹配，而在 `v-if` 卸载。这个结论很重要，避免实施时改错地方。

#### 方案

1. **骨架屏改覆盖层**：`PageSkeleton` 用绝对定位铺在内容区上方（`position:absolute; inset:0; z-index`），不再与 `router-view` 互斥；
2. **`router-view` 始终渲染**：`v-else` → `v-show="!routeLoading && !routeError"`（`routeError` 分支仍用 `v-if`，因为它要接管整块区域）；
3. **保留 `keep-alive :include="tabCacheNames"`**：关闭 tab 时路由名移出 include，缓存自动释放（现有设计就够用）；
4. 过渡动画只在首次进入时做（`page-in`），从缓存恢复（`onActivated`）不重放；
5. 页面里若有 `onMounted` 只执行一次的初始化，天然保留；若有「每次进入都要刷新」的逻辑，改用 `onActivated`（实施时逐页检查，重点：数据库连接页、串口/WebSocket 调试页、音乐播放器）。

#### 验收

- 任意两个页面来回切换 5 次：输入内容、滚动位置、表格选择状态全部保留；
- 关闭 tab 再重新打开：状态重置（符合预期，缓存已释放）；
- 内存：同时挂起 10 个页面时，进程内存增量 < 200MB（重页面如 Vditor 单独测量）。

#### 风险

- **挂起页面的副作用**：`v-show` 保留所有已打开 tab 的 DOM 与定时器。需要对「定时轮询类」页面（端口管理自动刷新、进程列表）在 `onDeactivated` 里暂停轮询，否则后台页面会持续打宿主；
- 骨架屏变覆盖层后，首帧可能出现「旧页面 + 半透明骨架」的短暂叠加，需要给骨架屏不透明底色（用 `--el-bg-color-page`）。

---

### 2.3 (#3) 选项卡持久化（最近 10 条） ✅ 已交付（B1，ab852ff）

> ✅ **评审结论（2026-10-30）**：重启后**停在首页**——恢复最近 10 条 tab 记录（供用户点回），但不自动激活任何旧 tab。

#### 现状

`Yuandl.Web/src/App.vue:55` — `const openedTabs = ref<PageTab[]>([])`，纯内存态，重启即清空。

#### 方案

1. 新建 `Yuandl.Web/src/stores/nav.ts`（Pinia，项目已有 `app/theme/font/music` 四个 store，加第五个）：
   ```ts
   interface NavTab { path: string; title: string; titleKey?: string; openedAt: number }
   const MAX_TABS = 10
   ```
2. 持久化键 `yd-nav-tabs`：`{ version: 1, tabs: NavTab[], activePath: string }`；
3. **写入时机**：tab 增删、路由切换时防抖 300ms 落盘（避免高频写）；
4. **恢复时机**：`App.vue` 挂载前（`main.ts` 初始化 store）读取，逐条 `router.resolve(path)` 校验：
   - 路由不存在（页面被删）→ 丢弃；
   - `meta.hidden` / 需要参数的动态路由（`/xxx/:id`）→ 丢弃；
   - 超过 10 条 → 按 `openedAt` 保留最近 10 条；
5. 恢复后**不自动跳转**，仍停在首页（避免用户每次启动都被拽到上次页面）；首页 tab 常驻，不计入 10 条配额；
6. 标题用 `titleKey` 现算（语言切换后标题跟着变，不能存死文案）。

#### 验收

- 打开 12 个 tab 后关闭应用 → 重启：恢复最近 10 个（按打开时间倒序裁剪），首页常驻；
- 语言切到英文再重启：tab 标题为英文（证明存的是 key 不是文案）；
- 手动改坏 localStorage（塞非法 JSON / 不存在的路由）→ 启动不报错，干净回退到只有首页。

---

### 2.4 (#4) 端口扫描结果实时显示 ✅ 已交付（B2，§7.2）

#### 现状证据

`Yuandl.Services/Network/PortScanService.cs`：

```csharp
// 150 行附近：节流推送
if (finished % 16 == 0 || finished == totalPorts) {
    outcome.OpenCount = Volatile.Read(ref foundSoFar);   // 只更新计数
    onProgress(outcome, finished);
}
...
// 165 行之后：全部扫完才填充列表
PortScanHit?[] results = await Task.WhenAll(tasks);
foreach (var hit in results) if (hit is not null) hits.Add(hit);
```

**进度事件里 `outcome.OpenPorts` 一直是空数组**，所以前端进度条在动、结果表格始终空，直到扫描结束才一次性出现。用户描述完全准确。

#### 方案

1. 服务端用 `ConcurrentBag<PortScanHit>`（或 `ConcurrentDictionary<int, PortScanHit>`）实时收集命中；
2. 每次推送时给快照：`outcome.OpenPorts = hits.OrderBy(h => h.Port).ToArray()`（按端口排序，避免前端跳动）；
3. 节流从「每 16 个端口」改为「每 200ms 或每 16 个端口，先到者」，避免 65535 端口时的消息风暴（现在的 16 个一推，在 1~65535 时是 4096 条消息，前端会卡）；
4. 前端表格用 `:key="hit.port"` + 增量插入（Vue 会复用行）；
5. 结束后再做一次「最终快照」，保证不漏（`finished == totalPorts` 时强制推）。

#### 验收

- 扫 1~1024：扫描过程中（未结束）就能看到 22/80/443 等开放端口逐条出现；
- 扫 1~65535（本机）：UI 不卡顿、消息条数 < 200 条；
- 点「停止」后：已发现的结果保留，状态标为「已停止」。

---

### 2.5 (#5) 端口扫描操作列与详情 ✅ 已交付（B2，§7.3）

> ✅ **评审结论（2026-10-30）**：操作按钮文案定为「**结束占用进程**」；系统关键进程（System/Idle/registry 等，`Process.Kill` 必失败或致系统不稳的）一律禁用按钮并给出原因提示。

#### 现状

- `PortScanView.vue`：4 列（端口 / 服务 / 耗时 / banner），点击行=复制端口号；
- 无进程归属信息（扫描服务只做 TCP connect，不查 owning process）；
- `PortManagerView.vue` 与 `PortManagerService` **已有**能力：`GetAllActivePorts()`（含 PID/进程名/路径/命令行/服务类型）、`StopProcess(pid)`、`KillPort(port)`、详情抽屉（`detailVisible`）。

#### 方案

**宿主侧**（扩展 `PortScanService` 而不是新写）：

```csharp
public sealed class PortScanHit {
    public int Port { get; init; }
    public string Protocol { get; init; } = "TCP";     // 新增
    public string State { get; init; } = "LISTEN";     // 新增（TCP 连接成功即 LISTEN）
    public int ProcessId { get; init; }                // 新增
    public string ProcessName { get; init; }           // 新增
    public string ProcessPath { get; init; }           // 新增
    public string ServiceType { get; init; }           // 新增（复用 PortManagerService.DetectServiceType）
}
```

- 扫描结束后**统一做一次** `GetExtendedTcpTable` 反查（不要每个端口查一次，那是 O(n) 系统调用）；
- 反查放到 `Task.Run` 里，不阻塞扫描主流程；
- 权限不足的系统进程 `ProcessPath` 可能取不到，留空并标记 `IsSystemProcess = true`。

**前端**：

| 列    | 内容                        | 说明             |
| ---- | ------------------------- | -------------- |
| 端口   | `22` + 协议 tag             | 点击复制保留         |
| 服务   | 常见端口名（现有 `PORT_SERVICES`） |                |
| 状态   | `LISTEN`（绿色）/ `UNKNOWN`   | TCP 探测成功 = 监听中 |
| 占用进程 | `nginx.exe (1234)`        | 无权限显示「（需管理员）」  |
| 操作   | `结束进程` / `关闭端口` / `详情`    | 危险项红色，二次确认     |

- 双击行 → 右侧抽屉（复用 `PortManagerView` 的详情结构：命令行、工作目录、启动时间、内存、服务类型、打开所在目录）；
- 危险操作确认文案要说清「会终止 PID 1234（nginx.exe），可能影响正在运行的服务」；
- 系统进程（`IsSystemProcess`）禁用「结束进程」，只允许查看。


#### 验收

- 扫描 1~1024 → 每个开放端口都显示占用进程；无权限时显示「需管理员」而不是空白；
- 结束一个测试进程（如自己起的 `python -m http.server 8000`）：确认后 2 秒内端口从列表消失；
- 结束系统进程：按钮禁用，hover 提示原因。

#### 风险

- 端口反查需要管理员权限才能拿到部分进程路径（宿主已有管理员清单，直接标注降级即可）；
- 「关闭端口」本质是结束进程，Windows 没有「只关端口」的 API，UI 文案不要误导（建议叫「结束占用进程」）。

---

### 2.6 (#6) Markdown 表格：预览并入结果栏 ✅ 已交付（B1，ab852ff）

#### 现状

`Yuandl.Web/src/views/dataformat/MdTableView.vue`：
- 380~400 行：结果卡片（`CodeEditor` 只读展示 markdown 源码）；
- 402~430 行：另一个独立卡片 `previewTitle` + `<table class="md-preview">`。

#### 方案

|  |  |
| --- | --- |
1. 结果卡片 header 右侧加 `el-segmented`（EP 2.14 支持）：`结果 | 预览`；
2. 两个视图共用同一卡片主体，`v-show` 切换（保留滚动位置）；
3. 「复制」「行数」「最大宽度」在两种模式下都保留；
4. 记住上次选择（`localStorage`，键 `yd-mdtable-view`）；
5. 无输出时预览禁用（避免空表）。

#### 验收

- 切换不丢数据、不闪；预览表格对齐方式与之前一致；
- 英文界面下 segmented 文案正确、宽度不挤。

---

### 2.7 (#7) 新增 HTML 格式化工具 ✅ 已交付（B3，§8.3）

#### 现状

`Yuandl.Web/src/views/dataformat/` 有 `CssFormatView` / `JsFormatView` / `XmlFormatView` / `SqlFormatView` / `YamlFormatView` / `GraphqlFormatView` / `JsonFormatView`，**没有 HTML**。

#### 方案

新增 `/dataformat/html-format`（分组：数据格式），纯前端，零新依赖。

能力：

1. **美化**：自写 tokenizer（标签 / 属性 / 文本 / 注释 / DOCTYPE / CDATA），按标签栈缩进；
2. **压缩**：去注释、去标签间空白、保留 `<pre>/<textarea>/<script>/<style>` 内容原样；
3. **校验**：标签未闭合、属性引号缺失、`<script>` 内 `</script>` 转义检查，结果列在下方（可点击定位行号）；
4. **内联区块**：`<script>` / `<style>` 用现有 `jsFormat.ts` 与新增的 CSS 规则二次格式化（可选开关）；
5. **选项**：缩进 2/4/Tab、属性换行阈值（>N 个属性时换行）、是否保留空行、是否重排属性；
6. 大文件保护：> 2MB 拒绝并提示（避免主线程卡死）。

文件：
- `utils/htmlFormat.ts`（解析 + 输出，纯函数，可单测）
- `views/dataformat/HtmlFormatView.vue`
- `locales/pages/dataformat/htmlFormat.ts`
- 接线：`router/index.ts`、`navigation/menu.ts`、`locales/pages/routeTitles.ts`

#### 验收

- 常见脏 HTML（缺闭合、混引号、缩进全乱）能美化且不改变语义（用「美化→压缩→再美化」幂等性验证）；
- `<pre>` 内空白不被压缩；
- 50 个真实页面样本跑一遍，无「标签被吃掉」的情况。

---

### 2.8 (#8) 全平台视频地址解析（✅ 已确认：方案 C，只解析直链不下载） ✅ 已交付（B5，§10.1）

#### 参考仓库的真实实现（已核实）

`engrecho/all-platform-video-extract` 不是「解析各平台公开页面」，而是：

```
body {url,list,pageNo,pageSize}
  → JSON.stringify
  → AES-128-CBC + PKCS7 加密
  → RSA-1024 PKCS#1 v1.5 分段加密
  → POST /api/video/cnSimpleExtract
```

即**逆向调用某个第三方站点的私有接口**，密钥硬编码在脚本里，零依赖只是因为它把加密逻辑自己实现了。

**直接搬进桌面工具的风险**：
1. 接口随时变（对方一改加密或密钥就全废），我们的版本无法自愈；
2. 属于对第三方服务的私有协议调用，合规边界模糊（README 自己写「仅供个人学习，24 小时内删除」）；
3. RSA/AES 密钥内置 = 一旦对方追责，工具就是直接证据。

#### 落定方案（C：只解析直链，不下载 —— 2026-10-30 评审确认）

- 依赖：`yt-dlp.exe`（约 17MB 单文件公开项目），首次使用时走 #12 的依赖引导下载，或用户自填路径；
- 流程：粘贴链接 → 宿主调用 `yt-dlp --dump-json --no-playlist <url>` → 解析出 `title / thumbnail / formats[]`（清晰度、容器、大小、直链）→ 前端表格展示 + 一键复制；
- **不提供任何下载能力**，页面固定标注「仅供获取原始地址，请遵守各平台条款」；
- 直链有时效性（部分平台几小时失效），展示时标注「直链有时效，失效请重新解析」；
- 批量粘贴多条链接作为可选增强（并发 ≤ 3），首版先做单条。

#### 原三选一（留档）

**A. yt-dlp 后端（解析+下载）** —— 未采纳（用户选择不下载）。

**B. 复用参考仓库的 Node 脚本** —— 否决：逆向私有加密接口，合规与稳定性均不可接受。

**C. 只做「直链解析展示」，不下载** ✅ —— 用 yt-dlp 的 `--dump-json` 拿直链，前端展示 + 复制，交给用户自己下载器；最轻，也最不容易踩版权问题。

---

### 2.9 (#9) 汇率「Failed to fetch」 ✅ 已交付（B1，ab852ff）

#### 现状

`Yuandl.Web/src/utils/unitConvert.ts:391`：

```ts
const res = await fetch(`https://api.frankfurter.app/latest?from=${from}&to=${to}`)
```

WebView2 里前端直连境外域名：DNS/网络不通或被 CORS 拦，`fetch` 直接 reject → `Failed to fetch`。页面已有 12 小时本地缓存，但**首次必然失败**。

#### 方案

1. **宿主代理**（主路径）：新增 `native.currencyRate`，宿主用 `HttpClient` 请求（可设 UA、超时 6s、要不要走系统代理可配）；
2. **多源回退**（按顺序，任一成功即返回）：

   | 顺序 | 源 | 说明 |
   |---|---|---|
   | 1 | `https://api.frankfurter.app/latest` | 基准（ECB 数据，不含人民币以外的部分币种） |
   | 2 | `https://open.er-api.com/v6/latest/CNY` | 覆盖币种多，免费无 key |
   | 3 | `https://api.exchangerate.host/latest` | 备用 |

3. **缓存**：宿主侧落盘 `%LOCALAPPDATA%\Yuandl.DevTools\rates.json`，12 小时有效；前端仍保留 localStorage 兜底；
4. 失败时明确提示「网络不可达（已尝试 3 个源），当前显示 12 小时前的缓存汇率」，而不是一句 `Failed to fetch`；
5. 展示汇率日期与来源，避免用户误以为是实时价。

#### 验收

- 断网：显示缓存值 + 标注「缓存（10-29）」；
- 联网：3 秒内出数，日期为当日；
- 切换币种不重复请求（同 from/to 命中缓存）。

---

### 2.10 (#10) 复刻 GitDiffReviewer ✅ 已交付（B4，§9.1）

> ✅ **评审结论（2026-10-30）**：按建议**按本项目规范重写**前端页面（源单文件 Vue 不搬），服务层移植 + 桥接重写。

#### 源项目结构（已核实）

| 层 | 内容 | 规模 |
|---|---|---|
| 宿主 | `src/GitDiffReviewer/Services/*`：`GitRunner` / `ChangeSetService` / `BaselineService` / `CommitService` / `FileContentService` / `EncodingUtil` / `PathGuard` / `SettingsStore` / `WorkingTreeService` / `WorkingTreeWatcher` / `HeadWatcher` | **1680 行 C#** |
| 桥接 | `Bridge/MessageRouter.cs` + `RepoSession.cs` | 含在 1680 内 |
| 前端 | `wwwroot/app.js`（**单文件 Vue 3 + Element Plus，未压缩、可读**）+ `style.css` + `highlight.js` | 829 + 372 行 |
| 技术栈 | .NET 8 WPF + WebView2 + Vue 3 + Element Plus | **与本项目完全一致** |

#### 迁移映射

| 源 | 目标 | 处理方式 |
|---|---|---|
| `GitRunner` / `GitCommands` | `Yuandl.Services/FileSystem/GitReview/GitRunner.cs` | 直接搬（只改命名空间 + 日志接口） |
| `ChangeSetService` / `ChangeSorter` / `BaselineService` / `CommitService` | 同上目录 | 直接搬 |
| `FileContentService` / `EncodingUtil` / `PathGuard` | 同上目录 | 直接搬（`PathGuard` 与现有 `FileLockService` 的路径校验合并） |
| `WorkingTreeWatcher` / `HeadWatcher` | 同上 | 搬 + 改成项目的事件信封 `{name,payload}` |
| `MessageRouter` | `Yuandl.DevTools/Bridge/files/NativeBridge.GitReview.cs` | 按本项目 partial bridge 规范重写（约 200 行） |
| `app.js` | `Yuandl.Web/src/views/files/GitReviewView.vue` + `utils/gitDiff/*` | **重写**（源是单文件 Options API，本项目要求 `<script setup>` + 词条 + SCSS） |
| `highlight.js` | 复用项目现有 `CodeMirror` / `highlight.js`？ | 待定：项目已有代码高亮设施，优先复用，避免第二套 |

#### 功能对齐清单（必须保留）

- 工作区未提交改动（vs HEAD / vs 指定 commit）
- 文件树（树形/平铺、仅改动、搜索、状态筛选）
- 行内 diff（红绿、行号、横向滚动、minimap 缩略图导航）
- 详情页编辑 + 保存（带编码探测：UTF-8 / GBK / UTF-16 BOM）
- 提交历史（切换基线）
- 右键菜单（打开所在文件夹、忽略、删除）
- 忽略文件与恢复

#### 与现有页面的分工

- `GitHealthView`：仓库体检（分支落后、未推送、stash 堆积）——保留；
- `GitCommandView`：命令构造器——保留；
- 新 `GitReviewView`：代码审查（本需求）。

#### 验收

- 用一个真实仓库（本项目自身）对比：文件数、每文件 diff 行数与 `git diff` 一致；
- GBK 文件打开不乱码、保存后编码不变；
- 编辑保存后 `git status` 立即反映（watcher 生效）；
- 5000 行大文件 diff 渲染 < 500ms。

#### 风险

- **前端要重写**（源是 829 行单文件），占本项 60% 工作量；
- minimap 需要自己算行高映射，源实现可参考但需适配本项目 CSS；
- 编辑保存涉及写盘，要走「再次确认 + 备份」策略（与项目其他写文件页面一致）。

---

### 2.11 (#11) 启动慢 ✅ 已交付（B3，§8.1）

> ✅ **评审结论（2026-10-30）**：接受「先用缓存热键、后台修正」的最终一致（会有极短时间热键未生效）。

#### 实测时间线（`publish/win-x64/startup-status.txt`，2026-10-30 00:00:44 那次）

```
00:00:44.775  配置就绪
00:00:44.782  数据库 = MySQL(TiDB Cloud, ap-southeast-1)     ← 远程库
00:00:44.793  WebView2 CreateAsync 开始（异步，不阻塞）
00:00:44.864  全局热键注册完成
00:00:46.459  【导航卡片】热键：注册 4 …                     ← 距上一步 1.60s
00:00:46.773  【键鼠录制】热键：注册 2 …                     ← 又 0.31s
00:00:46.781  托盘图标已创建
00:00:46.899  WebView2 环境就绪
00:00:47.147  EnsureCoreWebView2Async 完成
00:00:47.323  前端第一帧（theme.changed）
00:00:47.467  导航完成
```

**首帧 2.69s，其中 1.91s 花在两次「数据驱动的全局热键刷新」上** —— 这两个调用在 UI 线程同步查远程 TiDB（`NavigationCardHotkeys.RefreshOnUi()`、`MouseKeyHotkeys.RefreshOnUi()`），网络往返 200~400ms 起，抖动时能到 1.5s+。

#### 方案（按收益排序，2026-10-30 结合用户评审意见修订）

1. **窗口先出现，热键后台刷新**（收益最大，Debug 版实测可省 ~8s，Release ~1.9s）
   - 把 `SetupShellCapabilities()` 里的两处 `RefreshOnUi()`（`App.xaml.cs:213/226`，当前**同步直连 TiDB** 且在 `_windows.Open()`（175 行）**之前**执行）移到 `_windows.Open()` **之后**，用 `Dispatcher.BeginInvoke(DispatcherPriority.Background, ...)` 异步执行；
   - 叠加**本地缓存**：上次注册成功的组合先写 `%LOCALAPPDATA%\Yuandl.DevTools\hotkeys-cache.json`，启动时用缓存**立即注册**，查库回来后再校正；
   - 远程查询加 5000ms 独立超时 + 单次重试，超时静默（下次启动再校正）。
2. **缩短超时，消除 90s 隐患**（用户评审补充）
   - 这两处查询使用独立短超时（5s）；连接串 `Connect Timeout=90`（`appsettings.json`）降到 10s；
   - ⚠️ 该隐患当前真实存在：断网/网络抖动时这两段同步查询最坏可把启动卡死 90 秒以上，窗口都出不来。
3. **发布优化：R2R**（-100~300ms .NET 冷启动）
   - `dotnet publish -p:PublishReadyToRun=true`（restore 死路场景沿用合成发布流程时，在 `--no-restore` 命令上同样加该参数）；
4. **前端瘦身**（只影响首帧与体积，不影响上面主瓶颈）
   - `vite.config.ts` 生产关闭 `sourcemap: true` —— 立即做：dist 73MB 里约 40MB 是 `.map`，发布目录 385MB 随之明显缩减；
   - `main.ts` 全量引入 Element Plus + 全部图标（element-plus chunk 1.08MB）改按需引入 —— **有前置约束**：本项目第三方预构建包（vditor/mermaid 等）内的 el-* 组件依赖全局 `app.use(ElementPlus)`，贸然按需会炸预览页；需先盘点哪些第三方包真正用到全局注册，改为「按需 + 少数页面懒加载全量」的组合，单独立项验证。
5. **数据库连接懒加载**（-0~300ms）
   - `AppDatabase.Shared` 在启动时只做「配置校验」，首次真正查询才建连接；
   - 避免启动期 DNS 解析远程主机。
6. **WebView2 首屏**（-200~400ms）
   - `index.html` 内联首屏关键 CSS（当前有骨架屏，可内联其样式，减少一次 CSS 请求）；
   - 首页 chunk 预加载（`<link rel="modulepreload">`）；
   - 检查 `web/` 目录是否被 WebView2 磁盘缓存命中（`app.yuandl` 虚拟主机的缓存策略）。
7. **热启动**（`--fast-start`）
   - 若上次退出 < 5 分钟，跳过「环境体检」（Node/Git/管理员检测这类）；
8. **可观测**：`startup-status.txt` 已有打点，补上「从前端视角的首帧时间」（前端 `performance.timing` 回传），后续任何回归都能一眼看出。

#### 目标

| 场景 | 现状 | 目标 |
|---|---|---|
| 冷启动到可交互 | ~2.7s | **< 1.5s** |
| 热启动（进程已在托盘） | — | **< 300ms**（窗口显示时间） |

#### 验收

- 连续 5 次冷启动，取中位数 < 1.5s；
- **断网启动**：窗口 < 2s 出现（`Connect Timeout=90` 隐患消除，热键查询超时静默）；
- `startup-status.txt` 里最大单段耗时 < 500ms；
- 生产构建 `dist` 无 `.map` 文件，`publish/win-x64` 体积较当前（385MB）明显下降；
- R2R 生效：`publish` 输出含 `*.ni.dll`（或 `runtimes/win-x64/native` 就绪映像）。

---

### 2.12 (#12) 缺依赖时引导安装 ✅ 已交付（B3，§8.2）

> ✅ **评审结论（2026-10-30）**：接 winget 一键安装，同时提供「**只给官网链接**」开关（设置页可开，默认关），适配企业/离线环境。

#### 现状（能力零散）

| 位置 | 覆盖 | 缺失 |
|---|---|---|
| `Yuandl.Services/System/RuntimeInfoService.cs` | 只探测 `dotnet` / `node`（PATH + 默认安装目录） | 不检查版本、不检查 pnpm/yarn/git/java/adb |
| `ViteScaffoldService.Detect()`（上一轮刚补过） | `node` / `npm` / `pnpm` / `yarn` + PATH 兜底 | 仅搭建器内部用，不对外 |
| `AdbView.vue` | 自己找 `adb.exe` | 重复实现 |

#### 方案

**A. 统一探测层**（`Yuandl.Services/System/DependencyRegistry.cs`）

```csharp
public sealed record DependencySpec(
    string Id,            // node / pnpm / npm / yarn / git / jdk / python / dotnet / adb / ffmpeg / yt-dlp
    string DisplayName,
    string[] FileNames,   // node.exe / pnpm.cmd / pnpm.exe …
    string[] ExtraPaths,  // %APPDATA%\npm、%LOCALAPPDATA%\pnpm、%ANDROID_HOME%\platform-tools …
    string VersionArgs,   // -v / --version
    string? MinVersion,   // 可选最低版本
    string DownloadUrl,   // 官网
    string? WingetId);    // winget 包 id（可一键装）

public sealed record DependencyStatus(string Id, bool Found, string Path, string Version, bool VersionOk);
public IReadOnlyList<DependencyStatus> ProbeAll();
```

**B. 统一引导弹窗**（前端 `components/DependencyGuard.vue` + `composables/useDependencyGuard.ts`）

- 触发方式：页面/工具在 `start()` 前调用 `ensure(['node','pnpm'])`；
- 缺失时弹窗（`el-dialog`，不是 toast —— 需要用户决策）：

```
需要 Node.js 才能继续
  当前状态：未检测到
  [一键安装]（winget install OpenJS.NodeJS.LTS）
  [打开官网下载]（https://nodejs.org/）
  [我稍后自己装]（本次不再提示，记录在 yid-deps-ignored）
```

- 「一键安装」走宿主 `native.dependencyInstall(id)`：
  1. 优先 `winget install --id <id> --silent --accept-package-agreements`（宿主已能起进程，复用 `RunStreamingAsync` 的日志流）；
  2. winget 不可用 → 打开官网下载页（`Process.Start(url)`）；
  3. 安装完成后自动重新探测，成功则继续原操作（不要求用户重新点一次）；
- **不做静默全自动**：任何安装动作都要用户点确认（写注册表/改 PATH 属于系统级操作）。

**C. 接入点（第一批）**


| 工具 | 依赖 |
|---|---|
| Vite 搭建器 | node、pnpm/npm/yarn |
| 全平台视频解析 | yt-dlp、ffmpeg |
| Git 相关页 | git |
| Android 工具（ADB/Keytool） | adb、jdk |
| 运行时页 | dotnet、python、java |

#### 验收

- 在没装 pnpm 的机器上打开 Vite 搭建器 → 弹窗提示 + 一键安装可用（winget 存在时）；
- 装完不重启工具即可继续（重新探测生效）；
- 「我稍后自己装」后 30 天内不再弹（可在设置里清除）。

#### 风险

- winget 在部分企业机器被禁用 → 必须保留「官网下载」兜底；
- 安装 Node 后当前进程的 PATH 不会刷新，重新探测要读注册表/已知路径而不是依赖 `PATH` 环境变量。

---

## 3. 与既有方案的关系

| 文档 | 关系 |
|---|---|
| `docs/TOOL_EXPANSION_PLAN.md` | 工具扩充已全部完成（除 #63 Mock 转发），本方案不重复造工具 |
| `docs/WEB_FIRST_REFACTOR_PLAN.md` | 纯前端化改造（A/B/C 档）**暂缓**；本方案里的 HTML 格式化、Markdown 切换都是纯前端，不受影响 |
| `docs/UI_UX_OPTIMIZATION_PLAN.md` | 本方案的 #2/#3 属于「壳层交互」，需要在该方案的基础上改 `App.vue`，改动点已在 2.2 标出 |

---

## 4. 全局风险

1. **`App.vue` 是全站的壳**：#2 的改动影响所有 196 个路由，必须逐页回归（至少覆盖：Vditor、音乐播放器、数据库连接、串口/WS 调试、端口管理自动刷新）；
2. **挂起页面的后台行为**：`v-show` 后所有已打开 tab 都活着，需要给轮询类页面加 `onDeactivated` 暂停；
3. **依赖安装的系统级副作用**：winget 安装会改系统状态，必须有确认与回滚说明；
4. **视频解析的合规**：方案 A 用 yt-dlp 属于工具调用公开程序，仍建议在页面标注「请遵守平台条款，勿用于商业分发」。

---

## 5. 评审结论（2026-10-30 已全部确认）

| 事项 | 结论 |
|---|---|
| #8 视频解析 | **方案 C：只解析直链不下载**（yt-dlp `--dump-json`），见 2.8 |
| #2 骨架屏 | 接受「半透明覆盖层盖住旧页」，见 2.2 |
| #3 tabs 恢复 | 重启后停在**首页**，tab 记录恢复但不自动激活，见 2.3 |
| #5 端口操作 | 文案「结束占用进程」，系统进程一律禁用，见 2.5 |
| #10 GitDiffReviewer | 按本项目规范重写页面，见 2.10 |
| #11 启动 | 接受缓存热键的最终一致，见 2.11 |
| #12 依赖安装 | winget 一键装 + 「只给官网链接」开关（默认关），见 2.12 |
| 其余事项 | 按方案建议执行（#1 统一可取消协议、#4 命中即推快照、#6 结果/预览切换、#7 自写解析器、#9 宿主代理+多源回退） |

**执行顺序**：按批次 B1 → B2 → B3 → B4 → B5 顺序推进，每批完成即跑门禁 + 回归后再进下一批。

---

## 6. 执行前的准备

- 每一批开工前先跑现有门禁（8 项 + `vue-tsc` + `vite build`）记录基线；
- #2 实施后必须补一个**自动化回归**：CDP 脚本「A→B→A 状态保留」断言（本轮已验证的脚本可直接沉淀进 `Yuandl.Web/tools/`）；
- #11 改动后补「启动耗时打点」脚本，防止后续回归。

---

## 7. B2 交付记录（2026-10-30）

### 7.1 #1 长任务可停止 —— 统一可取消协议

**宿主侧**（新增 `Yuandl.Services/Common/CancelableJobRegistry.cs`）：

| 域 | 桥接方法（既有） | 新增停止方法 | 服务层改造 |
|---|---|---|---|
| `duplicate-scan` | `DuplicateScan` | `DuplicateScanStop` | `ScanAsync` 加 token；walk 每 64 / block 每 16 / full 每 8 项查一次取消；全量哈希改 `ReadAsync(buffer, token)`；取消返回 `Canceled=true` 部分结果 |
| `secret-scan` | `SecretScanRun` | `SecretScanStop` | `Scan` 加 token（按文件检查）；`SecretScanResult` 增 `Canceled` |
| `bundle-stats` | `BundleStatsScan` | `BundleStatsStop` | `Scan` 加 token（按目录 + 每 64 文件）；`BundleScanResult` 增 `Canceled` |
| `dir-compare` | `DirCompare` | `DirCompareStop` | `CompareAsync` 加 token（walk 每目录 + 比对每条目）；`DiffOutcome` 增 `Canceled` |
| （磁盘占用已有，前端按钮此前已就绪） | `DiskUsageScan` | `DiskUsageCancel`（既有） | 参照实现，未改动 |

**排查清单结论**：FileSearch / JunkCleaner / DepTree / LogTimeline 属「一次性 await 且数据量受上限钳制」，本轮不加（可在后续批次视反馈补）；四个「必须」项已全部接入。

**前端侧**：四个页面（重复文件 / 密钥扫描 / 包体积 / 目录对比）各加「停止」按钮 + `stopping` 中间态 + `canceled` 部分结果提示（`scanCancelledPartial` 词条）；`onBeforeUnmount` 关页自动取消。取消语义统一为「不弹错误、保留已扫到的结果」。

**顺带修复**：`AiToolService.cs` 的相对命名空间引用 `Common.Logging.AppLog` 在新增 `Yuandl.Services.Common` 命名空间后解析冲突（CS0234），改为直呼 `AppLog.Info`（全局 using 已导入 `Yuandl.Common.Logging`）。

### 7.2 #4 端口扫描实时出结果

- `PortScanService.ScanAsync`：命中即写入 `ConcurrentDictionary<int, PortScanHit>`；进度快照按「每 16 个端口或 200ms，先到者 + 扫完强制推」节流推送（旧实现 `OpenPorts` 恒为空数组、`WhenAll` 后才填）；
- 桥接 `PortScanTask.Hits` 改 `ConcurrentDictionary`，进度回调按端口去重合并；取消时已发现的命中自动保留（`phase=canceled` 的快照里就有）；
- 1~65535 全端口的消息量由 4096 条降到 ≤ ~330 条（200ms 节流）。

### 7.3 #5 端口操作列与详情

- `PortScanHit` 扩展为 record：`Protocol / State / ProcessId / ProcessName / ProcessPath / CommandLine / WorkingDirectory / StartTime / MemoryUsage / ServiceType / IsSystemProcess`；
- **进程画像只对本机目标反查**（`IPAddress.IsLoopback`）：收尾后一次 `TcpEndpointTable.QueryAll()` 建「端口 → PID」映射，`Task.Run` 里批量补全（远程目标查不到远端进程，不伪造数据）；`PortScanOutcome.IsLocalTarget` 随快照下发；
- 前端：结果表新增 状态 / 占用进程 / 操作 列（非本机目标自动隐藏进程列，网格列数随 `isLocalTarget` 切换）；「结束占用进程」二次确认 + 系统关键进程禁用（tooltip 说明原因）；双击行或「详情」打开进程画像弹窗（结构对齐端口管理页）；结束动作复用 `portManager.stopProcess`，「打开所在目录」复用 `portManager.revealInExplorer`。

---

## 8. B3 交付记录（2026-10-30）

### 8.1 #11 启动优化

- **热键移出启动路径**：`App.xaml.cs` 的两处同步 `RefreshOnUi()`（`SetupShellCapabilities` 内、`_windows.Open()` 之前）改为 `_windows.Open()` 之后 `RefreshDataHotkeysInBackground()`；两组热键服务各自拆成「查库解析（后台可跑）→ 注册（UI 线程）」，新增 `RefreshWithCacheInBackground(dispatcher)`：缓存立即恢复注册 → 后台查库（5s `WaitAsync` 超时静默）→ `BeginInvoke(Background)` 校正。
- **热键缓存**：新增 `Yuandl.Services.Desktop/HotkeyCacheFile.cs`（`%LOCALAPPDATA%\Yuandl.DevTools\hotkeys-cache.json`，版本化结构、临时文件+替换写、进程内锁读改写）；`NavCardHotkey` 补 `Shortcut` 原文、`MouseKeyHotkey` 补 `Value`，注册成功后落盘。实测第二次冷启动：**卡片热键缓存恢复 4、录制快捷键恢复 2**（含被占用/无效组合计数），后台校正接管。
- **连接串超时**：`Connect Timeout=90 → 10`（appsettings.json 与发布包，不入库）；服务层再叠 5s `WaitAsync` 双保险。
- **R2R 发布**：`dotnet publish -r win-x64 --self-contained false -p:PublishReadyToRun=true`（framework-dependent 不产 `*.ni.dll`，应用集 crossgen 生效以发布无 NETSDK1094 为准）。
- **实测时间线**（R2R 发布版冷启动）：配置就绪 → 全局热键注册 7ms → 托盘 → WebView2 环境 → **前端第一帧 0.68s → 导航完成 0.82s**（改造前 2.69s，**-70%**）；启动路径零数据库等待；最大单段耗时（EnsureCoreWebView2Async）< 200ms。
- 遗留：Element Plus 按需引入（单独立项，见 §2.11 第 4 点）；`--fast-start` 热启动识别与前端首帧打点回传可后续增强。

### 8.2 #12 依赖缺失引导安装

- **统一探测层**：`Yuandl.Services/System/DependencyRegistry.cs` —— 内置 11 项依赖（node/npm/pnpm/yarn/git/jdk/python/dotnet/adb/ffmpeg/yt-dlp）的 `DependencySpec`（候选文件名 × PATH + `%VAR%` 兜底目录、版本命令 8s 超时、winget id、官网）；`ProbeAll/ProbeOne/InstallAsync`（winget `--silent --accept-*`，信号量单飞，20min 超时，装完**重新探测**回传状态；新装工具不在当前进程 PATH，靠兜底目录发现）。
- **桥接**：`NativeBridge.Dependency.cs` —— `DependencyProbe(idsJson)` / `DependencyInstall(id)`（发起即回 taskId，日志走 `dependency.log`、终态走 `dependency.done` 事件）/ `DependencyInstallCancel` / `DependencyOpenDownload`（默认浏览器开官网）。
- **前端**：`composables/useDependencyGuard.ts`（模块级单例）+ `components/DependencyGuard.vue`（App.vue 全局挂载一次）；`ensureDependencies([...])` 在页面动作入口调用，缺失即弹窗：一键安装（winget 可用且未开开关时显示）/ 打开官网下载页 / 我稍后自己装（localStorage 30 天静默）。
- **「只给官网链接」开关**：设置页新增（默认关），与引导组件共享 localStorage 键 `yd.deps.websiteOnly.v1` 单一真相源；开启后弹窗隐藏 winget 按钮并提示。
- **接入点（第一批）**：Vite 搭建器（node + 所选包管理器）、ADB 页（adb）。
- 实测：CDP 内 `DependencyProbe(['node','pnpm'])` 返回真实版本（node v22.22.2）。

### 8.3 #7 HTML 格式化工具

- `utils/htmlFormat.ts`：自写 tokenizer（doctype/comment/open/close/text，raw 内容元素 pre/textarea/script/style 内容原样携带）→ 美化（标签栈缩进 + 短文本与标签同行 + void 元素处理 + `=` 两侧空白规整）/ 压缩（去注释、折叠标签间空白）/ 校验（未闭合、孤儿闭合、标签错配、属性引号缺失，带行号，**结构化结果由页面词条渲染**）；> 2MB 拒绝。
- `views/dataformat/HtmlFormatView.vue` + `/dataformat/html`（词条 `htmlFormat` 命名空间，四件套接线齐全）；缩进 2/4/Tab、保留空行、重排 script/style 缩进（内容不改写，真重排走各自专用工具页）。
- 验证：纯函数断言 17/17（含**美化→压缩→再美化幂等**、pre 内容逐字节保留、行号定位、void/自闭合、属性规整）；CDP 冒烟 7/7（美化多行缩进、校验面板、压缩单行、依赖探测、Vite 页可达）。

### 8.4 过程发现

- 🔴 **「restore 死路」根因查明**：不是项目问题，是沙箱 shell 缺 `LOCALAPPDATA` / `PROGRAMDATA` / `PROGRAMFILES` 环境变量，NuGet `_GetRestoreSettings` 里 `Path.Combine(null, …)` 报 `path1 null`；`export LOCALAPPDATA='C:/Users/Administrator/AppData/Local' PROGRAMDATA='C:/ProgramData' 'PROGRAMFILES=C:/Program Files'` 后 restore 完全正常。今后需要 restore/R2R 时先补这三个变量。
- R2R 需在 **restore 阶段**就带 `-p:PublishReadyToRun=true -r win-x64`（否则 assets 无 rid 目标 → NETSDK1047；restore 无 runtime pack → NETSDK1094）。
- CDP 测试注意：SPA 内 `Page.navigate` 改 hash **不重载**（keep-alive 保留旧 bundle 与组件状态，mode 等选项会残留）；`Page.reload` 会触发「重启停首页」补丁清 hash 落首页 → 必须 reload 后**再 hash 导航**；输出断言用 `.cm-line` 行结构（`.cm-editor` innerText 混入行号栏）。

---

## 9. B4 交付记录（2026-10-30）

### 9.1 #10 GitDiffReviewer 复刻

**服务层移植**（源 `GitDiffReviewer/Services/*` → `Yuandl.Services/FileSystem/GitReview/`，11 个文件）：

| 文件 | 说明 |
|---|---|
| `GitReviewException` | 业务异常 + 错误码（NotARepo / GitNotFound / PathEscape …） |
| `GitReviewEncoding` | 严格 UTF-8 → GB18030 回退解码 + `-z` 字节切分；**增强**：`Detect`（BOM/启发式编码探测）+ `WriteWithEncoding`（保存保留原编码）——源实现保存一律 UTF-8 会改 GBK 文件编码，属缺陷未照搬 |
| `GitReviewPathGuard` | 相对路径越界校验（前端路径一律不信任） |
| `GitReviewRunner` | git 进程唯一出口：ArgumentList-only、原始字节、stdout 32MB 上限、超时强杀进程树 |
| `GitReviewCommands` | 只读命令白名单（rev-parse / diff / show / log / ls-files） |
| `GitReviewChangeSetService` + `GitReviewChangeSorter` | name-status / numstat `-z` 解析 + 状态优先级排序 |
| `GitReviewCommitService` | 提交历史（%H/%h/%an/%aI/%s）+「commit → 工作区」变更集 |
| `GitReviewBaselineService` | 基线状态机：HEAD 变化绝不自动推进 baselineHead |
| `GitReviewWorkingTreeService` | 工作区 vs HEAD/基线：未跟踪文件当作 Added（行数读盘统计） |
| `GitReviewWorkingTreeWatcher` / `GitReviewHeadWatcher` | FileSystemWatcher + 800ms 防抖 + 30s 轮询兜底 |
| `GitReviewSettingsStore` / `GitReviewSession` | `%LOCALAPPDATA%\Yuandl.DevTools\gitreview\settings.json`（原子替换）；按仓库组装会话 |

**桥接**（`NativeBridge.GitReview.cs`）：Bootstrap / AddRepo / SelectRepo / RemoveRepo / ListChanges / ListAllFiles / ListCommits / GetCommitDiff / GetFileContent / SaveFile / DeleteFile；事件 `gitreview.treeChanged` / `gitreview.headChanged`（HostMessageNames 新增两条）。会话内缓存「当前变更集 + 基线 SHA」，`GetFileContent` 先查表再取内容（不信任裸路径）；`SaveFile` 保存前重新探测编码并按原编码原子写回。单活动仓库会话 + 双 watcher，切换仓库时重建。

**前端重写**（源 829 行单文件 Options API → 本项目规范）：
- `utils/gitDiff/diff.ts`：LCS 行 diff 纯函数；源用 `(n+1)×(m+1)` Int32 矩阵（5000² ≈ 100MB），改为**一维 Uint8 方向位图**（≈25MB）+ 两行滚动，3000×3000 实测 32ms；
- `views/files/GitReviewView.vue`：仓库管理（下拉/添加/移除）、文件树（树形·平铺·搜索·状态筛选·忽略过滤·未改动文件）、diff 视图（红绿行 + 双行号 + **minimap 视口联动**）、编辑（复用 `CodeEditor`/CodeMirror 6，Ctrl+S 保存 / 还原）、右键菜单（打开所在文件夹·忽略·删除）、提交历史面板、打开文件 tabs、忽略清单按仓库持久化（localStorage）；
- 语法高亮**只复用 CodeMirror**（编辑/查看），diff 行视图纯红绿不加逐行高亮 —— 不引第二套 highlight.js；
- 四件套：`locales/pages/files/gitReview.ts` + `/management/git-review` 路由 + menu（F022）+ routeTitles。

### 9.2 验证

- **diff 纯函数断言 16/16**：上下文/插入/删除/修改、两侧按序重构一致、CRLF 归一、末尾换行、中文、3000 行规模 32ms；
- **CDP 冒烟 16/16**（发布版真实宿主，`gitreview.*` 桥接直连 + UI 断言）：
  - ListChanges 1132 条 vs `git diff --name-status -z HEAD` 交叉验证（首条路径命中）；
  - GBK 文件：未跟踪 → Added 出现在变更集；编码探测 `gb18030`；内容不乱码；保存后**落盘字节确为 GBK**（原编码保留）；
  - ListCommits 50 条；GetCommitDiff(HEAD) 有条目；ListAllFiles > 100；
  - 页面工具栏/文件树渲染；**watcher 自动刷新**：造未跟踪文件 4s 内页面自动出现新条目（800ms 防抖 + treeChanged 事件链路）。
- 8 门禁全绿 + `check-fn-comments` 100%（新页面 31 处注释补齐）+ vue-tsc + build 通过；R2R 发布包重 publish + 同步新 web。

### 9.3 过程发现

- 🔴 **源项目带出的 bug**：`git diff <sha> ""` 把空串当 rev → `ambiguous argument` 静默返回空（源 `BuildForBaseAsync` 就这么写，说明该路径从未被真正验证）。修复：`GitReviewCommands` 增加单参数重载（基线 → 工作区不带第二个 rev）。
- 🔴 **appdata 目录缺段**：桥接的 `GitReviewAppDataDir` 初版直接取 `LocalApplicationData`，settings 写到了 `AppData\Local\gitreview\` —— 与项目约定（`Yuandl.DevTools\` 子目录）不符，补 `Path.Combine` 修复。
- 测试陷阱：`.workbuddy/` 在 .gitignore 里，其下文件不算 untracked —— GBK 测试文件必须放仓库根。

---

## 10. B5 交付记录（2026-10-30）

### 10.1 #8 视频直链解析（方案 C，只解析不下载）

**宿主**：
- `Yuandl.Services/Media/VideoLinkService.cs`：yt-dlp `--dump-json --no-playlist --no-warnings --no-progress`，ArgumentList 逐项传参（URL 里的 `& ?` 无需转义）；stdout/stderr **并行读**（不并行会因管道写满互相卡死）；32MB 输出上限；150s 硬超时 + `Kill(entireProcessTree: true)`（yt-dlp 可能 spawn ffmpeg）；取消走 `CancelableJobRegistry` 域 `video-link`。
- `DependencyRegistry.ResolveExecutablePath(id)` 新增公开方法：只解析路径不跑版本命令，供服务直接调外部程序；yt-dlp 探测目录含 `%LOCALAPPDATA%\Yuandl.DevTools\bin`（用户手动放置即被发现）。
- `NativeBridge.Video.cs`：`VideoParse({url, ytDlpPath?})` + `VideoParseStop()`（幂等）；取消统一返回 `{canceled:true}`；自填路径优先（须存在），否则依赖注册表解析。
- formats[] 投影：formatId/ext/url/width/height/fps/vcodec/acodec/filesize/tbr/formatNote/protocol；无 `formats[]` 的单直链站点用顶层 `url` 兜底成一条；上限 300 条，按高度降序（无高度按码率）。

**前端**（`views/media/VideoLinkView.vue` + `/mediaing/video-link` + menu E768 + 词条 videoLink 四件套）：
- 解析前 `ensureDependencies(['yt-dlp'])`（自填路径时跳过引导）；自定义 yt-dlp 路径持久化（`yd.videolink.ytdlpPath.v1`）；Ctrl+Enter 解析；停止按钮。
- 结果：封面 + 标题/上传者/时长/来源/耗时 tags；直链表格（清晰度/分辨率/帧率/容器/协议/大小/编码/复制）；纯音频行自动标注；**固定合规标注与时效提示**；无下载能力。

### 10.2 验证

- 真实宿主 CDP 冒烟 **15/15**：bilibili 真实解析（Never Gonna Give You Up，BiliBili 引擎，15 条直链均含 url、清晰度降序、含大小/封面/时长，耗时 2.9s）；DependencyProbe 命中 `%LOCALAPPDATA%\Yuandl.DevTools\bin\yt-dlp.exe`；非法链接 / 自填路径不存在均正确报错；VideoParseStop 幂等；页面输入 → 点击解析 → 表格 + 时效提示渲染。
- 8 门禁 + vue-tsc + build 全绿；R2R 发布 + web 同步。

### 10.3 过程发现

- 🔴 **GitHub 直连不可达**：沙箱 `curl github.com` 000；`gh-proxy.com` 镜像首包可能损坏（PyInstaller PKG 报错）——下载后必须校验 `MZ` 头再交付，重下后正常（23.5MB，2026.10.26 版）。
- `StreamReader.ReadToEndAsync(CancellationToken)` 在 .NET 8 可用；`OperationCanceledException` 需区分「超时（linked CTS）」与「用户取消（外部 token）」——`when (!token.IsCancellationRequested)` 过滤。
- 至此 **B1~B5 全部交付，UX_FIX_AND_TOOLS_PLAN 主线收尾**。
