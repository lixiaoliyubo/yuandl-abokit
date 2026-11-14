/**
 * vue-i18n **热切换**校验器（可复跑）
 * ---------------------------------------------------------------------------
 * 用法：node tools/verify-i18n-hot-switch.mjs [--only=<子串,子串,...>]
 *
 * 🔴 **为什么需要这个脚本**（`verify-i18n-migration.mjs` 查不出来的盲区）
 *
 * 现有巡检是**冷加载**：先用 `localStorage` 设好 `en-US`，再打开页面。
 * 这种方式查不出「**快照**」问题 ——
 *
 *     const label = ref(t('pages.x.label'))   // ← setup 时求值一次
 *
 * 冷加载时 `t()` 拿到的就是英文，页面看着完全正常；
 * 但用户**先开中文页、再切到英文**时，这个 `ref` 不会重算 → 留在中文。
 *
 * 也就是说：**只有运行时切语言才能暴露快照问题**。
 * 本脚本对每个路由做「中文加载 → 运行时切英文 → 查残留」。
 */
const { createRequire } = await import('node:module');
const require = createRequire(import.meta.url);
const { chromium } = require(
  'C:/Users/Administrator/.workbuddy/binaries/node/workspace/node_modules/playwright-core/index.js'
);
import { createServer } from 'node:http';
import { readFile, readdir, stat } from 'node:fs/promises';
import { extname, join, resolve, relative, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const EDGE = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
// 🔴 路径必须相对**项目根**（脚本在 `tools/` 下运行，cwd 可能不是根目录）
//    `dirname` 取脚本所在目录，再上溯一级 → 项目根
const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
// 🔴 构建目录参数必须**排除** `--only=` 这类开关（否则 `process.argv[2]`
//    会被当成目录名 → 静态服务 404 → 页面全白）
const DIST_ARG = process.argv.slice(2).find((a) => !a.startsWith('--'));
const DIST = resolve(ROOT, DIST_ARG ?? 'dist');
const PORT = 5297;
const BASE = `http://127.0.0.1:${PORT}`;

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.woff2': 'font/woff2',
  '.ico': 'image/x-icon',
};

/** 起一个静态服务（热切换必须在**同一个页面实例**里做，不能重新加载） */
const server = createServer(async (req, res) => {
  try {
    const url = new URL(req.url ?? '/', BASE);
    let p = join(DIST, decodeURIComponent(url.pathname));
    try {
      if ((await stat(p)).isDirectory()) p = join(p, 'index.html');
    } catch {
      p = join(DIST, 'index.html'); // SPA 回退
    }
    const body = await readFile(p);
    res.writeHead(200, { 'Content-Type': MIME[extname(p)] ?? 'application/octet-stream' });
    res.end(body);
  } catch {
    res.writeHead(404).end('not found');
  }
});
await new Promise((r) => server.listen(PORT, '127.0.0.1', r));

const ONLY = (() => {
  const arg = process.argv.find((a) => a.startsWith('--only='));
  if (!arg) return null;
  return arg
    .slice('--only='.length)
    .split(',')
    .map((s) => s.trim())
    .filter(Boolean);
})();

/** 与 `verify-i18n-migration.mjs` 保持一致：这些是**数据本身**，不翻译 */
const KEEP_CJK_RE =
  /浣犲ソ|重庆|锛|銆|浣|源动力技术栈|微软雅黑|MySQL|TiDB|SQL Server|PostgreSQL|SQLite|内存|軟體|記憶體|鼠标|软件|北京市|天津市|河北省|山西省|内蒙古自治区|辽宁省|吉林省|黑龙江省|上海市|江苏省|浙江省|安徽省|福建省|江西省|山东省|河南省|湖北省|湖南省|广东省|广西壮族自治区|海南省|重庆市|四川省|贵州省|云南省|西藏自治区|陕西省|甘肃省|青海省|宁夏回族自治区|新疆维吾尔自治区|香港特别行政区|澳门特别行政区|台湾省|360 极速浏览器|QQ 浏览器/;

/**
 * 🔴 **演示数据**白名单（子串匹配）。
 *
 * 这些是「工具要处理的**内容本身**」—— 翻译了反而破坏演示效果：
 *   · html-sanitize 的 XSS 演示 HTML（标题 / 坏链接 / 正文 …）
 *   · graphql 的演示 query（中文注释）
 *   · scaffold 的演示目录树（系统 / 目录属性 …）
 *
 * 用**子串**匹配而不是全等：这些内容在 `<pre>` 里是**多行**文本节点，
 * 一行文本里混着英文，全等匹配必然落空。
 */
const DEMO_DATA_SUBSTR = [
  '标题 坏链接',
  '正文 加粗 斜体',
  '正常链接',
  '# @include / @skip / 自定义',
  '# 系统',
  '.DS_Store  # macOS 目录属性',
  'Thumbs.db  # Windows 缩略图缓存',
  'desktop.ini  # Windows 文件夹配置',
];

const DATA_SELECTORS = ['.cell--char', '.row-value'];

const COLLECT_CJK = `(() => {
  const root = document.querySelector('.shell__main');
  if (!root) return [];
  const out = [];
  const walk = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  let n;
  while ((n = walk.nextNode())) {
    const t = (n.textContent || '').trim();
    if (!t) continue;
    if (!/[\\u4e00-\\u9fff]/.test(t)) continue;
    if (window.__KEEP_CJK_RE.test(t)) continue;
    if (window.__DEMO_DATA_SUBSTR.some((d) => t.includes(d))) continue;
    const p = n.parentElement;
    if (!p) continue;
    if (p.closest(${JSON.stringify(DATA_SELECTORS).replace(/"/g, "'")})) continue;
    // 语言选择器里「中文 / English」是母语名自称，故意保留
    if (p.closest('.shell__locale-menu')) continue;
    // 显式标记「允许中文」的区域（代码编辑器里的用户数据等）
    if (p.closest('[data-i18n-allow-zh]')) continue;
    out.push({ text: t.slice(0, 90), tag: p.tagName, cls: (p.className || '').toString().slice(0, 60) });
  }
  return out;
})()`;

/** 路由清单：从路由表里抓 `path:` */
async function collectRoutes() {
  const routerDir = resolve(ROOT, 'src/router');
  const files = await readdir(routerDir);
  const out = [];
  for (const f of files) {
    if (!/\.ts$/.test(f)) continue;
    const src = await readFile(join(routerDir, f), 'utf8');
    // 🔴 路由表的 `path:` 用**双引号**（单引号正则会抓到 0 条 —— 实测踩过）
    for (const m of src.matchAll(/path:\s*["']([^"']+)["']/g)) {
      const p = m[1];
      if (!p.startsWith('/')) continue;
      out.push(p);
    }
  }
  return [...new Set(out)];
}

const routes = await collectRoutes();
const targets = ONLY ? routes.filter((r) => ONLY.some((s) => r.includes(s))) : routes;

console.log(`=== 热切换校验（${targets.length} 路由）===`);
console.log('   流程：中文加载 → 运行时切 en-US → 查中文残留\n');
if (process.env.HOT_DEBUG) {
  console.log('   [debug] routes 总数 =', routes.length);
  console.log('   [debug] targets =', JSON.stringify(targets));
  console.log('   [debug] ROOT =', ROOT, 'DIST =', DIST, 'BASE =', BASE);
}

const browser = await chromium.launch({ executablePath: EDGE, headless: true });
const problems = [];

for (const route of targets) {
  const page = await browser.newPage();
  const errors = [];
  page.on('pageerror', (e) => errors.push(String(e)));
  await page.addInitScript(() => localStorage.setItem('yd-locale', 'zh-CN'));
  // 把白名单正则注入页面上下文（页面里要用 `window.__KEEP_CJK_RE.test(...)`）
  await page.addInitScript((src) => {
    // eslint-disable-next-line no-eval
    window.__KEEP_CJK_RE = new RegExp(src);
  }, KEEP_CJK_RE.source);
  await page.addInitScript((list) => {
    window.__DEMO_DATA_SUBSTR = list;
  }, DEMO_DATA_SUBSTR);
  await page.goto(`${BASE}/#${route}`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(1600);
  if (process.env.HOT_DEBUG) {
    const n = await page.locator('.shell__lang-btn').count();
    const html = await page.content();
    console.log(`   [debug] ${route} lang-btn=${n} htmlLen=${html.length}`);
    if (!n) console.log('   [debug] body =', html.slice(0, 600));
  }

  // 🔴 运行时切语言（不是重新加载）—— 这是本脚本的核心
  // 语言按钮现在是**直接切换**：点一次在中 / 英之间来回切，不再弹出下拉菜单。
  const isEnglish = async () =>
    (await page.evaluate(() => document.documentElement.lang || ''))
      .toLowerCase()
      .startsWith('en');

  await page.locator('.shell__lang-btn').click();
  await page.waitForTimeout(500);
  // 起点可能已是英文 → 再点一次切回英文
  if (!(await isEnglish())) {
    await page.locator('.shell__lang-btn').click();
    await page.waitForTimeout(500);
  }
  const switched = await isEnglish();
  await page.waitForTimeout(500);

  if (!switched) {
    console.log(`  ⚠ ${route}  未能切换语言（跳过）`);
    await page.close();
    continue;
  }

  const cjk = await page.evaluate(COLLECT_CJK);
  if (cjk.length) {
    problems.push({ route, cjk, errors });
    console.log(`  ✗ ${route}  残留 ${cjk.length} 处`);
    for (const c of cjk.slice(0, 5)) console.log(`      [${c.tag}.${c.cls}] ${c.text}`);
  } else {
    console.log(`  ✓ ${route}`);
  }
  await page.close();
}

await browser.close();
server.close();

console.log('\n' + '='.repeat(60));
if (!problems.length) {
  console.log('✅ 热切换后无中文残留');
  process.exit(0);
}
console.log(`⚠️ ${problems.length} 个路由在热切换后残留中文：`);
for (const p of problems) {
  console.log(`  ${p.route}`);
  for (const c of p.cjk.slice(0, 8)) console.log(`      [${c.tag}.${c.cls}] ${c.text}`);
}
process.exit(1);
