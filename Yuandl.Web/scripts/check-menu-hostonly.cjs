/**
 * 菜单能力分级门禁（`hostOnly` 与源码是否一致）。
 *
 * 背景：目标形态是 web 端工具站。浏览器直开时，`menu.ts` 里标了 `hostOnly: true`
 * 的菜单项会被折进「桌面专属」分组（置灰、点不开）。标错就出两种事故：
 *   - **漏标**：浏览器里点得开、进去全是「宿主不可用」——比看不到更糟；
 *   - **错标**：本来能在浏览器跑的工具被藏进桌面专属，功能凭空消失。
 * 所以这里**重扫源码**交叉校验，而不是维护第二份清单（两份清单必然漂移）。
 *
 * 判定口径（与 `docs/WEB_FIRST_REFACTOR_PLAN.md` §5.2 一致）：
 *   页面（及其 3 层内被 import 的 view / component / composable / util）只要满足任一条，
 *   就算依赖宿主：① import 了 `@/api/host`、`@/api/drop`、`@/api/appData`；
 *   ② 正文（去注释后）出现 `hostApi` / `window.host` / `getWebView(` / `invokeDomain(`。
 *   🔴 `@/api/web/**` 是**降级边界**，它内部可以调宿主，但页面只引它不算依赖宿主 ——
 *      这正是能力层的意义。`api/**` 其余模块整体定性，不进内部取证（否则
 *      `api/host.ts` 自己定义 `hostApi` 会被当成"页面依赖"）。
 *
 * 用法：node scripts/check-menu-hostonly.cjs
 */
const fs = require("node:fs");
const path = require("node:path");

const ROOT = path.resolve(__dirname, "..");
const SRC = path.join(ROOT, "src");

/**
 * 浏览器里可用的页面**但**代码里仍有宿主调用 —— 属于「宿主是可选增强」，
 * 缺失时页面自己降级，因此不进「桌面专属」。每条都要写清降级点。
 */
const WEB_TOLERANT = new Map([
  ["/", "首页卡片墙在无宿主时改用前端菜单常量生成（HomeView.buildWebCards）"],
  [
    "/utility/calendar",
    "「钉到桌面」按钮在无宿主时不渲染，月历与农历详情本身是纯前端计算",
  ],
  // ⚠️ `/settings` 不再登记：它已从侧边菜单移到窗口右上角齿轮（2026-11-01），
  //    本表只收「菜单里确实存在、但容忍宿主调用」的页面。
]);

/** import 到就视为依赖宿主 */
const HOST_MODULES = [/^@\/api\/host$/, /^@\/api\/drop$/, /^@\/api\/appData$/];

/**
 * 「从宿主模块里只引了这些符号」时**不算**依赖宿主。
 *
 * 这两个模块里混着两类东西：一类真的会打桥接（`hostApi` / `hostApi.data`），
 * 另一类是纯常量与纯类 —— 引它们不会让页面在浏览器里失效：
 * - `@/api/host` 的 `HostCallError`：只是 `Error` 的子类，能力层自己也抛它；
 * - `@/api/appData` 的 `APP_TABLES`（表名字符串常量）与 `nowLocalIso()`（纯函数）。
 *
 * 不加这条白名单会出现**错标**：页面已经改走 `@/api/web` 能力层，
 * 只因顺手引了个错误类或表名，就被藏进「桌面专属」。
 */
const PURE_HOST_IMPORTS = new Map([
  [/^@\/api\/host$/, new Set(["HostCallError"])],
  [/^@\/api\/appData$/, new Set(["APP_TABLES", "nowLocalIso", "AuditDto"])],
]);

/** 正文级指标 */
const HOST_CALLS = [
  /\bhostApi\b/,
  /window\.host\b/,
  /\bgetWebView\s*\(/,
  /\binvokeDomain\s*\(/,
  /\bpostMessageWithAdditionalObjects\b/,
];

const EXT = [".ts", ".vue", ".tsx", ".js"];
const IGNORE_DIR = /(^|\/)(locales|types|navigation|router|styles)\//;
const MAX_DEPTH = 3;

function stripComments(text) {
  return text
    .replace(/\/\*[\s\S]*?\*\//g, "")
    .replace(/^\s*\/\/.*$/gm, "")
    .replace(/<!--[\s\S]*?-->/g, "");
}

function exists(p) {
  for (const e of EXT) if (fs.existsSync(p + e)) return p + e;
  if (fs.existsSync(p) && fs.statSync(p).isFile()) return p;
  return null;
}

function relOf(file) {
  return path.relative(SRC, file).replace(/\\/g, "/");
}

function resolveSpec(fromFile, spec) {
  let base;
  if (spec.startsWith("@/")) base = path.join(SRC, spec.slice(2));
  else if (spec.startsWith("./") || spec.startsWith("../")) base = path.resolve(path.dirname(fromFile), spec);
  else return null;

  const rel = relOf(base);
  if (IGNORE_DIR.test(rel)) return null;
  // 能力层是降级边界；其余 api 模块整体定性，不进内部取证
  if (rel.startsWith("api/")) return null;
  return exists(base);
}

const SPEC_RE = /(?:\bfrom|\bimport)\s*['"]([^'"]+)['"]/g;

function escapeRe(text) {
  return text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

/**
 * 取某个模块被 import 进来的符号名（`*` 表示命名空间、`default` 表示默认导入）。
 *
 * 🔴 clause 用 `[^;]*?` 截断：ES 的 import 语句之间用 `;` 分隔（本项目统一带分号），
 *    用 `[\s\S]*?` 会让 clause 吃进前面若干条 import，把别的模块的符号误当成这里的。
 *
 * @returns 符号名数组；没有该模块的 import 语句时为空数组。
 */
function importedNames(text, spec) {
  const names = [];
  const re = new RegExp(
    `import\\s+(?:type\\s+)?([^;]*?)\\s+from\\s+['"]${escapeRe(spec)}['"]`,
    "g",
  );
  let m;
  while ((m = re.exec(text)) !== null) {
    const clause = m[1].trim();
    const braced = /\{([^}]*)\}/.exec(clause);
    if (braced) {
      braced[1]
        .split(",")
        .map((s) => s.trim())
        .filter(Boolean)
        .forEach((s) => names.push(s.split(/\s+as\s+/)[0].replace(/^type\s+/, "").trim()));
    }
    if (/^\*/.test(clause)) names.push("*");
    else if (!clause.startsWith("{") && /^[A-Za-z_$][\w$]*/.test(clause)) names.push("default");
  }
  return names;
}

/**
 * 这个 spec 的 import 是否"纯"（只引了白名单里的符号）。
 *
 * 纯导入不算依赖宿主；出现 `*` / `default` / 其它符号都按依赖处理（保守）。
 */
function isPureHostImport(text, spec) {
  const rule = PURE_HOST_IMPORTS.get(
    [...PURE_HOST_IMPORTS.keys()].find((re) => re.test(spec)) ?? "",
  );
  if (!rule) return false;
  const names = importedNames(text, spec);
  return names.length > 0 && names.every((name) => rule.has(name));
}

/** 返回宿主依赖命中点（空数组 = 浏览器可跑） */
function findHostDep(entryAbs) {
  const seen = new Set([entryAbs]);
  const culprits = [];
  let frontier = [{ file: entryAbs, depth: 0 }];

  while (frontier.length > 0) {
    const next = [];
    for (const { file, depth } of frontier) {
      const text = stripComments(fs.readFileSync(file, "utf8"));
      const rel = relOf(file);

      let hit = false;
      const specs = new Set();
      let im;
      SPEC_RE.lastIndex = 0;
      while ((im = SPEC_RE.exec(text)) !== null) specs.add(im[1]);
      for (const spec of specs) {
        if (!HOST_MODULES.some((re) => re.test(spec))) continue;
        if (!isPureHostImport(text, spec)) hit = true;
      }
      if (!hit && HOST_CALLS.some((re) => re.test(text))) hit = true;
      if (hit) culprits.push(rel);

      if (depth >= MAX_DEPTH) continue;
      for (const spec of specs) {
        const abs = resolveSpec(file, spec);
        if (!abs || seen.has(abs)) continue;
        seen.add(abs);
        next.push({ file: abs, depth: depth + 1 });
      }
    }
    frontier = next;
  }
  return [...new Set(culprits)];
}

// ---------------------------------------------------------------------------
// 路由表：path → 组件文件
// ---------------------------------------------------------------------------
const routerSrc = fs.readFileSync(path.join(SRC, "router/index.ts"), "utf8");

/**
 * path → 组件文件。
 *
 * 🔴 不写成「path 到 import 之间限定 N 个字符」的正则：注释长一点的块会超过上限，
 *    上一块的懒惰匹配还会顺手吞掉下一块的 import（实测漏 3 条路由）。
 *    这里按偏移量配对：每条 `path:` 归属**它之后、下一条 `path:` 之前**的 import。
 */
function parseRoutes(src) {
  const paths = [];
  const pathRe = /path:\s*['"]([^'"]+)['"]/g;
  let pm;
  while ((pm = pathRe.exec(src)) !== null) paths.push({ route: pm[1], at: pm.index });

  const imports = [];
  const impRe = /import\(\s*['"]@\/([^'"]+)['"]\s*\)/g;
  let im;
  while ((im = impRe.exec(src)) !== null) imports.push({ file: im[1], at: im.index });

  const map = new Map();
  for (let i = 0; i < paths.length; i++) {
    const from = paths[i].at;
    const to = i + 1 < paths.length ? paths[i + 1].at : src.length;
    const hit = imports.find((imp) => imp.at > from && imp.at < to);
    if (hit) map.set(paths[i].route, hit.file);
  }
  return map;
}

const routeToFile = parseRoutes(routerSrc);

// ---------------------------------------------------------------------------
// 菜单表：route → hostOnly
// ---------------------------------------------------------------------------
const menuSrc = fs.readFileSync(path.join(SRC, "navigation/menu.ts"), "utf8");
const menuFlags = new Map();
const itemRe = /\{ route: "([^"]+)", icon: "[^"]+"(, hostOnly: true)? \}/g;
let mm;
while ((mm = itemRe.exec(menuSrc)) !== null) menuFlags.set(mm[1], Boolean(mm[2]));

// ---------------------------------------------------------------------------
// 校验
// ---------------------------------------------------------------------------
const errors = [];
const notes = [];

if (menuFlags.size === 0) {
  errors.push("menu.ts 里一条菜单项都没解析出来 —— 菜单写法变了，请同步更新本脚本的正则");
}

for (const [route, hostOnly] of menuFlags) {
  const file = routeToFile.get(route);
  if (!file) {
    errors.push(`菜单项 ${route} 在 router/index.ts 里找不到对应路由`);
    continue;
  }

  const entry = exists(path.join(SRC, file));
  if (!entry) {
    errors.push(`菜单项 ${route} 的组件文件不存在：src/${file}`);
    continue;
  }

  const culprits = findHostDep(entry);
  const dep = culprits.length > 0;

  if (hostOnly && !dep) {
    errors.push(
      `${route} 标了 hostOnly 但页面已不依赖宿主（${file}）—— 应从 menu.ts 去掉标记，否则浏览器里白丢一个可用工具`,
    );
    continue;
  }

  if (!hostOnly && dep) {
    if (WEB_TOLERANT.has(route)) {
      notes.push(`${route} 保留在 web 菜单（${WEB_TOLERANT.get(route)}）`);
      continue;
    }
    errors.push(
      `${route} 依赖宿主但没标 hostOnly（命中：${culprits.slice(0, 2).join(", ")}）—— ` +
        `浏览器直开会点进一个用不了的页面；改走 @/api/web 能力层，或在 menu.ts 标 hostOnly: true`,
    );
  }
}

for (const route of WEB_TOLERANT.keys()) {
  if (!menuFlags.has(route)) {
    errors.push(`WEB_TOLERANT 里的 ${route} 不在菜单中，清掉这条登记`);
  }
}

const hostCount = [...menuFlags.values()].filter(Boolean).length;
console.log(
  `菜单项 ${menuFlags.size} 条，其中桌面专属 ${hostCount} 条；web 可跑 ${menuFlags.size - hostCount} 条。`,
);
for (const line of notes) console.log(`  例外：${line}`);

if (errors.length > 0) {
  console.error(`\n✗ 菜单能力分级校验失败（${errors.length} 项）：`);
  for (const e of errors) console.error(`  - ${e}`);
  process.exit(1);
}

console.log("✓ 菜单能力分级与源码一致。");
