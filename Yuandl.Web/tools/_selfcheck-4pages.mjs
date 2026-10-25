/**
 * 自查脚本：只针对本次迁移的 4 个页面
 *  · 切到 en-US 后逐页截图 + 抓「未翻译的键名」（pages.xxx）与中文残留
 *  · 顺带检查英文态布局：横向溢出（scrollWidth > clientWidth）
 */
const { createRequire } = await import('node:module');
const require = createRequire(import.meta.url);
const { chromium } = require(
  'C:/Users/Administrator/.workbuddy/binaries/node/workspace/node_modules/playwright-core/index.js'
);
import { createServer } from 'node:http';
import { readFile, stat } from 'node:fs/promises';
import { extname, join, resolve } from 'node:path';

const EDGE = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const DIST = resolve('dist-mig');
const PORT = 5399;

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
      Ping: async (m) => JSON.stringify({ ok: true, data: { echo: m, reply: 'pong', serverTime: new Date().toISOString() } }),
      GetHostInfo: async () => JSON.stringify({ ok: true, data: {
        appName: 'Mock', version: '1.0.0', machineName: 'MOCK-PC', osVersion: 'Windows 11',
        dotnetVersion: '8.0.0', userDataFolder: 'C:/mock', webView2Version: '120.0',
        isElevated: false, isDesigner: false, isDebug: false } }),
      GetNavigation: async () => JSON.stringify({ ok: true, data: { groups: [
        { title: 'Nav', icon: 'E80F', items: [{ title: 'Home', route: '/', icon: 'E80F' }] }
      ] } }),
    },
    native: {
      GetAppSettings: async () => JSON.stringify({ ok: true, data: { sections: { App: { restoreLastRoute: false } } } }),
      HomeCards: async () => JSON.stringify({ ok: true, data: { db: 'mock', hotkeys: 'mock', cards: [] } }),
      HomePageState: async () => JSON.stringify({ ok: true, data: { known: false, route: '/', title: '', name: null } }),
      HomeToggleFavorite: async () => JSON.stringify({ ok: true, data: { favorited: false } }),
    },
  },
  postMessage: () => {},
  addEventListener: () => {},
};
`;

const ROUTES = [
  { path: '/debugging/mock-server', name: 'mockServer', file: 'mockServer' },
  { path: '/string/text-diff', name: 'textDiff', file: 'textDiff' },
  { path: '/string/text-replace', name: 'textReplace', file: 'textReplace' },
  { path: '/dataformat/js', name: 'jsFormat', file: 'jsFormat' },
];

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
    } catch (e) { res.writeHead(404).end(String(e)); }
  });
  await new Promise((r) => server.listen(port, '127.0.0.1', r));
  return server;
}

const COLLECT = `(() => {
  const root = document.querySelector('.shell__main');
  if (!root) return { cjk: [], keys: [], overflow: [] };
  const skip = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','TEXTAREA','KBD','SAMP']);
  const cjk = [], keys = [];
  const w = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  let n;
  while ((n = w.nextNode())) {
    const p = n.parentElement;
    if (!p || skip.has(p.tagName)) continue;
    if (p.closest('.cm-editor, .vditor, [contenteditable="true"]')) continue;
    const t = (n.nodeValue || '').trim();
    if (!t) continue;
    if (/[\\u4e00-\\u9fff]/.test(t)) cjk.push(t);
    if (/\\bpages\\.[A-Za-z]/.test(t)) keys.push(t);
  }
  // 横向溢出检测：滚动宽度超过可视宽度的元素
  const overflow = [];
  for (const el of root.querySelectorAll('*')) {
    if (el.scrollWidth - el.clientWidth > 4 && el.clientWidth > 0) {
      const cs = getComputedStyle(el);
      if (cs.overflowX === 'visible' && cs.overflow === 'visible') {
        overflow.push(el.tagName + '.' + (typeof el.className === 'string' ? el.className.split(/\\s+/).slice(0,2).join('.') : '') + ' sw=' + el.scrollWidth + ' cw=' + el.clientWidth);
      }
    }
  }
  return { cjk: [...new Set(cjk)], keys: [...new Set(keys)], overflow: overflow.slice(0, 12) };
})()`;

const server = await serve(DIST, PORT);
const browser = await chromium.launch({ executablePath: EDGE, headless: true });
let problems = 0;
try {
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  await ctx.addInitScript(HOST_MOCK);
  const page = await ctx.newPage();
  page.on('pageerror', (e) => { console.log('  ⚠️ 页面异常:', e.message); problems++; });

  await page.goto(`http://127.0.0.1:${PORT}/#/`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(2500);
  await page.click('.shell__lang-btn');
  await page.waitForTimeout(400);
  await page.locator('.el-dropdown-menu:visible').last().getByText(/^English$/).first().click();
  await page.waitForTimeout(1500);

  for (const r of ROUTES) {
    await page.evaluate((p) => { location.hash = '#' + p; }, r.path);
    await page.waitForTimeout(1600);
    const res = await page.evaluate(COLLECT);
    console.log(`\n### ${r.path}  (${r.name})`);
    console.log(`  中文残留: ${res.cjk.length ? JSON.stringify(res.cjk) : '无'}`);
    console.log(`  未翻译键名: ${res.keys.length ? JSON.stringify(res.keys) : '无'}`);
    console.log(`  横向溢出: ${res.overflow.length ? JSON.stringify(res.overflow) : '无'}`);
    if (res.cjk.length || res.keys.length) problems++;
    await page.screenshot({ path: `tools/_shot-${r.file}-en.png`, fullPage: false });
  }
} finally {
  await browser.close();
  server.close();
}
console.log(problems ? `\n⚠️ ${problems} 处待查` : '\n✅ 4 个页面 en-US 态无中文残留 / 无未翻译键名');
process.exit(problems ? 1 : 0);
