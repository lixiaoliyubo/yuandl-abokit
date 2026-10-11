/**
 * JSON 格式化页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 页面布局照搬 `json-tool/JSON在线解析格式化工具.html`（顶栏统计 / 双栏 / 分隔条 /
 * 状态条 / 自绘树 / 工具栏），本脚本按该布局逐项断言。
 *
 * 覆盖：
 *   · 顶栏统计（字符 / 行 / 节点）
 *   · 输入区行号槽（数量 == 逻辑行数、连续 1..n）
 *   · 结果区自绘树的渲染（行 / 键 / 值着色 / 项数 meta）
 *   · 折叠 / 展开（**同一个按钮切换**，文案与图标随状态翻转）
 *   · 行号开关（默认开启；关闭后两侧一起隐藏）
 *   · 就地编辑（点键/点值 → 输入框，**预填不带引号**；Enter/失焦提交、Esc 取消）
 *   · 工具栏图标（照搬参考工具的 SVG）
 *   · 转 XML → 纯文本视图 + 返回结构
 *   · 格式化 / 压缩（**同一个按钮切换**：压缩↔还原缩进）
 *   · 工具栏按钮不被裁掉（可见性）
 *   · 状态条 ok / err（错误时给出"第 N 行第 M 列" + 定位入口）
 *   · 示例 / 清空
 *
 * 同时校验 `jsonToXml` / `parseJsonLoose` / `countJsonNodes` 的**算法**（不依赖宿主）。
 *
 * 前置：
 *   1) Yuandl.DevTools.exe --webview2-debug-port=9222
 *   2) node --experimental-strip-types tools/verify-json-format.mjs 9222
 */

import { connectCdp } from './lib/cdp.mjs'
import {
  jsonToXml,
  gutterText,
  parseJsonLoose,
  countJsonNodes,
  normalizeJsonKey,
  parseJsonScalar,
  setJsonByPath,
  renameJsonKey,
  buildJsonTreeRows,
} from '../Yuandl.Web/src/utils/format.ts'

const port = process.argv[2] ?? '9222'

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (JSON.stringify(actual) === JSON.stringify(expected)) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/* ---------------------------------------------------------------- 算法：jsonToXml */
check(
  'jsonToXml 标量/字符串转义',
  jsonToXml({ a: 1, b: 'x<y&"z"', c: true, d: null }, 'root'),
  ['<root>', '  <a>1</a>', '  <b>x&lt;y&amp;&quot;z&quot;</b>', '  <c>true</c>', '  <d>null</d>', '</root>'].join('\n'),
)
check(
  'jsonToXml 数组复用同一标签',
  jsonToXml({ list: [1, 2, 3] }, 'root'),
  ['<root>', '  <list>1</list>', '  <list>2</list>', '  <list>3</list>', '</root>'].join('\n'),
)
check('jsonToXml 空容器自闭合', jsonToXml({ o: {}, a: [] }, 'root'), ['<root>', '  <o/>', '  <a/>', '</root>'].join('\n'))
check('jsonToXml 键名净化', jsonToXml({ 'a b*c': 1 }, 'root'), ['<root>', '  <a_b_c>1</a_b_c>', '</root>'].join('\n'))
check('jsonToXml 默认根名', jsonToXml({ x: 1 }), ['<root>', '  <x>1</x>', '</root>'].join('\n'))

/* ---------------------------------------------------------------- 算法：parseJsonLoose */
const ok = parseJsonLoose('{"a":1}', false)
check('parseJsonLoose 成功', ok.status, 'ok')
check('parseJsonLoose 成功取值', ok.status === 'ok' ? ok.value.a : null, 1)
check('parseJsonLoose 空文本', parseJsonLoose('   ', false).status, 'empty')

const bad = parseJsonLoose('{"a": 1,}', false)
check('parseJsonLoose 失败', bad.status, 'error')
check('parseJsonLoose 失败带位置', bad.status === 'error' ? typeof bad.location?.line : 'n/a', 'number')
check('parseJsonLoose 中文提示含行列', bad.status === 'error' ? /第 \d+ 行，第 \d+ 列/.test(bad.message) : false, true)

// 保留转义：**照搬参考工具的转义顺序**（先 \\ → \\\\ 再 \" → \\"）。
// 注意：该顺序下 \" 已被第一步改写，第二条规则实际不会命中，因此
// 带 \" 的输入在 keepEscape=true 时反而解析失败 —— 这是参考工具的原行为，
// 我们**刻意保持一致**（见下方断言），不做"修正"。
const escaped = String.raw`{\"name\": \"Tom\"}`
check('保留转义：与参考工具同构（该形态下无法解析）', parseJsonLoose(escaped, true).status, 'error')
check('保留转义：关闭开关同样无法解析（输入本身非法）', parseJsonLoose(escaped, false).status, 'error')
check('保留转义：普通 JSON 不受影响', parseJsonLoose('{"name":"Tom"}', true).status, 'ok')

/* ---------------------------------------------------------------- 算法：countJsonNodes / gutterText */
check('countJsonNodes 标量 = 1', countJsonNodes(5), 1)
check('countJsonNodes 嵌套', countJsonNodes({ a: 1, b: [2, 3] }), 5) // obj + a + b + 2 + 3
check('gutterText 三行', gutterText('a\nb\nc'), '1\n2\n3')
check('gutterText 空', gutterText(''), '')

/* ---------------------------------------------------------------- 算法：编辑辅助 */
check('normalizeJsonKey 去引号', normalizeJsonKey(' "name" '), 'name')
check('normalizeJsonKey 普通键', normalizeJsonKey('name'), 'name')
check('parseJsonScalar 数字保类型', parseJsonScalar('123'), 123)
check('parseJsonScalar 布尔保类型', parseJsonScalar('true'), true)
check('parseJsonScalar null', parseJsonScalar('null'), null)
check('parseJsonScalar 裸字符串回退', parseJsonScalar('hello'), 'hello')
check('parseJsonScalar 空串', parseJsonScalar('  '), '')

// setByPath：改数组元素 / 改对象字段
{
  const doc = { a: { b: [10, 20] }, c: 1 }
  setJsonByPath(doc, ['a', 'b', 1], 99)
  check('setJsonByPath 改数组元素', doc.a.b[1], 99)
  setJsonByPath(doc, ['c'], 'x')
  check('setJsonByPath 改对象字段', doc.c, 'x')
  const replaced = setJsonByPath(doc, [], { root: true })
  check('setJsonByPath 空路径替换根', JSON.stringify(replaced), JSON.stringify({ root: true }))
}

// renameJsonKey：改名 / 重名拒绝 / 保序 / 数组拒绝
{
  const doc = { first: 1, second: 2, third: 3 }
  check('renameJsonKey 成功', renameJsonKey(doc, ['second'], 'middle'), true)
  check('renameJsonKey 保序', Object.keys(doc).join(','), 'first,middle,third')
  check('renameJsonKey 重名拒绝', renameJsonKey(doc, ['first'], 'third'), false)
  check('renameJsonKey 同名不动作', renameJsonKey(doc, ['first'], 'first'), false)
  check('renameJsonKey 数组拒绝', renameJsonKey({ list: [1, 2] }, ['list', 0], 'x'), false)
}

/* ------------------------------------------------- 算法：树节点的"编辑态"文本 */
// 展示文本带引号，编辑态文本不带引号 —— 就地编辑框里不该出现 JSON 的包裹引号
{
  const row = buildJsonTreeRows('hello "x"', 'k', false, ['k'])
  check('树节点展示文本带引号', row.scalarText, '"hello \\"x\\""')
  check('树节点编辑态文本不带引号', row.scalarRawText, 'hello "x"')

  const num = buildJsonTreeRows(42, 'n', false, ['n'])
  check('数字展示/编辑态一致（展示）', num.scalarText, '42')
  check('数字展示/编辑态一致（编辑）', num.scalarRawText, '42')

  const nul = buildJsonTreeRows(null, 'z', false, ['z'])
  check('null 展示文本', nul.scalarText, 'null')
  check('null 编辑态文本', nul.scalarRawText, 'null')

  const bool = buildJsonTreeRows(false, 'b', false, ['b'])
  check('布尔编辑态文本', bool.scalarRawText, 'false')

  const container = buildJsonTreeRows({ a: 1 }, 'o', false, ['o'])
  check('容器节点编辑态文本为空', container.scalarRawText, '')
}

/* ---------------------------------------------------------------- 页面 */
const { ev, close } = await connectCdp(port)

const SAMPLE = JSON.stringify(
  { name: 'Yuandl', tags: ['dev', 'tools'], nested: { version: 2, ok: true }, empty: {} },
  null,
  2,
)

try {
  await ev(`location.hash = '#/dataformat/json'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2200))

  check('页面挂载 .json-format', await ev(`!!document.querySelector('.json-format')`), true)
  check('统计行存在', await ev(`!!document.querySelector('.json-format__stats')`), true)
  check('无页面标题栏（标题交外壳）', await ev(`!!document.querySelector('.json-format__topbar')`), false)
  check('分隔条存在', await ev(`!!document.querySelector('.json-format__divider')`), true)
  check('状态条存在', await ev(`!!document.querySelector('.json-format__statusbar')`), true)

  // 输入样例
  await ev(`(() => {
    const el = document.querySelector('.json-format__source');
    el.value = ${JSON.stringify(SAMPLE)};
    el.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 700))

  // --- 统计行 ---
  const statTexts = await ev(`[...document.querySelectorAll('.json-format__stats .el-tag')].map(s => s.textContent.trim())`)
  const lineStat = String(SAMPLE.split('\n').length)
  check('统计共 3 个 tag', statTexts.length, 3)
  check('统计含"行"且数值正确', statTexts.some((t) => t.replace(/\s/g, '') === `${lineStat}行`), true)
  check('统计含"节点"', statTexts.some((t) => t.includes('节点')), true)

  // --- 输入区行号 ---
  const inputGutterLines = await ev(
    `document.querySelectorAll('.json-format__editor-wrap .json-format__gutter').length ? document.querySelector('.json-format__editor-wrap .json-format__gutter').textContent.trim().split('\\n').length : 0`,
  )
  check('输入区行号数量 == 逻辑行数', inputGutterLines, SAMPLE.split('\n').length)

  // --- 自绘树 ---
  check('结果区渲染出 .row', (await ev(`document.querySelectorAll('.json-format__tree .row').length`)) > 0, true)
  check('存在可折叠容器行 .row.obj', (await ev(`document.querySelectorAll('.json-format__tree .row.obj').length`)) > 0, true)
  check('存在数组行 .row.arr', (await ev(`document.querySelectorAll('.json-format__tree .row.arr').length`)) > 0, true)
  check('存在字符串着色 .val.str', (await ev(`document.querySelectorAll('.json-format__tree .val.str').length`)) > 0, true)
  check('存在数字着色 .val.num', (await ev(`document.querySelectorAll('.json-format__tree .val.num').length`)) > 0, true)
  check('存在布尔着色 .val.bool', (await ev(`document.querySelectorAll('.json-format__tree .val.bool').length`)) > 0, true)
  check('容器行显示项数 meta', (await ev(`document.querySelectorAll('.json-format__tree .meta').length`)) > 0, true)

  /* ---- 🔴 就地编辑：点值 → 输入框；失焦恢复 ---- */
  // 先换一个简单样例，方便定位具体键值
  const EDIT_SAMPLE = JSON.stringify({ name: 'Tom', age: 18 }, null, 2)
  await ev(`(() => {
    const el = document.querySelector('.json-format__source');
    el.value = ${JSON.stringify(EDIT_SAMPLE)};
    el.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 700))

  // 初始没有输入框
  check('默认无就地编辑框', await ev(`document.querySelectorAll('.json-format__tree .inline-edit').length`), 0)

  // 点第一个标量值 → 出现输入框
  await ev(`(() => {
    const v = document.querySelector('.json-format__tree .val');
    v.click();
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 300))
  check('点值后出现输入框', await ev(`document.querySelectorAll('.json-format__tree .inline-edit').length`), 1)
  check(
    '输入框预填当前值（不带引号）',
    await ev(`document.querySelector('.json-format__tree .inline-edit').value`),
    'Tom',
  )
  check('输入框已聚焦', await ev(`document.activeElement === document.querySelector('.json-format__tree .inline-edit')`), true)

  // 改值后失焦提交（输入框里也不该出现引号）
  await ev(`(() => {
    const input = document.querySelector('.json-format__tree .inline-edit');
    input.value = 'Jerry';
    input.dispatchEvent(new Event('blur'));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 500))
  check('编辑后输入框消失', await ev(`document.querySelectorAll('.json-format__tree .inline-edit').length`), 0)
  check(
    '编辑结果写回输入区',
    await ev(`/\\"Jerry\\"/.test(document.querySelector('.json-format__source').value)`),
    true,
  )

  // 按 Esc 取消 → 值不变
  const beforeCancel = await ev(`document.querySelector('.json-format__source').value`)
  await ev(`document.querySelector('.json-format__tree .val').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  check('再次点值出现输入框', await ev(`document.querySelectorAll('.json-format__tree .inline-edit').length`), 1)
  await ev(`(() => {
    const input = document.querySelector('.json-format__tree .inline-edit');
    input.value = 'Nope';
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 400))
  check('Esc 取消后值未变', await ev(`document.querySelector('.json-format__source').value`), beforeCancel)

  /* ---- 🔴 就地编辑：点键名 → 改名 ---- */
  await ev(`(() => {
    const k = [...document.querySelectorAll('.json-format__tree .key')].find(e => e.textContent.includes('name'));
    k.click();
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 300))
  check('点键名出现输入框', await ev(`document.querySelectorAll('.json-format__tree .inline-edit').length`), 1)
  check(
    '键名输入框预填不带引号',
    await ev(`document.querySelector('.json-format__tree .inline-edit').value`),
    'name',
  )
  await ev(`(() => {
    const input = document.querySelector('.json-format__tree .inline-edit');
    input.value = 'fullName';
    input.dispatchEvent(new Event('blur'));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 500))
  check(
    '改名写回输入区',
    await ev(`/\\"fullName\\"/.test(document.querySelector('.json-format__source').value)`),
    true,
  )
  check(
    '旧键名已消失',
    await ev(`!/\\"name\\"/.test(document.querySelector('.json-format__source').value)`),
    true,
  )

  // 复位到通用样例，供后续断言使用
  await ev(`(() => {
    const el = document.querySelector('.json-format__source');
    el.value = ${JSON.stringify(SAMPLE)};
    el.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 700))

  /* ---- 图标：工具栏按钮应带 svg 图标 ---- */
  check(
    '工具栏按钮带 svg 图标',
    await ev(`document.querySelectorAll('.json-format__pane-head .el-button svg.json-format__icon').length >= 6`),
    true,
  )
  check('图标为 24 viewBox 描边式', await ev(`document.querySelector('.json-format__icon').getAttribute('viewBox')`), '0 0 24 24')

  /* ---- 🔴 回归：点击子节点**只**折叠该节点，不得连同祖先一起折叠 ---- */
  // 必须先换成一个**够深**的样例（含 path 长度 ≥2 的容器），否则测不到冒泡 bug
  const DEEP = JSON.stringify({ a: { b: { c: { d: 'x' } }, keep: 1 }, z: 2 }, null, 2)
  await ev(`(() => {
    const el = document.querySelector('.json-format__source');
    el.value = ${JSON.stringify(DEEP)};
    el.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 700))

  const rowsBefore = await ev(`document.querySelectorAll('.json-format__tree .row').length`)
  const clickInfo = await ev(`(() => {
    const rows = [...document.querySelectorAll('.json-format__tree .row.obj, .json-format__tree .row.arr')];
    const deep = rows.find(r => JSON.parse(r.dataset.path).length >= 2);
    if (!deep) return null;
    deep.click();
    return { path: deep.dataset.path };
  })()`)
  await new Promise((r) => setTimeout(r, 300))
  const rowsAfterChildClick = await ev(`document.querySelectorAll('.json-format__tree .row').length`)
  const containersAfter = await ev(`document.querySelectorAll('.json-format__tree .row.obj, .json-format__tree .row.arr').length`)

  check('深层容器行可点到（path 长度 ≥2）', clickInfo !== null, true)
  check('点深层容器后行数减少（它自己折叠了）', rowsAfterChildClick < rowsBefore, true)
  check('点深层容器后祖先容器未被连带折叠（仍 ≥2 个容器行）', containersAfter >= 2, true)
  check(
    '根容器行仍在（未被连带折叠）',
    await ev(`!![...document.querySelectorAll('.json-format__tree .row')].find(r => r.dataset.path === '[]')`),
    true,
  )
  // 复位：换回通用样例并展开
  await ev(`(() => {
    const el = document.querySelector('.json-format__source');
    el.value = ${JSON.stringify(SAMPLE)};
    el.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 700))
  const rowsRestored = await ev(`document.querySelectorAll('.json-format__tree .row').length`)

  // --- 折叠 / 展开（**单按钮切换**） ---
  const btn = (label) =>
    `[...document.querySelectorAll('.json-format__pane--output .el-button')].find(b => b.textContent.trim() === '${label}')`
  // 默认应为"展开"态（树是展开的），且工具栏里**不再有**独立的两个按钮
  check('默认（未折叠）按钮文案为「折叠」', await ev(`!!${btn('折叠')}`), true)
  await ev(`(${btn('折叠')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  check('点折叠后行数变少', (await ev(`document.querySelectorAll('.json-format__tree .row').length`)) < rowsRestored, true)
  // 同一个位置现在应变成「展开」
  check('折叠后按钮文案切到「展开」', await ev(`!!${btn('展开')}`), true)
  check('折叠后原「折叠」按钮已不在', await ev(`!!${btn('折叠')}`), false)
  await ev(`(${btn('展开')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  check('展开后行数恢复', await ev(`document.querySelectorAll('.json-format__tree .row').length`), rowsRestored)
  check('展开后按钮文案回到「折叠」', await ev(`!!${btn('折叠')}`), true)

  // --- 行号开关（默认开启） ---
  check('默认显示行号（两侧行号槽都在）', await ev(`document.querySelectorAll('.json-format__gutter').length`), 2)
  await ev(`(${btn('行号')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  check('关闭后无行号槽', await ev(`document.querySelectorAll('.json-format__gutter').length`), 0)
  await ev(`(${btn('行号')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  check('开启后行号槽回来', (await ev(`document.querySelectorAll('.json-format__gutter').length`)) > 0, true)

  // --- 🔴 工具栏按钮不得被裁掉（右栏变窄时曾溢出，导致「下载」看不见） ---
  const toolbar = await ev(`(function(){
    const head = document.querySelector('.json-format__pane--output .json-format__pane-head');
    const hb = head.getBoundingClientRect();
    return [...head.querySelectorAll('.el-button')].map(function(b){
      const r = b.getBoundingClientRect();
      return {
        text: b.textContent.trim(),
        visible: r.width > 0 && r.height > 0 && r.right <= hb.right + 0.5 && r.bottom <= hb.bottom + 0.5,
      };
    });
  })()`)
  for (const label of ['压缩', '转 XML', '折叠', '行号', '复制', '下载']) {
    const item = toolbar.find((b) => b.text === label)
    check(`工具栏按钮「${label}」可见（未被裁掉）`, !!item && item.visible, true)
  }

  // --- 转 XML ---
  await ev(`(${btn('转 XML')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 400))
  const xmlText = await ev(`document.querySelector('.json-format__plain')?.textContent ?? ''`)
  check('转 XML 后出现纯文本视图', xmlText.length > 0, true)
  check('XML 根标签 <root>', xmlText.trimStart().startsWith('<root>'), true)
  check('XML 含 <tags>dev</tags>', xmlText.includes('<tags>dev</tags>'), true)
  check('XML 空对象自闭合 <empty/>', xmlText.includes('<empty/>'), true)

  // --- 返回结构 ---
  check('纯文本视图有「返回结构」', await ev(`!!${btn('返回结构')}`), true)
  await ev(`(${btn('返回结构')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  check('返回结构后树回来', (await ev(`document.querySelectorAll('.json-format__tree .row').length`)) > 0, true)

  // --- 格式化 / 压缩（**单按钮切换**） ---
  // 此刻输入区已被前面的「返回结构」流程重置过，先把编辑样例重新灌入
  await ev(`(() => {
    const el = document.querySelector('.json-format__source');
    el.value = ${JSON.stringify(JSON.stringify({ name: 'Tom', age: 18 }, null, 2))};
    el.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 600))
  check('默认（非压缩）按钮文案为「压缩」', await ev(`!!${btn('压缩')}`), true)
  check('默认不存在独立的「格式化」按钮', await ev(`!!${btn('格式化')}`), false)
  await ev(`(${btn('压缩')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 400))
  const minified = await ev(`document.querySelector('.json-format__plain')?.textContent ?? ''`)
  check('压缩后为单行', minified.includes('\n'), false)
  check('压缩后按钮文案切到「格式化」', await ev(`!!${btn('格式化')}`), true)
  check('压缩后原「压缩」按钮已不在', await ev(`!!${btn('压缩')}`), false)
  // 再点一次同一位置 → 还原缩进
  await ev(`(${btn('格式化')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 400))
  check('再点后回到「压缩」态', await ev(`!!${btn('压缩')}`), true)
  check(
    '还原后缩进回来（多行）',
    await ev(`/\\n/.test(document.querySelector('.json-format__source').value)`),
    true,
  )

  // --- 复制 / 下载 / 全屏 可用 ---
  check('有「复制」按钮', await ev(`!!${btn('复制')}`), true)
  check('有「下载」按钮', await ev(`!!${btn('下载')}`), true)
  check(
    '有「全屏」按钮',
    await ev(`[...document.querySelectorAll('.json-format__stats .el-button')].some(b => b.textContent.trim() === '全屏')`),
    true,
  )

  // --- 状态条 ok ---
  check('状态条为 ok', await ev(`document.querySelector('.json-format__statusbar').className.includes('is-ok')`), true)
  check('状态条提示解析成功', await ev(`/解析成功/.test(document.querySelector('.json-format__statusbar .msg').textContent)`), true)

  // --- 状态条 err + 定位 ---
  await ev(`(() => {
    const el = document.querySelector('.json-format__source');
    el.value = '{"a": 1,,}';
    el.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 600))
  check('状态条为 err', await ev(`document.querySelector('.json-format__statusbar').className.includes('is-err')`), true)
  check(
    '错误提示含行列',
    await ev(`/第 \\d+ 行，第 \\d+ 列/.test(document.querySelector('.json-format__statusbar .msg').textContent)`),
    true,
  )
  check(
    '错误详情可点击定位',
    await ev(`document.querySelector('.json-format__statusbar .detail').className.includes('clickable')`),
    true,
  )

  // --- 清空 → 回到 idle ---
  const inputBtn = (label) =>
    `[...document.querySelectorAll('.json-format__pane--input .el-button')].find(b => b.textContent.trim() === '${label}')`
  await ev(`(${inputBtn('清空')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 400))
  check('清空后状态条 idle', await ev(`document.querySelector('.json-format__statusbar').className.includes('is-idle')`), true)
  check('清空后输入为空', await ev(`document.querySelector('.json-format__source').value`), '')

  // --- 示例 ---
  await ev(`(${inputBtn('示例')}).click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 600))
  check('载入示例后输入非空', (await ev(`document.querySelector('.json-format__source').value.length`)) > 0, true)
  check('载入示例后状态条 ok', await ev(`document.querySelector('.json-format__statusbar').className.includes('is-ok')`), true)
} catch (e) {
  failures.push(`页面验证异常：${e.message}`)
} finally {
  close()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ JSON 格式化页面验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
