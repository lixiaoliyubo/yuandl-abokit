/**
 * 词条引用完整性检查（可复跑）
 * ---------------------------------------------------------------------------
 * vue-i18n 的 `t('pages.xxx.yyy')` 在**键不存在时静默回落**成键名本身
 * （不报错、不告警），所以「拼错命名空间」是极隐蔽的 bug：
 * 页面上会直接显示 `pages.foo.bar` 这串字，看起来像漏翻译。
 *
 * 本脚本做两件事：
 *   1. **正向**：源码里所有 `pages.*` 引用，其命名空间必须已登记
 *      （已登记 = `src/locales/pages/<ns>.ts` 存在）；
 *   2. **反向**：已登记的命名空间是否有人用（没人用 = 白建，或页面漏改了）。
 *
 * 🔴 排除规则：`pages.value` / `pages.length` 等是**页面里的本地变量**
 *    （如 PdfToolboxView 的 PDF 页数组），不是 i18n 命名空间 —— 必须排除，
 *    否则会误报。
 *
 * 用法：node tools/check-i18n-refs.cjs
 */
const fs = require('node:fs');
const path = require('node:path');
const { readdirSync, existsSync } = require('node:fs');

const SRC = path.resolve('src');
const CATALOG_DIR = path.resolve('src/locales/pages');

/**
 * 已登记的命名空间 = 词条目录下的 .ts 文件名（去掉 index）。
 * 🔴 还有一类**不在 pages/ 目录**的共享词条：`src/locales/common.ts`
 *    （宿主桥接错误等跨页面文案），它挂在 `pages.common` 命名空间下，
 *    由 `zh-CN.ts` / `en-US.ts` 显式合并 —— 这里一并登记。
 */
/**
 * 递归收集词条文件名（分类子目录只改变文件位置，命名空间仍是文件名）。
 * @param {string} dir 词条根目录
 * @param {Set<string>} out 收集结果
 * @returns {Set<string>} 命名空间集合
 */
function collectCatalogNames(dir, out = new Set()) {
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      collectCatalogNames(full, out);
    } else if (entry.name.endsWith('.ts') && entry.name !== 'index.ts') {
      out.add(entry.name.replace(/\.ts$/, ''));
    }
  }
  return out;
}

const catalogs = collectCatalogNames(CATALOG_DIR);

// 共享词条文件 → 它贡献的命名空间
const SHARED_CATALOGS = { 'src/locales/common.ts': 'common' };
for (const [file, ns] of Object.entries(SHARED_CATALOGS)) {
  if (existsSync(path.resolve(file))) catalogs.add(ns);
}

/** 收集 src 下所有源码文件 */
function collectFiles(dir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, entry.name);
    if (entry.isDirectory()) collectFiles(p, out);
    else if (/\.(vue|ts)$/.test(entry.name)) out.push(p);
  }
  return out;
}

/**
 * 匹配 `pages.<ns>.` 形式的 i18n 引用。
 * 排除后面紧跟 JS 成员访问（`.value` / `.length` / `.map` …）的情况 ——
 * 那是本地变量 `pages` 的属性访问，不是命名空间。
 */
const REF_RE = /\bpages\.([A-Za-z][A-Za-z0-9]*)\.(?![a-z]+\s*[(\[])/g;

const refs = new Map();
for (const file of collectFiles(SRC)) {
  const rel = path.relative(process.cwd(), file);
  if (rel.startsWith('src\\locales') || rel.startsWith('src/locales')) continue;
  const src = fs.readFileSync(file, 'utf8');
  for (const m of src.matchAll(REF_RE)) {
    const ns = m[1];
    if (!refs.has(ns)) refs.set(ns, new Set());
    refs.get(ns).add(rel);
  }
}

let bad = 0;
for (const [ns, files] of [...refs].sort()) {
  if (!catalogs.has(ns)) {
    bad++;
    console.log(`❌ 未登记的命名空间: ${ns}  ← ${[...files].join(', ')}`);
  }
}

console.log(`引用到的命名空间：${refs.size} 个 / 已登记：${catalogs.size} 个`);
console.log(bad ? `❌ ${bad} 个引用指向未登记的命名空间` : '✅ 全部引用均指向已登记的命名空间');

const unused = [...catalogs].filter((c) => !refs.has(c));
if (unused.length) {
  console.log(`⚠️ 已登记但无人引用（可能是页面漏改，或词条建多了）：${unused.join(', ')}`);
}

process.exit(bad ? 1 : 0);
