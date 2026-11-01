/**
 * 侧边菜单一致性门禁（六校验）。
 *
 * 目标：菜单结构归前端后，**防止菜单 / 路由表 / 词条三者漂移**。
 * 挂在 `npm run build` 前置阶段，任何一处对不上直接拦下。
 *
 * 背景：
 *   菜单结构已从宿主 `NavItems.cs` 迁到前端 `src/navigation/menu.ts`，
 *   文件里只允许有**结构标识**（route / icon / groupKey），不允许出现任何文案。
 *   文案一律走词条：分组 → `pages.routeTitles.group.<groupKey>`；
 *   菜单项 → 路由 `meta.titleKey` 对应的 `pages.routeTitles.<titleKey>`。
 *
 * 校验项：
 *   1. `menu.ts` 的每条 route 必须存在于 `router/index.ts`
 *   2. `router/index.ts` 的每条路由（除白名单）必须出现在 `menu.ts`
 *   3. `menu.ts` 的每个 groupKey 必须在 `pages.routeTitles.group` 有 zh / en 词条
 *   4. 每条菜单 route 必须能解析到 `meta.titleKey`（否则菜单项静默显示成路径）
 *   5. `menu.ts` 内**不得出现任何中文字符**（防文案回流）
 *   6. route / groupKey 均不得重复
 *
 * 用法：node tools/check-menu-consistency.cjs
 */
const fs = require("node:fs");
const path = require("node:path");

const ROOT = path.resolve(__dirname, "..");
const MENU = path.join(ROOT, "src", "navigation", "menu.ts");
const ROUTER = path.join(ROOT, "src", "router", "index.ts");
const CATALOG = path.join(ROOT, "src", "locales", "pages", "routeTitles.ts");

/**
 * 允许不出现在侧边菜单里的路由：
 *   - `/:pathMatch(.*)*` 兜底 404
 *   - `/encoding/jwt-verify` 已并入「JWT 工具」的两个 Tab，仅保留重定向
 *   - `/management/font-scale` 已并入设置页「外观」卡片，仅保留重定向
 *   - `/utility/mime` 已并入「开发者速查」Tab，仅保留重定向
 */
const ROUTE_WHITELIST = new Set([
  "/:pathMatch(.*)*",
  "/encoding/jwt-verify",
  "/management/font-scale",
  "/utility/mime",
  // 2026-11-01 用户要求从侧边菜单移出的三页，路由保留（收藏 / 卡片 / 直达仍可用）：
  //   /settings         → 入口改为窗口右上角齿轮（TitleBar.vue）
  //   /bridge           → 宿主桥接自检，仅调试直达
  //   /utility/css-vars → CSS 变量管理，仅调试直达
  "/settings",
  "/bridge",
  "/utility/css-vars",
]);

const CJK = /[\u4e00-\u9fff]/;

const menuSrc = fs.readFileSync(MENU, "utf8");
const routerSrc = fs.readFileSync(ROUTER, "utf8");
const catalogSrc = fs.readFileSync(CATALOG, "utf8");

/**
 * 解析菜单常量：按出现顺序收下 `groupKey` / `route`。
 *
 * 只做轻量文本扫描，不引 TS 编译器 —— 文件结构由本脚本的写法约定保证
 * （`groupKey: "x"` / `route: "x"`），改结构时脚本会报"解析不出内容"。
 *
 * 🔴 匹配不锚定行首：菜单项写成单行对象 `{ route: "/x", icon: "E80F" }`，
 *    锚定 `^\s*route:` 会一条都收不到。
 */
function parseMenu(src) {
  const groups = [];
  const items = [];
  for (const line of src.split("\n")) {
    const g = /\bgroupKey:\s*"([^"]+)"/.exec(line);
    if (g) {
      groups.push(g[1]);
      continue;
    }
    const r = /\broute:\s*"([^"]+)"/.exec(line);
    if (r) items.push(r[1]);
  }
  return { groups, items };
}

/**
 * 解析路由表：逐行记录最近的 `name`，遇到 `meta.titleKey` 收一条。
 *
 * 🔴 不能跨块正则匹配 —— 会把 A 路由的 path 与 B 路由的 titleKey 错配。
 */
function parseRoutes(src) {
  const rows = [];
  let cur = null;
  for (const line of src.split("\n")) {
    const p = /^\s*path:\s*'([^']+)'/.exec(line);
    if (p) {
      cur = { path: p[1], name: null, titleKey: null };
      rows.push(cur);
      continue;
    }
    const n = /^\s*name:\s*'([^']+)'/.exec(line);
    if (n && cur) {
      cur.name = n[1];
      continue;
    }
    const k = /^\s*meta:\s*\{\s*titleKey:\s*'([^']+)'/.exec(line);
    if (k && cur) cur.titleKey = k[1];
  }
  return rows;
}

/**
 * 取 `pages.routeTitles.group` 段的键（zh / en 各一份）。
 *
 * 定位方式：先找到 `group: {` 的起始位置，再从那里做括号配对找到结束位置，
 * 最后提取块内所有 `key: "..."`。缩进不写死 —— 文件可能被 Prettier 重排。
 */
function parseGroupKeys(segment) {
  const start = new RegExp("^const " + segment + "\\b", "m").exec(catalogSrc);
  if (!start) throw new Error(`词条文件里找不到段：${segment}`);
  const segEnd = catalogSrc.indexOf("\nconst ", start.index + 10);
  const body = catalogSrc.slice(
    start.index,
    segEnd < 0 ? catalogSrc.length : segEnd,
  );

  const gIdx = body.search(/^\s*group:\s*\{/m);
  if (gIdx < 0) return [];
  const open = body.indexOf("{", gIdx);
  let depth = 0;
  let close = -1;
  for (let i = open; i < body.length; i++) {
    if (body[i] === "{") depth++;
    else if (body[i] === "}") {
      depth--;
      if (depth === 0) {
        close = i;
        break;
      }
    }
  }
  if (close < 0) return [];
  const block = body.slice(open, close);
  return [...block.matchAll(/^\s*([A-Za-z][A-Za-z0-9]*)\s*:/gm)].map(
    (m) => m[1],
  );
}

const menu = parseMenu(menuSrc);
const routes = parseRoutes(routerSrc);
const routerPaths = new Set(routes.map((r) => r.path));
const zhGroupKeys = parseGroupKeys("zh");
const enGroupKeys = parseGroupKeys("en");

const problems = [];

if (!menu.items.length)
  problems.push("menu.ts 里没解析出任何 route —— 文件结构变了，脚本需更新");
if (!routes.length)
  problems.push(
    "router/index.ts 里没解析出任何 path —— 路由结构变了，脚本需更新",
  );

// 1. 菜单 route ⊆ 路由表
const missingInRouter = menu.items.filter((r) => !routerPaths.has(r));
if (missingInRouter.length) {
  problems.push(`菜单有、路由表没有：${missingInRouter.join(", ")}`);
}

// 2. 路由表 ⊆ 菜单（白名单除外）
const missingInMenu = [...routerPaths].filter(
  (p) => !ROUTE_WHITELIST.has(p) && !menu.items.includes(p),
);
if (missingInMenu.length) {
  problems.push(
    `路由表有、菜单没有（且不在白名单）：${missingInMenu.join(", ")}`,
  );
}

// 3. groupKey 必须有 zh / en 词条
for (const key of menu.groups) {
  if (!zhGroupKeys.includes(key)) problems.push(`分组缺中文词条：group.${key}`);
  if (!enGroupKeys.includes(key)) problems.push(`分组缺英文词条：group.${key}`);
}
const orphanZh = zhGroupKeys.filter((k) => !menu.groups.includes(k));
if (orphanZh.length)
  problems.push(`分组词条多余（菜单无此分组）：${orphanZh.join(", ")}`);

// 4. 菜单 route 必须能解析到 titleKey
const keyByPath = new Map(routes.map((r) => [r.path, r.titleKey]));
for (const r of menu.items) {
  if (!keyByPath.get(r))
    problems.push(`菜单项缺少 meta.titleKey（会显示成路径）：${r}`);
}

// 5. menu.ts 不得出现中文
menuSrc.split("\n").forEach((line, i) => {
  if (CJK.test(line) && !/^\s*(\/\/|\*|\/\*)/.test(line)) {
    problems.push(
      `menu.ts 第 ${i + 1} 行出现中文（文案必须走词条）：${line.trim()}`,
    );
  }
});

// 6. 去重
const dupRoutes = menu.items.filter((r, i) => menu.items.indexOf(r) !== i);
if (dupRoutes.length)
  problems.push(`菜单 route 重复：${[...new Set(dupRoutes)].join(", ")}`);
const dupGroups = menu.groups.filter((g, i) => menu.groups.indexOf(g) !== i);
if (dupGroups.length)
  problems.push(`分组 groupKey 重复：${[...new Set(dupGroups)].join(", ")}`);

// ---------------------------------------------------------------------------
// 7. 首页卡片描述词条：键必须 ⊆ 路由标题词条（同一路由派生同一 key）
// ---------------------------------------------------------------------------
const DESC_FILE = path.join(ROOT, "src", "locales", "pages", "homeCardDesc.ts");

/** 取某个 `const xxx = {` 段的**顶层**键（缩进不写死，兼容格式化重排） */
function segmentTopKeys(src, segment) {
  const start = new RegExp("^const " + segment + "\\b", "m").exec(src);
  if (!start) return [];
  const from = start.index;
  const next = src.indexOf("\nconst ", from + 10);
  const body = src.slice(from, next < 0 ? src.length : next);
  const rows = [...body.matchAll(/^(\s*)([A-Za-z][A-Za-z0-9]*)\s*:/gm)].map(
    (m) => ({
      indent: m[1].length,
      key: m[2],
    }),
  );
  if (!rows.length) return [];
  const top = Math.min(...rows.map((r) => r.indent));
  return rows.filter((r) => r.indent === top).map((r) => r.key);
}

/** 允许「有词条、暂无独立路由」的键（与 `check-route-titles.cjs` 保持一致） */
const KEYS_WITHOUT_ROUTE = new Set([
  "utilityDotnetInstall",
  "managementVideoManage",
  "mediaingVideoCrop",
  "utilityMime", // 路由 /utility/mime 只是重定向，没有 meta.titleKey
]);

/** 路由标题词条的顶层键（`group` 是嵌套命名空间，单独处理） */
const titleKeys = segmentTopKeys(catalogSrc, "zh").filter((k) => k !== "group");

/** 全部合法标题词条键（路由推导的 + 无独立路由页面的） */
const knownTitleKeys = new Set([...titleKeys, ...KEYS_WITHOUT_ROUTE]);

/** 宿主 `LegacyPageRoutes` 里解析出的条数（仅用于日志） */
let LEGACY_ROUTE_COUNT = 0;

if (fs.existsSync(DESC_FILE)) {
  const descSrc = fs.readFileSync(DESC_FILE, "utf8");
  const descZh = segmentTopKeys(descSrc, "zh");
  const descEn = segmentTopKeys(descSrc, "en");

  const orphanDesc = descZh.filter((k) => !knownTitleKeys.has(k));
  if (orphanDesc.length) {
    problems.push(
      `homeCardDesc 有、routeTitles 没有：${orphanDesc.join(", ")}`,
    );
  }

  const missingDescEn = descZh.filter((k) => !descEn.includes(k));
  if (missingDescEn.length) {
    problems.push(`homeCardDesc 中文有、英文缺：${missingDescEn.join(", ")}`);
  }
} else {
  problems.push(
    "缺少 src/locales/pages/homeCardDesc.ts —— 首页卡片描述词条必须存在",
  );
}

// ---------------------------------------------------------------------------
// 8. 宿主写库的 titleKey 必须命中词条
// ---------------------------------------------------------------------------
// `LegacyPageRoutes` 是宿主「页面类名 → 路由」的权威表，收藏写库时
// `NavigationCard.Title` 由路由推导成 `pages.routeTitles.<key>`；
// 若推导出的 key 在词条里不存在，卡片墙会显示成原始 key。
// 🔴 方案 19 分层重构后 `LegacyPageRoutes` 已从宿主壳迁到 `Yuandl.Services.Desktop`
// （`Yuandl.DevTools/Services/Home/` 已不存在）—— 路径必须跟着改，
// 否则门禁直接报「找不到 LegacyPageRoutes.cs」，**前端 `npm run build` 整条链挂掉**。
const LEGACY_ROUTES = path.join(
  ROOT,
  "..",
  "Yuandl.Services.Desktop",
  "Home",
  "LegacyPageRoutes.cs",
);

/** 与宿主 `RouteTitleKey.TryDeriveName` 同规则的推导 */
function deriveTitleKey(route) {
  if (route === "/") return "home";
  const segments = route
    .replace(/^#/, "")
    .split("?")[0]
    .replace(/\/$/, "")
    .split("/")
    .filter(Boolean);
  if (!segments.length) return null;
  const pascal = (s) =>
    s
      .split(/[-_.]/)
      .filter(Boolean)
      .map((w) => w[0].toUpperCase() + w.slice(1))
      .join("");
  return segments[0] + segments.slice(1).map(pascal).join("");
}

if (fs.existsSync(LEGACY_ROUTES)) {
  const csSrc = fs.readFileSync(LEGACY_ROUTES, "utf8");
  const legacyRoutes = [
    ...csSrc.matchAll(/\["[A-Za-z0-9_]+"\]\s*=\s*"([^"]+)"/g),
  ].map((m) => m[1]);
  LEGACY_ROUTE_COUNT = legacyRoutes.length;

  const badKeys = [];
  for (const route of legacyRoutes) {
    const key = deriveTitleKey(route);
    if (!key || !knownTitleKeys.has(key)) {
      badKeys.push(`${route} → ${key ?? "null"}`);
    }
  }

  if (badKeys.length) {
    problems.push(`宿主路由推导出的 titleKey 无词条：${badKeys.join(", ")}`);
  }
} else {
  problems.push("找不到 LegacyPageRoutes.cs —— 无法校验宿主写库的 titleKey");
}

console.log(`菜单：${menu.groups.length} 组 / ${menu.items.length} 项`);
console.log(`路由表：${routes.length} 条（白名单 ${ROUTE_WHITELIST.size} 条）`);
console.log(`分组词条：zh ${zhGroupKeys.length} / en ${enGroupKeys.length}`);
console.log(`卡片描述词条：zh ${titleKeys.length} 条可用键`);
console.log(
  `宿主旧页面路由：${LEGACY_ROUTE_COUNT} 条（titleKey 全部命中词条）`,
);

if (problems.length) {
  for (const p of problems) console.log(`❌ ${p}`);
  console.log(`❌ ${problems.length} 项不一致`);
  process.exit(1);
}

console.log("✅ 菜单 / 路由表 / 词条三者一致，且菜单内无文案");

