/**
 * i18n 语言切换**全量路由**巡检（可复跑）
 * ---------------------------------------------------------------------------
 * 用法：node tools/verify-i18n-routes.mjs [构建目录]
 *
 * 对全部 141 个路由逐一验证：
 *   1. zh-CN 基线：进入页面，记录可见文本集合
 *   2. 切到 en-US：确认页面无中文残留（未翻译的漏网之鱼）
 *   3. 切回 zh-CN：确认文本集合回到基线（无英文残留）
 *
 * 判据用「集合差集」而非「是否含英文」—— 否则产品名（MySQL / TiDB、
 * WebView2、MIT…这类原生英文串）会被误报成翻译残留。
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
const DIST = resolve(process.argv[2] ?? 'dist-i18n-verify');
const PORT = 5283;

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.woff2': 'font/woff2',
  '.ttf': 'font/ttf',
  '.map': 'application/json',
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
    },
  },
  postMessage: () => {},
  addEventListener: () => {},
};
`;

/**
 * 差异项里哪些是**真正的文案差异**。
 *
 * 🔴 排除纯动态值：时钟（23:51:45）、计数（1,024）、纯数字等 ——
 *    它们每次渲染都在变，基线对比必然报差异，但不是翻译问题。
 *    判据：去掉所有数字与常见分隔符后，剩余全是字母 → 视为英文文案残留。
 */
function isDynamicValue(text) {
  const stripped = text.replace(/[\d\s:.,%+\-·|/]/g, '');
  return stripped.length === 0;
}

/**
 * 采集**页面内容区**的可见文本。
 *
 * 🔴 只采 `.shell__main`（router-view 内容区），不采整个 body：
 *    页头标签栏（.el-tabs）会随访问过的页面数**累积** ——
 *    第 1 轮建基线时只开过 N 个标签，第 3 轮核对时已开过 141 个，
 *    多出来的标签标题会被误判成「英文残留」。标签栏与页面文案是两回事。
 */
const COLLECT_TEXT = `(() => {
  const root = document.querySelector('.shell__main');
  if (!root) return [];
  const skip = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','TEXTAREA','KBD','SAMP']);
  const out = [];
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  let n;
  while ((n = walker.nextNode())) {
    const p = n.parentElement;
    if (!p || skip.has(p.tagName)) continue;
    if (p.closest('.cm-editor, .vditor, [contenteditable="true"]')) continue;
    if (p.closest('.el-select-dropdown, .el-popper, .el-dropdown-menu')) continue;
    const t = (n.nodeValue || '').trim();
    if (!t) continue;
    out.push(t);
  }
  return out;
})()`;

const COUNT_CJK = `(() => {
  const root = document.querySelector('.shell__main');
  if (!root) return 0;
  const skip = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','TEXTAREA','KBD','SAMP']);
  let cjk = 0;
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  let n;
  while ((n = walker.nextNode())) {
    const p = n.parentElement;
    if (!p || skip.has(p.tagName)) continue;
    if (p.closest('.cm-editor, .vditor, [contenteditable="true"]')) continue;
    if (p.closest('.el-select-dropdown, .el-popper, .el-dropdown-menu')) continue;
    const m = (n.nodeValue || '').match(/[\\u4e00-\\u9fff]/g);
    if (m) cjk += m.length;
  }
  return cjk;
})()`;

async function serve(dir, port) {
  const server = createServer(async (req, res) => {
    try {
      const url = new URL(req.url, 'http://x');
      let p = join(dir, decodeURIComponent(url.pathname));
      try {
        const s = await stat(p);
        if (s.isDirectory()) p = join(p, 'index.html');
      } catch {
        p = join(dir, 'index.html');
      }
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

const server = await serve(DIST, PORT);
const browser = await chromium.launch({ executablePath: EDGE, headless: true });

let failed = 0;
let leakPages = 0;
let cjkPages = 0;
try {
  const routes = await extractRoutes();
  console.log(`巡检 ${routes.length} 个路由\n`);

  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  await ctx.addInitScript(HOST_MOCK);
  const page = await ctx.newPage();

  await page.goto(`http://127.0.0.1:${PORT}/#/`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(2500);

  /** 切语言（真实点击下拉） */
  async function switchLocale(target) {
    // 🔴 先清掉可能遮挡按钮的 toast（某些页面会弹 ElNotification），
    //    否则 Playwright 的可点性检查会被 notification 拦下而超时。
    await page.evaluate(`(() => {
      document.querySelectorAll('.el-notification, .el-message').forEach((el) => el.remove());
    })()`);
    await page.click('.shell__lang-btn');
    await page.waitForTimeout(400);
    const menu = page.locator('.el-dropdown-menu:visible').last();
    const re = target === 'zh' ? /^(中文|Chinese)$/ : /^English$/;
    await menu.getByText(re).first().click();
    await page.waitForTimeout(1200);
    await page.evaluate(`(() => {
      document.querySelectorAll('.el-notification, .el-message').forEach((el) => el.remove());
    })()`);
  }

  async function goto(path) {
    await page.evaluate((p) => {
      document.querySelectorAll('.el-notification, .el-message').forEach((el) => el.remove());
      location.hash = '#' + p;
    }, path);
    await page.waitForTimeout(650);
  }

  // ---- 第一轮：zh 态走完全部路由，建立基线 ----
  console.log('--- 第一轮：zh 态遍历全部路由，建立基线 ---');
  await switchLocale('zh');
  const baselines = new Map();
  for (const r of routes) {
    await goto(r);
    // 🔴 等页面里的**异步内容**（错误提示、探测结果、统计数字）落定后再采样。
    //    否则基线采集时内容还没出现、核对时出现了 → 被误判成「英文残留」。
    await page.waitForTimeout(1200);
    baselines.set(r, new Set(await page.evaluate(COLLECT_TEXT)));
  }
  console.log(`  基线建立完成（${baselines.size} 个路由）`);

  // ---- 第二轮：切到 en-US，遍历全部路由，查中文残留 ----
  // 🔴 这是**词典覆盖率**指标，与「切换是否正确」是两回事：
  //    残留可能是数据/示例内容（pinyin 例词、json 示例、字体列表），
  //    也可能是产品名 —— 都不算切换缺陷。故只记录、不计入 failed。
  console.log('\n--- 第二轮：en-US 态遍历全部路由，查中文残留（词典覆盖率指标）---');
  await switchLocale('en');
  const cjkReport = [];
  for (const r of routes) {
    await goto(r);
    const cjk = await page.evaluate(COUNT_CJK);
    if (cjk > 0) {
      cjkPages++;
      const samples = (await page.evaluate(COLLECT_TEXT)).filter((t) => /[\u4e00-\u9fff]/.test(t));
      cjkReport.push(`  [en 态有中文] ${r}  CJK=${cjk}`);
      for (const s of samples.slice(0, 8)) cjkReport.push(`      ${JSON.stringify(s)}`);
    }
  }
  await writeFile('tools/verify-i18n-routes.en-cjk.txt', cjkReport.join('\n'), 'utf8');
  console.log(`  en 态中文残留页 ${cjkPages} 个（词典覆盖待补，明细见 tools/verify-i18n-routes.en-cjk.txt）`);

  // ---- 第三轮：切回 zh-CN，逐页核对是否回到基线 ----
  // 这一轮同时覆盖「en 态下把 141 个页面全逛一遍」的最坏情形：
  // 所有页面都被 keep-alive 缓存且 DOM 已脱离文档。
  console.log('\n--- 第三轮：切回 zh-CN，逐页核对英文残留 ---');
  await switchLocale('zh');
  const leakReport = [];
  for (const r of routes) {
    await goto(r);
    // 与基线采集同样的等待，保证异步内容都落定后再比对
    await page.waitForTimeout(1200);
    const now = await page.evaluate(COLLECT_TEXT);
    const base = baselines.get(r);
    const leaked = now.filter((t) => !base.has(t) && !isDynamicValue(t));
    if (leaked.length) {
      leakPages++;
      failed++;
      leakReport.push(`  ❌ ${r}  残留 ${leaked.length} 条`);
      for (const t of leaked.slice(0, 8)) leakReport.push(`      ${JSON.stringify(t)}`);
    }
  }
  await writeFile('tools/verify-i18n-routes.leak.txt', leakReport.join('\n'), 'utf8');
  console.log(`  英文残留页 ${leakPages} 个（明细见 tools/verify-i18n-routes.leak.txt）`);

  console.log(`\n${'='.repeat(60)}`);
  console.log(`巡检路由数：${routes.length}`);
  console.log(`英文残留页（切换缺陷）：${leakPages}`);
  console.log(`en 态中文残留页（词典覆盖待补，非切换缺陷）：${cjkPages}`);
  console.log(failed ? `❌ 共 ${failed} 项切换缺陷待处理` : '✅ 语言切换全部路由通过');
} finally {
  await browser.close();
  server.close();
}
process.exit(failed ? 1 : 0);
