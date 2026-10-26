#!/usr/bin/env node
/**
 * 磁盘空间分析「停止」功能 —— 浏览器端到端验证（可复跑）。
 * ---------------------------------------------------------------------------
 * 对应用户需求 1「磁盘小空间分析一旦启动后需要加停止功能」。
 *
 * 覆盖场景：
 *   1. 扫描中工具栏出现「停止」按钮
 *   2. 点「停止」→ 调用宿主 `native.DiskUsageCancel`
 *   3. 宿主以 `code = "ScanCancelled"` 回失败 → 前端只弹 info，不弹 error
 *   4. 🔴 已有结果被保留（不清空 outcome）—— 关键回归点
 *   5. 进度事件驱动时，进度卡上出现第二个停止入口
 *   6. 英文模式下停止按钮 / 提示文案正确
 *
 * 用法：
 *   node tools/verify-disk-usage-stop-browser.cjs
 *   BASE_URL=http://127.0.0.1:4199 node tools/verify-disk-usage-stop-browser.cjs
 *
 * 🔴 宿主契约对齐（这几条踩过坑，改脚本前先读）：
 *   - 宿主失败是 **resolve 一个 `ok:false` 的 JSON**（`BridgeResult.FailJson`），
 *     **不是 reject**。写成 reject 会被 `withTimeout` 包成普通 Error，`code` 丢失，
 *     前端就分不出「取消」与「真失败」—— 表现为弹了红色错误条。
 *   - 事件信封形状是 `{ name, payload }`（`HostMessageEnvelope`）。
 *   - 语言存储键是 `yd-locale`（`src/locales/index.ts` 的 `LOCALE_KEY`）。
 *   - 不要中途「替换」宿主方法：新旧实现的 settle 引用不同源，
 *     会导致点了停止但扫描永不结束。统一用 `window.__mode` 切换行为。
 */
const path = require('path')
const { createRequire } = require('module')

const PW = 'C:/Users/Administrator/.workbuddy/binaries/node/workspace/node_modules/playwright-core'
const req = createRequire(path.join(PW, 'index.js'))
const { chromium } = req('playwright-core')

const EDGE = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'
const BASE = process.env.BASE_URL || 'http://127.0.0.1:4199'
const OUT = process.env.SHOT_DIR || path.resolve(__dirname, '../docs/shots/disk-usage-stop')

/** 注入一个假的 WebView2 宿主对象 */
const FAKE_HOST = () => {
  const calls = { scan: 0, cancel: 0, progress: 0 }
  window.__hostCalls = calls
  window.__mode = 'hang' // 'hang' | 'ok'
  window.__settleScan = null

  const ok = (data) => JSON.stringify({ ok: true, data })
  const fail = (code, message) => JSON.stringify({ ok: false, code, message })

  const msgListeners = []
  const postMessage = (envelope) => msgListeners.forEach((fn) => fn({ data: envelope }))

  const SUCCESS_DATA = {
    path: 'C:/',
    name: 'C:',
    totalSize: 1024,
    totalFiles: 7,
    totalDirectories: 2,
    elapsedMs: 100,
    truncated: false,
    children: [
      { name: 'Windows', path: 'C:/Windows', isDirectory: true, size: 900, fileCount: 5, modified: '2026-01-01' },
      { name: 'readme.txt', path: 'C:/readme.txt', isDirectory: false, size: 124, fileCount: 1, modified: '2026-01-01' },
    ],
    othersCount: 0,
    othersSize: 0,
    warnings: [],
    drives: [{ name: 'C:', totalBytes: 100, freeBytes: 50, label: '系统盘' }],
  }

  window.chrome = {
    webview: {
      hostObjects: {
        native: {
          DiskUsageScan(pathArg, maxChildren) {
            calls.scan += 1
            window.__emitProgress = () => {
              calls.progress += 1
              postMessage({
                name: 'diskusage.progress',
                payload: {
                  currentDir: 'C:/Windows/System32',
                  scannedBytes: 123456789,
                  scannedFiles: 4200,
                  scannedDirs: 310,
                  scannedEntries: 4510,
                  totalBudget: 400000,
                  percent: 1,
                  elapsedMs: 1500,
                },
              })
            }
            if (window.__mode === 'ok') {
              return Promise.resolve(ok(SUCCESS_DATA))
            }
            return new Promise((resolve) => {
              window.__settleScan = () => resolve(fail('ScanCancelled', '扫描已取消'))
            })
          },
          DiskUsageCancel() {
            calls.cancel += 1
            if (window.__settleScan) {
              const s = window.__settleScan
              window.__settleScan = null
              setTimeout(s, 10)
            }
            return Promise.resolve(ok({ cancelled: true }))
          },
          DiskUsageDrives() {
            return Promise.resolve(ok({
              drives: [{ name: 'C:', totalBytes: 100, freeBytes: 50, label: '系统盘' }],
            }))
          },
        },
        // 🔴 shell 域：不 mock 会导致侧边菜单「加载失败」，
        //    页面出现中文错误提示，干扰英文模式的残留检查。
        shell: {
          Ping(message) {
            return Promise.resolve(ok({ message: message || '', time: '2026-01-01 00:00:00' }))
          },
          GetHostInfo() {
            return Promise.resolve(ok({
              appName: 'Yuandl Tools',
              appVersion: '1.0.0',
              osVersion: 'Windows 11',
              webViewVersion: '120',
              runtime: 'net8.0',
              isDebug: false,
            }))
          },
          GetNavigation() {
            return Promise.resolve(ok({
              groups: [{
                title: '管理',
                icon: 'E943',
                items: [{ title: '磁盘空间分析', route: '/management/disk-usage', icon: 'EB05' }],
              }],
            }))
          },
        },
      },
      addEventListener(type, fn) {
        if (type === 'message') msgListeners.push(fn)
      },
      postMessage,
    },
  }
}

;(async () => {
  const browser = await chromium.launch({
    executablePath: EDGE,
    headless: true,
    args: ['--no-sandbox', '--disable-gpu'],
  })
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } })
  await context.addInitScript(FAKE_HOST)

  const errors = []
  const page = await context.newPage()
  page.on('pageerror', (e) => errors.push('pageerror: ' + e.message))
  page.on('console', (m) => {
    if (m.type() === 'error') errors.push('console.error: ' + m.text())
  })

  let fail = 0
  const ok = (cond, msg) => {
    console.log((cond ? '✅ ' : '❌ ') + msg)
    if (!cond) fail++
  }

  const clickBtn = (src) => page.evaluate((s) => {
    const rx = new RegExp(s)
    const hit = Array.from(document.querySelectorAll('button')).find((b) => rx.test(b.textContent || ''))
    if (hit) {
      hit.click()
      return (hit.textContent || '').trim()
    }
    return null
  }, src)

  const countBtns = (src) => page.$$eval('button', (bs, s) => {
    const rx = new RegExp(s)
    return bs.filter((b) => rx.test(b.textContent || '')).length
  }, src)

  /** 轮询捕获提示条（ElMessage 3s 自动消失，固定时点快照易漏） */
  const captureMsgs = async (ms = 2500) => {
    const seen = []
    const t0 = Date.now()
    while (Date.now() - t0 < ms) {
      const batch = await page.evaluate(() => Array.from(document.querySelectorAll('.el-message')).map((m) => ({
        type: Array.from(m.classList).find((c) => c.startsWith('el-message--')) || '',
        text: (m.textContent || '').trim(),
      })))
      for (const m of batch) {
        if (!seen.some((s) => s.type === m.type && s.text === m.text)) seen.push(m)
      }
      if (seen.length) break
      await page.waitForTimeout(120)
    }
    return seen
  }

  await page.goto(BASE + '/#/management/disk-usage', { waitUntil: 'networkidle' })
  await page.waitForTimeout(1500)

  // ================= 阶段 A：挂起扫描 → 停止 =================
  await clickBtn('刷新|Refresh')
  await page.waitForTimeout(800)

  const stopBtns1 = await countBtns('停止|Stop')
  ok(stopBtns1 >= 1, `场景1：扫描中工具栏出现「停止」按钮（${stopBtns1} 个）`)

  await page.evaluate(() => window.__emitProgress())
  await page.waitForTimeout(700)
  const stopBtns2 = await countBtns('停止|Stop')
  ok(stopBtns2 >= 2, `场景5：进度事件后出现第二个停止入口（${stopBtns2} 个）`)
  await page.screenshot({ path: path.join(OUT, '03-progress-with-stop.png'), fullPage: true })

  await clickBtn('停止|Stop')
  const msgsA = await captureMsgs()
  const callsA = await page.evaluate(() => window.__hostCalls)
  ok(callsA.cancel >= 1, `场景2：已调用 native.DiskUsageCancel（cancel=${callsA.cancel}）`)

  const errMsg = msgsA.find((m) => m.type.includes('error'))
  ok(!errMsg, `场景3a：未出现错误提示条${errMsg ? '：' + errMsg.text : ''}`)

  const infoMsg = msgsA.find((m) => m.type.includes('info'))
  ok(!!infoMsg, `场景3b：出现 info 提示条${infoMsg ? '：' + infoMsg.text : ''}`)

  // ================= 阶段 B：成功扫描 → 树图渲染 =================
  await page.evaluate(() => { window.__mode = 'ok' })
  await clickBtn('刷新|Refresh')
  await page.waitForTimeout(1200)
  const hasTree = await page.evaluate(() => ({
    readme: document.body.innerText.includes('readme.txt'),
    rankItems: document.querySelectorAll('.rank-item').length,
  }))
  ok(hasTree.readme && hasTree.rankItems >= 2,
    `场景4a：成功扫描后树图渲染出子项（readme=${hasTree.readme} rankItems=${hasTree.rankItems}）`)

  // ================= 阶段 C：再挂起 → 停止 → 已有结果保留 =================
  await page.evaluate(() => { window.__mode = 'hang' })
  await clickBtn('刷新|Refresh')
  await page.waitForTimeout(800)
  await clickBtn('停止|Stop')
  await page.waitForTimeout(1000)
  const kept = await page.evaluate(() => ({
    readme: document.body.innerText.includes('readme.txt'),
    rankItems: document.querySelectorAll('.rank-item').length,
  }))
  ok(kept.readme && kept.rankItems >= 2,
    `场景4b：停止后已有结果被保留（readme=${kept.readme} rankItems=${kept.rankItems}）`)
  await page.screenshot({ path: path.join(OUT, '04-keep-result-after-stop.png'), fullPage: true })

  // ================= 场景 6：英文模式 =================
  await page.evaluate(() => localStorage.setItem('yd-locale', 'en-US'))
  await page.reload({ waitUntil: 'networkidle' })
  await page.waitForTimeout(1800)

  const enState = await page.evaluate(() => ({
    zh: /停止|扫描|刷新|此电脑|选目录|上一级|子项/.test(document.body.innerText),
    sample: document.body.innerText.slice(0, 300).replace(/\n/g, ' | '),
  }))
  ok(!enState.zh, `场景6a：英文模式无中文残留（sample=${enState.sample.slice(0, 170)}）`)

  await clickBtn('Refresh|刷新')
  await page.waitForTimeout(800)
  const enStop = await page.$$eval('button', (bs) => bs
    .filter((b) => /Stop/i.test(b.textContent || ''))
    .map((b) => b.textContent.trim()))
  ok(enStop.length >= 1, `场景6b：英文模式出现 Stop 按钮（${JSON.stringify(enStop)}）`)

  await clickBtn('Stop')
  const enMsgs = await captureMsgs()
  ok(enMsgs.some((m) => /stopped/i.test(m.text)),
    `场景6c：英文模式提示文案正确（${JSON.stringify(enMsgs.map((m) => m.text))}）`)
  await page.screenshot({ path: path.join(OUT, '05-en-after-stop.png'), fullPage: true })

  ok(errors.length === 0, `无 JS 报错${errors.length ? '：' + errors.slice(0, 5).join(' ; ') : ''}`)

  await browser.close()
  console.log(fail === 0 ? '\n全部通过。' : `\n失败 ${fail} 项。`)
  process.exit(fail === 0 ? 0 : 1)
})().catch((e) => {
  console.error(e)
  process.exit(1)
})
