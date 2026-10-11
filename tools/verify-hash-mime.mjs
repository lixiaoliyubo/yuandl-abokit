/**
 * 哈希生成器 + MIME 类型 —— 验证
 * ----------------------------------------------------------------------------
 * 哈希：标准测试向量验证 MD5（自研）+ SHA + HMAC + 照抄的 SHA384/SHA512 颠倒 bug；
 * MIME：623 条数据 + 搜索逻辑；页面挂载。
 * 页面接线：#155 补齐的「粘贴 / 打开文件」（输入区与密钥区**各一组**，共 4 个按钮）。
 *
 * 运行：node --experimental-strip-types tools/verify-hash-mime.mjs 9222
 */

import { computeAllHashes } from '../Yuandl.Web/src/utils/hash.ts'
import { MIME_TYPES } from '../Yuandl.Web/src/utils/mimeType.ts'
import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'

let passed = 0
const failures = []
const skipped = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}
/** 环境受限（如剪贴板被第三方远控占用）时的显式跳过 —— 不计失败，也不假装通过 */
function skip(name, reason) {
  skipped.push(`${name}（${reason}）`)
}

/* ---------------------------------------------------------------- 哈希 */

const r = await computeAllHashes('hello', '', false, 'Hex', false)
check('MD5("hello")', r.md5, '5d41402abc4b2a76b9719d911017c592')
check('SHA1("hello")', r.sha1, 'aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d')
check('SHA256("hello")', r.sha256, '2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824')
// SHA384/SHA512 颠倒 bug 照抄：sha384 字段存 SHA512 结果、sha512 字段存 SHA384 结果
check('SHA384 字段存 SHA512 值（bug）', r.sha384, '9b71d224bd62f3785d96d46ad3ea3d73319bfbc2890caadae2dff72519673ca72323c3d99ba5c11d7c7acc6e14b8c5da0c4663475c2e5c3adef46f73bcdec043')
check('SHA384 字段 ≠ 真 SHA384', r.sha384 !== '59e1748777448c69de6b800d7a33bbfb9ff1b463e44354c3553bcdb9c666fa90125a3c79f90397bdf5f6a13de828684f', true)

// 大写
const up = await computeAllHashes('hello', '', false, 'Hex', true)
check('大写 MD5', up.md5, '5D41402ABC4B2A76B9719D911017C592')

// HMAC-SHA256（标准向量：key="key", data="The quick brown fox jumps over the lazy dog"）
const hmac = await computeAllHashes('The quick brown fox jumps over the lazy dog', 'key', true, 'Hex', false)
check('HMAC-SHA256 标准向量', hmac.sha256, 'f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8')

// 空输入
const empty = await computeAllHashes('', '', false, 'Hex', false)
check('空输入返回空', empty.md5 === '' && empty.sha256 === '', true)

// Base64 输出（对**大写** hex 字符串做 UTF-8→Base64，对齐 BitConverter.ToString 的大写输出）
const b64 = await computeAllHashes('hello', '', false, 'Base64', false)
check('Base64 输出为 hex 字符串的 Base64', b64.md5, Buffer.from('5D41402ABC4B2A76B9719D911017C592', 'utf8').toString('base64'))

/* ---------------------------------------------------------------- MIME */

check('MIME 条目数 623', MIME_TYPES.length, 623)
const zip = MIME_TYPES.find((i) => i.ext === '.zip')
check('.zip → application/zip', zip?.mime, 'application/zip')
check('搜索 zip 命中', MIME_TYPES.filter((i) => i.mime.toLowerCase().includes('zip')).length > 0, true)

/* ---------------------------------------------------------------- 页面挂载 */

const cdp = await connectCdp(port)

await cdp.ev(`location.hash = '#/utility/hash'; 'ok'`)
await cdp.reload()
check('哈希生成器页面挂载', await cdp.ev(`!!document.querySelector('.hash-generator')`), true)

/* ------------------------------------------------- 哈希页：粘贴 / 打开文件（#155） */

/** 取第 index 个字段区的按钮文案（`|` 连接） */
const fieldButtonLabels = (index) =>
  cdp.ev(`(function () {
    var field = document.querySelectorAll('.hash-generator .field')[${index}]
    if (!field) return null
    return Array.prototype.map
      .call(field.querySelectorAll('.field-actions button'), function (b) { return b.innerText.trim() })
      .join('|')
  })()`)

check('输入区有「粘贴」「打开文件」', await fieldButtonLabels(0), '粘贴|打开文件')
check('未勾选 HMAC 时只有输入区一组（密钥区折叠）', await cdp.ev(`document.querySelectorAll('.hash-generator .field').length`), 1)

// 勾选 HMAC → 密钥区出现（旧版密钥区默认 Collapsed，由 IsUsingHmacToggleSwitch_Checked 控制）
await cdp.ev(`document.querySelectorAll('.hash-generator .options .el-checkbox__original')[0].click(); 'ok'`)
await new Promise((r) => setTimeout(r, 250))
check('勾选 HMAC 后出现密钥区', await cdp.ev(`document.querySelectorAll('.hash-generator .field').length`), 2)
check('密钥区也有「粘贴」「打开文件」', await fieldButtonLabels(1), '粘贴|打开文件')
check('两区合计 4 个按钮', await cdp.ev(`document.querySelectorAll('.hash-generator .field-actions button').length`), 4)

// 接线验证：把探针文本放进剪贴板，分别点两区的「粘贴」，各自写回**自己的**字段
const probeText = `__yuandl_paste_${Date.now()}__`
const seeded = await cdp.ev(
  `(function () {
    return chrome.webview.hostObjects.native.CopyText(${JSON.stringify(probeText)})
  })()`,
)
const copied = seeded && JSON.parse(seeded).ok === true

if (!copied) {
  skip('点「粘贴」写回输入区', '剪贴板被占用，无法播种探针文本')
  skip('点「粘贴」写回密钥区', '剪贴板被占用，无法播种探针文本')
} else {
  // 先写脏两个字段，确保「粘贴」真的覆盖了它们（而不是本来就说对）
  await cdp.ev(`(function () {
    var areas = document.querySelectorAll('.hash-generator textarea')
    function set(el, value) {
      var setter = Object.getOwnPropertyDescriptor(window.HTMLTextAreaElement.prototype, 'value').set
      setter.call(el, value)
      el.dispatchEvent(new Event('input', { bubbles: true }))
    }
    set(areas[0], 'SENTINEL_INPUT')
    set(areas[1], 'SENTINEL_KEY')
    return 'ok'
  })()`)

  // 点输入区「粘贴」（第 0 个字段的第 0 个按钮）
  await cdp.ev(`document.querySelectorAll('.hash-generator .field')[0].querySelectorAll('.field-actions button')[0].click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 500))
  check('点「粘贴」写回输入区', await cdp.ev(`document.querySelectorAll('.hash-generator textarea')[0].value`), probeText)

  // 点密钥区「粘贴」（第 1 个字段的第 0 个按钮）
  await cdp.ev(`document.querySelectorAll('.hash-generator .field')[1].querySelectorAll('.field-actions button')[0].click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 500))
  check('点「粘贴」写回密钥区', await cdp.ev(`document.querySelectorAll('.hash-generator textarea')[1].value`), probeText)
  check('输入区未被密钥区粘贴覆盖', await cdp.ev(`document.querySelectorAll('.hash-generator textarea')[0].value`), probeText)
}

/* ---------------------------------------------------------------- MIME 页面 */

await cdp.ev(`location.hash = '#/utility/mime'; 'ok'`)
await cdp.reload()
check('MIME 类型页面挂载', await cdp.ev(`!!document.querySelector('.mime-type')`), true)

cdp.close()

console.log('\n=== 结论 ===')
for (const item of skipped) console.log(`  ⊘ 跳过 ${item}`)
if (failures.length === 0) {
  console.log(`\n✅ 哈希生成器 + MIME 类型验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
