/**
 * AI 助手（ChatView）的纯逻辑
 * ----------------------------------------------------------------------------
 * 这里放本页专用的两个字符串工具与几个展示映射。
 * 它们刻意不复用 `utils/stringUtils.ts`：那里的 `snakeCase` / `isEmpty` 是
 * 「通用工具」的语义，而本页要的是**本页专属的怪癖行为**，两者不等价 ——
 * 见下面各函数的注释。
 */

/**
 * AI 平台（与宿主 `Yuandl.Entity/Enums/AIPlatformType.cs` 逐字对应）。
 *
 * 🔴 顺序 = 枚举的 **int 值升序**（`DeepSeek=0, GiteeAI=1, AliyunAI=2, Siliconflow=3`），
 * 与旧 XAML 的 `EnumerationExtension`（按 `(int)e` 排序）产出的下拉顺序一致 ——
 * 不要按字典序重排，否则首项会变。
 *
 * `AIPlatformType` 四个成员**都没有 `[Description]`**，而 `EnumerationExtension.GetDescription`
 * 在取不到 `DescriptionAttribute` 时会退回 `enumValue.ToString()` —— 所以下拉文案
 * 就是这四个英文原名（界面上显示的正是 `GiteeAI` 而不是任何中文）。
 */
export const CHAT_PLATFORMS = ['DeepSeek', 'GiteeAI', 'AliyunAI', 'Siliconflow'] as const

/** 平台名（成员名，大小写敏感地与宿主 `TryParsePlatform` 对齐；宿主侧按 OrdinalIgnoreCase 解析）。 */
export type ChatPlatform = (typeof CHAT_PLATFORMS)[number]

/** 默认平台 —— 旧 VM 字段初始值 `AIPlatformType.GiteeAI`（等价于 int 1，即下拉的第二项）。 */
export const DEFAULT_CHAT_PLATFORM: ChatPlatform = 'GiteeAI'

/**
 * 旧 `ConvertHelper.IsNullOrEmpty(this object?)` 的移植。
 *
 * 判定规则：
 * ```
 * thisValue == null || ObjToString() == "" || == "undefined" || == "null" || == "{}"
 *   || string.IsNullOrWhiteSpace(ObjToString())
 * ```
 * 而 `ObjToString()` 内部先 `.Trim()`（同文件 :32）—— 所以 **`" {} "`、`" null "` 也算空**，
 * 这一点与 JS 里顺手写的 `value === '{}'` 不同，必须带 trim。
 */
export function isNullOrEmptyLegacy(value: string | null | undefined): boolean {
  if (value === null || value === undefined) return true
  const text = value.trim()
  return text === '' || text === 'undefined' || text === 'null' || text === '{}'
}

/**
 * 旧 `StringHelper.GenSnakeString` 的移植（`Yuandl.Common/Helper/StringHelper.cs:76`）：
 * ```
 * content.Split(' ').ToList().ForEach(x => sb.Append("_").Append(x.ToLower()));
 * return sb.ToString()[1..];
 * ```
 *
 * ⚠️ **只按空格分词**，不是"按大写字母/下划线分词"那种通用蛇形转换：
 * - `"Hello World"` → `"hello_world"`
 * - `"你好，介绍一下你自己"`（无空格）→ 原样返回（只多一次 `toLowerCase`）
 * - `""` → `""`（C# 的 `"".Split(' ')` 得到 `[""]`，拼成 `"_"` 再 `[1..]` 得到空串）
 *
 * 语义与 `utils/stringUtils.ts` 的 `snakeCase` **不同**，故自带一份。
 * （`toLowerCase()` 与 C# `ToLower()` 的差异只在土耳其语 `I` 等极端 locale 下出现，
 * 本页输入是聊天文本，不构成实际差异。）
 */
export function genSnakeString(content: string): string {
  const parts = content.split(' ').map((part) => `_${part.toLowerCase()}`)
  return parts.join('').slice(1)
}

/**
 * 角色显示名 —— 旧 `ChatRoleNameConverter`（`Converters/ChatRoleNameConverter.cs:22`）：
 * 先 `ToLower()` 再比对，命中 `user` / `assistant` / `system`，其余一律 `"未知"`。
 *
 * 🔴 这里返回的是**词条 key**（不是文案本身）—— 显示名要走 vue-i18n，
 *    视图里用 `t(chatRoleKey(role))` 取值。
 */
export function chatRoleKey(role: string | null | undefined): string {
  switch ((role ?? '').toLowerCase()) {
    case 'user':
      return 'pages.chat.roleUser'
    case 'assistant':
      return 'pages.chat.roleAssistant'
    case 'system':
      return 'pages.chat.roleSystem'
    default:
      return 'pages.chat.roleUnknown'
  }
}

/**
 * 角色对齐 —— `user` 靠右，其余靠左。
 *
 * 注意与显示名不同：这里比对的是**原值小写后是否为 `user`**，
 * 所以 `"USER"` 靠右但显示成 `"未知"`（两个转换器各写各的）。
 */
export function isUserRole(role: string | null | undefined): boolean {
  return (role ?? '').toLowerCase() === 'user'
}

/**
 * 模型列表的默认选中项 —— 旧 VM（`ChatPageViewModel.cs:147`）：
 * `FirstOrDefault(a => a.Contains("Coder") && a.Contains("Instruct")) ?? ""`
 * 即**第一个同时含 `Coder` 与 `Instruct` 的模型**，没有则空串（此时发送会被静默拦下）。
 *
 * ⚠️ 是 `Contains` 而非 `StartsWith`/后缀匹配，顺序即宿主返回顺序（不排序）。
 */
export function pickPreferredModel(models: readonly string[]): string {
  return models.find((model) => model.includes('Coder') && model.includes('Instruct')) ?? ''
}
