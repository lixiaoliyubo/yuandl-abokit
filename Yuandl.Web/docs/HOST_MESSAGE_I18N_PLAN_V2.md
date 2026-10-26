# 宿主返回中文的治理方案（v2 · 改进版）

> **状态**：方案稿（待评审实施）· 2026-10-26
> **前置**：`docs/HOST_MESSAGE_I18N_PLAN.md`（v1 草案）
> **v2 的核心变化**：**不再把 217 条中文当成一个整体去翻译**，
> 而是先按「谁该负责这条文案」分层，再决定每层怎么处理。

---

## 〇、v1 方案的自我批判

v1 提出「宿主传 `messageKey` + `params`，前端 `t()` 渲染」。方向对，但有 **4 个实测暴露的缺陷**：

| # | v1 的缺陷 | 实测证据 | 后果 |
| --- | --- | --- | --- |
| ① | **把 217 条当同质问题** | 176 条唯一消息中：**47 条是纯输入校验**（"XX不能为空"）、**17 条内嵌 `ex.Message`**（不可翻译）、**59 条带插值** | 217 条全量翻译 = 约 430 条词条 + 217 处 C# 改动，**性价比极低** |
| ② | **要求宿主逐条设计 key** | 217 处要各起一个语义化 key | 宿主（.NET）要理解前端词条命名，**跨栈耦合**，且 key 拼错只能运行时发现 |
| ③ | **词条数估算偏乐观** | 按语义归并后仍剩 **168 个不同句式**（去重空间极小） | "省 56%" 的承诺不成立 |
| ④ | **完全没碰"根本问题"** | 前端 `required: true` 仅 **4 处**、`.validate()` 调用 **0 处** | 47 条校验文案本该由前端表单层拦，宿主在兜底 |

**v2 的转向**：

> 不是「把 217 条中文翻译掉」，而是
> **「让每条文案回到它该在的层」** —— 该前端拦的让前端拦，
> 该宿主报的让宿主报但只报**事实**，该只是日志的别上屏。

---

## 一、实测：中文错误的真实分层

基于 176 条唯一（码,消息）对的语义分析：

```
唯一 (code, message) 对            176
├─ A. 输入校验类（前端该拦）        47   "XX不能为空" / "请输入XX" / "请选择XX"
├─ B. 系统异常透传（不可翻译）       17   含 ex.Message / ExitCode / COM 错误
├─ C. 业务事实类（宿主该报）        112   "文件不存在" / "已有一轮压测在运行" / "快捷键被占用"
│   └ 其中带插值参数                59
└─ D. 成功响应里的 message           12   "连通正常（N 个模型）"

事件回推（Publish）里的中文
├─ 状态类（UI 文案，需翻译）          ~5   "停止监听" / "开始监听" / "启动/停止"
└─ 日志流类（运行输出，豁免）         40   "🔴 正在取消部署操作..." / ADB 输出 / MQTT 日志
```

> 📌 **日志流 40 处明确豁免**（见层 2.2）：日志语言跟随"执行环境"而非"界面语言"，
> 且内容动态不可枚举 —— 翻译它是本项目 2026-10-25 已经踩过的坑（词典永远补不完）。

---

## 二、v2 方案：四层治理

### 层 0（新增，收益最大）：**校验归前端**

**问题**：47 条 "XX不能为空" 类文案，是宿主在替前端做表单校验。
**v1 做法**：把这 47 条翻译成词条，宿主继续做校验。
**v2 做法**：**前端表单层拦截**，宿主那条降级为兜底。

**为什么更好**：
- 用户**立刻**看到错误（不用等 IPC 往返），体验更好
- 前端已有 Element Plus `el-form` rules 基建，无需自造
- **英文模式下校验提示天然正确**（前端词条本来就双语）
- 宿主那 47 条可以**降级为纯技术日志**，不上屏 → 词条需求直接归零

**落地**：

```vue
<!-- 前端：Element Plus rules，词条已是双语 -->
<el-form :model="form" :rules="rules" ref="formRef">
  <el-form-item prop="host" :label="t('pages.ssh.host')">
    <el-input v-model="form.host" />
  </el-form-item>
</el-form>
```

```ts
const rules = computed(() => ({
  host: [{ required: true, message: t('pages.common.validation.required'), trigger: 'blur' }],
}))
```

```ts
// src/locales/pages/common.ts（已存在的 common 词条，加 validation 段）
export const zh = {
  validation: {
    required: '不能为空',
    // …
  },
}
```

> ⚠️ 注意：`common.ts` 在 `src/locales/` 根（不在 `pages/` 下），命名空间是 `pages.common.*`。

**成本对照**：

| | v1 | v2 |
| --- | --- | --- |
| 47 条校验文案 | 94 条词条 + 47 处 C# 改动 | **1~2 条通用词条 + 前端 rules** |
| 宿主侧 | 保持原样（仍会触发） | 降级为日志，不上屏 |

**宿主侧的改动**（可选，P3 再做）：
把这类校验从 `FailJson(code, "XX不能为空")` 改成**不上屏的技术错误**：

```csharp
// ✅ v2：校验失败 → 只记日志，UI 层已被前端 rules 拦下
return BridgeResult.FailJson("InvalidParams", "host.errors.invalidParams");
```

前端收到 `InvalidParams` 无 key → 兜底文案「参数无效」（不暴露细节）。

---

### 层 1：宿主只报**事实**，不报**句子**

这是 v1 的核心主张，**v2 保留但改进了粒度策略**。

**改进点**：v1 要宿主逐条设计 key（217 个），v2 改为
**「先复用 175 个既有错误码做粗分类，只对确实需要区分的才细分」**。

#### v2.1 三级错误码策略

```
L-通用码（不改）：InvalidParams / NotFound / Busy / InvalidId / …
    └─ 前端按码映射到一条通用文案（~15 条词条）
       典型：InvalidParams → "参数无效"

L-细分码（新增，仅在 UI 上确实需要区分时）：
    └─ 如 FileNotFound / DirNotFound / PathNotFound
       → 各配一条词条（~40~60 条）

L-结构化（新增，处理"同码不同事"）：
    └─ 如 NotFound + resourceKind=file|dir|path
       → 一条词条 + 参数，替代多条
```

#### v2.2 「同码不同事」用**参数化**而非新增码

实测 `InvalidParams` 有 **44 条不同消息**。若每条一个码，码会爆炸。
**v2 用一个 `detail` 结构化参数承载差异**：

```csharp
// ❌ v1：为 44 条 InvalidParams 各设计一个 key
FailJson("InvalidParams", "host.errors.hostEmpty");
FailJson("InvalidParams", "host.errors.subjectEmpty");
FailJson("InvalidParams", "host.errors.queryEmpty");
// … 44 个

// ✅ v2：一个码 + 结构化字段名
FailJson("InvalidParams", "host.errors.fieldRequired",
          new { field = "host" });        // field 是**英文标识符**，不是中文
```

```ts
// 前端词条：字段名走一个「字段名 → 词条」的二级映射
validation: {
  fieldRequired: '{field}不能为空',
}
```

```ts
// src/locales/pages/host.ts
const zh = {
  fieldNames: {
    host: '主机地址',
    subject: '订阅主题',
    // …
  },
  errors: {
    fieldRequired: '{field}不能为空',   // {field} 由 fieldNames 二次翻译后填入
  },
}
```

> 🔴 **关键**：宿主传的**永远是英文标识符**（`host` / `subject`），
> 不是中文。这样宿主侧完全不需要懂前端词条，
> 且字段名有**固定闭集**（几十个），可枚举、可校验、可类型化。

**这条改进直接解决了 v1 缺陷 ②**（跨栈耦合 + key 拼错运行时才发现）：
宿主传的是**受控标识符**，不是自由文本 key。

#### v2.3 参数类型化，杜绝占位符不匹配

v1 的隐患：C# 传 `{ path }`、词条写 `{p }` → 渲染出字面量。

**v2 做法**：参数名走**受控词表 + 门禁校验**：

```csharp
// C# 侧：用常量而非魔法字符串
public static class HostParams
{
    public const string Path = "path";
    public const string Field = "field";
    public const string Name = "name";
    public const string Detail = "detail";
}
```

门禁脚本交叉校验：
- C# 传的参数名 ⊆ 受控词表
- 词条用的占位符 ⊆ 受控词表
- 两边**必须完全一致**（否则报错）

---

### 层 2：**事件回推**（v1 完全漏掉的部分）

v1 只处理了「方法调用的返回值」，**漏了事件回推 payload 里的中文**。

实测：宿主通过 `_eventHub.Publish(...)` 推送的消息里也有中文：

```csharp
// ❌ 现在（实测样例）
PublishMqttServerState(running, running ? "停止监听" : "开始监听");
_eventHub.Publish(HostMessageNames.MqttClientState, new { running, text = "启动/停止" });
PublishSocketServerState(running: true, text = "停止监听");
```

**v2 做法**：

```csharp
// ✅ 状态类事件：走「键 + 参数」
PublishMqttServerState(running, running ? "host.events.listening" : "host.events.stopped");
```

```ts
// 前端订阅侧统一处理（收口到 formatHostMessage）
onHostEvent(HostMessageNames.MqttClientState, (payload) => {
  state.text = formatHostMessage(payload)   // ← 唯一收口，不让每个订阅者各写一遍
})
```

#### 2.1 🔴 但事件要分两类，处理方式**相反**

实测事件里的中文有两类，**不能一刀切**：

| 类型 | 实测规模 | 特征 | 处理 |
| --- | --- | --- | --- |
| **状态类**（UI 文案） | ~5 处 | 有限几种状态（"停止监听"/"开始监听"/"启动/停止"） | ✅ **翻译**（走键 + 参数）—— 状态集合是**闭集**，词条很少 |
| **日志流类**（运行输出） | **40 处** | 自由文本，逐行推送（ADB 输出、部署日志、MQTT 日志…） | ❌ **不翻译** —— 见下 |

#### 2.2 日志流为什么不该翻译

```csharp
PublishLog("🔴 正在取消部署操作...\n");
PublishLog($"❌ 错误：根目录 '{rootDir}' 不合法！\n");
PublishLog("⚠️ 警告：程序当前未以管理员权限运行！\n");
```

日志是**工具的运行输出**，与「界面文案」性质不同：

1. **内容是动态的、不可枚举的** —— 40 处里每条都带插值，且未来会持续增加。
   建词条 = 建一个永远补不完的词典（这正是本项目 2026-10-25
   撤销「运行时 DOM 词典翻译引擎」的根因）。
2. **日志的语言应当跟随"执行环境"而非"界面语言"** —— 一个中文开发者跑英文界面，
   看中文日志是**期望行为**，不是 bug。把它翻成英文反而丢失信息。
3. **日志常常混合多语言** —— 命令输出、第三方库消息、系统错误混在一起，
   逐条翻译会得到支离破碎的结果。

**v2 的处理**：日志流**标记为「不参与 i18n 验收」**。

```csharp
// 约定：日志流事件名统一前缀，验收脚本自动跳过
// HostMessageNames.AdbOutput / AdbLogcat / FrontEnvDevLog / MqttLog …
```

前端侧也标记：

```vue
<!-- 明确的"这是日志，不是界面文案"信号 -->
<div class="log-pane" data-i18n-allow-zh>{{ logText }}</div>
```

> 项目已有 `data-i18n-allow-zh` 机制（用于代码编辑器里的用户数据），
> **直接复用**，不新增概念。

**结论**：层 2 只需处理 **~5 处状态类事件**，40 处日志流**明确豁免**。

---

### 层 3：**成功响应里的 message**（12 处）

```csharp
// ❌ 现在
BridgeResult.OkJson(new { ok = true, message = $"连通正常（{n} 个模型）" });

// ✅ v2：成功响应不该有「面向用户的文案」
BridgeResult.OkJson(new { ok = true, latencyMs = latency, models = names });
```

前端自己拼：

```ts
if (res.ok) {
  ElMessage.success(t('pages.settings.aiConnected', { count: res.models.length }))
}
```

> **原则**：**成功路径的文案归前端，失败路径的事实归宿主**。
> 成功时前端最清楚上下文（哪个模型、几个），宿主反而不知道该怎么说。

---

## 三、v2 最终形态

### 3.1 协议（比 v1 更精简）

```csharp
internal sealed class BridgeResult
{
    public bool Ok { get; init; }
    public object? Data { get; init; }
    public string? Code { get; init; }

    /// <summary>面向用户的说明（**仅中文模式兜底**，新代码不应填）。</summary>
    public string? Message { get; init; }

    /// <summary>消息词条键（如 host.errors.fieldRequired）。</summary>
    public string? MessageKey { get; init; }

    /// <summary>结构化参数（如 { field = "host" }）。</summary>
    public Dictionary<string, object?>? MessageParams { get; init; }
}
```

> 与 v1 相同 —— **协议不变**，v2 改的是**填充策略**（填什么、填多少）。

### 3.2 前端：单一收口 + 类型安全

```ts
// src/api/bridge.ts

/** 宿主受控参数词表（与 C# 侧 HostParams 一一对应） */
export const HOST_PARAM_KEYS = ['path', 'name', 'field', 'detail', 'kind', 'reason'] as const
export type HostParamKey = (typeof HOST_PARAM_KEYS)[number]

export class HostCallError extends Error {
  readonly code: string
  readonly messageKey?: string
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

```ts
/**
 * 把宿主错误翻译成当前语言的文案（**唯一收口点**）。
 * 🔴 三条降级链，顺序不可换：
 *   ① 有 key              → t(key, params)
 *   ② 无 key，码有通用词条 → t(`host.errors.${code}`)
 *   ③ 都不行              → 英文模式只给 code（零中文残留），中文模式带上 detail
 */
export function formatHostError(cause: unknown, fallbackKey = 'pages.common.host.unknownError'): string {
  if (!(cause instanceof HostCallError)) {
    return cause instanceof Error ? cause.message : String(cause)
  }
  if (cause.messageKey) {
    return translate(cause.messageKey, cause.messageParams ?? {})
  }
  const genericKey = `pages.host.errors.${cause.code}`
  if (hasMessage(genericKey)) {
    return translate(genericKey)
  }
  return translate(fallbackKey, { code: cause.code })
}
```

### 3.3 词条组织

**沿用 v1 的 `src/locales/pages/host.ts`**（`import.meta.glob` 自动发现，零配置），
但**结构分三段**：

```ts
const zh = {
  // ① 通用码兜底（~15 条，覆盖 175 个错误码的大部分）
  errors: {
    InvalidParams: '参数无效',
    NotFound: '未找到目标',
    Busy: '操作正在进行中，请稍候',
    InvalidId: '标识不合法',
    // …
  },

  // ② 细分场景（~40~60 条）
  errorsDetail: {
    fileNotFound: '文件不存在：{path}',
    dirNotFound: '目录不存在：{path}',
    hotkeyOccupied: '该快捷键已被其他程序占用：{name}',
    // …
  },

  // ③ 受控字段名词表（宿主传英文标识符，前端二次翻译）
  fieldNames: {
    host: '主机地址',
    subject: '订阅主题',
    query: '查询内容',
    // …
  },
}
```

### 3.4 词条数量对照

| | v1 | **v2** |
| --- | --- | --- |
| 通用码兜底 | — | **~15 × 2 = 30** |
| 细分场景 | ~80 × 2 = 160 | **~50 × 2 = 100** |
| 字段名词表 | — | **~30 × 2 = 60** |
| 校验通用词条 | — | **~2 × 2 = 4**（层 0 复用） |
| **合计** | ~190 | **~194** |

> 词条总数**基本持平**，但：
> - **C# 改动从 217 降到 ~60**（176 条唯一消息里，只对「UI 确实需要区分」的做细分）
> - 47 条校验文案**根本不需要翻译**（层 0 前端拦）
> - 12 条成功 message **不需要翻译**（层 3 前端拼）

---

## 四、v2 的实施路线

| 批次 | 内容 | 规模 | 风险 |
| --- | --- | --- | --- |
| **P0** | 协议扩展 + 前端 `formatHostError`/`formatHostMessage` 收口 | 纯新增 | 极低 |
| **P1** | 建 `src/locales/pages/host.ts`（通用码段先建）+ 门禁脚本 | 新增 | 极低 |
| **P2** | **层 0：前端补表单校验**（优先覆盖 47 条对应的页面） | 中 | 低（纯前端） |
| **P3** | **层 3：12 处成功 message 移到前端** | 小 | 低 |
| **P4** | 迁移 **~60 处细分场景**（层 1） | 中 | 中 |
| **P5** | **层 2：事件回推的中文**（v1 漏掉的） | 小 | 低 |
| **P6** | **层 1 兜底：117 处剩余消息降级为「只报码不报句」** | 中 | 中 |
| **P7** | C 类数据（扩展名描述/夏令时）改枚举+标签 | 大 | 高（可独立） |

> 🔴 **P6 是 v2 相对 v1 的最大简化**：剩下 117 条**不逐条翻译**，
> 而是把它们的 `message` 清空、只保留 `code` →
> 前端按通用码兜底显示「参数无效」这类通用文案。
> **改动量小、覆盖率高、英文残留彻底清零。**

---

## 五、v2 的门禁（P1 就位）

`tools/check-host-message-keys.cjs`，四项校验：

| # | 校验 | 拦截什么 |
| --- | --- | --- |
| 1 | C# 侧 `FailJson(code, "含中文")` | 新增的硬编码中文（`ex.Message` 透传除外） |
| 2 | C# 侧 `MessageKey` 在词条文件里存在 | key 拼错 |
| 3 | C# 传的参数名 ⊆ 受控词表 | 参数名拼错 / 用了中文当参数值 |
| 4 | 词条占位符集合 == C# 传的参数名集合 | `{path}` vs `{p}` 不匹配 |

> 校验 3 是 v2 特有的 —— 它把「宿主传中文」从**不可能**变成**门禁可拦**。

---

## 六、v2 vs v1 对照总表

| 维度 | v1 | **v2** |
| --- | --- | --- |
| 治理对象 | 217 条中文（整体） | **分层**：47 前端拦 / 12 前端拼 / 17 不可译降级 / ~60 细分 / 剩余兜底 |
| C# 改动量 | 217 处 | **~60 处**（P6 只需清空 message） |
| 词条量 | ~190 | ~194（持平但覆盖更全） |
| 宿主是否需懂前端词条 | **需要**（逐条设计 key） | **不需要**（只传受控英文标识符 + 少量 key） |
| key 拼错风险 | 运行时才暴露 | **门禁可拦**（校验 2/3/4） |
| 校验类文案 | 翻译 94 条 | **~4 条通用词条**（前端 rules） |
| 成功 message | 忽略 | **单独处理**（前端拼） |
| 事件回推中文 | **漏了** | **覆盖**（层 2） |
| 用户体验 | 错误弹窗 | **即时校验**（不用等 IPC） |
| 英文残留 | 降级链兜底 | **降级链 + 门禁双重保证** |

---

## 七、v2 仍存在的问题（诚实列出）

| 问题 | 说明 | 缓解 |
| --- | --- | --- |
| **P6 的兜底文案精度低** | 117 条错误统一显示「参数无效」，用户不知道具体哪错了 | 只对**高频且用户能行动**的做细分；其余是开发者工具，技术性文案可接受 |
| **前端补 rules 需逐页面做** | 47 条校验分散在多个页面，前端要逐个加 rules | P2 优先做高频页面；`common.validation.required` 通用词条复用 |
| **受控字段词表需持续维护** | 新增字段要加词条 | 门禁校验 3 强制登记；且字段集合是**闭集**，增长慢 |
| **宿主仍需知道 `messageKey`** | 细分场景那 ~60 处还是跨栈耦合 | 收敛到 60 处，且用门禁兜住；这是**不可避免的代价** —— 宿主要知道"这句话给用户看" |

---

## 八、给评审的问题（v2 版）

1. **是否接受 P6 的"精度换覆盖率"**？
   即：117 条低频错误统一显示「参数无效」而非精确描述。
   我的判断：这些多是**开发者工具**的技术错误，精确描述对最终用户价值低。
2. **层 0（前端补校验）是否要先做**？
   它收益最大（47 条归零 + 体验提升），但要逐页面加 rules，工作量在**前端**而非宿主。
3. **C 类数据（扩展名描述/夏令时）是否纳入本方案**？
   我倾向**独立立项**（P7 可拆出去），因为它牵动 DTO，与错误消息治理是两件事。
4. **v1 文档是否保留**？
   建议保留为设计演进记录，v2 落地后在其顶部标注「已被 v2 取代」。
