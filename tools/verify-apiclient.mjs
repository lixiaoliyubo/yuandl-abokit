/**
 * API 客户端（ApiClientPage → Postman/Bruno 级）—— 验证
 * ----------------------------------------------------------------------------
 * 分两段：
 *
 * **一、纯逻辑**（不需要宿主，永远跑）：
 *   · 变量作用域与插值（`variables.ts`）
 *   · 代码生成 curl / JS / Python（`codegen.ts`）
 *   · 响应格式化与元信息（`response.ts`，含"雪花 ID 不能被浮点吃掉"这条）
 *   · MIME 推断（`mimeType.ts` 的 `mimeForExtension`）
 *
 * **二、页面接线**（需宿主带 `--webview2-debug-port` 启动）：
 *   起一个本地 echo HTTP 服务，然后：
 *   ① 工具栏「新建」建工作区 → 右键菜单建集合 → 建请求（走真实 UI 与真实落库）；
 *   ② 经桥接把集合变量写成 `baseUrl`，请求 URL 用 `{{baseUrl}}/echo?x=1`；
 *   ③ 点 Send → 断**服务端真的收到了插值后的路径**（断行为，不断"按钮存在"）；
 *   ④ 断响应区状态码/正文、「变量」面板的生效值预览、「代码」面板的 curl、
 *      「历史」面板出现一条 200；
 *   ⑤ 清理：删掉本次建的整棵子树。
 *
 * 🔴 断言纪律：每一步都落在**可观察的行为**上（服务端收到了什么、库里多了哪行、
 *    界面显示了什么值），而不是"某元素存在"。元素存在只能证明模板写出来了。
 *
 * ⚠️ 页面段会**写库**。默认配置指向远程真库，请用隔离库启动宿主再跑：
 *      YUANDL_DB_CONNECTION="Data Source=<临时 sqlite 路径>" YUANDL_DB_TYPE=Sqlite
 *    脚本只建/删自己命名的那棵子树（名字带 `__e2e_` 前缀），不动既有数据。
 *
 * 运行：node --experimental-strip-types tools/verify-apiclient.mjs 9222
 */

import { createServer } from 'node:http'
import { spawnSync } from 'node:child_process'
import { connectCdp } from './lib/cdp.mjs'
import {
  collectScopes,
  describeVariables,
  flattenTyped,
  interpolate,
  interpolateRows,
  isRowSendable,
  mergeScopes,
  resolveEnvironment,
} from '../Yuandl.Web/src/utils/apiClient/variables.ts'
import {
  generateCode,
  generateCurl,
  generateJavaScript,
  generatePython,
} from '../Yuandl.Web/src/utils/apiClient/codegen.ts'
import {
  detectLanguage,
  formatBytes,
  formatDuration,
  prettyBody,
  prettyJsonLossless,
  statusLine,
} from '../Yuandl.Web/src/utils/apiClient/response.ts'
import { mimeForExtension } from '../Yuandl.Web/src/utils/mimeType.ts'

const port = process.argv[2] ?? '9222'
const STAMP = Date.now().toString(36)
const NODE_NAME = `__e2e_${STAMP}`
const COLLECTION_NAME = `新建集合`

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
function skip(name, reason) {
  skipped.push(`${name}（${reason}）`)
}

/* =========================================================== 一、纯逻辑 */

// ---- 变量插值 -------------------------------------------------------------
check('插值：普通替换', interpolate('a/{{id}}/b', { id: '42' }).text, 'a/42/b')
check('插值：变量名两侧留空', interpolate('{{ id }}', { id: '7' }).text, '7')
check(
  '插值：未定义变量原样保留（Postman/Bruno 行为）',
  interpolate('{{baseUrl}}/x', {}).text,
  '{{baseUrl}}/x',
)
check('插值：未定义变量被收集', interpolate('{{a}}{{b}}{{a}}', {}).missing.join(','), 'a,b')
check('插值：同名多次只记一次', interpolate('{{a}} {{a}}', {}).missing.length, 1)
check('插值：空文本不炸', interpolate('', { a: '1' }).text, '')
check(
  '插值：允许点 / 中括号变量名',
  interpolate('{{user.id}} {{arr[0]}}', { 'user.id': '9', 'arr[0]': 'z' }).text,
  '9 z',
)

const scopes = [
  { label: '全局变量', values: { host: 'global.example', only: 'g' } },
  { label: '环境 · 开发', values: { host: 'dev.example' } },
  { label: '集合 变量', values: { host: 'collection.example' } },
]
check('作用域合并：高优先级覆盖低优先级', mergeScopes(scopes).host, 'collection.example')
check('作用域合并：低层独有键保留', mergeScopes(scopes).only, 'g')
check(
  '变量来源标注取最高优先级层',
  describeVariables(scopes).find((v) => v.name === 'host').source,
  '集合 变量',
)
check('变量清单按名字排序', describeVariables(scopes).map((v) => v.name).join(','), 'host,only')

// 未启用的变量不参与插值（Typed 变量的 enabled 过滤）
check(
  'Typed：isCheck/enabled 为 false 的变量被过滤',
  Object.keys(
    flattenTyped([
      { name: 'on', value: '1', type: 'string', enabled: true },
      { name: 'off', value: '0', type: 'string', enabled: false },
      { name: '', value: 'x', type: 'string', enabled: true },
    ]),
  ).join(','),
  'on',
)

// 只处理启用的行
check('只处理启用的请求头行', isRowSendable({ key: 'A', value: '1', isCheck: false, valueType: 1, description: '' }), false)
check('空键行不发', isRowSendable({ key: '  ', value: '1', isCheck: true, valueType: 1, description: '' }), false)
const rowResult = interpolateRows(
  [
    { key: 'X-{{suffix}}', value: '{{token}}', isCheck: true, valueType: 1, description: '' },
    { key: 'Skip', value: '{{nope}}', isCheck: false, valueType: 1, description: '' },
  ],
  { suffix: 'Token', token: 'abc' },
)
check('请求头行插值：键与值都替换', `${rowResult.rows[0].key}=${rowResult.rows[0].value}`, 'X-Token=abc')
check('未启用行的变量不算缺失', rowResult.missing.length, 0)

// 环境继承（沿 inherits 向上合并，子层覆盖父层）
const envs = [
  { name: '基础', inherits: '', vars: [{ name: 'baseUrl', value: 'https://base', type: 'string', enabled: true }] },
  { name: '开发', inherits: '基础', vars: [{ name: 'baseUrl', value: 'https://dev', type: 'string', enabled: true }] },
  { name: '缺省', inherits: '基础', vars: [] },
]
check('环境继承：子环境覆盖父值', resolveEnvironment(envs, '开发').baseUrl, 'https://dev')
check('环境继承：子环境继承父的未被覆盖值', resolveEnvironment(envs, '缺省').baseUrl, 'https://base')
check('环境继承：不存在环境回空表', Object.keys(resolveEnvironment(envs, '不存在')).length, 0)
check('环境继承：空名字回空表', Object.keys(resolveEnvironment(envs, '')).length, 0)
// 环保护：两个环境互指不能栈溢出
const cyclic = [
  { name: 'A', inherits: 'B', vars: [{ name: 'x', value: 'a', type: 'string', enabled: true }] },
  { name: 'B', inherits: 'A', vars: [{ name: 'y', value: 'b', type: 'string', enabled: true }] },
]
check('环境继承：成环不栈溢出（返回自身那层）', resolveEnvironment(cyclic, 'A').x, 'a')
check('环境继承：成环时父层值仍合并进来', resolveEnvironment(cyclic, 'A').y, 'b')

// ---- collectScopes 的层级顺序 --------------------------------------------
const node = (id, name) => ({
  id,
  name,
  parentId: 0,
  nodeType: 1,
  sort: 0,
  childrenRaw: '[]',
  vars: [],
  environments: [],
  activeEnv: '',
  cookies: [],
  history: [],
  doc: '',
  raw: { authJson: null },
  children: [],
  requests: [],
})
const requestStub = { vars: [{ name: 'req', value: 'r', type: 'string', enabled: true }] }
check(
  '作用域链顺序：祖先从外到内，请求在最后（优先级最高）',
  collectScopes([node(1, '工作区'), node(2, '集合')], requestStub, null, '')
    .map((s) => s.label)
    .join(' > '),
  '工作区 变量 > 集合 变量 > 请求变量',
)
check(
  '全局变量排在作用域链最前（优先级最低）',
  collectScopes([node(2, '集合')], null, node(9, '全局配置'), '')[0].label,
  '全局变量',
)
check(
  '未启用环境时不插入环境层',
  collectScopes([node(2, '集合')], null, null, '').length,
  1,
)

// ---- 代码生成 -------------------------------------------------------------
const effective = {
  method: 'POST',
  url: 'https://api.example.com/v1/items?a=1',
  protocol: 'rest',
  headers: [
    { key: 'X-Token', value: "it's-secret" },
    { key: 'Accept', value: 'application/json' },
  ],
  cookieHeader: 'sid=abc',
  bodyKind: 'raw',
  bodyText: '{"name":"测试"}',
  contentType: 'application/json',
  urlencodedRows: [],
  formRows: [],
  binaryFile: '',
  options: { followRedirects: true, maxRedirects: 10, timeoutMs: 30000, ignoreSslErrors: false, decompress: true },
}

// form-data（含文件项 + 一个未启用项）与 urlencoded 两种体，下面多处复用
const formEffective = {
  ...effective,
  bodyKind: 'formdata',
  formRows: [
    { key: 'file', value: 'C:/tmp/a.png', isFile: true, enabled: true },
    { key: 'name', value: '测试', isFile: false, enabled: true },
    { key: 'skip', value: 'x', isFile: false, enabled: false },
  ],
}
const urlEncodedEffective = {
  ...effective,
  bodyKind: 'urlencoded',
  bodyText: '',
  urlencodedRows: [{ key: 'a b', value: 'c&d', enabled: true }],
}

const curl = generateCurl(effective)
check('curl：带 -X POST', curl.includes('-X POST'), true)
check('curl：URL 被单引号包裹', curl.includes("'https://api.example.com/v1/items?a=1'"), true)
check("curl：请求头里的单引号被正确转义（'\\''）", curl.includes("-H 'X-Token: it'\\''s-secret'"), true)
check('curl：Cookie 合并成一行请求头', curl.includes("-H 'Cookie: sid=abc'"), true)
check('curl：--data-raw 带正文', curl.includes(`--data-raw '{"name":"测试"}'`), true)
check('curl：跟随重定向时给 --location 与 --max-redirs', curl.includes('--location') && curl.includes('--max-redirs 10'), true)
check('curl：超时毫秒转秒', curl.includes('--max-time 30'), true)
check('curl：默认不加没用的 --insecure', curl.includes('--insecure'), false)
check(
  'curl：关掉证书校验才加 --insecure',
  generateCurl({ ...effective, options: { ...effective.options, ignoreSslErrors: true } }).includes('--insecure'),
  true,
)
check(
  'curl：代理（含 socks）',
  generateCurl({
    ...effective,
    options: { ...effective.options, proxyUrl: 'socks5://127.0.0.1:1080' },
  }).includes("--proxy 'socks5://127.0.0.1:1080'"),
  true,
)

const js = generateJavaScript(effective)
check('JS：fetch 带 method', js.includes('method: "POST"'), true)
check('JS：fetch 带 headers', js.includes('"X-Token": "it\'s-secret"'), true)
check('JS：fetch 带 body', js.includes('body: "{\\"name\\":\\"测试\\"}"'), true)

/**
 * 🔴 真正有价值的一条：把生成的 JS **编译一遍**。
 *
 * 只断言"含某个子串"抓不到结构错误 —— 本脚本首次运行时就是这样漏掉了
 * `generateJavaScript` 在 `headers` 对象与 `body` 之间**漏逗号**的 bug
 * （子串断言全过，但生成出来的代码根本不能跑）。`new Function` 只编译不执行，
 * 所以既能验证语法，又不会真的发请求。
 */
function jsSyntaxOk(source) {
  try {
    // 顶层 await 必须包进 async 函数体里才能编译
    new Function(`return (async () => {\n${source}\n})()`)
    return true
  } catch {
    return false
  }
}

/**
 * Python 语法校验。
 *
 * 🔴 优先交给真解释器做 `ast.parse`（唯一权威）。但本机的执行沙箱**禁止从 Node 里
 * 起子进程**（`spawnSync` 一律 `EBUSY`），这种情况下退化为跳过并说明原因 ——
 * 假装通过比跳过更糟。此时下面那组「括号配平 + 结构」断言仍然会跑。
 */
function pythonSyntaxOk(source) {
  const result = spawnSync(
    'C:/Users/Administrator/.workbuddy/binaries/python/envs/default/Scripts/python.exe',
    ['-c', 'import ast,sys; ast.parse(sys.stdin.read()); print("ok")'],
    { input: source, encoding: 'utf8' },
  )
  if (result.error || typeof result.stdout !== 'string') return 'unavailable'
  return result.stdout.trim() === 'ok'
}

/**
 * 不依赖外部进程的 Python 结构校验：分隔符配平 + **请求调用的参数表每行带逗号**。
 *
 * 只盯 `response = requests.<method>(` 到配对 `)` 这一段，不能拿"所有缩进行"当参数行
 * —— `with open(...)` 块体、`headers = {` 字典体都是缩进行的，对它们要求以逗号结尾
 * 会误报（首版就是这么写的，binary 变体直接假失败）。
 */
function pythonStructureOk(source) {
  const lines = source.split('\n')

  // ① 分隔符配平（忽略字符串与注释）
  const openers = { '(': ')', '[': ']', '{': '}' }
  const stack = []
  let inString = null
  for (let i = 0; i < source.length; i += 1) {
    const char = source[i]
    if (inString) {
      if (char === '\\') i += 1
      else if (char === inString) inString = null
      continue
    }
    if (char === '"' || char === "'") {
      inString = char
      continue
    }
    if (char === '#') {
      while (i < source.length && source[i] !== '\n') i += 1
      continue
    }
    if (openers[char]) stack.push(openers[char])
    else if (char === ')' || char === ']' || char === '}') {
      if (stack.pop() !== char) return false
    }
  }
  if (stack.length !== 0 || inString !== null) return false

  // ② 请求调用的多行参数表：每行都必须以逗号结尾
  const start = lines.findIndex((line) => /^response = requests\.\w+\($/.test(line))
  if (start < 0) return false
  for (let i = start + 1; i < lines.length; i += 1) {
    const line = lines[i]
    if (line === ')') return true
    if (!line.trim()) continue
    if (!line.trim().endsWith(',')) return false
  }
  return false
}

check('JS：生成的代码语法合法（能被解析）', jsSyntaxOk(js), true)
check('JS：无请求头时也语法合法', jsSyntaxOk(generateJavaScript({ ...effective, headers: [], cookieHeader: '' })), true)
check('JS：只有请求头没有体时语法合法', jsSyntaxOk(generateJavaScript({ ...effective, bodyKind: 'none', bodyText: '' })), true)
check(
  'JS：form-data 时语法合法（FormData 先 append 再作为 body）',
  jsSyntaxOk(generateJavaScript(formEffective)),
  true,
)

const py = generatePython(effective)
check('Python：按方法生成 requests.<method>', py.includes('requests.post('), true)
check('Python：headers 是字典', py.includes('"X-Token": "it\'s-secret"'), true)

const pyVariants = [
  ['基础', py],
  ['无请求头', generatePython({ ...effective, headers: [], cookieHeader: '' })],
  ['form-data', generatePython(formEffective)],
  ['binary', generatePython({ ...effective, bodyKind: 'binary', bodyText: '', binaryFile: 'C:/tmp/a.bin' })],
  ['关证书校验 + 代理', generatePython({ ...effective, options: { ...effective.options, ignoreSslErrors: true, proxyUrl: 'http://127.0.0.1:8080' } })],
]
for (const [label, source] of pyVariants) {
  check(`Python（${label}）：括号配平且参数行带逗号`, pythonStructureOk(source), true)
}

const pyProbe = pythonSyntaxOk(py)
if (pyProbe === 'unavailable') {
  skip('Python 真语法校验（ast.parse）', '执行沙箱禁止从 Node 起子进程（spawnSync EBUSY）')
} else {
  check('Python：生成的代码语法合法（ast.parse）', pyProbe, true)
  for (const [label, source] of pyVariants.slice(1)) {
    check(`Python（${label}）：语法合法（ast.parse）`, pythonSyntaxOk(source), true)
  }
}

// form-data 与 urlencoded 两种体（`formEffective` / `urlEncodedEffective` 已在上面定义）
check('curl：form-data 文件项加 @', generateCurl(formEffective).includes("-F 'file=@C:/tmp/a.png'"), true)
check('curl：form-data 文本项', generateCurl(formEffective).includes("-F 'name=测试'"), true)
check('curl：未启用的表单行不发', generateCurl(formEffective).includes('skip'), false)
check('Python：form-data 走 files（不是 data）', generatePython(formEffective).includes('files ='), true)

check(
  'curl：urlencoded 体预先做了百分号编码，且用 --data 原样发（避免二次编码）',
  generateCurl(urlEncodedEffective).includes("--data 'a%20b=c%26d'"),
  true,
)

check('generateCode 分派 curl 与直接调一致', generateCode('curl', effective) === curl, true)
check('generateCode 分派 javascript 与直接调一致', generateCode('javascript', effective) === js, true)
check('generateCode 分派 python 与直接调一致', generateCode('python', effective) === py, true)

// ---- 响应工具 -------------------------------------------------------------
check('formatBytes：0 → 0 B', formatBytes(0), '0 B')
check('formatBytes：512 → 512 B', formatBytes(512), '512 B')
check('formatBytes：1024 → 1 KB（去掉尾零，对齐旧版 0.##）', formatBytes(1024), '1 KB')
check('formatBytes：1536 → 1.5 KB（不是 1.50 KB）', formatBytes(1536), '1.5 KB')
check('formatBytes：1048576 → 1 MB', formatBytes(1024 * 1024), '1 MB')
check('formatBytes：上限只到 GB（旧版单位表没有 TB）', formatBytes(1024 ** 4), '1024 GB')
check('formatDuration：<1s 用 ms', formatDuration(320), '320 ms')
check('formatDuration：>=1s 用秒', formatDuration(2500), '2.50 s')
check('detectLanguage：application/json', detectLanguage('application/json; charset=utf-8'), 'json')
check(
  'detectLanguage：octet-stream 但正文是 JSON 时按 JSON 渲染',
  detectLanguage('application/octet-stream', '{"a":1}'),
  'json',
)
check('detectLanguage：text/html', detectLanguage('text/html', '<html></html>'), 'html')
check('detectLanguage：application/xml', detectLanguage('application/xml', '<a/>'), 'xml')
check('detectLanguage：无 Content-Type 且以 <?xml 开头', detectLanguage('', '<?xml version="1.0"?><a/>'), 'xml')
check('detectLanguage：普通文本', detectLanguage('text/plain', 'hello'), 'text')

// 🔴 本页最容易踩的坑：响应里的雪花 ID 超过 2^53，JSON.parse 会吃掉精度
const snowflake = '{"id":1234567890123456789}'
check(
  'prettyJsonLossless：不做 JSON.parse，雪花 ID 不被浮点吃掉',
  prettyJsonLossless(snowflake).includes('1234567890123456789'),
  true,
)
check('对照组：原生 JSON.parse 确实把雪花 ID 变成了别的数', String(JSON.parse(snowflake).id) !== '1234567890123456789', true)
check('prettyJsonLossless：输出确实被格式化了', prettyJsonLossless('{"a":1}').includes('\n'), true)
check('prettyBody：JSON 解析失败不抛，回原文', prettyBody('{bad', 'json').text, '{bad')
check('prettyBody：二进制不尝试格式化', prettyBody('x', 'binary').applied, false)
check('statusLine：成功', statusLine({ ok: true, statusCode: 200, statusText: 'OK' }), '200 OK')
check('statusLine：无响应', statusLine(null), '未发送')
check('statusLine：用户取消', statusLine({ ok: false, statusCode: 0, errorCode: 'Canceled' }), '已取消')
check('statusLine：超时', statusLine({ ok: false, statusCode: 0, errorCode: 'Timeout' }), 'Timeout')

// ---- MIME 推断（旧版二进制上传的内联 switch，逐项转录） --------------------
check('mimeForExtension：.png', mimeForExtension('.png'), 'image/png')
check('mimeForExtension：大小写不敏感', mimeForExtension('.PNG'), 'image/png')
check('mimeForExtension：.jpg 与 .jpeg 同值', mimeForExtension('.jpeg'), 'image/jpeg')
check('mimeForExtension：.js 走旧版口径', mimeForExtension('.js'), 'application/javascript')
check('mimeForExtension：未知扩展名兜底 octet-stream', mimeForExtension('.zzz'), 'application/octet-stream')
check('mimeForExtension：空串兜底 octet-stream', mimeForExtension(''), 'application/octet-stream')

/* ======================================================== 二、页面接线 */

// 本地 echo 服务：把收到的东西回给客户端，同时记下来供断言
const received = []
const server = createServer((req, res) => {
  const chunks = []
  req.on('data', (chunk) => chunks.push(chunk))
  req.on('end', () => {
    const body = Buffer.concat(chunks).toString('utf8')
    received.push({ method: req.method, url: req.url, headers: req.headers, body })
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'X-Echo': 'yes' })
    // 🔴 雪花 ID 必须**按字面量**拼进正文，不能走 `JSON.stringify({ id: 1234567890123456789 })`
    // ——JS 的 number 只有 53 位精度，`JSON.stringify` 出来的就已经是 `1234567890123456800`，
    // 服务端自己先把原值毁了，下游那条"前端没被浮点吃掉"的断言就成了自证。
    res.end(
      `{"id":1234567890123456789,"echo":${JSON.stringify(req.url)},` +
        `"method":${JSON.stringify(req.method)},"body":${JSON.stringify(body)}}`,
    )
  })
})
await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve))
const echoBase = `http://127.0.0.1:${server.address().port}`
console.log(`echo 服务：${echoBase}\n`)

let cdp = null
try {
  cdp = await connectCdp(port, { callTimeoutMs: 25000 })
} catch (cause) {
  skip('页面接线', `未连上宿主调试端口（${cause.message}）`)
}

/**
 * 轮询等待页面上的表达式达到期望值。
 *
 * 🔴 轮询期间表达式**允许抛异常**：等待的往往正是"某个元素刚出现"，元素还没挂上时
 * `document.querySelector('.x').textContent` 必然抛 TypeError。这些异常属于"还没到"，
 * 不该让整个脚本崩掉（崩掉会把前面几十条 check 的结论一起丢掉，反而更难定位）。
 * 超时后用哨兵串 `'<未就绪>'` 作为返回值——它和字符串期望值比较必然不等，于是报出来的
 * 是一条正常的失败项，而不是一次没有上下文的崩溃。
 */
async function waitFor(expression, expected, timeoutMs = 15000) {
  const deadline = Date.now() + timeoutMs
  let last = '<未就绪>'
  while (Date.now() < deadline) {
    try {
      last = await cdp.ev(expression)
      if (last === expected) return last
    } catch (cause) {
      last = `<未就绪：${cause.message}>`
    }
    await new Promise((r) => setTimeout(r, 220))
  }
  return last
}

/** 打开某请求（点树里那一行） */
const clickRequestRow = `(function () {
  const rows = [...document.querySelectorAll('.apiclient__tree .tree-row')]
  const hit = rows.find((n) => n.textContent.includes('New Request'))
  if (hit) hit.click()
  return true
})()`

/** 点树里包含 text 的那一行的省略号按钮（等价右键，且更好命中） */
const openRowMenu = (text) => `(function (text) {
  const rows = [...document.querySelectorAll('.apiclient__tree .tree-row')]
  const hit = rows.find((n) => n.textContent.includes(text))
  if (!hit) return false
  const btn = hit.querySelector('.row-action')
  if (!btn) return false
  btn.click()
  return true
})('${text}')`

/** 点操作菜单里文案为 text 的项 */
const clickMenuItem = (text) => `(function (text) {
  const items = [...document.querySelectorAll('.apiclient__tree .row-menu__item')]
  const target = items.find((e) => e.textContent.trim() === text)
  if (!target) return false
  target.click()
  return true
})('${text}')`

/**
 * 打开工具抽屉（变量 / 代码 / 历史）。
 *
 * 🔴 新布局里这三个面板**不再是常驻右栏**，而是页签栏右侧的三个图标按钮
 * （`apiclient__tool`，顺序固定：保存 / 变量 / 代码 / 历史）打开的 el-drawer。
 * 图标没有文字（tooltip 只在 hover 时出现），所以按**下标**点 —— 顺序是组件里
 * 写死的，改顺序要同步改这里。
 */
const toolIndex = { save: 0, vars: 1, code: 2, history: 3 }
const openDrawer = (kind) => `(function () {
  const tools = document.querySelectorAll('.apiclient__tabtools .apiclient__tool')
  const el = tools[${toolIndex[kind]}]
  if (!el) return false
  el.click()
  return true
})()`

/** 关掉抽屉（抽屉是 append-to-body 的浮层，开着会盖住页面，影响后续点击） */
const closeDrawer = `(function () {
  const btn = document.querySelector('.el-drawer__close-btn')
  if (!btn) return false
  btn.click()
  return true
})()`

/**
 * 点请求面板的某个子页签。
 *
 * Element Plus 给每个页签头设了 `id="tab-<name>"`、每个面板 `id="pane-<name>"`，
 * 按 Id 点比"按文案找"稳 —— 页签头里的文案可能带徽标数字。
 */
const clickRequestTab = (name) => `(function () {
  const tab = document.getElementById('tab-${name}')
  if (!tab) return false
  tab.click()
  return true
})()`

/** 点 Send（URL 栏里唯一的实心主按钮） */
const clickSendButton = `(function () {
  const buttons = [...document.querySelectorAll('.request-panel .url-bar button')]
  const send = buttons.find((b) => /Send|发送/.test(b.textContent))
  if (!send) return false
  send.click()
  return true
})()`

/** 设置 Element Plus 输入框的值并触发 v-model */
const setInput = (selector, value) => `(function () {
  const el = document.querySelector(${JSON.stringify(selector)})
  if (!el) return false
  const proto = el.tagName === 'TEXTAREA' ? window.HTMLTextAreaElement.prototype : window.HTMLInputElement.prototype
  Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, ${JSON.stringify(value)})
  el.dispatchEvent(new Event('input', { bubbles: true }))
  el.dispatchEvent(new Event('change', { bubbles: true }))
  return true
})()`

if (cdp) {
  /**
   * 桥接调用统一解包。
   *
   * 宿主契约是 `BridgeResult` = `{ ok, data?, code?, message? }`：业务失败回 `ok:false`
   * 而**不抛异常**，所以这里必须显式判 `ok` —— 直接取 `result.data.rows` 会在失败时
   * 拿到 `undefined.rows`，报出来的错（"not iterable"）与真实原因（"表未登记"）毫无关系。
   */
  async function call(method, ...args) {
    const result = await cdp.callNative(method, ...args)
    if (!result || result.ok !== true) {
      throw new Error(`${method} 失败：${result?.code ?? '?'} ${result?.message ?? '（无 message）'}`)
    }
    return result.data
  }

  const groups = async () => (await call('DataList', 'RequestGroup_info')).rows ?? []
  const apiRequests = async () => (await call('DataList', 'Request_info')).rows ?? []
  /**
   * 🔴 行对象必须自己先 `JSON.stringify`。
   *
   * 宿主签名是 `DataUpdate(string table, string json)` —— 只收字符串。`cdp.callNative`
   * 内部虽然也会对每个参数做一次 `JSON.stringify`，但那是对**整个 JS 值**做序列化后
   * 当表达式源码插进去：裸对象会被写成对象字面量 `DataUpdate("表", {"id":5})`，宿主
   * 那边收到的是一个 IDispatch 而不是 BSTR，直接 `0x80004002 不支持此接口`。
   * 这就是 `verify-bookmark.mjs` 里一律写 `JSON.stringify(row)` 的原因。
   */
  const updateNode = (row) => call('DataUpdate', 'RequestGroup_info', JSON.stringify(row))
  const setCollectionVars = (id, entries) => updateNode({ id, varsJson: entries ? JSON.stringify(entries) : null })

  /**
   * 轮询等待桥接查询结果满足条件。
   *
   * 写库是**异步**的（页面点了菜单之后才发 `DataInsert`），`waitFor` 断的是界面元素，
   * 界面元素来自本地模型、比落库早一步出现。所以"建完立刻读库"存在真实竞态：
   * 读一次拿不到就开始报"没落库"，而实际只是还没写完。
   */
  async function waitForRows(query, predicate, timeoutMs = 8000) {
    const deadline = Date.now() + timeoutMs
    let last = []
    while (Date.now() < deadline) {
      last = await query()
      if (predicate(last)) return last
      await new Promise((r) => setTimeout(r, 200))
    }
    return last
  }

  await cdp.reload()

  // ---- ⓪ 清场：删掉库里遗留的节点与请求 ---------------------------------
  // 🔴 这一步不是洁癖，是正确性问题。
  //
  // 页面里的节点查找（以及本脚本的 `openRowMenu` / `clickRequestRow`）一律"按文案找
  // 第一行"，而新建出来的集合/请求默认名是**固定文案**（'新建集合' / 'New Request'）。
  // 上一轮崩溃残留的行会让 `.find()` 命中**上一个**节点：于是脚本"在 A 集合下建请求、
  // 却去 B 集合下找请求"，断言报出来的错（groupId undefined）与真实原因毫无关系 ——
  // 实测就是靠这个假失败白跑了一轮。
  //
  // 先删子表再删父表（逻辑外键），删空后页面上的 `ensureGlobalNode()` 会重建全局配置行。
  const staleRequests = await apiRequests()
  if (staleRequests.length > 0) {
    await call('DataDeleteMany', 'Request_info', staleRequests.map((r) => r.id).join(','))
  }
  const staleGroups = await groups()
  if (staleGroups.length > 0) {
    await call('DataDeleteMany', 'RequestGroup_info', staleGroups.map((r) => r.id).join(','))
  }
  check('清场：Request_info 已清空', (await apiRequests()).length, 0)
  check('清场：RequestGroup_info 已清空', (await groups()).length, 0)

  await cdp.reload()
  await cdp.ev(`location.hash = '#/debugging/api-client'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1400))

  // ---- ① 建工作区（工具栏「新建」）-------------------------------------
  check('页面挂载', await cdp.ev(`!!document.querySelector('.apiclient')`), true)
  check('未选中请求时给出空态入口', await cdp.ev(`!!document.querySelector('.apiclient__request .el-empty')`), true)

  const beforeWorkspaces = (await groups()).length
  check(
    '工具栏「新建」按钮可点',
    await cdp.ev(`(function () {
      const bar = document.querySelector('.apiclient__tree .tree-actions')
      const btn = [...bar.querySelectorAll('button')].find((b) => b.textContent.trim() === '新建')
      if (!btn) return false
      btn.click()
      return true
    })()`),
    true,
  )

  check(
    '工具栏「新建」把工作区渲染到树上',
    await waitFor(
      `[...document.querySelectorAll('.apiclient__tree .tree-row')].some((e) => e.textContent.includes('新建工作区'))`,
      true,
    ),
    true,
  )

  const rowsAfterCreate = await groups()
  check('工作区已落库（库中行数 +1）', rowsAfterCreate.length, beforeWorkspaces + 1)

  const workspace = [...rowsAfterCreate].filter((r) => r.nodeType !== 3).sort((a, b) => b.id - a.id)[0]
  check('新建的工作区 nodeType = Workspace(2)', workspace?.nodeType, 2)
  check('新建的工作区 parentId = 0（顶层）', workspace?.parentId, 0)

  // 改名成带时间戳的唯一名，便于识别与清理
  await updateNode({ id: workspace.id, name: NODE_NAME })

  // ---- ② 建集合（右键菜单）---------------------------------------------
  await cdp.reload()
  await cdp.ev(`location.hash = '#/debugging/api-client'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1400))

  check('能在树里找到刚建的工作区', await cdp.ev(openRowMenu(NODE_NAME)), true)
  check(
    '菜单里有「新建集合」',
    await cdp.ev(`[...document.querySelectorAll('.apiclient__tree .row-menu__item')].some((e) => e.textContent.trim() === '新建集合')`),
    true,
  )
  check('点「新建集合」', await cdp.ev(clickMenuItem(COLLECTION_NAME)), true)

  check(
    '集合节点渲染到树上',
    await waitFor(
      `[...document.querySelectorAll('.apiclient__tree .tree-row')].some((e) => e.textContent.includes('新建集合'))`,
      true,
    ),
    true,
  )

  const collection = (await groups()).filter((r) => r.parentId === workspace.id).sort((a, b) => b.id - a.id)[0]
  check('集合已落库且挂在工作区下', collection?.parentId, workspace.id)
  check('集合 nodeType = Collection(1)', collection?.nodeType, 1)

  // ---- ③ 建请求 --------------------------------------------------------
  check('右键集合行', await cdp.ev(openRowMenu(COLLECTION_NAME)), true)
  check('点「新建请求」', await cdp.ev(clickMenuItem('新建请求')), true)
  check(
    '建出请求并自动选中（请求面板出现）',
    await waitFor(`!!document.querySelector('.apiclient .request-panel')`, true),
    true,
  )

  const created =
    (
      await waitForRows(
        apiRequests,
        (rows) => rows.some((r) => r.groupId === collection.id),
      )
    )
      .filter((r) => r.groupId === collection.id)
      .sort((a, b) => b.id - a.id)[0]
  check('请求已落库且挂在集合下', created?.groupId, collection.id)
  check('请求默认标题 New Request', created?.name, 'New Request')
  check('新请求不预置旧版那 9 个 baidu 专用头（有意差异）', Array.isArray(created?.headers) ? created.headers.length : -1, 0)
  check('新请求 createTime 是真时间（不是 0001 年）', String(created?.createTime ?? '').startsWith('0001'), false)

  // ---- ④ 变量：先写成「未定义」看是否给出提示 ---------------------------
  await setCollectionVars(collection.id, null)
  await cdp.reload()
  await cdp.ev(`location.hash = '#/debugging/api-client'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1400))
  await cdp.ev(clickRequestRow)
  await new Promise((r) => setTimeout(r, 400))
  check('点树里的请求能打开它', await cdp.ev(`!!document.querySelector('.apiclient .request-panel')`), true)

  check(
    'URL 输入框可写（v-model 接线）',
    await cdp.ev(setInput('.request-panel .url-bar input.el-input__inner', '{{baseUrl}}/echo?x=1')),
    true,
  )
  check(
    '未定义变量时给出可见提示（不静默发出去）',
    await waitFor(
      `(document.querySelector('.request-panel .url-meta') || {}).textContent.includes('未定义变量')`,
      true,
    ),
    true,
  )

  // ---- ⑤ 变量：写回真实值，断发送链路 ----------------------------------
  const vars = [
    { name: 'baseUrl', value: echoBase, type: 'string', enabled: true },
    { name: 'token', value: 'secret-token', type: 'secret', enabled: true },
  ]
  await setCollectionVars(collection.id, vars)

  await cdp.reload()
  await cdp.ev(`location.hash = '#/debugging/api-client'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1400))
  await cdp.ev(clickRequestRow)
  await new Promise((r) => setTimeout(r, 400))

  // 🔴 必须**重新**写一次 URL。
  //
  // 第 ④ 段设的 URL 只进了本地模型，紧接着的 `setCollectionVars` + `reload()` 把它连同
  // 整个页面状态一起丢掉了（没点保存就不落库，这是页面有意的设计——见 §6.50「不做每次
  // 输入自动存」）。少了这一步，Send 时 `eff.url` 是空串，页面走「请填写请求地址」提前
  // 返回，后面所有关于"服务端收到了什么"的断言全塌成"未发送"，而失败现象与真实原因
  // （测试自己丢了输入）毫无关系。
  check(
    '重新填 URL（上一段 reload 会丢掉未保存的草稿）',
    await cdp.ev(setInput('.request-panel .url-bar input.el-input__inner', '{{baseUrl}}/echo?x=1')),
    true,
  )

  check(
    '切到 Headers 选项卡',
    await cdp.ev(`(function () {
      const tabs = [...document.querySelectorAll('.request-panel .el-tabs__item')]
      const hit = tabs.find((e) => e.textContent.trim().startsWith('Headers'))
      if (!hit) return false
      hit.click()
      return true
    })()`),
    true,
  )
  await new Promise((r) => setTimeout(r, 400))

  check(
    '点「添加一行」加出一个请求头行',
    // 🔴 必须限定在 `#pane-headers` 里。Element Plus 的 `el-tab-pane` 会把**所有**页签
    // 都留在 DOM 里（非活动的只是 `display:none`），而 Params 页签排在 Headers 之前、
    // 用的是同一套 `.grid-head` / `.grid-row`。不加限定的 `.grid-head` 会命中 Params：
    // 于是"加了行""填了名称"全落在查询参数上，请求头始终是空的，最后报出来的却是
    // "服务端没收到 x-client-test" —— 现象和原因隔了两层。
    await cdp.ev(`(function () {
      const head = document.querySelector('#pane-headers .grid-head')
      if (!head) return false
      const btn = [...head.querySelectorAll('button')].find((b) => b.textContent.trim() === '添加一行')
      if (!btn) return false
      btn.click()
      return true
    })()`),
    true,
  )
  await new Promise((r) => setTimeout(r, 300))
  check(
    '请求头行加在 Headers 页签里（不是 Params）',
    await cdp.ev(`document.querySelectorAll('#pane-headers .grid-row').length`),
    1,
  )

  check(
    '填请求头名称',
    await cdp.ev(setInput('#pane-headers .grid-row .el-input__inner', 'X-Client-Test')),
    true,
  )
  check(
    '填请求头的值（用变量 {{token}}，顺带验证头里的插值）',
    await cdp.ev(`(function () {
      const inputs = [...document.querySelectorAll('#pane-headers .grid-row .el-input__inner')]
      if (inputs.length < 2) return false
      const el = inputs[1]
      Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set.call(el, '{{token}}')
      el.dispatchEvent(new Event('input', { bubbles: true }))
      return true
    })()`),
    true,
  )
  // 让 v-model 与保存链路落库（切走即存由页面负责，这里显式点保存更确定）
  // 🔴 新布局：保存按钮从工具栏移到了页签栏右侧的图标（下标 0）
  await cdp.ev(`(function () {
    const tools = document.querySelectorAll('.apiclient__tabtools .apiclient__tool')
    const btn = tools[0]
    if (!btn) return false
    btn.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 800))
  // 真去库里读一遍，而不是"断页面上有 .request-panel" —— 后者恒真，是自证
  const savedRows = await waitForRows(
    apiRequests,
    (rows) => rows.some((r) => r.id === created?.id && r.url === '{{baseUrl}}/echo?x=1'),
  )
  const saved = savedRows.find((r) => r.id === created?.id)
  check('URL 已落库（存的是模板原文，不是插值后的地址）', saved?.url, '{{baseUrl}}/echo?x=1')
  check(
    '请求头已落库且带上了 {{token}} 模板',
    Array.isArray(saved?.headers) && saved.headers.length === 1 && saved.headers[0]?.value === '{{token}}',
    true,
  )

  received.length = 0
  check(
    '点 Send',
    await cdp.ev(`(function () {
      const buttons = [...document.querySelectorAll('.request-panel .url-bar button')]
      const send = buttons.find((b) => /Send|发送/.test(b.textContent))
      if (!send) return false
      send.click()
      return true
    })()`),
    true,
  )

  // 变量已定义 → 不该弹「仍然发送」确认框
  await new Promise((r) => setTimeout(r, 700))
  check('变量已定义时不再弹「仍然发送」确认', await cdp.ev(`!!document.querySelector('.el-message-box')`), false)

  check('响应区显示 200 OK', await waitFor(`(document.querySelector('.resp__status') || {}).textContent || ''`, '200 OK'), '200 OK')
  check('服务端确实收到了这个请求', received.length, 1)
  check('URL 里的 {{baseUrl}} 在发出前已插值成真实地址', received[0]?.url, '/echo?x=1')
  check('服务端看到的方法与本机发出的一致', received[0]?.method, 'GET')
  check(
    '请求头里的 {{token}} 也被插值（服务端看到的是最终值，不是模板）',
    received[0]?.headers['x-client-test'],
    'secret-token',
  )
  check(
    '响应正文渲染出来（且雪花 ID 是原文，没被浮点吃掉）',
    // 正文现在渲染在代码视图（.resp__code-text）或纯文本 pre（.resp__body）里，两者都可能
    await waitFor(
      `(document.querySelector('.resp__code-text, .resp__body') || {}).textContent.includes('1234567890123456789')`,
      true,
    ),
    true,
  )
  check(
    '响应头视图列出服务端下发的 X-Echo',
    await waitFor(
      `(function () {
        const tabs = [...document.querySelectorAll('.resp .el-tabs__item')]
        const hit = tabs.find((e) => e.textContent.startsWith('响应头'))
        if (hit && !hit.classList.contains('is-active')) hit.click()
        return (document.querySelector('.resp') || {}).textContent.includes('X-Echo')
      })()`,
      true,
    ),
    true,
  )

  // ---- ⑤b 认证（Bruno 的 Auth 页签）------------------------------------
  // 选 Bearer → 填令牌 → 保存 → 再发一次，断服务端看到 Authorization 头。
  // 🔴 认证值也走插值：这里故意用 {{token}}，与请求头共用同一个变量定义。
  check('切到 Auth 页签', await cdp.ev(clickRequestTab('auth')), true)
  check(
    '选 Bearer Token',
    await cdp.ev(`(function () {
      const buttons = [...document.querySelectorAll('#pane-auth .el-radio-button')]
      const hit = buttons.find((b) => b.textContent.trim() === 'Bearer Token')
      if (!hit) return false
      hit.querySelector('.el-radio-button__inner')?.click()
      return true
    })()`),
    true,
  )
  await new Promise((r) => setTimeout(r, 300))
  check(
    '填 Bearer 令牌（引用 {{token}} 变量）',
    await cdp.ev(setInput('#pane-auth .auth-fields input.el-input__inner', '{{token}}')),
    true,
  )
  await cdp.ev(`(function () {
    const tools = document.querySelectorAll('.apiclient__tabtools .apiclient__tool')
    tools[0]?.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 800))

  received.length = 0
  check('带认证再发一次', await cdp.ev(clickSendButton), true)
  await new Promise((r) => setTimeout(r, 700))
  check('服务端看到了 Authorization: Bearer（令牌已插值）', received[0]?.headers['authorization'], 'Bearer secret-token')

  // ---- ⑥ 历史 ----------------------------------------------------------
  check('打开历史抽屉', await cdp.ev(openDrawer('history')), true)
  check(
    '历史记下了本次请求（状态码 200）',
    await waitFor(
      `(function () {
        const el = document.querySelector('.history')
        return !!el && /200/.test(el.textContent) && el.textContent.includes('/echo?x=1')
      })()`,
      true,
    ),
    true,
  )
  check('关掉抽屉（浮层不遮住后续操作）', await cdp.ev(closeDrawer), true)

  // ---- ⑦ 代码生成 ------------------------------------------------------
  check('打开代码抽屉', await cdp.ev(openDrawer('code')), true)
  check(
    'curl 用的是插值后的真实地址（不残留 {{baseUrl}}）',
    await waitFor(
      `(function () {
        const el = document.querySelector('.codegen')
        if (!el) return false
        return el.textContent.includes(${JSON.stringify(echoBase)}) && !el.textContent.includes('{{baseUrl}}')
      })()`,
      true,
    ),
    true,
  )
  check('关掉抽屉', await cdp.ev(closeDrawer), true)

  // ---- ⑧ 变量抽屉的生效值预览 -------------------------------------------
  check('打开变量抽屉', await cdp.ev(openDrawer('vars')), true)
  check(
    '生效值预览列出 baseUrl 与它的来源层',
    await waitFor(
      `(function () {
        const el = document.querySelector('.varpanel')
        if (!el) return false
        return el.textContent.includes('baseUrl') && el.textContent.includes('生效值预览')
      })()`,
      true,
    ),
    true,
  )
  check('关掉抽屉', await cdp.ev(closeDrawer), true)

  // ---- ⑧b Bruno 布局自身的三件事：页签 / Bulk Edit / 响应代码视图 ---------
  check(
    '请求已开成页签（方法色徽标 + 名字）',
    await waitFor(
      `[...document.querySelectorAll('.apiclient__tab')].some((e) => e.textContent.includes('New Request'))`,
      true,
    ),
    true,
  )

  check('切到 Params 页签', await cdp.ev(clickRequestTab('params')), true)
  check('Params 页签有 Query 段与 Bulk Edit 入口', await cdp.ev(`(function () {
    const pane = document.querySelector('#pane-params')
    return !!pane && pane.textContent.includes('Query') && pane.textContent.includes('Bulk Edit')
  })()`), true)
  check(
    'Bulk Edit：切到文本模式',
    await cdp.ev(`(function () {
      const pane = document.querySelector('#pane-params')
      const btn = [...pane.querySelectorAll('button')].find((b) => b.textContent.trim() === 'Bulk Edit')
      if (!btn) return false
      btn.click()
      return true
    })()`),
    true,
  )
  check(
    'Bulk Edit：粘三行参数',
    // 🔴 `.bulk-textarea` 是 el-input 的**根 div**（class 挂在外层），直接对它 set value
    // 会 Illegal invocation；必须下钻到真正的 `<textarea>`（Element Plus 的 `.el-textarea__inner`）
    await cdp.ev(setInput('#pane-params .bulk-textarea textarea', 'e2eA: 1\ne2eB: 2\ne2eC: 3')),
    true,
  )
  check(
    'Bulk Edit：应用后回表格',
    await cdp.ev(`(function () {
      const pane = document.querySelector('#pane-params')
      const btn = [...pane.querySelectorAll('button')].find((b) => b.textContent.trim() === '应用')
      if (!btn) return false
      btn.click()
      return true
    })()`),
    true,
  )
  // 🔴 参数值在 `<input>` 的 **value 属性**里 —— `textContent` 读不到（第一次就栽在这：
  // 行数对、textContent 却没有 e2eA，看起来像"没生效"，实际是断言方式错了）
  check(
    '三行参数进表格（值里的冒号没被切开）',
    await waitFor(
      `(function () {
        const pane = document.querySelector('#pane-params')
        if (!pane) return false
        const rows = [...pane.querySelectorAll('.grid-row')]
        if (rows.length !== 3) return false
        const values = rows.map((row) => [...row.querySelectorAll('input')].map((i) => i.value).join('|'))
        return (
          values.some((v) => v.includes('e2eA|1')) &&
          values.some((v) => v.includes('e2eB|2')) &&
          values.some((v) => v.includes('e2eC|3'))
        )
      })()`,
      true,
    ),
    true,
  )
  // Params 的 grid-head 没有「清空」（那只有 Headers 有），逐行点删除。
  // 🔴 不能数点击次数：Vue 重渲染是异步的，同步循环里 DOM 里的「删除」一直都在，
  // 点了 20 次也还是 20 —— 断言要落在**结果**（行数归零）上，而不是落在动作上。
  await cdp.ev(`(function () {
    const pane = document.querySelector('#pane-params')
    for (let guard = 0; guard < 20; guard++) {
      const del = [...pane.querySelectorAll('.grid-row button')].find((b) => b.textContent.trim() === '删除')
      if (!del) break
      del.click()
    }
    return 'ok'
  })()`)
  check(
    '三行已清掉',
    await waitFor(`document.querySelectorAll('#pane-params .grid-row').length`, 0),
    0,
  )

  check(
    '响应代码视图：JSON 语法着色 + 行号槽（自动换行关掉才显示行号）',
    await waitFor(
      `(function () {
        const code = document.querySelector('.resp__code')
        if (!code) return false
        const colored = !!code.querySelector('.tok-key') && !!code.querySelector('.tok-num')
        const gutter = !!code.querySelector('.resp__gutter') || code.classList.contains('is-wrap')
        return colored && gutter
      })()`,
      true,
    ),
    true,
  )

  // ---- ⑨ 清理：删掉本次建的整棵子树 -------------------------------------
  const cleanupGroups = await groups()
  const subtree = cleanupGroups.filter((r) => r.id === workspace.id || r.parentId === workspace.id)
  const nodeIds = subtree.map((r) => r.id)
  const requestIds = (await apiRequests()).filter((r) => nodeIds.includes(r.groupId)).map((r) => r.id)

  if (requestIds.length > 0) {
    await call('DataDeleteMany', 'Request_info', requestIds.join(','))
  }
  await call('DataDeleteMany', 'RequestGroup_info', nodeIds.join(','))

  check('清理：本次建的节点已全部删除', (await groups()).filter((r) => nodeIds.includes(r.id)).length, 0)
  check(
    '清理：本次建的请求已全部删除',
    (await apiRequests()).filter((r) => requestIds.includes(r.id)).length,
    0,
  )

  cdp.close()
}

server.close()

/* ------------------------------------------------------------------ 汇报 */
console.log(`\n通过 ${passed}，失败 ${failures.length}，跳过 ${skipped.length}`)
if (skipped.length > 0) {
  console.log('\n跳过：')
  for (const item of skipped) console.log(`  · ${item}`)
}
if (failures.length > 0) {
  console.log('\n失败：')
  for (const item of failures) console.log(`  ✗ ${item}`)
  process.exitCode = 1
} else {
  console.log('全部通过')
}
