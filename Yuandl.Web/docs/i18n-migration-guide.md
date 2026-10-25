# vue-i18n 迁移指南

把工具页的中文文案迁移到真正的 vue-i18n。**迁完一页，这一页就完全脱离 DOM 翻译引擎的作用范围。**

## 为什么这么做

2026-10-25 之前用的是「运行时 DOM 词典翻译引擎」：切换语言时用 `MutationObserver`
扫描整个 `document.body`，把文本节点拿去查一张 6326 条的词典表替换。

这套方案的致命缺陷：**词典是封闭集，页面文案是开放集**。

- 运行时拼接的串（`周日 · 第 298 天 · Q4 · 平年`）—— 整句每次都不同，词典永远命中不了
- 第三方库（`lunar-typescript` 的宜/忌/干支/五行）—— 只输出中文且无英文 API
- 结构性遗漏（文本节点带引号 `"最深层的值"`）—— 词典里有这条，但整句匹配失败

为此反复补了 16 次提交、词典改了 12 次，仍反复漏译。**改为在数据源层产出正确语言。**

## 词条组织

`src/locales/pages/index.ts` 里每个页面一个命名空间，导出 `{ zh, en }` 一对：

```ts
const catalogs = {
  base64: {
    zh: {
      title: "Base64 编码 / 解码",
      copy: "复制",
      readOk: "已读取 {size}（{mime}）",
    },
    en: {
      title: "Base64 encode / decode",
      copy: "Copy",
      readOk: "Read {size} ({mime})",
    },
  },
} as const satisfies Record<string, PageCatalog>
```

**为什么 zh / en 放同一个文件**：
两种语言在同一处对照，改的时候不可能漏改一边。`as const satisfies` 在**编译期**
保证 `en` 与 `zh` 同构 —— 少一个键 / 多一个键 / 类型不符都会报 TS 错。

`pageMessages` 汇总后并入 `zh-CN.ts` / `en-US.ts` 的 `pages` 节点，
页面里用 `$t('pages.base64.copy')` 取值。

## 页面里怎么改

### 模板

```vue
<!-- 改前 -->
<el-button @click="doCopy">复制</el-button>
<el-input placeholder="输入要编码的文本" />

<!-- 改后 -->
<el-button @click="doCopy">{{ $t('pages.base64.copy') }}</el-button>
<el-input :placeholder="$t('pages.base64.placeholder')" />
```

`$t` 在模板里全局可用（vue-i18n 的 `legacy: false` + `globalInjection` 默认 `true`）。

### 脚本

```ts
import { useI18n } from 'vue-i18n'
const { t } = useI18n()

ElMessage.success(t('pages.base64.copied'))
ElMessage.error(t('pages.base64.copyFailed', { msg: errorText(error) }))
```

**带变量的用命名占位符** `{msg}`，不要用字符串拼接 —— 拼接会让不同语言的语序无法调整。

### 数据常量

`utils/` 里的数据常量（如下拉选项）如果含中文，**改成存词条 key**：

```ts
// 改前
export const UUID_VERSIONS = [{ label: 'v4（随机）', value: 4 }]

// 改后
export const UUID_VERSIONS = [{ labelKey: 'pages.uuidGenerator.version4', value: 4 }]
// 视图里：:label="$t(v.labelKey)"
```

## 不该翻译的内容

以下**保留中文是对的**，不要迁：

- **产品名 / 品牌名**：源动力开发者工具箱、微软雅黑
- **数据库 / 中间件产品名**：MySQL / TiDB、PostgreSQL
- **被展示的数据本身**：字符码表里被查询的「世」字、花样字的转换结果
- **刻意演示的内容**：乱码示例「浣犲ソ」、多音字例词「重庆/银行/长大」

## 验收

```bash
# 1. 抽出该页的文案（看有哪些要迁）
node tools/extract-page-strings.mjs <ViewName>

# 2. 类型检查
npx vue-tsc --noEmit

# 3. 构建 + 门禁校验
npx vite build --outDir dist-mig --emptyOutDir false
node tools/verify-i18n-migration.mjs dist-mig
```

`verify-i18n-migration.mjs` 做三件事：

1. **已登记的页面命名空间** —— 列出有哪些
2. **键引用有效** —— 源码里所有 `t()` / `$t()` 的键是否指向已登记的命名空间
   （拼错命名空间会静默回落成键名，必须查）
3. **运行时残留** —— 切到 en-US 后逐页查还有没有中文
   （排除上面「不该翻译」的四类）

第 3 项是核心：迁完一页，这一页在残留清单里就该**消失**。

## 已迁移的页面

见 `src/locales/pages/index.ts` 里的 `catalogs` 键。
