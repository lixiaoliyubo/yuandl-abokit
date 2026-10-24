/**
 * en-US 态中文残留**全量**巡检（可复跑）
 * ---------------------------------------------------------------------------
 * 用法：node tools/verify-i18n-en-coverage.mjs [构建目录]
 *
 * 与 verify-i18n-routes.mjs 互补：
 *   · verify-i18n-routes.mjs → 查「切回中文是否还原」（切换正确性）
 *   · 本脚本 → 查「切到英文是否还有中文」（翻译覆盖率）
 *
 * 判据：遍历全部路由，采集 en-US 态下**每一个**含中文的文本节点，
 * 排除「刻意保留中文」的内容（产品名 / 乱码演示 / 多音字例词…）。
 * 剩下的就是**该翻没翻**的漏译。
 */
const { createRequire } = await import('node:module');
const require = createRequire(import.meta.url);
const { chromium } = require(
  'C:/Users/Administrator/.workbuddy/binaries/node/workspace/node_modules/playwright-core/index.js'
);
import { createServer } from 'node:http';
import { readFile, stat, writeFile } from 'node:fs/promises';
import { extname, join, resolve } from 'node:path';

const EDGE = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const DIST = resolve(process.argv[2] ?? 'dist');
const PORT = 5291;

const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8', '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml', '.png': 'image/png', '.woff2': 'font/woff2',
  '.ttf': 'font/ttf', '.map': 'application/json',
};

const HOST_MOCK = `
window.chrome = window.chrome || {};
window.chrome.webview = {
  hostObjects: {
    shell: {
      Ping: async (m) => JSON.stringify({ ok: true, data: { echo: m, reply: 'pong: ' + m, serverTime: new Date().toISOString() } }),
      GetHostInfo: async () => JSON.stringify({ ok: true, data: {
        appName: '源动力开发者工具箱', version: '1.0.0', machineName: 'MOCK-PC',
        osVersion: 'Windows 11', dotnetVersion: '8.0.0', userDataFolder: 'C:/mock',
        webView2Version: '120.0', isElevated: false, isDesigner: false, isDebug: false
      } }),
      GetNavigation: async () => JSON.stringify({ ok: true, data: { groups: [
        { title: '常用', icon: 'E80F', items: [{ title: '概览', route: '/', icon: 'E80F' }] }
      ] } }),
    },
    native: {
      GetAppSettings: async () => JSON.stringify({ ok: true, data: { sections: { App: { restoreLastRoute: false } } } }),
      HomeCards: async () => JSON.stringify({ ok: true, data: { db: 'mock', hotkeys: 'mock', cards: [] } }),
      HomePageState: async () => JSON.stringify({ ok: true, data: { known: false, route: '/', title: '', name: null } }),
      HomeToggleFavorite: async () => JSON.stringify({ ok: true, data: { favorited: false } }),
      // 宿主真实存在这两个方法，mock 必须补上 —— 否则页面会显示
      // 「宿主域 'native' 上不存在方法」的中文报错，被误判成漏翻译
      FFConverterProbe: async () => JSON.stringify({ ok: true, data: { available: true, version: '6.0' } }),
      FFConverterFormats: async () => JSON.stringify({ ok: true, data: { formats: [
        'MP4','AVI','MKV','MOV','WMV','FLV','WEBM','MPEG','M4V','TS','3GP','F4V','RMVB',
        'MP3','WAV','M4A','AAC','FLAC','OGG','WMA','ALAC','AIFF','PCM','AC3','DSD',
      ] } }),
      PortManagerListPorts: async () => JSON.stringify({ ok: true, data: [] }),
    },
  },
  postMessage: () => {},
  addEventListener: () => {},
};
`;

/**
 * 刻意保留中文的内容（不算漏译）：
 *   · 译文本身含中文的词典条目 —— 乱码演示「浣犲ソ」、多音字例词「重庆/银行/长大」
 *   · 产品名 / 品牌名 —— 源动力、微软雅黑
 *   · 数据库 / 中间件产品名 —— MySQL / TiDB、PostgreSQL
 * 🔴 放在模板**外**定义再注入：模板里的正则会被 JS 字符串转义吃掉转义符。
 */
const KEEP_CJK_RE = /浣犲ソ|重庆|锛|銆|浣|源动力|微软雅黑|MySQL|TiDB|SQL Server|PostgreSQL|SQLite|内存|軟體|記憶體|鼠标|软件/;

/**
 * 「被展示的数据」所在的选择器 —— 这些容器里是**工具要处理的内容本身**，
 * 不是 UI 文案，翻译了反而破坏功能：
 *   · `.cell--char` —— 字符码表里被查询的字符（用户在查「世」字的码位）
 *   · `.row-value` —— 花样字的转换结果（整行文本就是输入内容）
 */
const DATA_SELECTORS = ['.cell--char', '.row-value'];

/** 采集所有含中文的文本节点（含 DOM 路径，便于定位源码） */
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
    // 🔴 组合符（U+0300–U+036F 等）会插在字符之间，把「源动力」拆成
    //    「源 + 组合符 + 动 + …」→ 子串匹配失效。故先剥掉组合符再判断。
    const bare = t.replace(/[\u0300-\u036f\ufe00-\ufe0f]/g, '');
    if (window.__KEEP_CJK_RE.test(bare)) continue;
    // 被展示的数据本身（字符码表 / 转换结果）—— 翻译会破坏工具功能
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
      const url = new URL(req.url, 'http://x');
      let p = join(dir, decodeURIComponent(url.pathname));
      try {
        const s = await stat(p);
        if (s.isDirectory()) p = join(p, 'index.html');
      } catch { p = join(dir, 'index.html'); }
      res.writeHead(200, { 'Content-Type': MIME[extname(p)] ?? 'application/octet-stream' });
      res.end(await readFile(p));
    } catch (e) {
      res.writeHead(404).end(String(e));
    }
  });
  await new Promise((r) => server.listen(port, '127.0.0.1', r));
  return server;
}

/** 从路由表提取全部路径 */
async function extractRoutes() {
  const src = await readFile(resolve('src/router/index.ts'), 'utf8');
  return [...src.matchAll(/path:\s*'([^']+)'/g)].map((m) => m[1]);
}

const routes = await extractRoutes();
const server = await serve(DIST, PORT);
const browser = await chromium.launch({ executablePath: EDGE, headless: true });

const report = [];
const unique = new Map();
let totalNodes = 0;

try {
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  await ctx.addInitScript(HOST_MOCK);
  await ctx.addInitScript(`window.__KEEP_CJK_RE = new RegExp(${JSON.stringify(KEEP_CJK_RE.source)});`);
  const page = await ctx.newPage();

  await page.goto(`http://127.0.0.1:${PORT}/#/`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(2500);

  // 切到 en-US
  await page.click('.shell__lang-btn');
  await page.waitForTimeout(400);
  await page.locator('.el-dropdown-menu:visible').last().getByText(/^English$/).first().click();
  await page.waitForTimeout(1500);

  for (const r of routes) {
    await page.evaluate((p) => {
      document.querySelectorAll('.el-notification, .el-message').forEach((el) => el.remove());
      location.hash = '#' + p;
    }, r);
    await page.waitForTimeout(1400);
    const items = await page.evaluate(COLLECT_CJK);
    if (!items.length) continue;
    report.push(`\n### ${r}  （${items.length} 处）`);
    for (const it of items) {
      totalNodes++;
      if (!unique.has(it.text)) unique.set(it.text, { route: r, path: it.path, count: 0 });
      unique.get(it.text).count++;
      report.push(`  ${JSON.stringify(it.text)}`);
      report.push(`      ${it.path}`);
    }
  }

  console.log(`\n${'='.repeat(60)}`);
  console.log(`巡检路由数：${routes.length}`);
  console.log(`en 态中文残留：${totalNodes} 处 / ${unique.size} 个唯一串`);

  await writeFile('tools/verify-i18n-en-coverage.txt', report.join('\n'), 'utf8');
  const uniq = [...unique.entries()]
    .sort((a, b) => b[1].count - a[1].count)
    .map(([t, v]) => `${v.count}×  ${JSON.stringify(t)}\n      [${v.route}] ${v.path}`);
  await writeFile('tools/verify-i18n-en-coverage.unique.txt', uniq.join('\n'), 'utf8');
  console.log('明细已写入 tools/verify-i18n-en-coverage.txt');
  console.log(totalNodes === 0 ? '✅ 英文模式无中文残留' : '⚠️ 仍有中文残留，见明细');
} finally {
  await browser.close();
  server.close();
}
