/**
 * 把代码生成器（`Yuandl.Web/src/utils/apiClient/codegen.ts`）的各种变体输出打印出来。
 * ----------------------------------------------------------------------------
 * 用途有两个：
 *   1. 人工看一遍"生成出来的代码到底长什么样"（模板改动的第一道眼睛）；
 *   2. 喂给 `tools/check-python-codegen.py` 做**真解释器**语法校验
 *      （`node --experimental-strip-types tools/dump-codegen.mjs > out.txt`
 *       然后 `python tools/check-python-codegen.py out.txt`）。
 *
 * 为什么语法校验要绕一圈到 Python：Node 的执行沙箱禁止 `spawnSync` 起子进程，
 * 所以 `verify-apiclient.mjs` 里的 `ast.parse` 校验只能降级为跳过。
 *
 * 运行：node --experimental-strip-types tools/dump-codegen.mjs
 */

import { generateJavaScript, generatePython } from '../Yuandl.Web/src/utils/apiClient/codegen.ts'

/** 覆盖各条分支：体形态 × 重定向 × 证书 × 代理 × 文件上传 */
const base = {
  method: 'PATCH',
  url: 'https://api.example.com/v1/items?a=1',
  protocol: 'rest',
  headers: [
    { key: "X-Token", value: "it's-secret" },
    { key: 'Accept', value: 'application/json' },
  ],
  cookieHeader: 'sid=abc',
  bodyKind: 'raw',
  bodyText: '{"name":"测试"}',
  contentType: 'application/json',
  urlencodedRows: [],
  formRows: [],
  binaryFile: '',
  options: {
    followRedirects: true,
    maxRedirects: 10,
    timeoutMs: 30_000,
    ignoreSslErrors: false,
    decompress: true,
  },
}

const variants = {
  'raw + 重定向': base,
  'none（无体、无头）': { ...base, headers: [], cookieHeader: '', bodyKind: 'none', bodyText: '' },
  'urlencoded': {
    ...base,
    bodyKind: 'urlencoded',
    bodyText: '',
    urlencodedRows: [
      { key: 'a b', value: 'c&d', enabled: true },
      { key: 'skip', value: 'x', enabled: false },
    ],
  },
  'formdata（含文件）': {
    ...base,
    bodyKind: 'formdata',
    formRows: [
      { key: 'avatar', value: 'C:/tmp/a.png', isFile: true, enabled: true },
      { key: 'name', value: '测试', isFile: false, enabled: true },
    ],
  },
  'binary（关证书校验 + 代理）': {
    ...base,
    bodyKind: 'binary',
    bodyText: '',
    binaryFile: 'C:/tmp/b.bin',
    options: { ...base.options, ignoreSslErrors: true, proxyUrl: 'http://127.0.0.1:8080' },
  },
  'HEAD（不跟随重定向）': {
    ...base,
    method: 'HEAD',
    bodyKind: 'none',
    bodyText: '',
    options: { ...base.options, followRedirects: false },
  },
}

for (const [name, request] of Object.entries(variants)) {
  console.log(`===PY:${name.replace(/[^\w]/g, '_')}===`)
  console.log(generatePython(request))
}

for (const [name, request] of Object.entries(variants)) {
  console.log(`===JS:${name.replace(/[^\w]/g, '_')}===`)
  console.log(generateJavaScript(request))
}
