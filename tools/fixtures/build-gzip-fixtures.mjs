// GZip 夹具生成器
//
// 与 YAML / CSS 那批同理：输入里有换行 → 用**模板字符串写真实换行**。
//
// 重新生成：node tools/fixtures/build-gzip-fixtures.mjs

import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))

const compress = (name, input) => ({ name, action: 'compress', input })
const decompress = (name, input) => ({ name, action: 'decompress', input })

const fixtures = [
  compress('ascii', 'hello world'),
  compress('chinese', '你好，世界！这是一段中文测试文本。'),
  compress('mixed', 'abc中文def🎉emoji'),
  compress('empty', ''),
  compress('whitespace', '   \n\t  '),
  compress('single-char', 'a'),
  compress(
    'repetitive',
    'abcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabcabc',
  ),
  compress(
    'long-text',
    'Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.',
  ),
  compress('json', JSON.stringify({ id: 1, name: '张三', tags: ['a', 'b'], nested: { x: 1 } })),
  compress('multiline', 'line1\nline2\nline3\n'),
  compress('crlf', 'a\r\nb\r\n'),
  compress('control-char', 'a\u0000b\u0001c'),
  compress('high-unicode', '𝕳𝖊𝖑𝖑𝖔 世界 🚀'),
  compress('quotes', 'he said "hi" and \'bye\' \\ backslash'),
  compress('tabs', 'a\tb\tc'),

  // 解压方向：故意放几组非法的
  decompress('bad-base64', '这不是 base64!!!'),
  decompress('base64-not-gzip', Buffer.from('hello world', 'utf8').toString('base64')),
  decompress('empty-base64', ''),
  decompress('truncated-gzip', 'H4sIAAAAAAAA'),
]

const broken = fixtures.filter((item) => item.input.includes('/n'))
if (broken.length > 0) {
  console.error('❌ 夹具自检失败，换行被改写：', broken.map((i) => i.name).join(', '))
  process.exit(1)
}

const seen = new Set()
const duplicated = fixtures.filter((item) => (seen.has(item.name) ? true : (seen.add(item.name), false)))
if (duplicated.length > 0) {
  console.error('❌ 夹具名称重复：', duplicated.map((i) => i.name).join(', '))
  process.exit(1)
}

writeFileSync(join(here, 'gzip.fixtures.json'), JSON.stringify(fixtures, null, 2) + '\n')
console.log(`已生成 ${fixtures.length} 条 GZip 夹具，自检通过`)
