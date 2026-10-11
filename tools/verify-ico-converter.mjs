/**
 * Ico 转换（IcoConverterPage）：页面接线验证
 * ----------------------------------------------------------------------------
 * 与 `tools/test-ico.mjs` 的分工：
 *   · `test-ico.mjs`     —— 纯逻辑（不连宿主）：头 22 字节与基准逐字节比对
 *   · 本脚本             —— 页面接线：真实 UI 操作 → 真实落盘 → 读回文件比对
 *
 * 判据：**逐字节全等**，白名单恰好一项 —— 头里 `[14..17]`（内嵌 PNG 字节数）。
 *   旧实现 GDI+ 缩放 + PNG 编码，前端 canvas 缩放 + `toBlob('image/png')`，
 *   两者 PNG 字节数必然不同；头里其余 18 字节必须完全一致。
 *
 * 有意差异（见 README §6.51）：
 *   ① 256x256 —— 基准 `ok:false`（旧版 `> 255` 直接 return false），新实现**允许**它并把宽高记为 0
 *   ② 失败时如实报错 —— 旧 VM 丢弃返回值、无论成败都弹"转换成功"
 *
 * ⚠️ 本脚本只读写 **临时目录**（`.workbuddy/tmp/ico-e2e/`）里的图片副本，
 *    不碰 `tools/fixtures/ico-input.png` 本身（"转换"是输出到源图同目录同名 `.ico`）。
 *
 * 运行：node --experimental-strip-types tools/verify-ico-converter.mjs 9222
 */

import { copyFileSync, existsSync, mkdirSync, readFileSync, rmSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'
import { connectCdp } from './lib/cdp.mjs'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, '..')
const port = process.argv[2] ?? '9222'

const workDir = join(root, '.workbuddy/tmp/ico-e2e')
const sourceImage = join(workDir, 'input.png')
const targetIco = join(workDir, 'input.ico')

const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/ico.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/ico.reference.json'), 'utf8'))
const byName = new Map(reference.map((item) => [item.name, item]))

/** 头里允许不同、不参与比对的字节（内嵌 PNG 的字节数，小端 4 字节）。 */
const LENGTH_FIELD = new Set([14, 15, 16, 17])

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

function skip(name, reason) {
  skipped.push(`${name}（${reason}）`)
}

/**
 * 读回产出文件并与基准的头比对。
 *
 * @returns `{ ok, detail }` —— detail 在失败时给出可读原因
 */
function compareHeader(filePath, caseName) {
  if (!existsSync(filePath)) {
    return { ok: false, detail: '产出文件不存在' }
  }

  const bytes = readFileSync(filePath)
  const ref = byName.get(caseName)
  if (!ref) {
    return { ok: false, detail: `基准缺 ${caseName}` }
  }

  if (bytes.length < 22) {
    return { ok: false, detail: `文件只有 ${bytes.length} 字节，不足一个 ICO 头` }
  }

  // 256 基准里旧版没产出文件，头只能验"新实现的写法"（宽高记 0）
  if (!ref.header) {
    const dims = `${bytes[6]},${bytes[7]}`
    return dims === '0,0'
      ? { ok: true, detail: '' }
      : { ok: false, detail: `256 的宽高应为 0,0，实际 ${dims}` }
  }

  const expected = Uint8Array.from(Buffer.from(ref.header, 'hex'))
  const diffs = []
  for (let i = 0; i < 22; i += 1) {
    if (LENGTH_FIELD.has(i)) continue
    if (bytes[i] !== expected[i]) diffs.push(`byte[${i}] 期望 ${expected[i]} 实际 ${bytes[i]}`)
  }

  return diffs.length === 0 ? { ok: true, detail: '' } : { ok: false, detail: diffs.join('; ') }
}

/** 头里内嵌 PNG 的字节数（小端），用来确认长度字段如实写了。 */
function pngLengthOf(bytes) {
  return (bytes[14] | (bytes[15] << 8) | (bytes[16] << 16) | ((bytes[17] << 24) >>> 0)) >>> 0
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms))

async function waitFor(expression, predicate, timeoutMs = 8000) {
  const deadline = Date.now() + timeoutMs
  let last = null
  while (Date.now() < deadline) {
    try {
      last = await ev(expression)
      if (predicate(last)) return last
    } catch {
      // 等待期间元素还没挂上时表达式会抛，继续轮询
    }
    await sleep(120)
  }
  return last
}

let cdp = null
const ev = (expression) => cdp.ev(expression)

// ---------------------------------------------------------------------------
// 页面段
// ---------------------------------------------------------------------------

try {
  cdp = await connectCdp(port, { callTimeoutMs: 25000 })
} catch (cause) {
  skip('页面接线', `未连上宿主调试端口（${cause.message}）`)
}

if (cdp) {
  // 准备：把 fixture 复制到临时目录，避免"输出到源图同目录"污染 fixtures/
  rmSync(workDir, { recursive: true, force: true })
  mkdirSync(workDir, { recursive: true })
  copyFileSync(join(here, 'fixtures', fixtures.input), sourceImage)
  check('临时源图已就位', existsSync(sourceImage), true)

  const sourcePathJs = JSON.stringify(sourceImage.replace(/\\/g, '/'))

  await cdp.reload()
  await cdp.ev(`location.hash = '#/converters/ico'; 'ok'`)

  // 🔴 reload 之后 Vue Router 的切换是**异步**的 —— 立刻断言必然落空（表现为"页面没挂载"，
  //    而实际上只是还没渲染完）。必须先轮询等挂载，否则后面每一条交互断言都会连带失败。
  const mounted = await waitFor(`!!document.querySelector('.ico')`, (value) => value === true, 10000)
  check('页面挂载', mounted, true)
  check('未选图时显示空态提示', await cdp.ev(`!!document.querySelector('.ico__hint')`), true)

  // ---- ① 路径框输入 → 预览 ----
  const setPath = `(function () {
    const input = document.querySelector('.ico__path input')
    if (!input) return false
    const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set
    setter.call(input, ${sourcePathJs})
    input.dispatchEvent(new Event('input', { bubbles: true }))
    input.dispatchEvent(new Event('change', { bubbles: true }))
    return true
  })()`
  check('路径框可写入', await cdp.ev(setPath), true)

  const hasPreview = await waitFor(
    `(function () {
      const img = document.querySelector('.ico__image')
      return !!img && img.getAttribute('src').startsWith('data:image/')
    })()`,
    (value) => value === true,
  )
  check('输入路径后出现预览（宿主读回 Base64）', hasPreview, true)
  check('空态提示已消失', await cdp.ev(`!!document.querySelector('.ico__hint')`), false)
  check('状态栏显示输出路径', await cdp.ev(`document.querySelector('.ico__status')?.textContent.includes('input.ico') ?? false`), true)

  // ---- ② 未选尺寸 → 如实拒绝 ----
  rmSync(targetIco, { force: true })
  await cdp.ev(`(function () { const b = [...document.querySelectorAll('.ico__bar button')].find((x) => x.textContent.trim() === '转换'); if (b) b.click(); return true })()`)
  const sizeWarn = await waitFor(
    `[...document.querySelectorAll('.el-message')].map((el) => el.textContent.trim()).join('|')`,
    (value) => typeof value === 'string' && value.includes('Ico大小'),
    4000,
  )
  check('未选尺寸时如实提示', typeof sizeWarn === 'string' && sizeWarn.includes('请选择要输出的Ico大小.'), true)
  check('未选尺寸时不产出文件', existsSync(targetIco), false)
  await cdp.ev(`(function () { if (window.ElMessage) window.ElMessage.closeAll(); return true })()`)
  await sleep(200)

  // ---- ③ 选 32x32 → 转换 → 读回文件比对 ----
  const openSize = `(function () {
    const wrapper = document.querySelector('.ico__size .el-select__wrapper') || document.querySelector('.ico__size')
    if (!wrapper) return false
    wrapper.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }))
    wrapper.click()
    return true
  })()`
  check('展开尺寸下拉', await cdp.ev(openSize), true)

  const pickOption = (label) => `(function () {
    const items = [...document.querySelectorAll('.el-select-dropdown__item')]
    const target = items.find((el) => el.textContent.trim() === '${label}')
    if (!target) return false
    target.click()
    return true
  })()`
  const picked32 = await waitFor(pickOption('32x32'), (value) => value === true, 4000)
  check('选中 32x32', picked32, true)
  await sleep(200)

  rmSync(targetIco, { force: true })
  await cdp.ev(`(function () { const b = [...document.querySelectorAll('.ico__bar button')].find((x) => x.textContent.trim() === '转换'); if (b) b.click(); return true })()`)

  const file32 = await waitFor(`1`, () => existsSync(targetIco), 10000)
  void file32
  check('32x32 转换后文件已落盘', existsSync(targetIco), true)

  if (existsSync(targetIco)) {
    const bytes = readFileSync(targetIco)
    const verdict = compareHeader(targetIco, '32x32')
    check('32x32 头 18 字节逐字节等于基准（除长度字段）', verdict.detail || '一致', '一致')
    check('32x32 偏移字段照留 0', [...bytes.slice(18, 22)].join(','), '0,0,0,0')
    check('32x32 宽高字节 = 32', `${bytes[6]},${bytes[7]}`, '32,32')
    check('32x32 类型/数量/位深', `${bytes[2]},${bytes[3]},${bytes[4]},${bytes[12]},${bytes[13]}`, '1,0,1,32,0')
    check('32x32 长度字段等于实际 PNG 段长度', pngLengthOf(bytes), bytes.length - 22)
    check('32x32 文件长度 > 22（含 PNG 段）', bytes.length > 22, true)
  }

  const successMsg = await waitFor(
    `[...document.querySelectorAll('.el-message')].map((el) => el.textContent.trim()).join('|')`,
    (value) => typeof value === 'string' && value.includes('转换成功'),
    4000,
  )
  check('转换成功提示出现', typeof successMsg === 'string' && successMsg.includes('转换成功'), true)
  await cdp.ev(`(function () { if (window.ElMessage) window.ElMessage.closeAll(); return true })()`)
  await sleep(200)

  // ---- ④ 256x256 → 新实现允许（基准里旧版 ok:false） ----
  check('基准证实旧版拒绝 256', byName.get('256x256').ok, false)
  check('展开尺寸下拉（第二次）', await cdp.ev(openSize), true)
  const picked256 = await waitFor(pickOption('256x256'), (value) => value === true, 4000)
  check('选中 256x256', picked256, true)
  await sleep(200)

  rmSync(targetIco, { force: true })
  await cdp.ev(`(function () { const b = [...document.querySelectorAll('.ico__bar button')].find((x) => x.textContent.trim() === '转换'); if (b) b.click(); return true })()`)

  await waitFor(`1`, () => existsSync(targetIco), 15000)
  check('256x256 新实现**能**落盘（有意差异）', existsSync(targetIco), true)

  if (existsSync(targetIco)) {
    const bytes = readFileSync(targetIco)
    check('256x256 宽高字节按规范记为 0', `${bytes[6]},${bytes[7]}`, '0,0')
    const verdict = compareHeader(targetIco, '256x256')
    check('256x256 头结构合法', verdict.detail || '一致', '一致')
    check('256x256 长度字段等于实际 PNG 段长度', pngLengthOf(bytes), bytes.length - 22)
  }

  // ---- ⑤ 非图片扩展名被拒绝 ----
  await cdp.ev(`(function () { if (window.ElMessage) window.ElMessage.closeAll(); return true })()`)
  const setBadPath = `(function () {
    const input = document.querySelector('.ico__path input')
    if (!input) return false
    const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set
    setter.call(input, 'C:/tmp/not-an-image.gif')
    input.dispatchEvent(new Event('input', { bubbles: true }))
    input.dispatchEvent(new Event('change', { bubbles: true }))
    return true
  })()`
  check('路径框可改为非图片', await cdp.ev(setBadPath), true)
  const badWarn = await waitFor(
    `[...document.querySelectorAll('.el-message')].map((el) => el.textContent.trim()).join('|')`,
    (value) => typeof value === 'string' && value.includes('只支持以下图片格式'),
    4000,
  )
  check('非图片扩展名被拒绝（旧版拖拽同一套规则）', typeof badWarn === 'string' && badWarn.includes('.png, .jpg, .jpeg, .bmp'), true)

  cdp.close()
}

// ---------------------------------------------------------------------------
// 收尾
// ---------------------------------------------------------------------------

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
