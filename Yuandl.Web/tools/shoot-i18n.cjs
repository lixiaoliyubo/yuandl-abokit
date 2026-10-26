/**
 * 截图：验证 i18n 迁移后的页面在 zh-CN / en-US 下的实际渲染。
 *
 * 用法：node tools/shoot-i18n.cjs
 */
const { createRequire } = require('node:module')
const path = require('node:path')
const fs = require('node:fs')

const require2 = createRequire(
  path.join('C:\\Users\\Administrator\\.workbuddy\\binaries\\node\\workspace\\node_modules', 'x.js'),
)
const { chromium } = require2('playwright-core')

const BASE = 'http://127.0.0.1:4180'
const EDGE = 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe'
const OUT = path.resolve('docs/i18n-shots')
fs.mkdirSync(OUT, { recursive: true })

const PAGES = [
  { route: '#/debugging/db-browse', name: 'db-browse' },
  { route: '#/management/bookmark', name: 'bookmark' },
  { route: '#/management/env-vars', name: 'env-vars' },
  { route: '#/converters/json-schema', name: 'json-schema' },
  { route: '#/mediaing/svg-tool', name: 'svg-tool' },
  { route: '#/utility/font-zoom', name: 'font-zoom' },
  // 🔴 本轮改动覆盖到的页面（布局层 / 组件层 / utils 层）
  { route: '#/debugging/ping', name: 'ping' },
  { route: '#/utility/uuid', name: 'uuid' },
  { route: '#/converters/xml-json', name: 'xml-json' },
  { route: '#/dataformat/sql-dialect', name: 'sql-dialect' },
  // 🔴 热切换修复覆盖到的页面（快照类：选项数组 / 样张 / 拖放遮罩）
  { route: '#/mediaing/id-photo', name: 'id-photo' },
  { route: '#/mediaing/image-compress', name: 'image-compress' },
  { route: '#/converters/yaml-format', name: 'yaml-format' },
  { route: '#/debugging/serial', name: 'serial-debug' },
]

;(async () => {
  const browser = await chromium.launch({
    executablePath: EDGE,
    args: ['--no-sandbox', '--disable-dev-shm-usage'],
  })
  const ctx = await browser.newContext({ viewport: { width: 1500, height: 950 } })
  const page = await ctx.newPage()

  for (const p of PAGES) {
    for (const loc of ['zh-CN', 'en-US']) {
      await page.goto(`${BASE}${p.route}`, { waitUntil: 'domcontentloaded', timeout: 20000 })
      await page.evaluate((l) => localStorage.setItem('yd-locale', l), loc)
      await page.reload({ waitUntil: 'networkidle' })
      await page.waitForTimeout(900)
      const file = path.join(OUT, `${p.name}-${loc}.png`)
      await page.screenshot({ path: file })
      console.log(`✓ ${path.basename(file)}`)
    }
  }

  await browser.close()
})()
