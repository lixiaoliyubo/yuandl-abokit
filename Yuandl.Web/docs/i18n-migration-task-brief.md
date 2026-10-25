# 迁移任务说明（给并行子代理）

## 背景

项目 `E:\Yuandl.ToolsApp.Vue\Yuandl.Web`（Vue3 + Element Plus + vite + TS）。

2026-10-25 之前，界面语言切换靠一套「运行时 DOM 词典翻译引擎」：切换语言时扫描整个
`document.body`，把文本节点拿去查一张 6326 条的词典表替换。**这套方案已彻底移除。**

现在改为**真正的 vue-i18n**：每个页面把自己的文案登记到词条表，
用 `$t('pages.<命名空间>.<键>')` 取值。

**你的任务：把指定页面的中文文案迁移到 vue-i18n。**

## 必读

先读 `E:\Yuandl.ToolsApp.Vue\Yuandl.Web\docs\i18n-migration-guide.md` —— 里面有完整的范式。

再参考一个已完成的例子（**照着这个写**）：
- 页面：`src/views/Base64View.vue`
- 词条：`src/locales/pages/base64.ts`

## 硬性规则

1. **只碰分配给你的页面**。不要改其它页面文件，不要改 `src/locales/pages/index.ts`
   （它用 `import.meta.glob` 自动发现文件，**不需要登记**）。
2. **词条文件名 = 命名空间**。比如迁 `FooView.vue` → 建 `src/locales/pages/foo.ts`，
   命名空间就是 `foo`，页面里用 `$t('pages.foo.xxx')`。
3. **zh / en 必须成对**，写在同一个文件里：
   ```ts
   export default {
     zh: { copy: "复制" },
     en: { copy: "Copy" },
   }
   ```
   键必须一一对应，数量、内容类型都一样。
4. **带变量的用命名占位符** `{msg}`，不要字符串拼接 —— 拼接会让语序无法调整。
   ```ts
   // 改前
   ElMessage.error(`复制失败：${err}`)
   // 改后
   ElMessage.error(t('pages.foo.copyFailed', { msg: err }))
   ```
5. **数据常量**（`utils/` 里的下拉选项等）如果含中文，**改成存词条 key**，
   视图里用 `$t(v.labelKey)` 取值。改了 `utils/` 里的常量要说明。
6. **注释不用翻译**。只迁「面向用户的文案」。
7. **以下内容保留中文是对的，不要迁**：
   - 产品名 / 品牌名（源动力开发者工具箱、微软雅黑）
   - 数据库产品名（MySQL / TiDB、PostgreSQL）
   - **被展示的数据本身**（字符码表里被查询的「世」字、花样字的转换结果、示例 JSON 的内容）
   - 刻意演示的内容（乱码示例「浣犲ソ」、多音字例词「重庆/银行/长大」）
8. **不要改 `src/locales/index.ts`、`zh-CN.ts`、`en-US.ts`** —— 那三个是基建，已完成。
9. 如果页面用了**共享组件**（`src/components/`），组件里的中文属于组件的词条，
   不要在本页词条里重复登记。**如果组件已被别的页面迁过，用它现有的命名空间。**
   如果组件还没迁，且它的文案只服务于你这一批页面，可以在自己的词条文件里
   用独立命名空间（如 `fooWorkbench`），并在报告里说明。

## 验收（必须全过）

```bash
cd /e/Yuandl.ToolsApp.Vue/Yuandl.Web

# 1. 类型检查
npx vue-tsc --noEmit

# 2. 构建
npx vite build --outDir dist-mig --emptyOutDir false

# 3. 门禁校验（看「残留」那一行 —— 你负责的页面应该从残留清单里消失）
node tools/verify-i18n-migration.mjs dist-mig
```

第 3 步的明细写在 `tools/verify-i18n-migration.txt`。
**你负责的页面不应出现在里面**。如果出现了，看明细里的 DOM 路径定位漏网的文案。

## 交付报告

完成后报告：
1. 迁移了哪些页面、各自的命名空间
2. 新建/修改了哪些文件
3. 验收结果（vue-tsc / build / 残留页数变化）
4. **遇到的判断题**：哪些文案你判断为「不该翻译」并保留了中文、为什么
5. 有没有改到 `utils/` 里的数据常量
