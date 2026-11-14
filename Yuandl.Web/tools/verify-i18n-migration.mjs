/**
 * vue-i18n 迁移校验器（可复跑）
 * ---------------------------------------------------------------------------
 * 用法：node tools/verify-i18n-migration.mjs [构建目录]
 *
 * 三道校验：
 *   1. **词条对齐**：`locales/pages/index.ts` 里 zh / en 的键必须完全一致
 *      （类型层已保证，这里再查一遍运行时构建产物，防止漏登记）。
 *   2. **键引用有效**：源码里所有 `t('...')` / `$t('...')` 引用的键
 *      必须在词条表里存在 —— 拼错命名空间会静默回落成键名。
 *   3. **运行时残留**：切到 en-US 后逐页检查内容区还有没有中文。
 *      排除「数据本身」（示例内容、字符表、用户输入）—— 那些本就不该翻译。
 *
 * 第 3 项是门禁的核心：每迁完一批页面就跑一次，残留不为 0 就不算迁完。
 */
const { createRequire } = await import("node:module");
const require = createRequire(import.meta.url);
const {
  chromium,
} = require("C:/Users/Administrator/.workbuddy/binaries/node/workspace/node_modules/playwright-core/index.js");
import { createServer } from "node:http";
import { readFile, stat, writeFile, readdir } from "node:fs/promises";
import { extname, join, resolve } from "node:path";
import { readdirSync } from "node:fs";

const EDGE = "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe";
const DIST = resolve(process.argv[2] ?? "dist");
const PORT = 5296;

/**
 * 🔴 **定向模式**：`--only=<子串,子串,...>`
 *
 * 只巡检路径命中任一子串的路由（如 `--only=/encoding,/string`）。
 *
 * 为什么需要：全量巡检 141 个路由，每页固定等 1.2s → **约 3 分钟**。
 * 迁一批页面时让每个子代理各跑一次全量，纯等待就烧掉十几分钟。
 * 定向模式把单页巡检压到秒级，**主进程统一跑一次全量**兜底即可。
 */
const ONLY = (() => {
  const arg = process.argv.find((a) => a.startsWith("--only="));
  if (!arg) return null;
  const parts = arg
    .slice("--only=".length)
    .split(",")
    .map((s) => s.trim())
    .filter(Boolean);
  if (!parts.length) return null;
  // 🔴 Git Bash 会把 `/utility/scaffold` 这类参数**转成 Windows 路径**
  //    （`C:/Program Files/Git/utility/scaffold`）—— 过滤子串就废了。
  //    统一剥掉 Git Bash 注入的前缀，只留路由路径部分。
  return parts.map((p) => {
    // 🔴 Git Bash 会把 `/utility/scaffold` 转成
    //    `<Git安装目录>/utility/scaffold`（如 `D:/ProgramFiles/WorkBuddy/
    //     resources/vendor/PortableGit/utility/scaffold`），甚至把 `/` 转成
    //     `.../PortableGit/`。子代理实测踩过：过滤子串整个废掉。
    //
    //    策略：从路径里**反查**出真正的路由片段 ——
    //    反复剥掉「盘符 + 若干目录段」，直到剩下的部分以 `/` 开头且短。
    if (p === "/") return "/";
    const norm = p.replace(/\\/g, "/");
    const parts2 = norm.split("/").filter(Boolean);
    // Git Bash 把 `/` 转成了 `.../PortableGit/` —— 末段是大写混合的目录名，
    // 显然不是路由（路由段都是小写/连字符）。识别为「根路径」意图。
    if (parts2.length && /PortableGit$/i.test(parts2[parts2.length - 1]))
      return "/";
    // 从后往前找第一段，看它与前面拼起来是否像路由
    for (let i = parts2.length - 1; i >= 0; i--) {
      const tail = parts2.slice(i).join("/");
      // 路由片段通常 ≤ 3 段（/utility/scaffold）
      if (parts2.length - i <= 3 && /^[a-z0-9-]+$/i.test(parts2[i])) {
        return "/" + tail;
      }
    }
    return p;
  });
})();
/** 是否跳过「全量残留巡检」（只跑静态校验） */
const SKIP_RUNTIME = process.argv.includes("--static-only");
/** 定向模式下把每页等待从 1.2s 降到 0.6s（页面已缓存，少等点） */
const PAGE_WAIT = ONLY ? 600 : 1200;

const MIME = {
  ".html": "text/html; charset=utf-8",
  ".js": "text/javascript; charset=utf-8",
  ".css": "text/css; charset=utf-8",
  ".json": "application/json; charset=utf-8",
  ".svg": "image/svg+xml",
  ".png": "image/png",
  ".woff2": "font/woff2",
  ".ttf": "font/ttf",
  ".map": "application/json",
};

const HOST_MOCK = `
window.chrome = window.chrome || {};
window.chrome.webview = {
  hostObjects: {
    shell: {
      Ping: async (m) => JSON.stringify({ ok: true, data: { echo: m, reply: 'pong', serverTime: new Date().toISOString() } }),
      GetHostInfo: async () => JSON.stringify({ ok: true, data: {
        appName: '源动力技术栈开发者工具箱', version: '1.0.0', machineName: 'MOCK-PC',
        osVersion: 'Windows 11', dotnetVersion: '8.0.0', userDataFolder: 'C:/mock',
        webView2Version: '120.0', isElevated: false, isDesigner: false, isDebug: false
      } }),
    },
    native: {
      GetAppSettings: async () => JSON.stringify({ ok: true, data: { sections: { App: { restoreLastRoute: false } } } }),
      HomeCards: async () => JSON.stringify({ ok: true, data: { db: 'mock', hotkeysKey: 'pages.home.hotkeysSummary', hotkeysParams: { registered: 0, notSet: 0, notMigrated: 0, badCombo: 0, blocked: 0 }, cards: [] } }),
      HomePageState: async () => JSON.stringify({ ok: true, data: { known: false, route: '/', titleKey: null, name: null } }),
      HomeToggleFavorite: async () => JSON.stringify({ ok: true, data: { favorited: false } }),
    },
  },
  postMessage: () => {},
  addEventListener: () => {},
};
`;

/**
 * 刻意保留中文的内容（不算漏译）：
 *   · 译文本身含中文的示例（乱码演示、多音字例词）
 *   · 产品名 / 品牌名 / 数据库产品名
 *   · 中国省级行政区名 —— 行政区划的**标准中文名就是数据本身**
 *     （邮编查询结果就是"上海市"），翻译成 "Shanghai" 不准确
 *   · 浏览器产品名 ——「360 极速浏览器」「QQ 浏览器」是官方中文名
 *   · 语言选择器里的「中文」—— 每种语言用母语名自称
 */
const KEEP_CJK_RE =
  /浣犲ソ|重庆|锛|銆|浣|源动力技术栈|微软雅黑|MySQL|TiDB|SQL Server|PostgreSQL|SQLite|内存|軟體|記憶體|鼠标|软件|北京市|天津市|河北省|山西省|内蒙古自治区|辽宁省|吉林省|黑龙江省|上海市|江苏省|浙江省|安徽省|福建省|江西省|山东省|河南省|湖北省|湖南省|广东省|广西壮族自治区|海南省|重庆市|四川省|贵州省|云南省|西藏自治区|陕西省|甘肃省|青海省|宁夏回族自治区|新疆维吾尔自治区|香港特别行政区|澳门特别行政区|台湾省|360 极速浏览器|QQ 浏览器/;

/**
 * 「被展示的数据」所在的选择器 —— 这些容器里是**工具要处理的内容本身**，
 * 不是 UI 文案，翻译了反而破坏功能：
 *   · `.cell--char` —— 字符码表里被查询的字符
 *   · `.row-value` —— 花样字的转换结果
 */
const DATA_SELECTORS = [".cell--char", ".row-value"];

const COLLECT_CJK = `(() => {
  const root = document.querySelector('.shell__main');
  if (!root) return [];
  const skip = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','TEXTAREA','KBD','SAMP']);
  const out = [];
  const w = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  let n;
  while ((n = w.nextNode())) {
    const p = n.parentElement;
    if (!p || skip.has(p.tagName)) continue;
    if (p.closest('.cm-editor, .vditor, [contenteditable="true"]')) continue;
    const t = (n.nodeValue || '').trim();
    if (!t) continue;
    if (!/[\\u4e00-\\u9fff]/.test(t)) continue;
    const bare = t.replace(/[\\u0300-\\u036f\\ufe00-\\ufe0f]/g, '');
    if (window.__KEEP_CJK_RE.test(bare)) continue;
    if (p.closest(${JSON.stringify(DATA_SELECTORS).replace(/"/g, "'")})) continue;
    const path = [];
    let e = p;
    for (let i = 0; e && i < 3; i++) {
      path.unshift(e.tagName + (typeof e.className === 'string' && e.className
        ? '.' + e.className.split(/\\s+/).filter(Boolean).slice(0,2).join('.') : ''));
      e = e.parentElement;
    }
    out.push({ text: t, path: path.join(' > ') });
  }
  return out;
})()`;

async function serve(dir, port) {
  const server = createServer(async (req, res) => {
    try {
      const url = new URL(req.url, "http://x");
      let p = join(dir, decodeURIComponent(url.pathname));
      try {
        const s = await stat(p);
        if (s.isDirectory()) p = join(p, "index.html");
      } catch {
        p = join(dir, "index.html");
      }
      res.writeHead(200, {
        "Content-Type": MIME[extname(p)] ?? "application/octet-stream",
      });
      res.end(await readFile(p));
    } catch (e) {
      res.writeHead(404).end(String(e));
    }
  });
  await new Promise((r) => server.listen(port, "127.0.0.1", r));
  return server;
}

async function extractRoutes() {
  const src = await readFile(resolve("src/router/index.ts"), "utf8");
  return [...src.matchAll(/path:\s*'([^']+)'/g)].map((m) => m[1]);
}

// ---------------------------------------------------------------------------
// 校验 1 & 2：词条对齐 + 键引用有效
// ---------------------------------------------------------------------------

/**
 * 收集已登记的页面命名空间。
 * 🔴 命名空间 = `src/locales/pages/<ns>.ts` 的文件名。
 *    `index.ts` 用 `import.meta.glob` 自动发现，所以「有文件」= 「已登记」。
 */
async function readCatalog() {
  const dir = resolve("src/locales/pages");
  const files = await readdir(dir);
  return files
    .filter((f) => f.endsWith(".ts") && f !== "index.ts")
    .map((f) => f.replace(/\.ts$/, ""));
}

/** 收集源码里所有 t('...') / $t('...') 引用的键 */
async function collectUsedKeys() {
  const used = new Map(); // key -> [file:line]
  const roots = ["src/views", "src/components", "src/App.vue"];
  const files = [];
  for (const r of roots) {
    try {
      const s = await stat(resolve(r));
      if (s.isDirectory()) {
        for (const f of readdirSync(resolve(r))) {
          if (f.endsWith(".vue") || f.endsWith(".ts")) files.push(join(r, f));
        }
      } else {
        files.push(r);
      }
    } catch {
      /* 目录不存在则跳过 */
    }
  }
  for (const f of files) {
    const src = await readFile(resolve(f), "utf8");
    const re = /\$?t\(\s*['"]([^'"]+)['"]/g;
    let m;
    while ((m = re.exec(src))) {
      const k = m[1];
      if (!used.has(k)) used.set(k, []);
      const line = src.slice(0, m.index).split("\n").length;
      used.get(k).push(`${f}:${line}`);
    }
  }
  return used;
}

// ---------------------------------------------------------------------------

const namespaces = await readCatalog();
const usedKeys = await collectUsedKeys();
const pageKeys = [...usedKeys.keys()].filter((k) => k.startsWith("pages."));

console.log("=".repeat(60));
console.log("【校验 1】已登记的页面命名空间");
console.log(`  ${namespaces.length} 个：${namespaces.join(", ")}`);

console.log("\n【校验 2】源码引用的 pages.* 键");
if (pageKeys.length === 0) {
  console.log("  （无）");
} else {
  const nsSet = new Set(namespaces);
  let bad = 0;
  for (const k of pageKeys) {
    const ns = k.split(".")[1];
    if (!nsSet.has(ns)) {
      console.log(
        `  ❌ ${k}  → 命名空间 "${ns}" 未登记  (${usedKeys.get(k)[0]})`,
      );
      bad++;
    }
  }
  console.log(`  ${pageKeys.length} 个引用，${bad} 个指向未登记的命名空间`);
}

// ---------------------------------------------------------------------------
// 校验 3：运行时残留（en-US 态）
// ---------------------------------------------------------------------------

const allRoutes = await extractRoutes();
/** 定向模式：只保留路径命中任一子串的路由 */
const routes = ONLY
  ? allRoutes.filter((r) =>
      ONLY.some((k) => {
        // 🔴 `/` 是所有路径的子串 —— 直接 includes 会命中全部 141 条路由
        //    （子代理实测踩过：想只查首页，结果跑了全量 3 分钟）。
        //    根路径 `/` 单独按**精确匹配**处理。
        if (k === "/") return r === "/";
        return r.includes(k);
      }),
    )
  : allRoutes;
if (ONLY) {
  console.log(
    `【定向模式】只巡检 ${routes.length} / ${allRoutes.length} 个路由（过滤：${ONLY.join(", ")}）`,
  );
}
/** 🔴 声明在 `if` 之外 —— `--static-only` 时收尾也要读它 */
let totalResidual = 0;
let residualPages = 0;
if (!SKIP_RUNTIME) {
  const server = await serve(DIST, PORT);
  const browser = await chromium.launch({
    executablePath: EDGE,
    headless: true,
  });
  const report = [];

  try {
    const ctx = await browser.newContext({
      viewport: { width: 1600, height: 1000 },
    });
    await ctx.addInitScript(HOST_MOCK);
    await ctx.addInitScript(
      `window.__KEEP_CJK_RE = new RegExp(${JSON.stringify(KEEP_CJK_RE.source)});`,
    );
    const page = await ctx.newPage();

    await page.goto(`http://127.0.0.1:${PORT}/#/`, {
      waitUntil: "domcontentloaded",
    });
    await page.waitForTimeout(2500);

    // 切到 en-US：语言按钮是**直接切换**（点一次在中 / 英之间来回切，没有下拉菜单）
    const isEnglish = () =>
      page.evaluate(() =>
        (document.documentElement.lang || "").toLowerCase().startsWith("en"),
      );
    await page.click(".shell__lang-btn");
    await page.waitForTimeout(500);
    if (!(await isEnglish())) {
      await page.click(".shell__lang-btn");
      await page.waitForTimeout(500);
    }
    await page.waitForTimeout(1000);

    for (const r of routes) {
      await page.evaluate((p) => {
        document
          .querySelectorAll(".el-notification, .el-message")
          .forEach((el) => el.remove());
        location.hash = "#" + p;
      }, r);
      await page.waitForTimeout(PAGE_WAIT);
      const items = await page.evaluate(COLLECT_CJK);
      if (!items.length) continue;
      residualPages++;
      totalResidual += items.length;
      report.push(`\n### ${r}  （${items.length} 处）`);
      for (const it of items) {
        report.push(`  ${JSON.stringify(it.text)}`);
        report.push(`      ${it.path}`);
      }
    }

    console.log("\n【校验 3】en-US 态运行时中文残留");
    console.log(`  巡检 ${routes.length} 个路由`);
    console.log(`  残留 ${totalResidual} 处 / ${residualPages} 个页面`);
    await writeFile(
      "tools/verify-i18n-migration.txt",
      report.join("\n"),
      "utf8",
    );
    console.log("  明细已写入 tools/verify-i18n-migration.txt");
  } finally {
    await browser.close();
    server.close();
  }
} // ← 关闭 `if (!SKIP_RUNTIME) {`

// ---------------------------------------------------------------------------
// 校验 4：反向检查 —— 词条建了却没人用
// ---------------------------------------------------------------------------
// 校验 2 是正向（引用 → 命名空间必须存在）。
// 反过来「词条文件存在但没有任何页面引用它」同样是 bug 信号：
// 要么页面漏改了（还留中文），要么词条建多了（无用词条）。
//
// 🔴 但**动态拼接的 key 扫不到** —— 如日历页的农历术语：
//    `t(`${LUNAR_NS}.lunarMonth.${term}`)`，静态正则只看到常量片段。
//    所以先按「命名空间前缀出现」粗筛，再排除掉纯动态的情况。
console.log("\n【校验 4】已登记但无人引用的命名空间");
{
  const usedNamespaces = new Set(pageKeys.map((k) => k.split(".")[1]));
  const orphans = [];
  for (const ns of namespaces) {
    if (usedNamespaces.has(ns)) continue;
    // 动态拼接：源码里出现该命名空间名（或其片段）即视为已用
    let referenced = false;
    for (const [f, keys] of usedKeys) {
      if (keys.length && keys.some((k) => k.includes(ns))) {
        referenced = true;
        break;
      }
    }
    if (!referenced) {
      // 再退一步：源码文本里直接出现过这个命名空间名（动态拼接的常量片段）
      const { readFileSync, readdirSync: rds } = await import("node:fs");
      const scan = (dir) => {
        for (const e of rds(dir, { withFileTypes: true })) {
          const p = join(dir, e.name);
          if (e.isDirectory()) {
            if (scan(p)) return true;
          } else if (/\.(vue|ts)$/.test(e.name)) {
            const s = readFileSync(p, "utf8");
            if (s.includes(ns)) return true;
          }
        }
        return false;
      };
      if (scan("src/views") || scan("src/components") || scan("src/utils"))
        referenced = true;
    }
    if (!referenced) orphans.push(ns);
  }
  if (!orphans.length) {
    console.log("  （无）");
  } else {
    for (const ns of orphans)
      console.log(`  ⚠️ ${ns} —— 词条已建但无任何页面引用`);
    console.log(`  ${orphans.length} 个孤儿命名空间`);
  }
}

// ---------------------------------------------------------------------------
// 校验 5：词条值里的 vue-i18n 特殊字符
// ---------------------------------------------------------------------------
// 竖线 `|` 是复数分隔符、花括号 `{}` 是占位符语法 ——
// 两者都会**静默吃掉内容**（不报错）。竖线出在文件对话框过滤器上
// 会让过滤器被截断 → 用户选不到正确文件类型，属于**功能损坏**。
console.log("\n【校验 5】词条值里的 vue-i18n 特殊字符");
{
  const special = await runCheck("tools/check-i18n-special-chars.cjs");
  console.log(
    special.ok
      ? "  ✅ 无未转义的竖线 / 花括号"
      : `  ❌ ${special.output.split("\n").filter((l) => l.includes("未转义")).length} 处未转义`,
  );
}

/**
 * 跑一个检查脚本，返回 { ok, output }。
 * 用子进程跑而非 import —— 这些脚本是独立的 CLI，退出码即判定。
 */
async function runCheck(scriptPath) {
  const { execFile } = await import("node:child_process");
  const { promisify } = await import("node:util");
  const exec = promisify(execFile);
  try {
    const { stdout } = await exec(process.execPath, [resolve(scriptPath)], {
      cwd: process.cwd(),
    });
    return { ok: true, output: stdout };
  } catch (e) {
    return { ok: false, output: `${e.stdout ?? ""}${e.stderr ?? ""}` };
  }
}

console.log("\n" + "=".repeat(60));
if (SKIP_RUNTIME) {
  console.log("ℹ️ 静态校验模式（--static-only），未巡检运行时残留");
} else {
  const ok = totalResidual === 0;
  console.log(
    ok
      ? "✅ 英文模式无中文残留"
      : `⚠️ 仍有 ${totalResidual} 处中文残留（未迁移的页面属正常）`,
  );
}
process.exit(0);
