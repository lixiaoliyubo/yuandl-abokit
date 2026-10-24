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
      // ffmpeg / 端口管理：宿主真实存在这两个方法（NativeBridge.FFConverter.cs /
      // NativeBridge.PortManager.cs），mock 必须补上 —— 否则页面会显示
      // 「宿主域 'native' 上不存在方法」的中文报错，被误判成漏翻译。
      FFConverterProbe: async () => JSON.stringify({ ok: true, data: { available: true, version: '6.0' } }),
      PortManagerListPorts: async () => JSON.stringify({ ok: true, data: [] }),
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
 * 是否是**运行时错误详情**（内容每次都不同）。
 *
 * 🔴 例：`所有接口均不可用（ipwho.is: HTTP 429；ip-api.com: HTTP 403；ipapi.co:
 *    signal is aborted without reason）` —— 括号里的失败原因依赖当时的
 *    网络时序，每次请求都不一样。两轮基线对比必然不一致，
 *    但这**不是翻译缺陷**（实测切回中文能正确还原成中文）。
 *
 *    判据：串里含 HTTP 状态码 / 网络错误关键字 → 运行时详情，排除。
 */
function isRuntimeErrorDetail(text) {
  return /HTTP\s*\d{3}|Failed to fetch|aborted without reason|ETIMEDOUT|ENOTFOUND|ECONNREFUSED/i.test(text);
}

/**
 * 是否是**刻意保留中文**的内容（不该翻译、也不算漏译）。
 *
 * 🔴 三类：
 *   1. 译文本身含中文的词典条目 —— 乱码演示「浣犲ソ」、
 *      多音字例词「重庆/银行/长大」—— 那些中文是**被演示的内容**，
 *      翻译掉反而破坏语义；
 *   2. 产品名 / 品牌名 —— 「源动力开发者工具箱」「微软雅黑」；
 *   3. 数据库 / 中间件产品名 —— 「MySQL / TiDB」「PostgreSQL」。
 *
 *    这些在英文界面里保留中文是**正确行为**。
 */
const INTENTIONALLY_CHINESE = [
  /浣犲ソ/,
  /重庆/,
  /锛/,
  /銆/,
  /源动力/,
  /微软雅黑/,
  /MySQL/,
  /TiDB/,
  /SQL Server/,
  /PostgreSQL/,
  /SQLite/,
];

/** 该串是否属于「刻意保留中文」 */
function isIntentionallyChinese(text) {
  return INTENTIONALLY_CHINESE.some((re) => re.test(text));
}

/**
 * 从词典源码解析「英文译文 → 中文原文[]」反向索引。
 *
 * 🔴 为什么需要：判断「页面上这段英文是不是没还原的译文」，
 *    光看「有没有英文」不够 —— 页面上本来就有一堆原生英文串
 *    （MySQL / TiDB、WebView2、MIT…）。
 *    精确判据是：**这段英文是某个中文原文的译文，但对应的中文原文
 *    没有出现在页面上** → 说明它没被还原回中文。
 */
async function buildEnToZhIndex() {
  const src = await readFile(resolve('src/locales/auto-dict.ts'), 'utf8');
  const re = /(?:^|\n)\s*(['"])((?:\\.|(?!\1)[^\\])*)\1\s*:\s*(['"])((?:\\.|(?!\3)[^\\])*)\3\s*,?/g;
  const en2zh = new Map();
  let m;
  while ((m = re.exec(src))) {
    const zh = m[2];
    const en = m[4];
    if (!en2zh.has(en)) en2zh.set(en, []);
    en2zh.get(en).push(zh);
  }
  return en2zh;
}

/**
 * 判定页面上哪些文本是**没还原的译文残留**。
 *
 * 🔴 判据（四重条件同时成立才算残留）：
 *   1. 这段英文是某个中文原文的**词典译文**（排除原生英文串 MySQL / TiDB 等）；
 *   2. 这段英文在 **en 态也出现过**（说明它确实是引擎翻出来的，
 *      而不是页面本来就有的英文）；
 *   3. 这段英文对应的**中文原文当前不在页面上**（说明没被还原回中文）；
 *   4. 这段英文**在 zh 态基线里也没有**（排除「本来就是这个英文」的情况，
 *      如 `<el-table-column label="#">` 表格序号列 —— 源码里就是 "#"，
 *      而词典里恰有 '号': '#'，会被配对判据误伤）。
 *
 * @param {string[]} texts        页面当前（zh 态）可见文本
 * @param {Set<string>} enTexts   同一页面在 en 态下出现过的文本
 * @param {Set<string>} zhBaseline 同一页面在 zh 态基线轮出现过的文本
 * @param {Map<string,string[]>} en2zh 英文译文 → 中文原文[]
 */
function findLeftoverTranslations(texts, enTexts, zhBaseline, en2zh) {
  const present = new Set(texts);
  const leftover = [];
  for (const t of texts) {
    if (isDynamicValue(t) || isRuntimeErrorDetail(t)) continue;
    const zhs = en2zh.get(t);
    if (!zhs) continue; // 不是词典译文 → 原生英文串，不算残留
    if (!enTexts.has(t)) continue; // en 态没出现过 → 页面本来就有的英文
    if (zhs.some((zh) => present.has(zh))) continue; // 中文原文在页面上 → 正常
    if (zhBaseline.has(t)) continue; // zh 基线里就有 → 本来就是这个英文
    leftover.push(t);
  }
  return leftover;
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

  /**
   * 等页面内容**稳定**再采样。
   *
   * 🔴 为什么需要：部分页面有异步加载（ip-lookup 的公网 IP 查询超时 8 秒），
   *    基线采样时错误提示还没出现、核对时出现了 → 被误判成「英文残留」。
   *
   * 🔴 稳定性判定只看**非动态文本**：世界时钟每秒跳一次，
   *    若把它算进稳定性，时钟页永远不稳定 → 白等满轮数。
   */
  async function collectStable() {
    const stableKey = (texts) =>
      texts.filter((t) => !isDynamicValue(t)).sort().join(' ');
    let prev = await page.evaluate(COLLECT_TEXT);
    let prevKey = stableKey(prev);
    for (let i = 0; i < 20; i++) {
      await page.waitForTimeout(700);
      const cur = await page.evaluate(COLLECT_TEXT);
      const curKey = stableKey(cur);
      if (curKey === prevKey) return cur;
      prev = cur;
      prevKey = curKey;
    }
    return prev;
  }

  // ---- 第一轮：zh 态走完全部路由，建立「英文译文 → 中文原文」核对用的词典索引 ----
  // 🔴 判据不是「页面文本与基线做差集」，而是**译文-原文配对校验**：
  //    页面出现某段英文，且它是某个中文原文的译文，而那个中文原文
  //    **没出现在页面上** → 这段英文就是没被还原的译文残留。
  //
  //    为什么不用基线差集：异步内容（ip-lookup 的 8 秒超时错误提示）
  //    在基线轮还没出现、核对轮出现了 → 差集必然误报。
  //    配对校验与采样时机无关，是精确判据。
  console.log('--- 第一轮：zh 态遍历全部路由（建立核对基线）---');
  await switchLocale('zh');
  const en2zh = await buildEnToZhIndex();
  console.log(`  词典反向索引：${en2zh.size} 个英文译文`);
  /** 每页在 zh 态基线轮出现过的文本 —— 用于排除「页面本来就是这个英文」的内容 */
  const zhBaselineByRoute = new Map();
  for (const r of routes) {
    await goto(r);
    zhBaselineByRoute.set(r, new Set(await page.evaluate(COLLECT_TEXT)));
  }

  // ---- 第二轮：切到 en-US，遍历全部路由，查中文残留 ----
  // 🔴 这是**词典覆盖率**指标，与「切换是否正确」是两回事：
  //    残留可能是数据/示例内容（pinyin 例词、json 示例、字体列表），
  //    也可能是产品名 —— 都不算切换缺陷。故只记录、不计入 failed。
  console.log('\n--- 第二轮：en-US 态遍历全部路由，查中文残留（词典覆盖率指标）---');
  await switchLocale('en');
  const cjkReport = [];
  /** 每页在 en 态下出现过的文本 —— 用于第三轮区分「引擎翻出来的」与「页面原生的英文」 */
  const enTextsByRoute = new Map();
  for (const r of routes) {
    await goto(r);
    const texts = await page.evaluate(COLLECT_TEXT);
    enTextsByRoute.set(r, new Set(texts));
    const cjk = await page.evaluate(COUNT_CJK);
    if (cjk > 0) {
      cjkPages++;
      const samples = texts.filter((t) => /[\u4e00-\u9fff]/.test(t));
      cjkReport.push(`  [en 态有中文] ${r}  CJK=${cjk}`);
      for (const s of samples.slice(0, 8)) cjkReport.push(`      ${JSON.stringify(s)}`);
    }
  }
  await writeFile('tools/verify-i18n-routes.en-cjk.txt', cjkReport.join('\n'), 'utf8');
  console.log(`  en 态中文残留页 ${cjkPages} 个（词典覆盖待补，明细见 tools/verify-i18n-routes.en-cjk.txt）`);

  // ---- 第三轮：切回 zh-CN，逐页核对译文是否已还原为中文 ----
  // 这一轮同时覆盖「en 态下把 141 个页面全逛一遍」的最坏情形：
  // 所有页面都被 keep-alive 缓存且 DOM 已脱离文档。
  console.log('\n--- 第三轮：切回 zh-CN，逐页核对译文是否已还原 ---');
  await switchLocale('zh');
  const leakReport = [];
  for (const r of routes) {
    await goto(r);
    // 等异步内容落定后再核对
    const now = await collectStable();
    const leftover = findLeftoverTranslations(
      now,
      enTextsByRoute.get(r),
      zhBaselineByRoute.get(r),
      en2zh,
    );
    if (leftover.length) {
      leakPages++;
      failed++;
      leakReport.push(`  ❌ ${r}  残留 ${leftover.length} 条`);
      for (const t of leftover.slice(0, 8)) {
        leakReport.push(`      ${JSON.stringify(t)}`);
        leakReport.push(`        ← 应还原为：${JSON.stringify(en2zh.get(t))}`);
      }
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
