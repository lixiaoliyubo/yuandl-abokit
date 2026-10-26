/**
 * 英文模式**布局溢出**巡检（可复跑）
 * ---------------------------------------------------------------------------
 * 用法：node tools/verify-en-layout-overflow.mjs [--only=<子串,子串,...>] [dist目录]
 *
 * 🔴 **为什么需要这个脚本**（对应用户需求 3「多语言切换英文后要考虑文字宽度是否超出布局」）
 *
 * 英文比中文宽得多（同一个词，英文常常是中文的 1.5～2.5 倍）。
 * 中文下排版正常的界面，切到英文后可能出现：
 *   ① 元素 `scrollWidth > clientWidth`（内容被裁切 / 出现横向滚动条）
 *   ② 子元素**超出父容器**（`el-main` 里的页面被无限拉宽 —— 番茄钟 `pomodoro-page`
 *      就是这个 bug：宽度没有 `min-width: 0` 约束，flex 子项按内容宽度撑开）
 *   ③ 单个元素宽度**超过视口**（长英文单词 / URL 不换行）
 *
 * 现有巡检（`verify-i18n-hot-switch.mjs`）查的是「**文字内容**有没有漏翻译」，
 * 查不出「**翻译对了但放不下**」—— 这两类问题的排查手段完全不同。
 */
import { createRequire } from 'node:module';
const require = createRequire(import.meta.url);
const { chromium } = require(
  'C:/Users/Administrator/.workbuddy/binaries/node/workspace/node_modules/playwright-core/index.js'
);
import { createServer } from 'node:http';
import { readFile, readdir } from 'node:fs/promises';
import { extname, join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const EDGE = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const ONLY_ARG = process.argv.slice(2).find((a) => a.startsWith('--only='));
const ONLY = ONLY_ARG ? ONLY_ARG.slice('--only='.length).split(',').filter(Boolean) : null;
const DIST_ARG = process.argv.slice(2).find((a) => !a.startsWith('--'));
const DIST = resolve(ROOT, DIST_ARG ?? 'dist');
const PORT = 5299;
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
  '.ttf': 'font/ttf',
};

const server = createServer(async (req, res) => {
  try {
    const url = decodeURIComponent((req.url ?? '/').split('?')[0]);
    let file = join(DIST, url === '/' ? 'index.html' : url);
    let body;
    try {
      body = await readFile(file);
    } catch {
      file = join(DIST, 'index.html');
      body = await readFile(file);
    }
    res.writeHead(200, { 'Content-Type': MIME[extname(file)] ?? 'application/octet-stream' });
    res.end(body);
  } catch (e) {
    res.writeHead(500);
    res.end(String(e));
  }
});
await new Promise((r) => server.listen(PORT, '127.0.0.1', r));

async function collectRoutes() {
  const routerDir = resolve(ROOT, 'src/router');
  const files = await readdir(routerDir);
  const out = [];
  for (const f of files) {
    if (!/\.ts$/.test(f)) continue;
    const src = await readFile(join(routerDir, f), 'utf8');
    for (const m of src.matchAll(/path:\s*["']([^"']+)["']/g)) {
      const p = m[1];
      if (!p.startsWith('/')) continue;
      out.push(p);
    }
  }
  return [...new Set(out)];
}

/**
 * 页面内溢出探针。
 * 判定三类问题：
 *   A. 元素自身横向溢出（scrollWidth 明显超过 clientWidth）
 *   B. 元素超出其定位祖先（absolute/fixed 之外的普通流元素越界）
 *   C. 元素宽度超过视口宽度
 */
const PROBE = () => {
  const vw = document.documentElement.clientWidth;
  const main = document.querySelector('.shell__main');
  const mainRect = main ? main.getBoundingClientRect() : null;

  const selfOverflow = [];
  const outOfParent = [];
  const widerThanViewport = [];

  const all = Array.from(document.querySelectorAll('body *'));

  /**
   * 判断元素是否**被某个祖先裁剪**（祖先 overflow 不是 visible）。
   * 🔴 这是区分「真溢出」与「假溢出」的关键：
   *    - Element Plus 的 `.el-tabs__nav-wrap` 有 `overflow:hidden`，
   *      里面的 `.el-tabs__nav` 天然比容器宽 —— 但 EP 会渲染左右滚动箭头，
   *      用户能滚到，**不是**布局破坏。
   *    - CodeMirror 的 `.cm-scroller` 同理。
   *    只有「溢出且没有任何裁剪/滚动机制」才是真的把布局撑破了。
   */
  const isClippedByAncestor = (el, stopAt) => {
    let p = el.parentElement;
    while (p && p !== stopAt) {
      const ox = getComputedStyle(p).overflowX;
      if (ox === 'hidden' || ox === 'clip' || ox === 'auto' || ox === 'scroll') {
        return true;
      }
      p = p.parentElement;
    }
    return false;
  };

  /**
   * 元素所在祖先是否提供了「可达的滚动机制」。
   * 🔴 三种都算可达：
   *   ① 原生横向滚动（overflow-x: auto/scroll 且内容确实超宽）
   *   ② EP tabs 的左右箭头（.el-tabs__nav-prev / .el-tabs__nav-next）
   *      —— 它用 transform 平移 .el-tabs__nav，不是原生滚动条，
   *         但用户点箭头能滚到，属于「内容可达」
   *   ③ 祖先是 overflow:hidden 但内部另有可滚动子容器
   */
  const hasScrollableAncestor = (el, stopAt) => {
    let p = el.parentElement;
    while (p && p !== stopAt) {
      const cs = getComputedStyle(p);
      if (
        (cs.overflowX === 'auto' || cs.overflowX === 'scroll') &&
        p.scrollWidth > p.clientWidth
      ) {
        return true;
      }
      // EP tabs 箭头
      if (p.classList && p.classList.contains('el-tabs__nav-wrap')) {
        const hasArrow = !!p.querySelector('.el-tabs__nav-prev, .el-tabs__nav-next');
        if (hasArrow) return true;
      }
      p = p.parentElement;
    }
    return false;
  };

  for (const el of all) {
    const cs = getComputedStyle(el);
    if (cs.display === 'none' || cs.visibility === 'hidden') continue;
    if (cs.position === 'absolute' || cs.position === 'fixed') continue;
    // 只看有实际文字内容的元素（纯容器不报）
    const hasText = Array.from(el.childNodes).some(
      (n) => n.nodeType === 3 && (n.textContent ?? '').trim().length > 0
    );

    const rect = el.getBoundingClientRect();
    if (rect.width === 0 && rect.height === 0) continue;

    // A. 自身横向溢出（允许 2px 的舍入误差）
    if (hasText && el.scrollWidth > el.clientWidth + 2 && el.clientWidth > 0) {
      const overflowX = cs.overflowX;
      // overflow-x 不是 visible/hidden 才算「内容被裁切」
      if (overflowX !== 'visible' && overflowX !== 'clip') {
        // 🔴 祖先有裁剪/滚动机制 → 内容仍可达，不是布局破坏（EP tabs / CM）
        if (!isClippedByAncestor(el, main)) {
          selfOverflow.push({
            tag: el.tagName.toLowerCase(),
            cls: (el.className && String(el.className).slice(0, 60)) || '',
            text: (el.textContent ?? '').trim().slice(0, 40),
            scrollWidth: el.scrollWidth,
            clientWidth: el.clientWidth,
            overflowX,
          });
        }
      }
    }

    // B. 超出 el-main 边界（页面被拉宽的经典症状）
    if (mainRect && rect.width > 0) {
      const overflowRight = rect.right - mainRect.right;
      if (overflowRight > 4) {
        // 🔴 被祖先裁剪/滚动 → 只是内部内容更长，用户能滚到，不算破坏
        const clipped = isClippedByAncestor(el, main);
        const scrollable = hasScrollableAncestor(el, main);
        if (!clipped || !scrollable) {
          outOfParent.push({
            tag: el.tagName.toLowerCase(),
            cls: (el.className && String(el.className).slice(0, 60)) || '',
            text: (el.textContent ?? '').trim().slice(0, 40),
            overflowRight: Math.round(overflowRight),
            width: Math.round(rect.width),
            clipped,
            scrollable,
          });
        }
      }
    }

    // C. 宽度超过视口
    if (rect.width > vw + 4) {
      widerThanViewport.push({
        tag: el.tagName.toLowerCase(),
        cls: (el.className && String(el.className).slice(0, 60)) || '',
        width: Math.round(rect.width),
        vw,
      });
    }
  }

  // 去重（同一 class 只留一条，取溢出差值最大的）
  const dedup = (arr, keyFn) => {
    const map = new Map();
    for (const item of arr) {
      const k = keyFn(item);
      const prev = map.get(k);
      if (!prev) {
        map.set(k, item);
      }
    }
    return [...map.values()].slice(0, 8);
  };

  return {
    vw,
    documentScrollWidth: document.documentElement.scrollWidth,
    bodyScrollWidth: document.body.scrollWidth,
    selfOverflow: dedup(selfOverflow, (i) => `${i.tag}.${i.cls}`),
    outOfParent: dedup(outOfParent, (i) => `${i.tag}.${i.cls}`),
    widerThanViewport: dedup(widerThanViewport, (i) => `${i.tag}.${i.cls}`),
  };
};

const routes = await collectRoutes();
const targets = ONLY ? routes.filter((r) => ONLY.some((s) => r.includes(s))) : routes;

console.log(`=== 英文布局溢出巡检（${targets.length} 路由）===`);
console.log('   判定：英文态下元素超出 el-main / 自身横向溢出 / 宽于视口\n');

const browser = await chromium.launch({ executablePath: EDGE, headless: true });
const problems = [];

for (const route of targets) {
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  await page.addInitScript(() => localStorage.setItem('yd-locale', 'en-US'));
  await page.goto(`${BASE}/#${route}`, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(1400);

  const r = await page.evaluate(PROBE);

  const issues = [];
  if (r.outOfParent.length) issues.push(`超出 el-main ${r.outOfParent.length} 处`);
  if (r.selfOverflow.length) issues.push(`自身横向溢出 ${r.selfOverflow.length} 处`);
  if (r.widerThanViewport.length) issues.push(`宽于视口 ${r.widerThanViewport.length} 处`);
  // 文档级横向滚动条（最直观的症状）
  const docOverflow = r.documentScrollWidth > r.vw + 4;

  if (issues.length || docOverflow) {
    problems.push({ route, r });
    console.log(`❌ ${route}  ${issues.join('；')}${docOverflow ? `；文档横向滚动 ${r.documentScrollWidth}>${r.vw}` : ''}`);
    for (const i of r.outOfParent.slice(0, 3)) {
      console.log(`     ↳ 越界 ${i.tag}.${i.cls} 超出 ${i.overflowRight}px  w=${i.width}  "${i.text}"`);
    }
    for (const i of r.selfOverflow.slice(0, 3)) {
      console.log(`     ↳ 裁切 ${i.tag}.${i.cls} ${i.scrollWidth}>${i.clientWidth} (${i.overflowX})  "${i.text}"`);
    }
    for (const i of r.widerThanViewport.slice(0, 3)) {
      console.log(`     ↳ 宽视口 ${i.tag}.${i.cls} w=${i.width}>${i.vw}`);
    }
  } else {
    console.log(`✅ ${route}`);
  }
  await page.close();
}

await browser.close();
server.close();

console.log();
if (problems.length === 0) {
  console.log('✅ 英文模式无布局溢出');
  process.exit(0);
}
console.log(`❌ ${problems.length} 个路由存在英文布局溢出`);
process.exit(1);
