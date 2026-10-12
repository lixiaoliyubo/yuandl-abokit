/**
 * 全路由「页面头部按钮尺寸」一致性检查。
 *
 * 为什么必须运行时实测：按钮尺寸受 size 属性、全局 CSS、卡片内 flex 三方影响，
 * 静态 grep 分不清"页面头部工具条"和"卡片内的子面板工具条/表格行内按钮"——
 * 第一版按 grep 统计时，进程管理那个只有 1 个按钮的工具条被数成了 2 个
 * （把表格里的「结束进程」也算进去了）。只有取渲染后的高度才作数。
 *
 * 判据口径：**页面级动作条** = 文档中第一个「不含 .el-table 的 .el-card」内，
 * 属于下列容器的按钮组（这些容器的类名是运行时实测归纳出来的，
 * 覆盖了类名不含 toolbar、但语义同样是"页面顶部主操作区"的条）：
 *   - `[class*="toolbar"]`   页面头部工具条（书签/进程/软件管理/启动项/远程桌面/文件搜索/Base64/剪贴板/XML）
 *   - `.action-row`          正则匹配
 *   - `.option-row`          CSS 格式化 / JWT
 *   - `.option-actions`      各页的「结果 → 输入 / 清空」
 *   - `.settings__bar-inner` 设置页顶部状态条
 *   - `.mousekey__bar-inner` 键鼠录制顶部状态条
 *   - `.button-group`        文本工具箱调色板（对齐系统工具页的 .tool-grid）
 *
 * 刻意**不含 `actions`**：这个类名在页面级动作区（证书页）与子面板内部
 * （MQTT 客户端分区、垃圾清理步骤区）都在用，无法据此区分主次，故不作判据。
 *
 * 以全路由出现最多的按钮高度为基准，列出偏离的页面。
 *
 * 用法：宿主需带 --webview2-debug-port=9222
 *   NO_PROXY='127.0.0.1,localhost' node tools/check-toolbar-buttons.mjs [端口]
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

/** 取页面头部工具条的按钮实测尺寸。 */
const PROBE = `(function () {
  const HEADER_CONTAINERS = [
    '[class*="toolbar"]',
    '.action-row',
    '.option-row',
    '.option-actions',
    '.settings__bar-inner',
    '.mousekey__bar-inner',
    '.button-group',
  ];
  const sel = HEADER_CONTAINERS.join(',');

  const cards = Array.from(document.querySelectorAll('.el-card'));
  for (const card of cards) {
    // 带表格的卡片是内容区，跳过
    if (card.querySelector('.el-table')) continue;

    const holders = Array.from(card.querySelectorAll(sel));
    if (holders.length === 0) continue;

    const btns = [];
    for (const holder of holders) {
      for (const b of holder.querySelectorAll('.el-button')) {
        // 卡片头（el-card__header，如日志区/面板头）与表格内的按钮不属于页面动作条
        if (b.closest('.el-card__header') || b.closest('.el-table')) continue;
        if (btns.includes(b)) continue;
        btns.push(b);
      }
    }
    if (btns.length === 0) continue;

    return {
      found: true,
      holders: holders.map((h) => h.className).join(' | '),
      buttons: btns.map((b) => {
        const r = b.getBoundingClientRect();
        return {
          text: (b.innerText || '').trim().slice(0, 8),
          h: Math.round(r.height),
          small: b.classList.contains('el-button--small'),
          // 小号按钮的字号也会跟着变小，一并记下来便于诊断
          fontSize: getComputedStyle(b).fontSize,
          padding: getComputedStyle(b).paddingTop + '/' + getComputedStyle(b).paddingLeft,
        };
      }),
    };
  }
  return { found: false };
})()`

const perRoute = []
try {
  for (const route of routes) {
    await cdp.ev(`location.hash = '${route}'; 'ok'`)
    await new Promise((r) => setTimeout(r, 1200))
    const raw = await cdp.ev(PROBE)
    const data = typeof raw === 'string' ? JSON.parse(raw) : raw
    perRoute.push({ route, ...data })
  }
} finally {
  cdp.close()
}

// 基准高度 = 全路由出现最多的按钮高度（按"按钮个数"加权）
const tally = new Map()
for (const r of perRoute) {
  for (const b of r.buttons ?? []) {
    const key = b.h
    tally.set(key, (tally.get(key) ?? 0) + 1)
  }
}
const baseline = [...tally.entries()].sort((a, b) => b[1] - a[1])[0]

console.log(`=== 按钮高度分布（共 ${[...tally.values()].reduce((a, b) => a + b, 0)} 个头部按钮）===`)
for (const [h, n] of [...tally.entries()].sort((a, b) => b[1] - a[1])) {
  console.log(`  ${h}px × ${n}`)
}

if (!baseline) {
  console.log('未采集到任何头部按钮')
  process.exit(0)
}

console.log(`\n=== 基准（最多数）= ${baseline[0]}px ===\n`)

console.log('=== 逐页实测（供核对"书签页确实被量到了"）===')
for (const r of perRoute) {
  if (!r.found) {
    console.log(`  ${r.route.padEnd(32)} ——   （本页首个非表格卡片内没有页面级动作条）`)
    continue
  }
  const hs = [...new Set((r.buttons ?? []).map((b) => b.h))].sort((a, b) => a - b)
  console.log(
    `  ${r.route.padEnd(32)} ${String(r.buttons.length).padStart(2)} 个按钮  ${hs.join('/')}px  [${r.holders}]`,
  )
}

const offenders = []
for (const r of perRoute) {
  if (!r.found) continue
  const bad = (r.buttons ?? []).filter((b) => b.h !== baseline[0])
  if (bad.length > 0) {
    offenders.push({ route: r.route, holders: r.holders, bad, all: r.buttons })
  }
}

console.log('')
if (offenders.length === 0) {
  console.log(`（全部页面头部按钮尺寸一致：均为 ${baseline[0]}px）`)
} else {
  console.log(`=== 尺寸不一致的页面（${offenders.length} 个）===`)
  for (const o of offenders) {
    const detail = o.bad.map(
      (b) => `"${b.text}" ${b.h}px${b.small ? ' [small]' : ''} font=${b.fontSize} pad=${b.padding}`,
    )
    console.log(`  • ${o.route}  [${o.holders}]`)
    for (const d of detail) console.log(`      ${d}`)
  }
  process.exitCode = 1
}
