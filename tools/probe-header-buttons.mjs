/**
 * 全路由「卡片内按钮」体检（一次性诊断工具，比 check-toolbar-buttons.mjs 口径更宽）。
 *
 * 动机：`check-toolbar-buttons.mjs` 只认 `[class*="toolbar"]` 容器，
 * 于是 `.action-row`（正则匹配）、`.option-actions`（SQL 格式化）这类
 * 同样是"页面级动作条"但类名不含 toolbar 的容器会被静默跳过。
 * 本脚本不预设类名：取**第一个不含 .el-table 的 .el-card**，
 * 把其中所有 `.el-button` 按「最近的带 class 祖先」分组，
 * 逐组报出高度，供人工判定哪些组属于"页面头部动作条"。
 *
 * 用法：宿主需带 --webview2-debug-port=9222
 *   NO_PROXY='127.0.0.1,localhost' node tools/probe-header-buttons.mjs [端口]
 */

import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'
const cdp = await connectCdp(port)

const routes = [
  '/encoding/base64', '/encoding/url', '/encoding/html', '/encoding/gzip', '/encoding/cron',
  '/encoding/jwt', '/encoding/certificate', '/encoding/qrcode',
  '/string/utilities', '/string/regex', '/string/text-replace', '/string/escape', '/string/texttospeech',
  '/dataformat/json', '/dataformat/xml', '/dataformat/sql', '/dataformat/css', '/dataformat/markdown',
  '/converters/number-base', '/converters/json-to-code', '/converters/json-yaml', '/converters/ico', '/converters/ffmpeg',
  '/utility/uuid', '/utility/password', '/utility/hash', '/utility/mime', '/utility/timestamp',
  '/utility/clipboard', '/utility/android-keytool', '/utility/adb',
  '/debugging/ping', '/debugging/api-client', '/debugging/color', '/debugging/color-picker',
  '/debugging/socket', '/debugging/mqtt', '/debugging/serial', '/debugging/database-sync',
  '/debugging/port-manager', '/debugging/port-proxy', '/debugging/front-env',
  '/management/system-tool', '/management/chat', '/management/win-startup', '/management/registry-scan',
  '/management/process', '/management/mouse-key', '/management/remote-desktop',
  '/management/soft-manage', '/management/file-search', '/management/bookmark',
  '/management/junk-cleaner', '/management/wins-optimizer',
  '/mediaing/gif', '/mediaing/music', '/mediaing/screencut', '/mediaing/recorder',
  '/settings', '/',
]

const PROBE = `(function () {
  const cards = Array.from(document.querySelectorAll('.el-card'));
  for (const card of cards) {
    if (card.querySelector('.el-table')) continue;

    // 只统计卡片体直接可见区域里的按钮；排除被折叠/隐藏的
    const btns = Array.from(card.querySelectorAll('.el-button')).filter((b) => {
      const r = b.getBoundingClientRect();
      return r.height > 0 && !b.closest('.el-table');
    });
    if (btns.length === 0) continue;

    const groups = new Map();
    for (const b of btns) {
      // 最近的带 class 的祖先（不含按钮自身）
      let node = b.parentElement;
      let key = '(card-body)';
      while (node && node !== card) {
        if (node.className && typeof node.className === 'string' && node.className.trim()) {
          key = node.className.trim().split(/\\s+/).slice(0, 3).join('.');
          break;
        }
        node = node.parentElement;
      }
      if (!groups.has(key)) {
        // 记录该容器到卡片体的祖先链，用于判定"页面级动作条"还是"子面板内次级按钮"
        const chain = [];
        let n = node && node !== card ? node : b.parentElement;
        while (n && n !== card) {
          const c = n.className && typeof n.className === 'string' ? n.className.trim().split(/\\s+/)[0] : n.tagName.toLowerCase();
          chain.unshift(c);
          n = n.parentElement;
        }
        groups.set(key, { chain: chain.join(' > '), buttons: [] });
      }
      const r = b.getBoundingClientRect();
      groups.get(key).buttons.push({
        text: (b.innerText || '').trim().slice(0, 10),
        h: Math.round(r.height),
        small: b.classList.contains('el-button--small'),
        text_: b.classList.contains('el-button--text') || b.classList.contains('is-text'),
      });
    }

    return {
      found: true,
      groups: [...groups.entries()].map(([k, v]) => ({ container: k, chain: v.chain, buttons: v.buttons })),
    };
  }
  return { found: false };
})()`

const perRoute = []
try {
  for (const route of routes) {
    await cdp.ev(`location.hash = '${route}'; 'ok'`)
    await new Promise((r) => setTimeout(r, 1100))
    const raw = await cdp.ev(PROBE)
    const data = typeof raw === 'string' ? JSON.parse(raw) : raw
    perRoute.push({ route, ...data })
  }
} finally {
  cdp.close()
}

// 按容器类名聚合：同一个容器名在各页的高度分布
const byContainer = new Map()
for (const r of perRoute) {
  for (const g of r.groups ?? []) {
    // 只保留构成本质区分的类名（去掉 hash/scope 后缀之类）
    const key = g.container
    if (!byContainer.has(key)) byContainer.set(key, [])
    for (const b of g.buttons) {
      byContainer.get(key).push({ route: r.route, chain: g.chain, ...b })
    }
  }
}

console.log('=== 按「最近带 class 祖先」聚合的按钮高度分布 ===\n')
const keys = [...byContainer.keys()].sort()
for (const k of keys) {
  const list = byContainer.get(k)
  const tally = new Map()
  for (const b of list) tally.set(b.h, (tally.get(b.h) ?? 0) + 1)
  const dist = [...tally.entries()].sort((a, b) => b[1] - a[1]).map(([h, n]) => `${h}px×${n}`).join(' ')
  const mixed = tally.size > 1 ? '  ⚠️ 混用' : ''
  console.log(`[${k}]  ${dist}${mixed}`)
  // 每个容器只打印一条祖先链（同容器名通常结构一致）
  const seen = new Map()
  for (const b of list) if (!seen.has(b.chain)) seen.set(b.chain, b.route)
  for (const [ch, rt] of seen) console.log(`      ↳ ${ch}   (e.g. ${rt})`)
}

console.log('\n=== 明细（仅列出存在非基准高度的容器）===\n')
for (const k of keys) {
  const list = byContainer.get(k)
  const tally = new Map()
  for (const b of list) tally.set(b.h, (tally.get(b.h) ?? 0) + 1)
  if (tally.size === 1) continue
  console.log(`[${k}]`)
  for (const b of list) {
    console.log(`   ${String(b.h).padStart(3)}px ${b.small ? '[small]' : '       '} ${b.text_ ? '[text] ' : '       '} ${b.route.padEnd(30)} "${b.text}"`)
  }
  console.log('')
}
