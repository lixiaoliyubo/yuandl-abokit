# i18n 页面迁移指南（给子代理用）

> 本文件是**项目内的常驻规范**，不是一次性文档。每个迁移批次的 prompt 只需给出
> 「哪些页面 + 读这份指南」，不必重复粘贴全部规则 —— 这能显著减少 token 消耗。

## 一、范式（不可偏离）

### 1. 每页建词条文件 `src/locales/pages/<ns>.ts`

`<ns>` = 视图文件名去掉 `View` 后缀 + 首字母小写。
`HomeView.vue` → `home.ts`　`MockServerView.vue` → `mockServer.ts`

```ts
/**
 * xxx 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  key1: "中文",
  key2: "带变量：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  key1: "English",
  key2: "With variable: {msg}",
}

export default { zh, en }
```

- `en` 的键必须与 `zh` **完全一致**（少一个/多一个都编译报错）
- 值可以不同 —— `PageMessages` 只约束结构
- **不要**手工去 `src/locales/pages/index.ts` 登记 —— 那里用 `import.meta.glob` 自动发现

### 2. 视图改造

```ts
import { useI18n } from 'vue-i18n'
const { t } = useI18n()
```

- 模板：`{{ t('pages.ns.someKey') }}`
- 脚本：`t('pages.ns.someKey')`
- 带变量：`t('pages.ns.someKey', { msg: err.message })`
- `ElMessage.success/error/warning(...)` 的提示**也要**走 `t()`
- 注释、代码示例、技术名词（TypeScript / JSON / CSS 等）**不翻译**
- 被展示的**数据本身**（示例内容、解析结果、生成代码）**不翻译**

### 3. 数据常量存词条 key

`src/utils/` 里含中文的下拉选项常量 → 改成存 key（`labelKey: 'pages.xxx.label'`），视图里 `t(u.labelKey)`。

- 只改**属于本页**的常量
- 共享常量若被未迁移页面使用 → **不要动**，在页面内自己定义一份

### 4. 语言分支

**不要**在模块级放 `currentLocale` 变量（非响应式 → 切语言不刷新）。
正确：组件内 `const { t, locale } = useI18n()`，在 `computed` 里用 `locale.value === 'en-US'`。
工具函数需按语言分支时，**显式接收 locale 参数**，由组件传响应式的值。

## 二、vue-i18n 的三个坑

### 坑 1：竖线 `|` 是复数分隔符

未转义的 `|` 会让编译器**吞掉后半段内容**（不报错）。

- 🔴 源码里要写**两个**反斜杠：`"A (*.png)\\|*.png"`
- 这是**两层解析**决定的：TS 字面量解析吃掉一个反斜杠，vue-i18n 再解一个
- 单反斜杠 `\|` 或不转义的 `|` **都是错的**
- 文件对话框的 filter 尤其容易踩 —— 截断会导致**功能损坏**（选不到文件类型）

### 坑 2：花括号 `{}` 是占位符语法

- 字面花括号写 `"\\{"` `"\\}"`
- `{domain}` `{msg}` `{count}` 这类**具名占位符是正常的**，不要转义

### 坑 3：`t` 被局部变量遮蔽

循环里的 `const t = ...` 会遮蔽 `useI18n()` 的 `t` → 翻译**静默失效**。
改个名（如 `item`）。

## 三、验收（三条命令，缺一不可）

```bash
cd /e/Yuandl.ToolsApp.Vue/Yuandl.Web
npx vue-tsc --noEmit                    # 0 错误
npx vite build --outDir dist-mig --emptyOutDir false   # 构建成功
node tools/check-migrated-pages.cjs <你的页面名>          # ← 必跑
```

### 🔴 用**定向验证**，不要跑全量

```bash
# ✅ 定向（只巡检你负责的路由，约 8 秒）
node tools/verify-i18n-migration.mjs dist-mig --only=/encoding,/string

# ❌ 全量（141 路由，约 3 分钟 —— 强烈避免，每个子代理跑一次就是 3 分钟）
node tools/verify-i18n-migration.mjs dist-mig
```

**主进程会统一跑一次全量兜底**，你只需要验证自己负责的路由。

`--only` 参数传**路径子串**（逗号分隔）。从 `src/router/index.ts` 查自己页面的路由路径。

### 其它门禁（秒级，随便跑）

```bash
node tools/check-i18n-refs.cjs            # 引用完整性
node tools/check-i18n-special-chars.cjs   # 特殊字符转义
```

## 四、交付要求

**必须报告**（用实际命令输出，不要复述记忆）：

1. 改了哪些文件
2. 每页词条数
3. 三条验收命令的**实际输出**（尤其是 `check-migrated-pages` 必须显示全部 ✅）
4. 遇到的问题

⚠️ **不要虚报**。`check-migrated-pages.cjs` 是独立于你的客观核查 ——
它读文件事实（`useI18n` 是否出现、词条文件是否存在、`en` 段是否非空）。
声称完成但脚本显示 ❌ = 未完成。

## 五、其它注意

- 项目里有并行任务，**只改分配给你的页面**
- 改完**不要**提交 git（主进程统一提交）
- 只用 `dist-mig` 一个构建目录
- 临时脚本用完**删掉**
- 发现**英文态特有的布局问题**（英文比中文长导致溢出/挤压）也一并修掉
