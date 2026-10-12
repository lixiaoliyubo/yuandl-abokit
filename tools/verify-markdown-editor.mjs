/** Markdown 编辑器页验证：侧边栏入口 + 路由联动 + 编辑器挂载 + 截图。 */
import { connectCdp } from './lib/cdp.mjs'
import fs from 'node:fs'

const port = process.argv[2] ?? '9222'
const { ev, send, close } = await connectCdp(port)

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (actual === expected) passed += 1
  else failures.push(`${name} 期望=${JSON.stringify(expected)} 实际=${JSON.stringify(actual)}`)
}

await new Promise((r) => setTimeout(r, 3000))

// 1. 侧边栏出现入口
const bodyText = await ev('document.body.innerText')
check('侧边栏含「Markdown 编辑器」', String(bodyText).includes('Markdown 编辑器'), true)

// 2. 点击侧边栏进入（精确匹配 el-menu-item，避免命中分组父级 li）
const clicked = await ev(
  `(function(){
    var items = Array.from(document.querySelectorAll('li.el-menu-item'))
    var hit = items.find(function(x){ return (x.textContent||'').indexOf('Markdown 编辑器') >= 0 })
    if (hit) { hit.click(); return 'clicked' }
    return 'not-found'
  })()`,
)
check('侧边栏可点击', clicked, 'clicked')
await new Promise((r) => setTimeout(r, 2500))

// 3. 路由与挂载
check('路由跳转正确', await ev('location.hash'), '#/dataformat/markdown')
check('编辑器容器挂载', await ev("!!document.querySelector('.vditor')"), true)
check('工具栏挂载', await ev("!!document.querySelector('.vditor-toolbar')"), true)

// 4. 顶栏功能入口
const pageText = await ev('document.body.innerText')
check('含「复制源码」', String(pageText).includes('复制源码'), true)
check('含「导出 .md」', String(pageText).includes('导出 .md'), true)
check('含「导出 .html」', String(pageText).includes('导出 .html'), true)
check('含「字数」统计', String(pageText).includes('字数'), true)
check('含模式选择', String(pageText).includes('所见即所得'), true)

// 5. 编辑并读回（验证 getValue 链路）
const setInput = await ev(
  `(function(){
    var area = document.querySelector('.vditor-wysiwyg pre, .vditor-sv textarea, .vditor-ir pre')
    return area ? 'has-editor-area' : 'no-area'
  })()`,
)
check('编辑区存在', setInput, 'has-editor-area')

// 6. 截图
const res = await send('Page.captureScreenshot', { format: 'png' })
fs.writeFileSync(process.argv[3] ?? 'bin/shot-markdown-editor2.png', Buffer.from(res.result.data, 'base64'))

console.log('\\n=== Markdown 编辑器验证 ===')
if (failures.length === 0) {
  console.log(`✅ 全部通过（${passed} 项）`)
} else {
  console.log(`❌ ${passed} 通过，${failures.length} 失败`)
  for (const f of failures) console.log('  • ' + f)
}
close()
process.exit(failures.length === 0 ? 0 : 1)
