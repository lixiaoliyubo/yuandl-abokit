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
const PORT = 5407;
const MIME = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.json': 'application/json; charset=utf-8', '.svg': 'image/svg+xml', '.png': 'image/png', '.woff2': 'font/woff2', '.ttf': 'font/ttf' };
const HOST_MOCK = `window.chrome={webview:{hostObjects:{shell:{Ping:async()=>JSON.stringify({ok:true,data:{}}),GetHostInfo:async()=>JSON.stringify({ok:true,data:{appName:'M',version:'1',machineName:'M',osVersion:'W',dotnetVersion:'8',userDataFolder:'C:/m',webView2Version:'120',isElevated:false,isDesigner:false,isDebug:false}}),GetNavigation:async()=>JSON.stringify({ok:true,data:{groups:[{title:'N',icon:'E80F',items:[{title:'H',route:'/',icon:'E80F'}]}]}})},native:{GetAppSettings:async()=>JSON.stringify({ok:true,data:{sections:{App:{restoreLastRoute:false}}}}),HomeCards:async()=>JSON.stringify({ok:true,data:{db:'m',hotkeys:'m',cards:[]}}),HomePageState:async()=>JSON.stringify({ok:true,data:{known:false,route:'/',title:'',name:null}}),HomeToggleFavorite:async()=>JSON.stringify({ok:true,data:{favorited:false}})}},postMessage:()=>{},addEventListener:()=>{}}}`;

async function serve(dir, port) {
  const server = createServer(async (req, res) => {
    try {
      const url = new URL(req.url, 'http://x');
      let p = join(dir, decodeURIComponent(url.pathname));
      try { const s = await stat(p); if (s.isDirectory()) p = join(p, 'index.html'); } catch { p = join(dir, 'index.html'); }
      res.writeHead(200, { 'Content-Type': MIME[extname(p)] ?? 'application/octet-stream' });
      res.end(await readFile(p));
    } catch (e) { res.writeHead(404).end(String(e)); }
  });
  await new Promise((r) => server.listen(port, '127.0.0.1', r));
  return server;
}

const server = await serve(DIST, PORT);
const browser = await chromium.launch({ executablePath: EDGE, headless: true });
let bad = 0;
try {
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  await ctx.addInitScript(HOST_MOCK);
  const page = await ctx.newPage();
  await page.goto(`http://127.0.0.1:${PORT}/#/`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(2500);
  await page.evaluate(() => { localStorage.setItem('yd-locale', 'zh-CN'); });
  await page.reload({ waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(1500);

  for (const [route, sel] of [['/string/text-diff', '.diff'], ['/dataformat/js', '.js-format']]) {
    await page.evaluate((p) => { location.hash = '#' + p; }, route);
    await page.waitForTimeout(1600);
    const readHint = () => page.evaluate((s) => {
      const host = document.querySelector(s);
      const ov = host && host.querySelector('.drop-load-overlay');
      return ov ? ov.textContent.trim() : '(no overlay)';
    }, sel);
    const zhHint = await readHint();
    // 切到英文
    await page.click('.shell__lang-btn');
    await page.waitForTimeout(400);
    await page.locator('.el-dropdown-menu:visible').last().getByText(/^English$/).first().click();
    await page.waitForTimeout(1200);
    const enHint = await readHint();
    console.log(`\n${route}`);
    console.log(`  zh 遮罩提示: "${zhHint}"`);
    console.log(`  en 遮罩提示: "${enHint}"`);
    const ok = /[\u4e00-\u9fff]/.test(zhHint) && !/[\u4e00-\u9fff]/.test(enHint);
    console.log(`  ${ok ? '✅ 随语言切换刷新' : '❌ 未随语言切换'}`);
    if (!ok) bad++;
    // 切回中文
    await page.click('.shell__lang-btn');
    await page.waitForTimeout(400);
    await page.locator('.el-dropdown-menu:visible').last().getByText(/^中文$/).first().click();
    await page.waitForTimeout(1000);
  }
} finally {
  await browser.close();
  server.close();
}
console.log(bad ? `\n⚠️ ${bad} 处遮罩提示未跟随语言` : '\n✅ 两页的拖入遮罩提示都随语言实时切换');
process.exit(bad ? 1 : 0);
