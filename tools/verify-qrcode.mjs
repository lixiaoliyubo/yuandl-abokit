/**
 * 二维码 / 条形码（QRCodePage）：页面接线验证
 * ----------------------------------------------------------------------------
 * 基准 = `tools/fixtures/qrcode.reference.json`（由 `tools/oracle-qrcode` 把旧 `.cs`
 * 原样 `Compile Include` 跑出来的，即"旧实现本人"）。判据分七段：
 *
 *   ① 静态清单        —— 格式清单逐项（**含顺序**）、QR_CODE 已排除、纠错级别 M→L→H→Q
 *   ② 生成            —— **逐字节全等**（PNG 的 SHA256 + Base64 长度 + 像素尺寸）
 *   ③ 识别            —— 命中/格式/文本 + 源图重编码后的 PNG **逐字节**
 *   ④ 本地图片仓库    —— 相对路径形状 / 去重 / 幂等 / 越界拒绝 / 删除
 *   ⑤ 另存为编码器怪癖 —— 7 个扩展名逐个**逐字节**（`.png`→PNG，其余一切→JPEG）
 *   ⑥ 页面接线        —— 三页签、下拉清单、默认参数、校验文案、出图 SHA256、
 *                        拖拽缩放的两页签独立性、上下文菜单
 *   ⑦ 真实入库        —— 盯两处 DDL（`Content` 放宽为 text、补 `BarcodeType` 列）
 *
 * ②③⑤ 的判据是**四档里的"逐字节全等"**，白名单**恰好为空**：
 * 两侧同版本 ZXing（0.16.9）+ 同版本 System.Drawing.Common（8.0.10），PNG 无损编码，
 * 因此"页面接线产出的字节"必须与"旧实现产出的字节"完全相同。
 *
 * 🔴 有意差异清单（见 README §6.54）—— 全部落在下面这段，逐条都有对应用例盯着：
 *   ① 空内容（`""` / `"null"` / `"undefined"` / `"{}"` / `"   "`，旧 `IsNullOrEmpty` 语义）：
 *      旧 `GenerateQRCode` 返回**空串**；本实现回 `ok:false + code=EmptyContent`。
 *      旧页面在调用前已挡掉空内容，故这条差异不可观测（登记备查）。
 *   ② 识别未命中：旧版直接 `result.BarcodeFormat` → `NullReferenceException`，
 *      被 `App.xaml.cs` 的全局处理器 `e.Handled = true` **静默吞掉**（用户看到"图出来了、
 *      结果栏空着、没有任何提示"）；本实现回 `ok:true + found:false` + 明确提示。
 *   ③ 图片路径不存在：旧版 `new Bitmap(path)` 抛 `ArgumentException: Parameter is not valid.`
 *      （同样被吞掉）；本实现回 `ok:false + code=ImageLoadFailed` + 可读原因。
 *   ④ AZTEC + 非空纠错级别：**两侧都失败**（`InvalidCastException`），只是外层包装不同
 *      —— 故条形码页签必须传空级别（页面接线里那条 `bar-code128-null` 就是盯这个）。
 *
 * ⚠️ 会往远程库 `BarCode_Info` 写一行（内容带 `__e2e_qrcode__` 前缀），跑完按 id 删除；
 *    中途失败也会在收尾段尽力清理。想完全隔离请用 `YUANDL_DB_CONNECTION` 指临时 SQLite。
 *
 * 运行（宿主须带 --webview2-debug-port=9222 启动）：
 *   node --experimental-strip-types tools/verify-qrcode.mjs 9222
 */

import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { createHash } from 'node:crypto'
import { deflateSync } from 'node:zlib'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'
import { connectCdp } from './lib/cdp.mjs'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, '..')
const port = process.argv[2] ?? '9222'

const workDir = join(root, '.workbuddy/tmp/qrcode-e2e')
const logoPath = join(here, 'fixtures/qrcode-logo.png')
const storeRoot = join(process.env.LOCALAPPDATA ?? '', 'Yuandl.DevTools')

const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/qrcode.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/qrcode.reference.json'), 'utf8'))

const encodeRef = new Map(reference.encode.map((item) => [item.name, item]))
const decodeRef = new Map(reference.decode.map((item) => [item.name, item]))
const saveRef = new Map(reference.saveProbe.map((item) => [item.ext, item]))
const colorMap = new Map(fixtures.colors.map((c) => [c.name, c]))

/**
 * 识别用例的**输入描述**来自夹具，**期望结果**来自基准 —— 两者不能混。
 * 🔴 预言机写出的 `decode[]` 只有结果字段（`found`/`format`/`text`/`imgSource*`），
 *    **不含** `fromEncode` / `kind` / `argb`。早期版本从 `reference.decode` 里读
 *    `fromEncode`，拿到 `undefined` → 每个用例都被当成"前置生成也失败"跳过，
 *    于是整段识别验证**静默空转**、却仍然报"全部通过"。故此处显式分开取。
 */
const decodeSpec = new Map(fixtures.decodes.map((item) => [item.name, item]))

/**
 * 识别段**不参与 imgSource 逐字节比对**的用例（白名单，必须恰好等于下列集合）。
 * 见循环内 `DECODE_BYTE_WHITELIST` 分支的备注。
 */
const DECODE_BYTE_WHITELIST = new Set(['dec-solid'])

let passed = 0
const failures = []
const skipped = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n  期望: ${JSON.stringify(expected)}\n  实际: ${JSON.stringify(actual)}`)
  }
}

/**
 * 聚合断言的纯函数形式：差异集合为空即通过。
 * 失败时把**全部**差异明细列出来 —— 这正是"差异集合恰好等于白名单"的口径。
 */
function report(name, diffs) {
  if (diffs.length === 0) {
    passed += 1
  } else {
    failures.push(`${name}（${diffs.length} 条差异）\n  ${diffs.join('\n  ')}`)
  }
}

function skip(name, reason) {
  skipped.push(`${name}（${reason}）`)
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms))
const sha256 = (buffer) => createHash('sha256').update(buffer).digest('hex')

/* -------------------------------------------------------------------------- */
/* 最小 PNG 编码器                                                            */
/* -------------------------------------------------------------------------- */
/* 只为造一张"纯色、不含条码"的图，复刻基准里的 dec-solid（旧预言机用 GDI+ 画的
 * 32bppArgb 纯色位图）。自己写而不是引依赖：Node 侧没有图像库，而这里只需要
 * "一个合法 PNG" 这一个能力，40 行足够，且字节完全确定。                        */

const CRC_TABLE = (() => {
  const table = new Int32Array(256)
  for (let n = 0; n < 256; n += 1) {
    let c = n
    for (let k = 0; k < 8; k += 1) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1
    table[n] = c
  }
  return table
})()

function crc32(buffer) {
  let c = -1
  for (let i = 0; i < buffer.length; i += 1) c = CRC_TABLE[(c ^ buffer[i]) & 0xff] ^ (c >>> 8)
  return (c ^ -1) >>> 0
}

function pngChunk(type, data) {
  const body = Buffer.concat([Buffer.from(type, 'latin1'), data])
  const out = Buffer.alloc(body.length + 8)
  out.writeUInt32BE(data.length, 0)
  body.copy(out, 4)
  out.writeUInt32BE(crc32(body), body.length + 4)
  return out
}

/** 纯色 RGBA PNG（color type 6，与 GDI+ 存 32bppArgb 的形状一致）。 */
function solidPng(width, height, [a, r, g, b]) {
  const stride = width * 4 + 1
  const raw = Buffer.alloc(stride * height)
  for (let y = 0; y < height; y += 1) {
    const row = y * stride
    raw[row] = 0 // filter: None
    for (let x = 0; x < width; x += 1) {
      const p = row + 1 + x * 4
      raw[p] = r
      raw[p + 1] = g
      raw[p + 2] = b
      raw[p + 3] = a
    }
  }

  const ihdr = Buffer.alloc(13)
  ihdr.writeUInt32BE(width, 0)
  ihdr.writeUInt32BE(height, 4)
  ihdr[8] = 8 // bit depth
  ihdr[9] = 6 // color type: truecolor + alpha
  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    pngChunk('IHDR', ihdr),
    pngChunk('IDAT', deflateSync(raw)),
    pngChunk('IEND', Buffer.alloc(0)),
  ])
}

/** 夹具里的颜色名 → `#AARRGGBB`（WPF `Color.ToString()` 口径，也是宿主接口的口径）。 */
function argbOf(name) {
  const c = colorMap.get(name)
  const hex = (value) => value.toString(16).padStart(2, '0').toUpperCase()
  return `#${hex(c.a)}${hex(c.r)}${hex(c.g)}${hex(c.b)}`
}

/**
 * 夹具 → 宿主 `BarcodeGenerate` 的入参。
 *
 * ⚠️ 这里**有意不做**"条形码页签传空级别"的替换：直调宿主是为了与预言机逐字节对齐，
 * 必须原样喂夹具里的 `errorLevel`。页面的那条口径由 UI 段（`bar-code128-null`）单独盯。
 */
function buildInput(name) {
  const c = fixtures.encodes.find((item) => item.name === name)
  return {
    content: c.content,
    format: c.format,
    foreground: argbOf(c.foreground),
    background: argbOf(c.background),
    width: c.width,
    height: c.height,
    margin: c.margin,
    errorLevel: c.errorLevel,
    logoPath: c.logo ? logoPath : null,
  }
}

/* -------------------------------------------------------------------------- */
/* 页面内测试辅助（注入一次，后续表达式复用）                                     */
/* -------------------------------------------------------------------------- */

const PAGE_HELPERS = `(function () {
  const visible = (selector) => [...document.querySelectorAll(selector)].filter((el) => el.offsetParent !== null)
  window.__qr = {
    visible: visible,
    /** 当前**可见**的页签容器（el-tabs 用 v-show，隐藏页签 offsetParent 为 null） */
    activePane: () => [...document.querySelectorAll('.el-tab-pane')].find((p) => p.offsetParent !== null) || null,
    tab: (label) => {
      const item = visible('.el-tabs__item').find((el) => el.textContent.trim() === label)
      if (!item) return false
      item.click()
      return true
    },
    /** 展开某个范围内的 el-select（先 mousedown 再 click，popper 才稳定） */
    openSelect: (scopeSelector) => {
      const box = document.querySelector(scopeSelector)
      if (!box) return false
      const wrapper = box.querySelector('.el-select__wrapper') || box.querySelector('.el-select')
      if (!wrapper) return false
      wrapper.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }))
      wrapper.click()
      return true
    },
    /** 可见的 popper（🔴 popper 常驻 DOM，隐藏的带 aria-hidden="true"） */
    poppers: () =>
      [...document.querySelectorAll('.el-select-dropdown')].filter(
        (p) => p.getAttribute('aria-hidden') !== 'true' && p.offsetParent !== null,
      ),
    /**
     * 在可见 popper 里点条目。
     * 🔴 多个 select 的 popper 会同时存在于 DOM，所以必须"按可见 + 含目标文案"筛，
     *    不能取第一个（早期吃过的坑）。
     */
    pickOption: (label) => {
      for (const popper of window.__qr.poppers()) {
        const item = [...popper.querySelectorAll('.el-select-dropdown__item')].find(
          (el) => el.textContent.trim() === label,
        )
        if (item) {
          item.click()
          return true
        }
      }
      return false
    },
    optionCount: () => {
      const popper = window.__qr.poppers()[0]
      return popper ? popper.querySelectorAll('.el-select-dropdown__item').length : -1
    },
    setInput: (el, value) => {
      if (!el) return false
      const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set
      setter.call(el, value)
      el.dispatchEvent(new Event('input', { bubbles: true }))
      el.dispatchEvent(new Event('change', { bubbles: true }))
      return true
    },
    contentInput: () => {
      const pane = window.__qr.activePane()
      return pane ? pane.querySelector('.content-input input') : null
    },
    clickButton: (text) => {
      const scope = window.__qr.activePane() || document
      const btn = [...scope.querySelectorAll('button')].find(
        (b) => b.textContent.trim() === text && b.offsetParent !== null,
      )
      if (!btn) return false
      btn.click()
      return true
    },
    /** 页签里的参数快照（宽度/高度/边距/下拉显示值），对着旧 VM 默认值核 */
    paramSnapshot: () => {
      const pane = window.__qr.activePane()
      if (!pane) return ''
      const nums = [...pane.querySelectorAll('.el-input-number input')].map((el) => el.value)
      const type = (pane.querySelector('.el-select')?.textContent || '').trim()
      return [nums[0], nums[1], nums[2], type].join('|')
    },
    previewImage: () => {
      const pane = window.__qr.activePane()
      return pane ? pane.querySelector('.preview-image') : null
    },
    previewTransform: () => {
      const img = window.__qr.previewImage()
      return img ? img.style.transform : null
    },
    previewSource: () => {
      const img = window.__qr.previewImage()
      return img ? img.getAttribute('src') : null
    },
    /** 预览图字节的 SHA256 —— 与预言机基准逐字节比对用 */
    previewSha: async () => {
      const img = window.__qr.previewImage()
      if (!img) return null
      const src = img.getAttribute('src') || ''
      const comma = src.indexOf(',')
      if (comma < 0) return null
      const bytes = Uint8Array.from(atob(src.slice(comma + 1)), (ch) => ch.charCodeAt(0))
      const digest = await crypto.subtle.digest('SHA-256', bytes)
      return [...new Uint8Array(digest)].map((b) => b.toString(16).padStart(2, '0')).join('')
    },
    /**
     * 探针：在预览图上派发一次 pointerdown，看组件有没有去调 setPointerCapture。
     * 🔴 这是"处理器真的挂上了"的**确定性**证据 —— 旧 UIElementMoveManager 是静态单例，
     *    DragMove 只认第一个元素，第二个图**完全没有**事件处理器（拖不动）。
     *    直接比 transform 是否变化会受 CheckBounds 的钳制影响（容器小就钳成 0），
     *    不如探针稳。
     * 顺带把 pointerup 也发掉，别把 dragging 状态留着。
     */
    probePointerDown: () => {
      const img = window.__qr.previewImage()
      if (!img) return null
      let captured = null
      img.setPointerCapture = (id) => { captured = id }
      img.hasPointerCapture = () => true
      img.releasePointerCapture = () => {}
      const base = { bubbles: true, cancelable: true, pointerId: 11, pointerType: 'mouse', isPrimary: true, clientX: 5, clientY: 5 }
      img.dispatchEvent(new PointerEvent('pointerdown', { ...base, button: 0, buttons: 1 }))
      img.dispatchEvent(new PointerEvent('pointerup', { ...base, button: 0, buttons: 0 }))
      return captured
    },
    /** 合成拖拽（绕开 setPointerCapture：合成 PointerEvent 没有活动指针，真调会抛 NotFoundError） */
    dragPreview: (dx, dy) => {
      const img = window.__qr.previewImage()
      if (!img) return false
      img.setPointerCapture = () => {}
      img.hasPointerCapture = () => true
      img.releasePointerCapture = () => {}
      const rect = img.getBoundingClientRect()
      const x = rect.left + rect.width / 2
      const y = rect.top + rect.height / 2
      const send = (type, cx, cy, buttons) =>
        img.dispatchEvent(
          new PointerEvent(type, {
            bubbles: true, cancelable: true, pointerId: 1, pointerType: 'mouse',
            isPrimary: true, button: type === 'pointermove' ? -1 : 0, buttons,
            clientX: cx, clientY: cy,
          }),
        )
      send('pointerdown', x, y, 1)
      send('pointermove', x + dx, y + dy, 1)
      send('pointerup', x + dx, y + dy, 0)
      return true
    },
    notifications: () =>
      [...document.querySelectorAll('.el-notification')].map((el) => el.textContent.trim()).join('|'),
    closeAll: () => {
      document.querySelectorAll('.el-message, .el-notification').forEach((el) => el.remove())
      return true
    },
    /** 在历史区右键（旧 XAML 的 ContextMenu 挂在整个 ListView 上，不是逐行） */
    contextClickHistory: () => {
      const card = window.__qr.activePane()?.querySelector('.history')
      if (!card) return false
      const box = card.getBoundingClientRect()
      card.dispatchEvent(
        new MouseEvent('contextmenu', {
          bubbles: true, cancelable: true,
          clientX: Math.round(box.left + 20), clientY: Math.round(box.top + 40),
        }),
      )
      return true
    },
    ctxMenuVisible: () => !!document.querySelector('.ctx-menu'),
    clickCtxDelete: () => {
      const item = document.querySelector('.ctx-menu .ctx-item')
      if (!item) return false
      item.click()
      return true
    },
  }
  return 'ok'
})()`

/* -------------------------------------------------------------------------- */
/* 主流程                                                                      */
/* -------------------------------------------------------------------------- */

let cdp = null
let insertedId = null
const generated = new Map() // encode 夹具名 -> 新宿主产出的 PNG base64

const ev = (expression) => cdp.ev(expression)
const native = (method, ...args) => cdp.callNative(method, ...args)

async function waitFor(expression, predicate, timeoutMs = 8000) {
  const deadline = Date.now() + timeoutMs
  let last = null
  while (Date.now() < deadline) {
    try {
      last = await ev(expression)
      if (predicate(last)) return last
    } catch {
      // 元素/状态还没就绪时表达式会抛，继续轮询
    }
    await sleep(120)
  }
  return last
}

try {
  cdp = await connectCdp(port, { callTimeoutMs: 60000 })
} catch (cause) {
  skip('页面接线与宿主桥接', `未连上宿主调试端口（${cause.message}）`)
}

if (cdp) {
  rmSync(workDir, { recursive: true, force: true })
  mkdirSync(workDir, { recursive: true })

  /* ======================================================================= */
  /* ① 静态清单                                                              */
  /* ======================================================================= */

  const catalog = await native('BarcodeFormats')
  check('格式清单调用成功', catalog.ok, true)

  const catalogDiffs = []
  if (catalog.data.formats.length !== reference.formats.length) {
    catalogDiffs.push(`条目数 期望 ${reference.formats.length} 实际 ${catalog.data.formats.length}`)
  }
  reference.formats.forEach((name, index) => {
    if (catalog.data.formats[index] !== name) {
      catalogDiffs.push(`[${index}] 期望 ${name} 实际 ${catalog.data.formats[index]}`)
    }
  })
  report('格式清单与基准逐项一致（顺序一致 —— 即下拉框可见顺序）', catalogDiffs)
  check('已排除 QR_CODE（它由二维码页签独占）', catalog.data.formats.includes('QR_CODE'), false)

  const levelDiffs = reference.errorLevelNames
    .map((item, index) =>
      catalog.data.errorLevels[index] === item.text
        ? null
        : `[${index}] 期望 ${item.text} 实际 ${catalog.data.errorLevels[index]}`,
    )
    .filter(Boolean)
  report('纠错级别顺序 = 旧 XAML 的 M→L→H→Q（非自然序，用户看到的次序不能变）', levelDiffs)

  /* ======================================================================= */
  /* ② 生成 —— 逐字节                                                        */
  /* ======================================================================= */

  const byteDiffs = []
  const failureDiffs = []
  const emptyDiffs = []
  let byteChecked = 0
  let failureChecked = 0
  let emptyChecked = 0

  for (const item of reference.encode) {
    const result = await native('BarcodeGenerate', JSON.stringify(buildInput(item.name)))

    // ---- 基准里也失败的用例：失败集合必须恰好对上（± 外层包装） ----
    if (!item.ok) {
      failureChecked += 1
      if (result.ok !== false) {
        failureDiffs.push(`${item.name}: 期望 ok:false，实际 ok:true`)
        continue
      }
      // 只核对"失败原因类别"：本实现统一走 BridgeResult，不照搬 .NET 异常类型名
      const marker = item.error.startsWith('InvalidCastException')
        ? 'IConvertible'
        : item.error.replace(/^[A-Za-z]+Exception: /, '')
      if (!String(result.message ?? '').includes(marker)) {
        failureDiffs.push(`${item.name}: 失败原因里找不到「${marker}」，实际 message=${result.message}`)
      }
      continue
    }

    // ---- 有意差异①：空内容，基准"返回空串"，本实现明确拒绝 ----
    if (item.empty) {
      emptyChecked += 1
      if (result.ok !== false || result.code !== 'EmptyContent') {
        emptyDiffs.push(`${item.name}: 应回 ok:false/EmptyContent，实际 ${JSON.stringify(result)}`)
      }
      continue
    }

    // ---- 逐字节 ----
    byteChecked += 1
    if (result.ok !== true) {
      byteDiffs.push(`${item.name}: 生成失败 ${result.code} ${result.message}`)
      continue
    }

    const bytes = Buffer.from(result.data.base64, 'base64')
    generated.set(item.name, result.data.base64)

    if (sha256(bytes) !== item.sha256) {
      byteDiffs.push(
        `${item.name}: SHA256 期望 ${item.sha256.slice(0, 16)}… 实际 ${sha256(bytes).slice(0, 16)}…`,
      )
    }
    if (result.data.base64.length !== item.base64Len) {
      byteDiffs.push(`${item.name}: Base64 长度 期望 ${item.base64Len} 实际 ${result.data.base64.length}`)
    }
    if (result.data.width !== item.pngWidth || result.data.height !== item.pngHeight) {
      byteDiffs.push(
        `${item.name}: 像素尺寸 期望 ${item.pngWidth}x${item.pngHeight} 实际 ${result.data.width}x${result.data.height}`,
      )
    }
  }

  report(`生成出图 SHA256 逐字节等于基准（${byteChecked} 例，白名单为空）`, byteDiffs)
  report(`生成失败集合恰好等于基准（${failureChecked} 例）`, failureDiffs)
  report(`空内容被明确拒绝（${emptyChecked} 例，有意差异①）`, emptyDiffs)
  check('空内容用例数 = 基准里的 empty 条数', emptyChecked, reference.encode.filter((e) => e.empty).length)

  // 单点采样：失败时一眼能定位到是哪一类
  check('qr-default 出图长度 = 基准', generated.get('qr-default')?.length, encodeRef.get('qr-default').base64Len)
  check('带 Logo 合成（qr-logo）出图长度 = 基准', generated.get('qr-logo')?.length, encodeRef.get('qr-logo').base64Len)
  check('大图（1024²）出图长度 = 基准', generated.get('qr-big')?.length, encodeRef.get('qr-big').base64Len)
  check('基准事实：最小尺寸请求 20 高，ZXing 实际出 21', encodeRef.get('qr-min-size').pngHeight, 21)
  check('基准事实：PLESSEY 请求 300 宽，ZXing 自行加宽到 1029', encodeRef.get('bar-plessey').pngWidth, 1029)
  check(
    'PLESSEY 新实现同样被加宽（故前端必须按真实尺寸算预览缩放）',
    (await native('BarcodeGenerate', JSON.stringify(buildInput('bar-plessey')))).data.width,
    1029,
  )
  check(
    'AZTEC + 非空级别两侧都失败（有意差异④）',
    (await native('BarcodeGenerate', JSON.stringify(buildInput('qr-aztec')))).ok,
    false,
  )
  check(
    'AZTEC + 空级别能生成（这就是"条形码页签必须传空级别"的原因）',
    (await native('BarcodeGenerate', JSON.stringify(buildInput('bar-aztec-null')))).ok,
    true,
  )

  /* ======================================================================= */
  /* ③ 识别                                                                  */
  /* ======================================================================= */

  const decodeDiffs = []
  let decodeChecked = 0
  let decodeSkipped = 0
  const byteWhitelisted = []

  for (const item of reference.decode) {
    const spec = decodeSpec.get(item.name) ?? {}

    // ---- 有意差异③：路径不存在 ----
    if (spec.kind === 'missing') {
      const missingPath = join(workDir, 'definitely-missing-file.png')
      rmSync(missingPath, { force: true })
      const result = await native('BarcodeDecode', JSON.stringify({ path: missingPath }))
      decodeChecked += 1
      check('图片不存在时回可读失败（有意差异③）', `${result.ok}/${result.code}`, 'false/ImageLoadFailed')
      continue
    }

    let imagePath
    if (spec.kind === 'solid') {
      imagePath = join(workDir, 'dec-solid.png')
      writeFileSync(imagePath, solidPng(spec.width, spec.height, spec.argb))
    } else {
      const base64 = generated.get(spec.fromEncode)
      if (!base64) {
        decodeSkipped += 1
        skip(`识别 ${item.name}`, `前置生成 ${spec.fromEncode} 在基准里也失败（没图可比）`)
        continue
      }
      imagePath = join(workDir, `${item.name}.png`)
      writeFileSync(imagePath, Buffer.from(base64, 'base64'))
    }

    const result = await native('BarcodeDecode', JSON.stringify({ path: imagePath }))
    decodeChecked += 1

    if (result.ok !== item.ok) {
      decodeDiffs.push(`${item.name}: ok 期望 ${item.ok} 实际 ${result.ok}（${result.message ?? ''}）`)
      continue
    }
    if (item.ok !== true) continue

    if (result.data.found !== item.found) {
      decodeDiffs.push(`${item.name}: found 期望 ${item.found} 实际 ${result.data.found}`)
    }
    if (result.data.format !== (item.format ?? '')) {
      decodeDiffs.push(
        `${item.name}: format 期望 ${JSON.stringify(item.format ?? '')} 实际 ${JSON.stringify(result.data.format)}`,
      )
    }
    if (result.data.text !== (item.text ?? '')) {
      decodeDiffs.push(
        `${item.name}: text 期望 ${JSON.stringify(item.text ?? '')} 实际 ${JSON.stringify(result.data.text)}`,
      )
    }

    // 识别路径 = 源图 GDI+ 解码 → PNG 重编码（= 旧 `ImageHelper.BitmapToBase64`），故同样可逐字节
    if (DECODE_BYTE_WHITELIST.has(item.name)) {
      // ⚠️ 白名单：这条的夹具是脚本现画的纯色 PNG，与预言机用 GDI+ 画的那张
      //    "像素相同、PNG 块结构不同"，GDI+ 重新编码时可能选不同位深/过滤器，
      //    字节数必然不同。它不是迁移判据（用户可见行为是"无码图不报错、found:false"），
      //    故只比结果与像素尺寸、不比字节。
      byteWhitelisted.push(item.name)
      if (result.data.width !== spec.width || result.data.height !== spec.height) {
        decodeDiffs.push(
          `${item.name}: 像素尺寸 期望 ${spec.width}x${spec.height} 实际 ${result.data.width}x${result.data.height}`,
        )
      }
      continue
    }

    // 🔴 `imgSourceLen` 是**Base64 字符数**（旧 `BitmapToBase64(...).Length`），不是字节数
    if (result.data.base64.length !== item.imgSourceLen) {
      decodeDiffs.push(`${item.name}: imgSource Base64 长度 期望 ${item.imgSourceLen} 实际 ${result.data.base64.length}`)
    }
    if (sha256(Buffer.from(result.data.base64, 'base64')) !== item.imgSourceSha256) {
      decodeDiffs.push(`${item.name}: imgSource SHA256 不一致`)
    }
  }

  report(`识别结果与基准一致（${decodeChecked} 例，含源图 PNG 逐字节）`, decodeDiffs)
  // 🔴 防"空转也报通过"：用例数必须补齐，且跳过只允许那一条（前置生成在基准里就失败）
  check('识别用例全覆盖（检查数 + 跳过数 = 基准条数）', decodeChecked + decodeSkipped, reference.decode.length)
  check('只允许跳过 1 条（dec-qr-aztec：前置生成在基准里也失败）', decodeSkipped, 1)
  check('字节比对白名单恰好命中', byteWhitelisted.length, DECODE_BYTE_WHITELIST.size)
  report(
    '  …白名单内容',
    [...DECODE_BYTE_WHITELIST]
      .filter((name) => !byteWhitelisted.includes(name))
      .map((name) => `白名单里的 ${name} 未被命中`),
  )

  // 基准里的几处"识别不出"事实（不是缺陷，但改动了就是行为差异）
  check('基准事实：EAN_13 识别不出', decodeRef.get('dec-bar-ean13').found, false)
  check('基准事实：UPC_A 识别不出', decodeRef.get('dec-bar-upca').found, false)
  check('基准事实：UPC_E 识别不出', decodeRef.get('dec-bar-upce').found, false)
  check('基准事实：MSI 识别不出', decodeRef.get('dec-bar-msi').found, false)
  check('基准事实：全透明背景的二维码识别不出', decodeRef.get('dec-qr-transparent').found, false)
  check('基准事实：EAN_8 能识别且回带校验位', decodeRef.get('dec-bar-ean8').text, '12345670')
  check('基准事实：半透明背景的二维码能识别', decodeRef.get('dec-qr-half-alpha').found, true)
  check('纯色图不报错、只是 found:false', decodeRef.get('dec-solid').found, false)

  /* ======================================================================= */
  /* ④ 本地图片仓库                                                          */
  /* ======================================================================= */

  const sampleBase64 = generated.get('qr-default')
  const store1 = await native('BarcodeStoreImage', sampleBase64)
  check('存图成功', store1.ok, true)

  const storedPath = store1.data.path
  check('入库值是相对路径（BarCode\\<32 位十六进制>.png）', /^BarCode\\[0-9a-f]{32}\.png$/.test(storedPath), true)
  check('图片文件确实落盘', existsSync(join(storeRoot, storedPath)), true)

  const store2 = await native('BarcodeStoreImage', sampleBase64)
  check('同内容重复存图去重（落同一文件）', store2.data.path, storedPath)

  const read1 = await native('BarcodeReadImage', storedPath)
  check('按相对路径读回', `${read1.ok}/${read1.data.found}`, 'true/true')
  const readBytes = Buffer.from(read1.data.base64, 'base64')
  check('读回的是 PNG', readBytes.subarray(0, 4).toString('hex'), '89504e47')
  check('读回的长度与落盘文件一致', readBytes.length, readFileSync(join(storeRoot, storedPath)).length)

  const store3 = await native('BarcodeStoreImage', read1.data.base64)
  check('「读回再存」幂等（同路径）', store3.data.path, storedPath)

  const escaped = await native('BarcodeReadImage', 'BarCode\\..\\..\\win.ini')
  check('路径越界被拒绝（共享库里的恶意路径不能变成任意文件读取）', escaped.data.found, false)

  const missing = await native('BarcodeReadImage', 'BarCode\\ffffffffffffffffffffffffffffffff.png')
  check('文件不存在的行回 found:false（前端据此回退重生成缩略图）', `${missing.ok}/${missing.data.found}`, 'true/false')

  check('删除图成功', (await native('BarcodeDeleteImage', storedPath)).data.removed, true)
  check('删除后读不回来', (await native('BarcodeReadImage', storedPath)).data.found, false)

  /* ======================================================================= */
  /* ⑤ 另存为的编码器怪癖                                                    */
  /* ======================================================================= */

  const probeBase64 = generated.get('qr-default')
  const saveDiffs = []
  for (const [ext, item] of saveRef) {
    const target = join(workDir, `saveprobe${ext}`)
    rmSync(target, { force: true })
    const result = await native('BarcodeSaveToFile', probeBase64, target)
    if (result.ok !== true) {
      saveDiffs.push(`${ext || '(无扩展名)'}: 另存失败 ${result.code} ${result.message}`)
      continue
    }

    const bytes = readFileSync(target)
    const magic = bytes.subarray(0, Math.min(8, bytes.length)).toString('hex')
    if (magic !== item.magic) {
      saveDiffs.push(`${ext || '(无扩展名)'}: magic 期望 ${item.magic} 实际 ${magic}`)
    }
    if (bytes.length !== item.length) {
      saveDiffs.push(`${ext || '(无扩展名)'}: 长度 期望 ${item.length} 实际 ${bytes.length}`)
    }
  }

  report(`另存为逐字节等于基准（${saveRef.size} 个扩展名）`, saveDiffs)
  check(
    '🔴 怪癖复刻：.bmp 落成 JPEG（magic ffd8ffe0）',
    readFileSync(join(workDir, 'saveprobe.bmp')).subarray(0, 4).toString('hex'),
    'ffd8ffe0',
  )
  check(
    '🔴 怪癖复刻：.png 落成 PNG',
    readFileSync(join(workDir, 'saveprobe.png')).subarray(0, 4).toString('hex'),
    '89504e47',
  )

  /* ======================================================================= */
  /* ⑥ 页面接线                                                              */
  /* ======================================================================= */

  await cdp.reload()
  await cdp.ev(`location.hash = '#/encoding/qrcode'; 'ok'`)

  check('页面挂载', await waitFor(`!!document.querySelector('.qrcode-page')`, (v) => v === true, 10000), true)
  check('注入页面测试辅助', await ev(PAGE_HELPERS), 'ok')

  const tabLabels = await ev(`window.__qr.visible('.el-tabs__item').map((el) => el.textContent.trim())`)
  report(
    '三个页签文案与旧 XAML 一致',
    ['生成(条形码)', '生成(二维码)', '识别(条形码/二维码)']
      .map((label, index) => (tabLabels[index] === label ? null : `[${index}] 期望 ${label} 实际 ${tabLabels[index]}`))
      .filter(Boolean),
  )

  check(
    '条形码页内容输入框存在（🔴 首屏未点任何页签即渲染 —— 盯 el-tabs 的 name/v-model 类型不一致缺陷）',
    await waitFor(`window.__qr.contentInput() !== null`, (v) => v === true, 8000),
    true,
  )
  report(
    '条形码页默认参数 = 旧 VM（300×100 边距 2、格式 CODE_128）',
    (await ev(`window.__qr.paramSnapshot()`))
      .split('|')
      .map((actual, index) => {
        const expected = ['300', '100', '2', 'CODE_128'][index]
        return actual === expected ? null : `[${index}] 期望 ${expected} 实际 ${actual}`
      })
      .filter(Boolean),
  )

  check('展开格式下拉', await ev(`window.__qr.openSelect('.params')`), true)
  check(
    `格式下拉项数 = 基准清单长度（${reference.formats.length}）`,
    await waitFor(`window.__qr.optionCount()`, (v) => v > 0, 4000),
    reference.formats.length,
  )

  // ---- 生成条形码 → 与基准逐字节 ----
  check('写入条形码内容 ABC-1234', await ev(`window.__qr.setInput(window.__qr.contentInput(), 'ABC-1234')`), true)
  await sleep(200)
  check('点「生成条码」', await ev(`window.__qr.clickButton('生成条码')`), true)
  const barSha = await waitFor(`window.__qr.previewSha()`, (v) => typeof v === 'string', 12000)
  check(
    '条形码出图 SHA256 = 基准（页面口径：条形码页签传空纠错级别）',
    barSha,
    encodeRef.get('bar-code128-null').sha256,
  )
  check('预览是 PNG data URL', await ev(`(window.__qr.previewSource() || '').slice(0, 22)`), 'data:image/png;base64,')

  // ---- 拖拽缩放：两个页签必须各自独立 ----
  check('条形码预览的事件处理器已挂上', await ev(`window.__qr.probePointerDown()`), 11)
  const barBefore = await ev(`window.__qr.previewTransform()`)
  check('拖动条形码预览', await ev(`window.__qr.dragPreview(10, 10)`), true)
  await sleep(150)
  const barAfter = await ev(`window.__qr.previewTransform()`)
  check('条形码预览 transform 随拖拽变化', barAfter !== barBefore, true)

  // ---- 长度校验文案（旧版在 try 之前，不进异常分支）----
  await ev(`window.__qr.closeAll()`)
  check('展开格式下拉（第二次）', await ev(`window.__qr.openSelect('.params')`), true)
  check('选中 EAN_13', await waitFor(`window.__qr.pickOption('EAN_13')`, (v) => v === true, 4000), true)
  await sleep(250)
  check('写入 5 位数字', await ev(`window.__qr.setInput(window.__qr.contentInput(), '12345')`), true)
  await sleep(200)
  check('点「生成条码」', await ev(`window.__qr.clickButton('生成条码')`), true)
  const lengthNotice = await waitFor(
    `window.__qr.notifications()`,
    (v) => typeof v === 'string' && v.length > 0,
    4000,
  )
  check(
    'EAN_13 长度校验文案逐字等于旧版（含结尾英文句点）',
    typeof lengthNotice === 'string' && lengthNotice.includes('输入信息必须是12位数字，不能有字母.'),
    true,
  )

  // ---- 数字校验（旧 NumberValidationRule 的红色错误态）----
  await ev(`window.__qr.closeAll()`)
  check('写入非法数字 1a2', await ev(`window.__qr.setInput(window.__qr.contentInput(), '1a2')`), true)
  await sleep(200)
  check(
    '非法输入标红',
    await ev(`!!window.__qr.activePane()?.querySelector('.content-invalid')`),
    true,
  )
  check('写入全角数字 １２３', await ev(`window.__qr.setInput(window.__qr.contentInput(), '１２３')`), true)
  await sleep(200)
  check(
    '全角数字合法（.NET \\d 是 Unicode 语义，不是 [0-9]）',
    await ev(`!!window.__qr.activePane()?.querySelector('.content-invalid')`),
    false,
  )

  // ---- 生成二维码 → 与基准逐字节 ----
  await ev(`window.__qr.closeAll()`)
  check('切到二维码页签', await ev(`window.__qr.tab('生成(二维码)')`), true)
  check('二维码页内容输入框存在', await waitFor(`window.__qr.contentInput() !== null`, (v) => v === true, 8000), true)
  report(
    '二维码页默认参数 = 旧 VM（300×300 边距 2、容错 H）',
    (await ev(`window.__qr.paramSnapshot()`))
      .split('|')
      .map((actual, index) => {
        const expected = ['300', '300', '2', 'H'][index]
        return actual === expected ? null : `[${index}] 期望 ${expected} 实际 ${actual}`
      })
      .filter(Boolean),
  )
  check(
    '写入二维码内容（默认前景 #FF000000 / 背景 #FFFFFFFF，与基准同参）',
    await ev(`window.__qr.setInput(window.__qr.contentInput(), '你好，世界 Hello 123')`),
    true,
  )
  await sleep(200)
  check('点「生成」', await ev(`window.__qr.clickButton('生成')`), true)
  const qrSha = await waitFor(`window.__qr.previewSha()`, (v) => typeof v === 'string', 15000)
  check('二维码出图 SHA256 = 基准（页面接线口径）', qrSha, encodeRef.get('qr-default').sha256)

  // 🔴 旧 UIElementMoveManager 是静态单例：DragMove 只认第一个元素，第二个图完全拖不动，
  //    而且两者还共用同一份 scaleTransform/translateTransform。这里逐条盯。
  check('二维码预览的事件处理器已挂上（旧版此处为 null）', await ev(`window.__qr.probePointerDown()`), 11)
  const qrBefore = await ev(`window.__qr.previewTransform()`)
  check('拖动二维码预览', await ev(`window.__qr.dragPreview(10, 10)`), true)
  await sleep(150)
  const qrAfter = await ev(`window.__qr.previewTransform()`)
  check('🔴 第二个预览图也能拖（旧静态单例的坑已消）', qrAfter !== qrBefore, true)

  check('切回条形码页签', await ev(`window.__qr.tab('生成(条形码)')`), true)
  await sleep(250)
  check('🔴 两个预览图的 transform 互不影响（旧版共用同一份 Transform）', await ev(`window.__qr.previewTransform()`), barAfter)

  // ---- 识别页签 ----
  check('切到识别页签', await ev(`window.__qr.tab('识别(条形码/二维码)')`), true)
  check(
    '识别页有摄像头卡片',
    await waitFor(`!!window.__qr.activePane().querySelector('.camera-card')`, (v) => v === true, 8000),
    true,
  )
  check('未选图时点「解析」', await ev(`window.__qr.clickButton('解析')`), true)
  const decodeNotice = await waitFor(
    `window.__qr.notifications()`,
    (v) => typeof v === 'string' && v.length > 0,
    4000,
  )
  check(
    '未选图提示逐字等于旧版',
    typeof decodeNotice === 'string' && decodeNotice.includes('请先选择一张图片.'),
    true,
  )

  // ---- 历史区右键菜单（旧 XAML 的 ContextMenu 挂在整个 ListView 上）----
  await ev(`window.__qr.closeAll()`)
  check('在历史区右键', await ev(`window.__qr.contextClickHistory()`), true)
  check('右键菜单出现', await waitFor(`window.__qr.ctxMenuVisible()`, (v) => v === true, 3000), true)
  check('点菜单里的「删除」', await ev(`window.__qr.clickCtxDelete()`), true)
  const deleteNotice = await waitFor(
    `window.__qr.notifications()`,
    (v) => typeof v === 'string' && v.length > 0,
    4000,
  )
  check(
    '未选中行时提示逐字等于旧版（旧版无确认框、直接删）',
    typeof deleteNotice === 'string' && deleteNotice.includes('请先选中一条数据.'),
    true,
  )
  await ev(`window.__qr.closeAll()`)

  /* ======================================================================= */
  /* ⑦ 真实入库（盯两处 DDL）                                                */
  /* ======================================================================= */

  // 300 个字 —— 旧列是 varchar(255)，在远程库 STRICT_TRANS_TABLES 下必抛 1406
  const longContent = `__e2e_qrcode__${'长'.repeat(300)}`
  const payload = {
    content: longContent,
    picUrl: null,
    codeType: 1, // CodeTypeEnum.BarCode
    width: 300,
    height: 100,
    margin: 2,
    foreground: '#FF000000',
    background: '#FFFFFFFF',
    errorLevel: 'H',
    logoSource: null,
    imgSource: 'BarCode\\00000000000000000000000000000000.png',
    barcodeType: 'EAN_13',
    createTime: '2026-10-10T12:00:00',
  }

  const inserted = await native('DataInsert', 'BarCode_Info', JSON.stringify(payload))
  check('入库成功（Content 已放宽为 text，300 字符不再触发 1406）', inserted.ok, true)

  if (inserted.ok) {
    insertedId = inserted.data.id
    const listed = await native('DataList', 'BarCode_Info')
    const row = listed.data.rows.find((item) => item.id === insertedId)
    check('能在表里读回刚插入的行', !!row, true)
    check('长内容完整往返（text 列未被截断）', row?.content === longContent, true)
    check('🔴 BarcodeType 如实落库（旧实体里是字段 → 从不落库、恒 CODE_128）', row?.barcodeType, 'EAN_13')
    check('ImgSource 存相对路径（旧版存 Base64 必失败）', row?.imgSource, payload.imgSource)
    check('枚举按整数落库', row?.codeType, 1)
    // 桥接 JSON 用 `DefaultIgnoreCondition = WhenWritingNull`，NULL 列会**整个键消失**
    // → 因此"如实落 NULL"表现为 `null | undefined`，两者都算通过
    check('可空列如实落 NULL（序列化忽略 null，故表现为缺失键）', row?.logoSource ?? null, null)
  }
}

/* -------------------------------------------------------------------------- */
/* 收尾：尽力清掉 e2e 写入的行，再断开 CDP                                     */
/* -------------------------------------------------------------------------- */

if (cdp && insertedId !== null) {
  try {
    // `data.remove` 返回的是**受影响行数**（`{ removed: 1 }`），不是布尔
    const removed = await cdp.callNative('DataDelete', 'BarCode_Info', String(insertedId))
    check('清理 e2e 入库行', removed.data.removed, 1)
  } catch (cause) {
    failures.push(`⚠️ 清理 e2e 入库行失败，请手工删除 BarCode_Info.Id=${insertedId}：${cause.message}`)
  }
}

if (cdp) {
  try {
    cdp.close()
  } catch {
    // 已断开
  }
}

rmSync(workDir, { recursive: true, force: true })

console.log('')
if (failures.length === 0) {
  const skipNote = skipped.length ? `，跳过 ${skipped.length}` : ''
  console.log(`通过 ${passed}，失败 0${skipNote}`)
  if (skipped.length) {
    console.log('')
    console.log('跳过：')
    for (const item of skipped) console.log(`  · ${item}`)
  }
  console.log('全部通过')
} else {
  console.log(`通过 ${passed}，失败 ${failures.length}`)
  console.log('')
  for (const failure of failures) {
    console.log(`· ${failure}`)
  }
  process.exitCode = 1
}
