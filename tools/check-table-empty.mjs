/** 表格空态检测：空数据的表格，空态块必须完整显示且文案居中。 */
import { connectCdp } from './lib/cdp.mjs'
import fs from 'node:fs'

const { ev, send, close } = await connectCdp(process.argv[2] ?? '9222')
await new Promise((r) => setTimeout(r, 2500))

// 有 el-table 且大概率空数据的页面
const routes = [
  ['#/management/file-search', '文件搜索'],
  ['#/management/process', '进程管理'],
  ['/debugging/port-manager', '端口管理'],
  ['#/debugging/port-proxy', '端口转发'],
  ['#/management/remote-desktop', '远程桌面'],
  ['#/management/soft-manage', '软件管理'],
  ['#/management/win-startup', '启动项'],
  ['#/management/registry-scan', '注册表扫描'],
  ['#/management/bookmark', '书签管理'],
]

const problems = []
for (const [route, name] of routes) {
  await ev(`location.hash = '${route}'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2000))
  const r = await ev(`(function(){
    var blocks = Array.from(document.querySelectorAll('.el-table__empty-block'))
    if (blocks.length === 0) return JSON.stringify({ none: true })
    return JSON.stringify(blocks.map(function(b){
      var text = b.querySelector('.el-table__empty-text')
      return {
        h: b.offsetHeight,
        sh: b.scrollHeight,
        clipped: b.scrollHeight > b.clientHeight + 2,
        textVisible: !!text && text.offsetTop >= 0 && (text.offsetTop + text.offsetHeight) <= b.clientHeight,
        text: (b.textContent || '').trim().slice(0, 14)
      }
    }))
  })()`)
  const blocks = JSON.parse(r)
  if (blocks.none) {
    console.log(`${name}: 无空态块（有数据或无表格）`)
    continue
  }
  for (const b of blocks) {
    if (b.clipped || !b.textVisible) {
      problems.push(`${name}: 高度=${b.h}/${b.sh} 裁切=${b.clipped} 文案可见=${b.textVisible} "${b.text}"`)
    } else {
      console.log(`${name}: ✓ 空态块 ${b.h}px 完整居中 "${b.text}"`)
    }
  }
  // 文件搜索页截图
  if (route.includes('file-search')) {
    const res = await send('Page.captureScreenshot', { format: 'png' })
    fs.writeFileSync('E:/Yuandl.ToolsApp.Vue/bin/shot-filesearch-empty.png', Buffer.from(res.result.data, 'base64'))
  }
}

console.log('\\n=== 空态问题 ===')
if (problems.length === 0) console.log('（全部正常）')
for (const p of problems) console.log('  • ' + p)
close()
