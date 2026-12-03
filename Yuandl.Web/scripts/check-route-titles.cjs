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
 * 用法：node scripts/check-route-titles.cjs
 */
const fs = require("node:fs");
const path = require("node:path");

const ROUTER = path.resolve("src/router/index.ts");
const CATALOG = path.resolve("src/locales/pages/routeTitles.ts");

const routerSrc = fs.readFileSync(ROUTER, "utf8");
const catalogSrc = fs.readFileSync(CATALOG, "utf8");

/**
 * 逐行扫路由表：记录最近的 `name`，遇到 `meta.titleKey` 就收一条。
 *
 * 🔴 不能一个大正则跨块匹配 —— `[\s\S]*?` 会跳过中间的 name，
 *    把 A 路由的 path 和 B 路由的 titleKey 配成一对。
 */
const routeEntries = [];
let curName = null;
for (const line of routerSrc.split("\n")) {
  const nameM = /^\s*name:\s*'([^']+)'/.exec(line);
  if (nameM) {
    curName = nameM[1];
    continue;
  }
  const keyM = /^\s*meta:\s*\{\s*titleKey:\s*'([^']+)'/.exec(line);
  if (keyM) routeEntries.push({ name: curName, key: keyM[1] });
}

/** 取 `const zh = {` / `const en: ... = {` 段的正文（到下一个 `const` 前） */
function segmentBody(segment) {
  const start = new RegExp("^const " + segment + "\\b", "m").exec(catalogSrc);
  if (!start) throw new Error(`词条文件里找不到段：${segment}`);
  const from = start.index;
  const next = catalogSrc.indexOf("\nconst ", from + 10);
  return catalogSrc.slice(from, next < 0 ? catalogSrc.length : next);
}

/**
 * 取 `const zh = {` / `const en: ... = {` 段里的**顶层**键（保持出现顺序）。
 *
 * 🔴 顶层键 = 缩进最小的那一批 `key:` 行 —— 不能写死 `^\s{4}`：
 *    文件缩进可能被 Prettier 重排（本项目词条统一 2 空格），写死会错配。
 *    这样 `group` 这类嵌套命名空间的内层键（缩进更深）会被自动排除。
 *
 * 🔴 `group` 本身虽是顶层键，但它是**嵌套命名空间**（侧边菜单分组标题），
 *    不对应任何路由，故显式跳过（由 `scripts/check-menu-consistency.cjs` 校验）。
 */
function segmentKeys(segment) {
  const body = segmentBody(segment);
  const rows = [...body.matchAll(/^(\s*)([A-Za-z][A-Za-z0-9]*)\s*:/gm)].map(
    (m) => ({
      indent: m[1].length,
      key: m[2],
    }),
  );
  if (!rows.length) return [];
  const top = Math.min(...rows.map((r) => r.indent));
  return rows
    .filter((r) => r.indent === top)
    .map((r) => r.key)
    .filter((k) => k !== "group");
}

/** 取 en 段**顶层**键的原始值（用于查空串；嵌套对象的值不在同一行，自然跳过） */
function englishValues() {
  const body = segmentBody("en");
  const rows = [
    ...body.matchAll(/^(\s*)([A-Za-z][A-Za-z0-9]*)\s*:\s*"([^"]*)"/gm),
  ].map((m) => ({
    indent: m[1].length,
    key: m[2],
    value: m[3],
  }));
  if (!rows.length) return [];
  const top = Math.min(...rows.map((r) => r.indent));
  return rows
    .filter((r) => r.indent === top)
    .map(({ key, value }) => ({ key, value }));
}

const zhKeys = segmentKeys("zh");
const enKeys = segmentKeys("en");
const routeKeys = routeEntries.map((r) => r.key);

/**
 * 允许「有词条、暂无路由」的键。
 *
 * - 前三个页面在旧宿主里有数据、有卡片、可收藏，但**尚未迁移到前端路由**；
 * - `utilityMime` 的路由 `/utility/mime` 只是重定向（并入「开发者速查」的 MIME Tab），
 *   没有自己的 `meta.titleKey`，但卡片墙仍要按这个 key 显示标题。
 *
 * 词条先建好，等页面（或路由）落地时直接复用（`NavigationCard.Title` 存的就是这个 key）。
 */
const KEYS_WITHOUT_ROUTE = new Set([
  "utilityDotnetInstall", // DotNetInstallPage
  "managementVideoManage", // VideoManagePage
  "mediaingVideoCrop", // VideoCropPage
  "utilityMime", // MimeTypePage（路由为重定向）
]);

const problems = [];

if (!routeEntries.length) {
  problems.push(
    "路由表里没解析出任何 meta.titleKey —— 路由结构可能变了，脚本需要更新",
  );
}

// 1. 三方集合一致
const missingInCatalog = routeKeys.filter((k) => !zhKeys.includes(k));
const missingInRoutes = zhKeys.filter(
  (k) => !routeKeys.includes(k) && !KEYS_WITHOUT_ROUTE.has(k),
);
const missingInEn = zhKeys.filter((k) => !enKeys.includes(k));
const extraInEn = enKeys.filter((k) => !zhKeys.includes(k));

if (missingInCatalog.length)
  problems.push(`路由表有、词条没有：${missingInCatalog.join(", ")}`);
if (missingInRoutes.length)
  problems.push(`词条有、路由表没有：${missingInRoutes.join(", ")}`);
if (missingInEn.length)
  problems.push(`zh 有、en 缺：${missingInEn.join(", ")}`);
if (extraInEn.length) problems.push(`en 多出：${extraInEn.join(", ")}`);

// 2. titleKey 必须等于 name 派生的 camelCase key
const keyOf = (name) => name.replace(/-([a-z])/g, (_, c) => c.toUpperCase());
for (const r of routeEntries) {
  if (keyOf(r.name) !== r.key) {
    problems.push(
      `titleKey 与路由名不匹配：${r.name} → ${r.key}（应为 ${keyOf(r.name)}）`,
    );
  }
}

// 3. en 不得有空串
for (const { key, value } of englishValues()) {
  if (!value.trim()) problems.push(`en 译文为空：${key}`);
}

// 4. zh / en 顺序一致
if (zhKeys.length === enKeys.length && zhKeys.some((k, i) => k !== enKeys[i])) {
  problems.push("zh / en 的键顺序不一致");
}

console.log(`路由表 titleKey：${routeKeys.length} 条`);
console.log(`词条 zh：${zhKeys.length} 条 / en：${enKeys.length} 条`);

if (problems.length) {
  for (const p of problems) console.log(`❌ ${p}`);
  console.log(`❌ ${problems.length} 项不一致`);
  process.exit(1);
}

console.log("✅ 路由表与路由标题词条完全对应");

