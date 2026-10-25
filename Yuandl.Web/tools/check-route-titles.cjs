/**
 * 路由标题词条 ↔ 路由表 一致性检查（可复跑）。
 * ---------------------------------------------------------------------------
 * 路由表存的是 `meta.titleKey`（词条 key），文案在 `src/locales/pages/routeTitles.ts`
 * 的 `pages.routeTitles` 命名空间下 —— 两边必须**一一对应**。
 *
 * 🔴 为什么必须有这个检查：
 *    路由表加了一条路由却忘了加词条 → `t()` 静默回落成键名本身
 *    （页签上直接显示 `pages.routeTitles.xxx`），不报错、不告警。
 *    词条加了但路由表没有 → 多余词条，永远不会被显示。
 *
 * 检查项：
 *   1. 路由表的 `titleKey` 集合 == 词条 zh 键集合 == 词条 en 键集合
 *   2. `titleKey` 必须等于路由 `name` 派生的 camelCase key
 *   3. en 段不得有空串（空串 = 漏翻译）
 *   4. zh / en 的键**顺序**必须一致（便于人工对照）
 *
 * 用法：node tools/check-route-titles.cjs
 */
const fs = require('node:fs');
const path = require('node:path');

const ROUTER = path.resolve('src/router/index.ts');
const CATALOG = path.resolve('src/locales/pages/routeTitles.ts');

const routerSrc = fs.readFileSync(ROUTER, 'utf8');
const catalogSrc = fs.readFileSync(CATALOG, 'utf8');

/**
 * 逐行扫路由表：记录最近的 `name`，遇到 `meta.titleKey` 就收一条。
 *
 * 🔴 不能一个大正则跨块匹配 —— `[\s\S]*?` 会跳过中间的 name，
 *    把 A 路由的 path 和 B 路由的 titleKey 配成一对。
 */
const routeEntries = [];
let curName = null;
for (const line of routerSrc.split('\n')) {
  const nameM = /^\s*name:\s*'([^']+)'/.exec(line);
  if (nameM) {
    curName = nameM[1];
    continue;
  }
  const keyM = /^\s*meta:\s*\{\s*titleKey:\s*'([^']+)'/.exec(line);
  if (keyM) routeEntries.push({ name: curName, key: keyM[1] });
}

/** 取 `const zh = {` / `const en: ... = {` 段里的键（保持出现顺序） */
function segmentKeys(segment) {
  const start = new RegExp('^const ' + segment + '\\b', 'm').exec(catalogSrc);
  if (!start) throw new Error(`词条文件里找不到段：${segment}`);
  const from = start.index;
  const next = catalogSrc.indexOf('\nconst ', from + 10);
  const body = catalogSrc.slice(from, next < 0 ? catalogSrc.length : next);
  return [...body.matchAll(/^\s{4}([A-Za-z][A-Za-z0-9]*)\s*:/gm)].map((m) => m[1]);
}

/** 取 en 段的原始值（用于查空串） */
function englishValues() {
  const start = new RegExp('^const en\\b', 'm').exec(catalogSrc);
  if (!start) throw new Error('词条文件里找不到段：en');
  const from = start.index;
  const next = catalogSrc.indexOf('\nconst ', from + 10);
  const body = catalogSrc.slice(from, next < 0 ? catalogSrc.length : next);
  return [...body.matchAll(/^\s{4}([A-Za-z][A-Za-z0-9]*)\s*:\s*"([^"]*)"/gm)].map((m) => ({
    key: m[1],
    value: m[2],
  }));
}

const zhKeys = segmentKeys('zh');
const enKeys = segmentKeys('en');
const routeKeys = routeEntries.map((r) => r.key);

const problems = [];

if (!routeEntries.length) {
  problems.push('路由表里没解析出任何 meta.titleKey —— 路由结构可能变了，脚本需要更新');
}

// 1. 三方集合一致
const missingInCatalog = routeKeys.filter((k) => !zhKeys.includes(k));
const missingInRoutes = zhKeys.filter((k) => !routeKeys.includes(k));
const missingInEn = zhKeys.filter((k) => !enKeys.includes(k));
const extraInEn = enKeys.filter((k) => !zhKeys.includes(k));

if (missingInCatalog.length) problems.push(`路由表有、词条没有：${missingInCatalog.join(', ')}`);
if (missingInRoutes.length) problems.push(`词条有、路由表没有：${missingInRoutes.join(', ')}`);
if (missingInEn.length) problems.push(`zh 有、en 缺：${missingInEn.join(', ')}`);
if (extraInEn.length) problems.push(`en 多出：${extraInEn.join(', ')}`);

// 2. titleKey 必须等于 name 派生的 camelCase key
const keyOf = (name) => name.replace(/-([a-z])/g, (_, c) => c.toUpperCase());
for (const r of routeEntries) {
  if (keyOf(r.name) !== r.key) {
    problems.push(`titleKey 与路由名不匹配：${r.name} → ${r.key}（应为 ${keyOf(r.name)}）`);
  }
}

// 3. en 不得有空串
for (const { key, value } of englishValues()) {
  if (!value.trim()) problems.push(`en 译文为空：${key}`);
}

// 4. zh / en 顺序一致
if (zhKeys.length === enKeys.length && zhKeys.some((k, i) => k !== enKeys[i])) {
  problems.push('zh / en 的键顺序不一致');
}

console.log(`路由表 titleKey：${routeKeys.length} 条`);
console.log(`词条 zh：${zhKeys.length} 条 / en：${enKeys.length} 条`);

if (problems.length) {
  for (const p of problems) console.log(`❌ ${p}`);
  console.log(`❌ ${problems.length} 项不一致`);
  process.exit(1);
}

console.log('✅ 路由表与路由标题词条完全对应');
