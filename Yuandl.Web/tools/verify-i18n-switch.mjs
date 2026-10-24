/**
 * i18n 语言切换回归验证（可复跑）
 * ---------------------------------------------------------------------------
 * 用法：node tools/verify-i18n-switch.mjs [构建目录]
 *
 * 验证目标（真实点击语言下拉，不走 localStorage 直改）：
 *   A. 同页往返：zh → en → zh，当前页文本集合应回到初始状态
 *   B. 跨页往返：zh → en → 切走页面 → 切回 zh → 再切回该页面，
 *      文本集合应回到初始状态（keep-alive 缓存页是重点）
 *
 * 判定「残留英文」的方式：**同页前后文本集合做 diff**，
 * 新增的文本项 = 切回中文后仍显示英文的内容。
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
const DIST = resolve(process.argv[2] ?? 'dist-i18n-verify');
const PORT = 5277;

/** 受测路由：覆盖工具页 + 有 keep-alive 缓存的场景 */
const ROUTES = [
  { path: '/', name: '概览' },
  { path: '/encoding/base64', name: 'Base64' },
  { path: '/management/junk-cleaner', name: '垃圾清理' },
  { path: '/debugging/port-scan', name: '端口扫描' },
  { path: '/settings', name: '设置' },
];

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.woff2': 'font/woff2',
  '.ttf': 'font/ttf',
  '.map': 'application/json',
};

/** 宿主桥接 mock —— 只提供外壳启动必需的少数方法 */
const HOST_MOCK = `
window.chrome = window.chrome || {};
window.chrome.webview = {
  hostObjects: {
    shell: {
      Ping: async (msg) => JSON.stringify({ ok: true, data: { echo: msg, reply: 'pong: ' + msg, serverTime: new Date().toISOString() } }),
      GetHostInfo: async () => JSON.stringify({ ok: true, data: {
        appName: '源动力开发者工具箱', version: '1.0.0', machineName: 'MOCK-PC',
        osVersion: 'Windows 11', dotnetVersion: '8.0.0', userDataFolder: 'C:/mock',
        webView2Version: '120.0', isElevated: false, isDesigner: false, isDebug: false
      } }),
      GetNavigation: async () => JSON.stringify({ ok: true, data: { groups: [
        { title: '编码', icon: 'E943', items: [
          { title: 'Base64 加密/解密', route: '/encoding/base64', icon: 'E943' }
        ] },
        { title: '常用', icon: 'E80F', items: [
          { title: '概览', route: '/', icon: 'E80F' },
          { title: '垃圾清理', route: '/utility/junk-cleaner', icon: 'E8BD' },
          { title: '端口扫描', route: '/network/port-scan', icon: 'E9A5' },
          { title: '设置', route: '/settings', icon: 'E713' }
        ] }
      ] } }),
    },
    native: {
      GetAppSettings: async () => JSON.stringify({ ok: true, data: { sections: { App: { restoreLastRoute: false } } } }),
      HomeCards: async () => JSON.stringify({ ok: true, data: { db: 'mock', hotkeys: 'mock', cards: [] } }),
      HomePageState: async () => JSON.stringify({ ok: true, data: { known: false, route: '/', title: '', name: null } }),
      HomeToggleFavorite: async () => JSON.stringify({ ok: true, data: { favorited: false } }),
      // ffmpeg / 端口管理：宿主真实存在这两个方法，mock 必须补上，
      // 否则页面会显示「宿主域 'native' 上不存在方法」的中文报错（误判为漏翻译）
      FFConverterProbe: async () => JSON.stringify({ ok: true, data: { available: true, version: '6.0' } }),
      PortManagerListPorts: async () => JSON.stringify({ ok: true, data: [] }),
    },
  },
  postMessage: () => {},
  addEventListener: () => {},
};
`;

/**
 * 采集可见文本。
 * 🔴 排除 el-select / el-dropdown 的**弹出层**（teleport 到 body）：
 *    里面是产品名等原生中英混合串（MySQL / TiDB、SQLite（本地文件）…），
 *    不是 UI 文案，计入会污染「翻译残留」判据。
 */
const COLLECT_TEXT = `(() => {
  const skip = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','TEXTAREA','KBD','SAMP']);
  const out = [];
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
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

/** 统计中文残留（同上，排除弹出层） */
const COUNT_CJK = `(() => {
  const skip = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','TEXTAREA','KBD','SAMP']);
  let cjk = 0;
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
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
      const body = await readFile(p);
      res.writeHead(200, { 'Content-Type': MIME[extname(p)] ?? 'application/octet-stream' });
      res.end(body);
    } catch (e) {
      res.writeHead(404).end(String(e));
    }
  });
  await new Promise((r) => server.listen(port, '127.0.0.1', r));
  return server;
}

const server = await serve(DIST, PORT);
const browser = await chromium.launch({ executablePath: EDGE, headless: true });

/** 切到指定语言（真实点击下拉） */
async function switchLocale(page, target) {
  await page.click('.shell__lang-btn');
  await page.waitForTimeout(450);
  const menu = page.locator('.el-dropdown-menu:visible').last();
  const re = target === 'zh' ? /^(中文|Chinese)$/ : /^English$/;
  await menu.getByText(re).first().click();
  await page.waitForTimeout(1400);
}

let failed = 0;
try {
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  await ctx.addInitScript(HOST_MOCK);
  const page = await ctx.newPage();
  page.on('pageerror', (e) => console.log('  [pageerror]', e.message));

  await page.goto(`http://127.0.0.1:${PORT}/#/`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(2500);

  // ==========================================================
  // 场景 A：同页往返
  // ==========================================================
  console.log('=== 场景 A：同页 zh → en → zh ===');
  await switchLocale(page, 'en');
  const cjkEn = await page.evaluate(COUNT_CJK);
  console.log(`  切到 en-US 后 CJK 残留 = ${cjkEn}`);
  await switchLocale(page, 'zh');
  const cjkBackA = await page.evaluate(COUNT_CJK);
  console.log(`  切回 zh-CN 后 CJK = ${cjkBackA}`);

  // ==========================================================
  // 场景 B：跨页往返（keep-alive 缓存页）
  // ==========================================================
  console.log('\n=== 场景 B：跨页 zh → en → 切走 → 切回 zh → 切回原页 ===');

  for (const r of ROUTES) {
    // 回到 zh 态、停在目标路由，记录「切换前」的中文文本集合
    await switchLocale(page, 'zh');
    await page.evaluate((p) => { location.hash = '#' + p; }, r.path);
    await page.waitForTimeout(1300);
    const zhBefore = await page.evaluate(COLLECT_TEXT);

    // 切到 en-US
    await switchLocale(page, 'en');
    const cjkEn = await page.evaluate(COUNT_CJK);

    // 切走页面（触发 keep-alive 缓存 / 组件卸载）
    await page.evaluate(() => { location.hash = '#/settings'; });
    await page.waitForTimeout(900);

    // 切回中文
    await switchLocale(page, 'zh');

    // 切回原路由
    await page.evaluate((p) => { location.hash = '#' + p; }, r.path);
    await page.waitForTimeout(1300);
    const zhAfter = await page.evaluate(COLLECT_TEXT);

    // 精确判据：**zh 态切换前 vs 切换后**做差集。
    // 新增项 = 切换后多出来的文本 = 切回中文后仍显示的英文（翻译残留）。
    // 「MySQL / TiDB」这类原生英文串前后都在，不会被算作残留。
    const beforeSet = new Set(zhBefore);
    const leaked = zhAfter.filter((t) => !beforeSet.has(t));
    const cjk = await page.evaluate(COUNT_CJK);
    console.log(
      `\n  [${r.name} ${r.path}] en态CJK=${cjkEn} → zh态CJK=${cjk}，zh 片段 ${zhBefore.length} → ${zhAfter.length}`,
    );
    if (leaked.length) {
      failed++;
      console.log(`    ❌ 翻译残留 ${leaked.length} 条：`);
      for (const t of leaked.slice(0, 12)) console.log('       + ' + JSON.stringify(t));
    } else {
      console.log('    ✅ 无翻译残留');
    }
  }

  // ==========================================================
  // 场景 C：同页内往返（不切走页面）
  // ==========================================================
  console.log('\n=== 场景 C：同页 zh → en → zh（不切走页面） ===');
  await switchLocale(page, 'zh');
  await page.evaluate(() => { location.hash = '#/encoding/base64'; });
  await page.waitForTimeout(1400);
  const zhBeforeC = await page.evaluate(COLLECT_TEXT);
  await switchLocale(page, 'en');
  await switchLocale(page, 'zh');
  await page.waitForTimeout(800);
  const zhAfterC = await page.evaluate(COLLECT_TEXT);
  const beforeSetC = new Set(zhBeforeC);
  const leakedC = zhAfterC.filter((t) => !beforeSetC.has(t));
  console.log(`  同页往返：初始 ${zhBeforeC.length} → 切回后 ${zhAfterC.length} 片段`);
  if (leakedC.length) {
    failed++;
    console.log(`    ❌ 翻译残留 ${leakedC.length} 条：`);
    for (const t of leakedC.slice(0, 15)) console.log('       + ' + JSON.stringify(t));
  } else {
    console.log('    ✅ 无翻译残留');
  }

  // ==========================================================
  // 场景 D：en 态下连续浏览多页，再切回中文 —— 全量核对所有缓存页
  // （用户描述的「一直不是这里漏了就是哪里漏了」的最坏情形）
  // ==========================================================
  console.log('\n=== 场景 D：en 态连续浏览 5 页 → 切回 zh → 逐页核对 ===');
  await switchLocale(page, 'zh');
  // 先在 zh 态把 5 页全部走一遍，缓存各页的「应有文本」
  const baseline = new Map();
  for (const r of ROUTES) {
    await page.evaluate((p) => { location.hash = '#' + p; }, r.path);
    await page.waitForTimeout(1200);
    baseline.set(r.path, new Set(await page.evaluate(COLLECT_TEXT)));
  }

  // 切到 en，逐页浏览（每页都被翻译成英文并被 keep-alive 缓存）
  await switchLocale(page, 'en');
  for (const r of ROUTES) {
    await page.evaluate((p) => { location.hash = '#' + p; }, r.path);
    await page.waitForTimeout(1200);
  }
  const cjkInEn = await page.evaluate(COUNT_CJK);
  console.log(`  en 态浏览完 5 页，当前页 CJK 残留 = ${cjkInEn}`);

  // 切回中文，再逐页核对
  await switchLocale(page, 'zh');
  for (const r of ROUTES) {
    await page.evaluate((p) => { location.hash = '#' + p; }, r.path);
    await page.waitForTimeout(1200);
    const now = await page.evaluate(COLLECT_TEXT);
    const base = baseline.get(r.path);
    const leaked = now.filter((t) => !base.has(t));
    const lost = [...base].filter((t) => !now.includes(t));
    if (leaked.length) {
      failed++;
      console.log(`    ❌ [${r.name}] 翻译残留 ${leaked.length} 条：`);
      for (const t of leaked.slice(0, 10)) console.log('       + ' + JSON.stringify(t));
    } else if (lost.length) {
      failed++;
      console.log(`    ❌ [${r.name}] 原文丢失 ${lost.length} 条：`);
      for (const t of lost.slice(0, 10)) console.log('       - ' + JSON.stringify(t));
    } else {
      console.log(`    ✅ [${r.name}] 与基线完全一致`);
    }
  }

  await page.screenshot({ path: 'tools/verify-i18n-switch.png', fullPage: false });
  console.log(failed ? `\n❌ 验证未通过（${failed} 项）` : '\n✅ 验证通过');
} finally {
  await browser.close();
  server.close();
}
process.exit(failed ? 1 : 0);
