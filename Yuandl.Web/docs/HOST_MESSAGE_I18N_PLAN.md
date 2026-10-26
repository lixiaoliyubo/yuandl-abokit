# 宿主返回中文的治理方案

> **状态**：方案稿（待评审实施）
> **提出**：2026-10-26
> **核心主张**：**宿主（C#）不传中文**，只传「稳定的错误码 / 消息键 / 结构化参数」，
> 由前端用 `t()` 按当前语言渲染 —— 与现有 `locales/pages/<ns>.ts` 完全同一套机制。

---

## 一、问题现状（实测数据）

### 1.1 中文的来源分布

宿主 `Yuandl.DevTools` 中所有会**穿过 COM 边界进入前端**的中文：

| 位置 | 数量 | 典型例子 |
| --- | --- | --- |
| `BridgeResult.FailJson(code, "中文…")` | **217 处**（共 439 个 `FailJson` 调用） | `FailJson("NotFound", $"文件不存在：{full}")` |
| ├ 其中**固定句**（无插值） | 144 处 | `FailJson("InvalidParams", "参数不能为空")` |
| ├ 其中**带参句**（有 `{…}` 插值） | 73 处 | `FailJson("NotFound", $"文件不存在：{full}")` |
| ├ 其中**内嵌 `ex.Message`** | 16 处 | `FailJson("ReadFailed", ex.Message)` ← **不可翻译** |
| └ 其中**纯英文/无中文** | 222 处 | `FailJson("InvalidParams", "invalid params")` ← 已可国际化 |
| `BridgeResult.OkJson(new { message = "中文…" })` | **12 处** | `message = $"连通正常（{models.Data.Count} 个模型）"` |
| 业务数据字段（DTO / 返回对象里的文本值） | 约 **30 处** | `"应用程序(.exe)"`、`"夏令时"`、`"未实行夏令时"` |
| 事件回推 payload | 少量 | 进度条状态文本 |

**唯一错误码 175 个**，其中高频：`InvalidParams`(67)、`AdbActionFailed`(22)、`NotFound`(17)、
`InvalidPath`(14)、`InvalidOptions`(9)、`InvalidId`(9)。

> 📌 **重要修正**：439 个 `FailJson` 里**已有 222 个（50.6%）本身不含中文**
> （直接传 `ex.Message` 或英文短语）—— 这些**不需要改协议**，
> 只需前端能正确处理「无 key」的降级路径。
> 真正要迁移的是 **217 处中文**。

### 1.2 为什么这是必须解决的问题

1. **英文模式下必然残留中文。** 前端 315 处消费 `cause.message` / `err.message`，
   这些文本是宿主写死的中文 —— 英文界面里会直接冒中文，
   i18n 迁移的「零残留中文」验收在**宿主错误路径上直接失效**。
2. **动态内容无法进词典。** `文件不存在：{full}`、`目录 {folderPath} 已成功共享为 {shareName}`
   这类句子每次都不同，运行时拼出来的整句永远补不完词典
   （这正是本项目 2026-10-25 撤销「运行时 DOM 词典翻译引擎」的原因）。
3. **错误码与文案耦合。** 同一个语义（"文件不存在"）在 217 处各写一遍中文，
   改一次措辞要改 217 个文件；也无法保证同一语义在 UI 上措辞一致。

---

## 二、方案总览

### 2.1 三类文本，三种处理方式

| 类别 | 判定标准 | 宿主传什么 | 前端怎么渲染 |
| --- | --- | --- | --- |
| **A. 固定文案** | 同一句话永远一样 | `messageKey`（如 `host.errors.fileNotFound`） | `t(messageKey)` |
| **B. 带参文案** | 句式固定，只有参数变 | `messageKey` + `params`（如 `{ path }`） | `t(messageKey, params)` |
| **C. 数据** | 是数据不是文案（文件名、路径、扩展名描述） | **保持原样**，但改用**枚举/结构化字段** | 按语义分派到 key |

**关键点**：错误消息**几乎全是 B 类**（"文件不存在：{path}"），不是 A 类。
所以方案的核心不是"建个错误码→文案的映射表"，而是
**「错误码 + 参数字典」→ 词条**。

### 2.2 目标形态

```csharp
// ❌ 现在：宿主拼好中文再传
return BridgeResult.FailJson("NotFound", $"文件不存在：{full}");

// ✅ 之后：宿主只传「键 + 参数」
return BridgeResult.FailJson("NotFound", "host.errors.fileNotFound",
                              new { path = full });
```

```ts
// 前端自动查词条渲染
// host.errors.fileNotFound → "文件不存在：{path}" / "File not found: {path}"
```

---

## 三、详细设计

### 3.1 桥接信封扩展

`BridgeResult` 增加两个可选字段（**不破坏现有协议**，旧调用点可继续只传 `message`）：

```csharp
internal sealed class BridgeResult
{
    public bool Ok { get; init; }
    public object? Data { get; init; }

    /// <summary>机器可读错误码（如 NotFound / Denied / InvalidPath）。</summary>
    public string? Code { get; init; }

    /// <summary>
    /// 用户可读说明（**兼容字段**，仅中文时使用）。
    /// 🔴 新代码不应再填中文 —— 走 <see cref="MessageKey"/> + <see cref="MessageParams"/>。
    /// </summary>
    public string? Message { get; init; }

    /// <summary>消息词条键（如 host.errors.fileNotFound）。前端用 t() 渲染。</summary>
    public string? MessageKey { get; init; }

    /// <summary>消息插值参数（如 { path = "C:\a.txt" }）。</summary>
    public Dictionary<string, object?>? MessageParams { get; init; }

    public static string FailJson(string code, string message) => ...      // 保留（旧）
    public static string FailJson(string code, string key, object? parameters = null) => ...  // 新增
}
```

> **重载签名不冲突**：`FailJson(code, string)` 与 `FailJson(code, string, object?)`
> 在 C# 里会歧义 → **新方法改名**为 `FailKeyJson(code, key, params)`，
> 或把旧签名改名为 `FailTextJson`。推荐：`FailJson(code, key, params)` +
> 旧调用点批量迁移（217 处，可脚本化）。

### 3.2 前端渲染：统一入口，不散落在 315 个调用点

**不要**让每个页面写 `t(cause.messageKey, cause.messageParams)` —— 315 处会写错。

在 `src/api/bridge.ts` 里做**一次性解析**：

```ts
export class HostCallError extends Error {
  readonly code: string
  /** 词条键（A/B 类文本） */
  readonly messageKey?: string
  /** 插值参数（B 类文本） */
  readonly messageParams?: Record<string, unknown>

  constructor(code: string, message: string, messageKey?: string, messageParams?: Record<string, unknown>) {
    super(message)
    this.name = 'HostCallError'
    this.code = code
    this.messageKey = messageKey
    this.messageParams = messageParams
  }
}
```

`unwrapResult` 里：

```ts
if (!parsed.ok) {
  throw new HostCallError(
    parsed.code ?? 'Unknown',
    parsed.message ?? translate('pages.common.host.methodCallFailed', { method }),
    parsed.messageKey,
    parsed.messageParams,
  )
}
```

再提供一个**给 UI 用的格式化函数**（页面只调这一个）：

```ts
/**
 * 把宿主错误翻译成当前语言的文案。
 * 🔴 为什么必须在这里统一做，而不是让 315 个调用点各自处理：
 *    页面拿到的是 `HostCallError`，翻译规则要在**一处**定义，
 *    否则「有 key 的翻译、没 key 的原样透传」这种分支会散落成 315 份，
 *    漏一处就是一处英文残留。
 */
export function formatHostError(cause: unknown, fallbackKey = 'pages.common.host.unknownError'): string {
  if (cause instanceof HostCallError) {
    if (cause.messageKey) {
      return translate(cause.messageKey, cause.messageParams ?? {})
    }
    // 旧宿主 / 无 key：message 是中文 → 不能直接显示（英文模式会残留）
    // 降级策略见 §3.5
    return translate(fallbackKey, { code: cause.code, detail: cause.message })
  }
  return cause instanceof Error ? cause.message : String(cause)
}
```

页面改法（一次性 sed 替换 315 处）：

```ts
// ❌ 现在
ElMessage.error(t('pages.diskUsage.scanFailed', { msg: toMessage(cause) }))

// ✅ 之后
ElMessage.error(t('pages.diskUsage.scanFailed', { msg: formatHostError(cause) }))
```

### 3.3 词条组织：与 `locales/pages` 完全同构

**新建 `src/locales/pages/host.ts`**（与现有 151 个页面词条文件同格式）：

> ✅ **零配置生效**：`src/locales/pages/index.ts` 用 `import.meta.glob('./*.ts', { eager: true })`
> **自动发现**本目录下所有 `.ts`（命名空间 = 文件名），
> 并对非词条文件做 `{ zh, en }` 存在性过滤。
> → 放进 `pages/host.ts` 即自动成为 `pages.host.*` 命名空间，**无需改 `index.ts`**。
> （`import.meta.glob` 只扫 `./*.ts`，不递归 —— 所以放 `pages/` 根下，不要建子目录。）

```ts
/**
 * 宿主错误/消息词条（中文 / English 成对）。
 * 🔴 命名空间是 host（不是 pages.xxx）—— 它对应「宿主桥接」这一类，
 *    而不是某个具体页面。键名与 C# 侧 `MessageKey` 一一对应。
 */
import type { PageMessages } from '../catalog-types/types'

const zh = {
  errors: {
    fileNotFound: '文件不存在：{path}',
    dirNotFound: '目录不存在：{path}',
    pathNotFound: '路径不存在：{path}',
    invalidParams: '参数无效：{reason}',
    scanFailed: '枚举目录失败：{reason}',
    technical: '操作失败：{detail}',
    // …
  },
  warnings: {
    // …
  },
}

const en: PageMessages<typeof zh> = {
  errors: {
    fileNotFound: 'File not found: {path}',
    dirNotFound: 'Directory not found: {path}',
    pathNotFound: 'Path not found: {path}',
    invalidParams: 'Invalid parameters: {reason}',
    scanFailed: 'Failed to enumerate directory: {reason}',
    technical: 'Operation failed: {detail}',
    // …
  },
  warnings: {
    // …
  },
}

export default { zh, en }
```

**键名与 C# 的对应关系**：

| C# `MessageKey` | 前端词条 |
| --- | --- |
| `host.errors.fileNotFound` | `pages.host.errors.fileNotFound` |
| `host.warnings.hotkeyOccupied` | `pages.host.warnings.hotkeyOccupied` |

> 约定：宿主只写**不带命名空间前缀的相对键**（`host.errors.fileNotFound`），
> 前端在 `translate()` 里统一加 `pages.` 前缀 —— 这样 C# 侧不必知道前端的词条树结构，
> 换命名空间时不用动 217 个 C# 文件。

### 3.4 C 类（数据）怎么处理

有些中文**是数据不是文案**，比如：

```csharp
".exe" => "应用程序(.exe)",     // 扩展名描述
"夏令时模糊时间",              // 时区状态
```

这类**不能简单翻译**（"夏令时" 是专有名词），也**不能直接进错误消息词典**。

**方案：宿主返回「枚举值 + 标签」双字段**：

```csharp
// ❌ 现在
new { dstMessage = "夏令时模糊时间" }

// ✅ 之后：机器可读枚举 + 独立标签
new { dstKind = "AmbiguousDst", dstLabel = "夏令时模糊时间" }
```

前端：

```ts
// dstLabel 是数据（中文专有名），dstKind 才是可翻译的
t(`pages.time.dst.${dstKind}`)  // "Ambiguous DST"
```

**判定标准**：这个值**需要用户看懂**吗？需要 → 走词条；
只是内部标识 → 直接传标识。

**扩展名描述**同理：

```csharp
// ❌
".exe" => "应用程序(.exe)",
// ✅
".exe" => new { Kind = "app", Label = "应用程序(.exe)" },
// 前端
t(`pages.fileType.${kind}`)   // "Application (.exe)"
```

> **注意**：这类改动会牵动 DTO，**建议放到第二批**（§6 路线图），
> 先把「错误消息」这条主线（占 217/230 处）做完。

### 3.5 兼容与降级（关键：不能一刀切切崩）

改造期间**新旧宿主并存**，必须有降级链：

```
前端拿到 HostCallError：
  ① 有 messageKey         → t(messageKey, params)        【新路径，最优】
  ② 无 key，code 已知      → t(`host.errors.${code}`)    【按错误码兜底】
  ③ 无 key，code 未知      → t(fallbackKey, {code, detail}) 【最后兜底】
```

第 ② 步很重要：**175 个错误码**里，高频的十几个（`InvalidParams` / `NotFound` /
`InvalidPath` / `InvalidOptions` / `InvalidId` …）可以**只建码→词的映射**，
不必为 217 处消息逐条建词条 —— 大幅降低改造成本。

第 ③ 步的 `detail` 是宿主传来的中文，**英文模式下仍会残留**。
所以第 ③ 步的文案要写成"技术性兜底"，例如：

```ts
unknownError: '操作失败（{code}）'   // 不带 detail，避免中文残留
unknownErrorWithDetail: '操作失败（{code}）：{detail}'  // 中文模式下用
```

→ **英文模式走前者，中文模式走后者**（按 `locale` 分支）。

> **实现约束**：现有 `translate(key, named?)` 走的是 `i18n.global.t`，
> **非组件模块**用它是安全的（一次性求值，与"错误消息是抛出那一刻的快照"语义一致）。
> 但 `formatHostError` 在**组件的事件回调**里被调用 —— 若 `translate` 返回的是
> 当前语言的即时值就没问题；**不要**把它缓存成模块级常量（会退化成"快照"问题，
> 见 i18n 规范里的热切换陷阱）。

### 3.6 专项：`ex.Message` 类（16 处，不可翻译）

`FailJson("ReadFailed", ex.Message)` 这类把**系统异常原文**直接透传。
它可能是中文、英文、任何语言，且内容每次都不同 —— **不能进词典**。

**处理原则：区分「技术异常」与「业务文案」**

| 类型 | 例子 | 处理 |
| --- | --- | --- |
| **业务文案** | "文件不存在：{path}" | → 走 `messageKey` + 参数 |
| **技术异常** | `ex.Message`（IO 错误、COM HRESULT…） | → **保留原样**，但归到统一码 + 明确标记 |

具体做法：给技术异常一个**专属词条壳**，把原文作为**参数**传：

```csharp
// ❌ 现在：原文直接当 message
BridgeResult.FailJson("ReadFailed", ex.Message);

// ✅ 之后：原文作为 detail 参数，壳由词条提供
BridgeResult.FailJson("ReadFailed", "host.errors.technical", new { detail = ex.Message });
```

```ts
technical: '操作失败：{detail}',      // zh
technical: 'Operation failed: {detail}', // en
```

> ⚠️ `detail` 里若含中文，英文模式仍会残留（如"拒绝访问"）。
> **根治办法**：宿主在抛错前**归一化异常类型** —— 把已知异常映射成稳定错误码，
> 只把真正未知的异常原文透传。例如：
> ```csharp
> catch (UnauthorizedAccessException)
> {
>     return BridgeResult.FailJson("Denied", "host.errors.denied");   // 无 detail
> }
> catch (Exception ex)
> {
>     return BridgeResult.FailJson("ReadFailed", "host.errors.technical",
>                                   new { detail = ex.Message });       // 兜底才带原文
> }
> ```
> 这样**已知异常 100% 可翻译**，只有真正未知的才可能残留（可接受，且罕见）。

---

## 四、错误码 → 词条的映射策略

### 4.1 不逐条建词条（务实做法）

217 条消息若逐条翻译 = 217×2 条词条 + 217 个 C# 改动点。

**务实拆法**：

| 层级 | 数量 | 做法 |
| --- | --- | --- |
| **L1 通用码** | ~15 个高频码 | 建 `host.errors.<code>` 通用词条，**参数化到具体语境** |
| **L2 具体句** | 需要区分语境的（如「文件不存在」vs「目录不存在」） | 单独建词条 |
| **L3 透传** | 极少数特殊场景 | `detail` 原样透传（中文模式下） |

L1 举例：

```ts
errors: {
  // 一个码覆盖多句，靠参数区分
  notFound: '未找到：{subject}',        // subject 由 C# 传 "文件"/"目录"
  invalidParams: '参数无效：{reason}',
}
```

C# 侧：

```csharp
BridgeResult.FailJson("NotFound", "host.errors.notFound", new { subject = "文件", path = full })
```

> ⚠️ 但 `subject = "文件"` **又是中文**！
> → 正确做法：`subject` 传**枚举**（`"file"` / `"dir"`），前端在词条里拼：
> ```ts
> notFound: '未找到{subject}：{path}',
> ```
> → 前端需要把枚举映射成词条 → **多一层间接**。

**结论**：L1 层适合「语义单一」的码（`InvalidParams` 只有一种意思）；
「文件不存在 / 目录不存在」这种**同码不同句**的场景必须走 L2 具体句。

### 4.2 建议的分层结果（估算）

| 层 | 条目数（zh + en） | 说明 |
| --- | --- | --- |
| L1 通用码 | 15 × 2 = 30 | `InvalidParams` / `Busy` / `NotStarted` / `Timeout` … |
| L2 具体句 | ~80 × 2 = 160 | 按高频语义归并后的实际差异句 |
| L3 透传 | ~137 处 | 低频，保持 `detail` 原样（中文模式）或归到通用码（英文模式） |

**总计约 190 条词条**，相比 217×2=434 条，**减少约 56%**，且 L3 可迭代补齐。

---

## 五、实施路线图

| 批次 | 内容 | 影响面 | 风险 |
| --- | --- | --- | --- |
| **P0** | 协议扩展：`BridgeResult` 加 `MessageKey`/`MessageParams`；前端 `HostCallError` 加字段 + `formatHostError` | 纯新增，向后兼容 | 极低 |
| **P1** | 建 `src/locales/pages/host.ts` 词条文件；建 `tools/check-host-message-keys.cjs` 门禁 | 新增文件 | 极低 |
| **P2** | 迁移 **L1 高频码**（~15 个码 / ~67 处调用）；前端 315 处 `toMessage` → `formatHostError` | 中 | 中（需回归错误路径） |
| **P3** | 迁移 **L2 具体句**（~80 句） | 中 | 中 |
| **P3.5** | **`ex.Message` 类专项**（16 处）：宿主把已知异常归一化成稳定码，只留未知异常透传 | 中 | 中（异常路径回归） |
| **P4** | C 类数据（扩展名描述、夏令时、文件类型）改枚举+标签 | 大（牵动 DTO） | 高 |
| **P5** | 清理 C# 侧 `Message` 字段（全部走 key），加编译期/脚本门禁禁止新中文 | — | 低 |

### 5.1 门禁脚本（P1 就要建，防回归）

`tools/check-host-message-keys.cjs`：

- 扫 `Yuandl.DevTools/**/*.cs`：
  - `FailJson(code, "含中文")` → 报「应改用 messageKey」
  - `OkJson(new { message = "含中文" })` → 报「应改用 messageKey」
- 扫 `Yuandl.Web/src/locales/pages/host.ts`：
  - 每个 key 的 zh/en 都非空
  - 插值占位符 `{xxx}` 两边一致
- **交叉校验**：C# 里出现的每个 `MessageKey` 都能在词条文件里找到（防拼错）

> 这与现有 `check-catalog-compile.mjs`（词条编译校验）同源，可复用其
> "走真实 import"的验证方式。

---

## 六、关键设计决策记录（ADR 摘要）

### ADR-1：宿主传「键 + 参数」而非「键」或「整句」

- 只传键 → 丢失路径/原因等上下文（"文件不存在" 少了是哪个文件）
- 只传整句 → 无法翻译
- **传键 + 参数** → 兼顾可翻译与信息完整 ✅

### ADR-2：词条放 `locales/pages/host.ts`，不放 `common.ts`

- `common.ts` 是**跨页面共享**的词条；宿主错误是**跨页面的一类**，
  独立命名空间更清晰，也避免 `common.ts` 膨胀。
- 与现有 151 个页面词条文件同构，`import.meta.glob` 自动发现，零配置。

### ADR-3：保留 `message` 字段但降级为「兼容字段」

- 改造期必然有新旧并存；直接删 `message` 会让未迁移的调用点丢信息。
- 保留但标注"新代码不应再填中文"，最后一批（P5）再清理。

### ADR-4：前端翻译点收口到 `formatHostError` 一个函数

- 315 个调用点若各自写翻译分支 → 必然漏改 → 英文残留。
- 收口一处 = 逻辑可审计。

### ADR-5：C 类数据（枚举+标签）单独排期

- 牵动 DTO 与消费方，风险最高、收益最低 → 放最后。

---

## 七、风险与已知挑战

| 风险 | 影响 | 缓解 |
| --- | --- | --- |
| **遗漏式回归**：217 处迁移中漏一处 | 英文模式该处仍显示中文 | 门禁脚本 P1 就位；每批迁移后跑 `verify-en-layout-overflow` + 残留中文扫描 |
| **参数占位符不匹配**（C# 传 `{path}`，词条写 `{p}`） | 渲染出 `{path}` 字面量 | 词条校验脚本交叉比对占位符集合；`check-catalog-integrity.mjs` 可扩展 |
| **`ex.Message` 内嵌**（如 `$"枚举目录失败：{ex.Message}"`） | 系统异常文本可能是任何语言 | 这类**不翻译**，只透传技术细节 → 归入 L3 或单独 `host.errors.withDetail` |
| **英文模式下 `detail` 残留** | 英文界面有中文 | 第 ③ 步降级按 locale 分支，英文模式不带 `detail` |
| **C# 侧不知道前端词条树** | 键名漂移 | 约定相对键 + 前端加 `pages.` 前缀；门禁交叉校验 |

---

## 八、附录：现状快照（供评审对照）

```
宿主 FailJson 调用总数        439
├─ message 不含中文          222  (50.6%)  ← 无需改协议（已含 ex.Message / 英文）
└─ message 含中文            217  (49.4%)  ← 需要迁移
   ├─ 固定句（无插值）       144
   ├─ 带参句（有 {…}）        73
   └─ 内嵌 ex.Message         16  ← 专项处理（P3.5）

OkJson 带 message 字段          12
业务数据字段含中文            ~30
唯一错误码                    175
高频错误码 Top5              InvalidParams(67) / AdbActionFailed(22) / NotFound(17)
                             / InvalidPath(14) / InvalidOptions(9)
前端消费 cause.message 处     315
现有页面词条文件              151
现有词条总数                  16182
```

---

## 九、给评审的三个问题

1. **是否接受"英文模式下英文不显示 detail"**？
   （即 L3 层的降级文案不带宿主原文。代价：英文用户看不到具体路径；
   收益：零中文残留。可改为把路径等参数结构化传，路径本身不是中文。）
2. **P0 的协议字段名**：`messageKey` / `messageParams` 是否合适？
   （备选：`i18nKey` / `i18nParams`，语义更明确但与 vue-i18n 的 `key` 术语不完全对齐）
3. **C 类数据（扩展名描述 / 夏令时）是否必须进本方案**？
   还是单开一个「宿主数据本地化」议题？
