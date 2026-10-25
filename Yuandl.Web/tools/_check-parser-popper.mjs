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
const PORT = 5405;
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
try {
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 }, deviceScaleFactor: 2 });
  await ctx.addInitScript(HOST_MOCK);
  const page = await ctx.newPage();
  await page.goto(`http://127.0.0.1:${PORT}/#/`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(2500);
  for (const lang of ['en-US', 'zh-CN']) {
    await page.evaluate((l) => { localStorage.setItem('yd-locale', l); }, lang);
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForTimeout(1500);
    await page.evaluate(() => { location.hash = '#/dataformat/js'; });
    await page.waitForTimeout(1600);
    await page.locator('.parser-select').click();
    await page.waitForTimeout(700);
    const pop = page.locator('.el-select-dropdown.js-format-parser-popper');
    console.log(`${lang}: popper 可见 = ${await pop.isVisible()}`);
    const items = await page.evaluate(() => {
      return [...document.querySelectorAll('.js-format-parser-popper .el-select-dropdown__item')].map((el) => {
        const r = el.getBoundingClientRect();
        return { text: (el.innerText || '').replace(/\s+/g, ' ').trim(), w: Math.round(r.width), h: Math.round(r.height), scrollH: el.scrollHeight, clientH: el.clientHeight };
      });
    });
    console.log(JSON.stringify(items, null, 1));
    await pop.screenshot({ path: `tools/_shot-parser-popper-${lang}.png` });
    await page.keyboard.press('Escape');
    await page.waitForTimeout(400);
  }
} finally {
  await browser.close();
  server.close();
}
