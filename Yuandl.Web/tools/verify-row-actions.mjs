/**
 * 定向验证「表格操作列」下拉按钮（`RowActionMenu`）的文案。
 *
 * 🔴 为什么需要这个脚本
 *
 * `RowActionMenu` 组件早期把中文「操作」写死当默认值，靠**每个调用方**
 * 显式传 `label` 来避免英文态残留 —— 实测 4 个页面漏传。
 * 组件改成内部 i18n 兜底后，需要一个能覆盖**所有调用页面**的验证。
 *
 * 🔴 难点：这些页面都要宿主数据才有行，无宿主时**根本渲染不出按钮**。
 *    所以本脚本走**两条腿**：
 *      1. 页面实测 —— 有按钮就查有没有中文；
 *      2. **产物静态核查** —— 在构建产物里确认「操作」不再是硬编码字面量
 *         （而是走 i18n 词条）。这一条才是真正能抓到「默认值写死中文」的地方。
 *
 * 用法：node tools/verify-row-actions.mjs
 */
const { createRequire } = await import('node:module');
const require = createRequire(import.meta.url);
const { chromium } = require(
  'C:/Users/Administrator/.workbuddy/binaries/node/workspace/node_modules/playwright-core/index.js'
);
import { createServer } from 'node:http';
import { readFile, stat, readdir } from 'node:fs/promises';
import { extname, join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const EDGE = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const DIST = resolve(ROOT, 'dist');
const PORT = 5295;
const BASE = `http://127.0.0.1:${PORT}`;

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.woff2': 'font/woff2',
};

const server = createServer(async (req, res) => {
  try {
    const url = new URL(req.url ?? '/', BASE);
    let p = join(DIST, decodeURIComponent(url.pathname));
    try {
      if ((await stat(p)).isDirectory()) p = join(p, 'index.html');
    } catch {
      p = join(DIST, 'index.html');
    }
    const body = await readFile(p);
    res.writeHead(200, { 'Content-Type': MIME[extname(p)] ?? 'application/octet-stream' });
    res.end(body);
  } catch {
    res.writeHead(404).end('not found');
  }
});
await new Promise((r) => server.listen(PORT, '127.0.0.1', r));

/** 所有用了 `RowActionMenu` 的页面路由 */
const ROUTES = [
  { route: '/debugging/port-manager', name: 'PortManager' },
  { route: '/debugging/port-proxy', name: 'PortProxy' },
  { route: '/management/registry-scan', name: 'RegistryScan' },
  { route: '/management/remote-desktop', name: 'RemoteDesktop' },
  { route: '/management/win-startup', name: 'WinStartup' },
  { route: '/mediaing/music', name: 'Music' },
];

const browser = await chromium.launch({ executablePath: EDGE, headless: true });
const problems = [];

console.log(`=== 操作列按钮文案校验（${ROUTES.length} 页面）===\n`);

// ---------------------------------------------------------------------------
// 腿 1：页面实测（页面有数据时才有操作按钮）
// ---------------------------------------------------------------------------
for (const { route, name } of ROUTES) {
  const page = await browser.newPage();
  await page.addInitScript(() => localStorage.setItem('yd-locale', 'en-US'));
  await page.goto(`${BASE}/#${route}`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(1600);

  const buttons = await page.evaluate(() => {
    const out = [];
    for (const dd of document.querySelectorAll('.el-dropdown')) {
      const trigger = dd.querySelector('.el-button');
      if (trigger) out.push((trigger.textContent || '').trim());
    }
    return out;
  });

  const zh = buttons.filter((b) => /[\u4e00-\u9fff]/.test(b));
  if (zh.length) {
    problems.push({ where: name, detail: `页面按钮 ${JSON.stringify(zh.slice(0, 5))}` });
    console.log(`  ✗ ${name}  ${zh.length} 个中文按钮: ${JSON.stringify(zh.slice(0, 5))}`);
  } else {
    console.log(`  ✓ ${name}  (${buttons.length} 个下拉按钮，无中文)`);
  }
  await page.close();
}

// ---------------------------------------------------------------------------
// 腿 2：产物静态核查 —— 「操作」不能是硬编码字面量
//
// 🔴 不能只查「含 rowActions 的 chunk」—— terser 会把 key 拆散，
//    组件 chunk（RowActionMenu-*.js）里根本找不到 `rowActions` 字符串。
//    正确做法：扫**所有** chunk，找「?? '操作'」这种**兜底表达式**。
//    词条 chunk 里的「操作」是 zh 段的值（形如 `rowActions:"操作"`），
//    不带 `??` / `||` 前缀，可以据此区分。
// ---------------------------------------------------------------------------
console.log('\n--- 组件默认兜底（产物静态核查）---');
const assets = join(DIST, 'assets');
let scanned = 0;
const bad = [];
// 🔴 terser 会把字符串统一转成**反引号**（模板字符串）—— 正则要三种引号都覆盖
const FALLBACK_RE = /(?:\?\?|\|\|)\s*(["'`])操作\1/;
for (const f of await readdir(assets)) {
  if (!f.endsWith('.js')) continue;
  scanned++;
  const src = await readFile(join(assets, f), 'utf8');
  if (FALLBACK_RE.test(src)) bad.push(f);
}
if (scanned === 0) {
  problems.push({ where: '产物', detail: '未找到任何 JS chunk' });
  console.log('  ⚠ 未找到任何 JS chunk');
} else if (bad.length) {
  problems.push({ where: '产物', detail: `硬编码中文兜底: ${bad.join(', ')}` });
  console.log(`  ✗ 产物中仍有硬编码「操作」兜底: ${bad.join(', ')}`);
} else {
  console.log(`  ✓ 扫描 ${scanned} 个 chunk，无「?? '操作'」式硬编码兜底`);
}

await browser.close();
server.close();

console.log('\n' + '='.repeat(60));
if (!problems.length) {
  console.log('✅ 所有操作列按钮在英文模式下均为英文');
  process.exit(0);
}
console.log(`⚠️ ${problems.length} 处问题`);
for (const p of problems) console.log(`  ${p.where}: ${p.detail}`);
process.exit(1);
