// CSS 夹具生成器
//
// 与 YAML 那批同理（见 tools/oracle-json-yaml/README.md）：
// 输入里有大量换行，用**模板字符串写真实换行**，不要写成 `'a\nb'` 这种转义串。
//
// 重新生成：node tools/fixtures/build-css-fixtures.mjs

import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))

const fixtures = [
  {
    name: 'basic',
    input: `body { margin: 0; padding: 0; }`,
  },
  {
    name: 'multi-rule',
    input: `body {
  margin: 0;
}
.name { color: red; }
#id { color: blue }
`,
  },
  {
    name: 'with-comments',
    input: `/* 头部注释 */
body { margin: 0; /* 行内注释 */ padding: 0; }
/* 尾部
   多行注释 */
a { color: red; }
`,
  },
  {
    name: 'media-query',
    input: `@media (max-width:600px) {
  body { font-size: 12px; }
  .a { color: red; }
}
`,
  },
  {
    name: 'pseudo',
    input: `a:hover { color: red; }
li:first-child { margin-top: 0; }
p::before { content: "x"; }
`,
  },
  {
    name: 'attribute-selector',
    input: `input[type=text] { border: 1px solid #ccc; }
a[href^="http"] { color: green; }
`,
  },
  {
    name: 'uppercase-props',
    input: `BODY { MARGIN: 0; COLOR: RED; BACKGROUND-COLOR: #FFF; }`,
  },
  {
    name: 'minified-input',
    input: `body{margin:0;padding:0}a{color:red}b{color:blue}`,
  },
  {
    name: 'combined-selectors',
    input: `h1, h2 , h3 { margin: 0 }`,
  },
  {
    name: 'important',
    input: `.a { color: red !important; }`,
  },
  {
    name: 'url-and-content',
    input: `.a { background: url("a b.png") no-repeat; content: "a;b{c}"; }`,
  },
  {
    name: 'keyframes',
    input: `@keyframes spin {
  from { transform: rotate(0deg); }
  to { transform: rotate(360deg); }
}
`,
  },
  {
    name: 'import-charset',
    input: `@charset "utf-8";
@import url("a.css");
body { margin: 0 }
`,
  },
  {
    name: 'decl-no-semicolon',
    input: `.a { color: red
      }`,
  },
  {
    name: 'double-semicolons',
    input: `.a { color: red;; margin: 0 ; ; }`,
  },
  {
    name: 'css-variables',
    input: `:root { --main-color: #06c; --gap: 8px; }
.a { color: var(--main-color); margin: calc(var(--gap) * 2); }
`,
  },
  { name: 'empty-string', input: `` },
  { name: 'only-whitespace', input: `   \n\t  \n` },
  { name: 'empty-rule', input: `.a {}` },
  {
    name: 'numeric-selectors',
    input: `.c1 { color: red; }
.c2 , .c3 { color: blue; }
#d4 { color: green; }
`,
  },
  {
    name: 'trailing-comment-only',
    input: `/* 只有注释 */
`,
  },
  {
    name: 'comment-inside-decl',
    input: `.a { color: /* c */ red; }`,
  },
  {
    name: 'deep-nesting',
    input: `@media screen {
  @supports (display: grid) {
    .a { display: grid; }
  }
}
`,
  },
  {
    name: 'crlf-input',
    input: `.a {\r\n  color: red;\r\n}\r\n`,
  },
]

// 自检：换行必须是真换行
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

writeFileSync(join(here, 'css.fixtures.json'), JSON.stringify(fixtures, null, 2) + '\n')
console.log(`已生成 ${fixtures.length} 条 CSS 夹具，自检通过`)
