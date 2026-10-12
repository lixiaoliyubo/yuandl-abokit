import { connectCdp } from './lib/cdp.mjs'
import { writeFileSync } from 'node:fs'
const cdp = await connectCdp(Number(process.argv[2] || 9222))
const wait = (ms) => new Promise((r) => setTimeout(r, ms))
try {
  await cdp.ev(`location.hash = '#/management/win-startup'; 'ok'`)
  await wait(4000)
  const s = await cdp.ev(`(function () {
    const t = document.querySelector('.win-startup .el-table');
    const heads = Array.from(t.querySelectorAll('thead th')).map((h) => h.innerText.trim());
    const rows = Array.from(t.querySelectorAll('tbody tr'));
    const first = rows.map((tr) => tr.querySelector('td'));
    const imgs = Array.from(t.querySelectorAll('td img.file-icon'));
    return {
      heads: heads,
      rows: rows.length,
      img: imgs.length,
      ph: first.filter((td) => td && td.querySelector('.file-icon--empty')).length,
      decoded: imgs.filter((i) => i.naturalWidth > 0).length,
      distinct: new Set(imgs.map((i) => i.getAttribute('src') || '')).size,
      size: imgs[0] ? imgs[0].naturalWidth + 'x' + imgs[0].naturalHeight : null,
      names: rows.slice(0, 6).map((tr) => tr.children[1].innerText.trim()),
    };
  })()`)
  console.log(JSON.stringify(s, null, 2))
  const res = await cdp.send('Page.captureScreenshot', { format: 'png' })
  writeFileSync('bin/u-win-startup.png', Buffer.from(res.result.data, 'base64'))
  // 顺带截一张详情对话框（点第一行「操作」→ 文件详细信息）
  await cdp.ev(`(function(){ [...document.querySelectorAll('.win-startup tbody button')].find((b)=>b.innerText.trim()==='操作')?.click(); return 'ok' })()`)
  await wait(400)
  await cdp.ev(`(function(){ [...document.querySelectorAll('.row-action__item')].find((i)=>i.innerText.trim()==='文件详细信息'&&i.offsetParent!==null)?.click(); return 'ok' })()`)
  await wait(1600)
  const head = await cdp.ev(`(function(){ const b=document.querySelector('.details-head'); const i=b&&b.querySelector('img.file-icon'); return b? {name: b.querySelector('.details-head-name').innerText, path: b.querySelector('.details-head-path').innerText, iconDecoded: !!i && i.naturalWidth>0} : null })()`)
  console.log('详情头部：', JSON.stringify(head))
  const res2 = await cdp.send('Page.captureScreenshot', { format: 'png' })
  writeFileSync('bin/u-win-startup-details.png', Buffer.from(res2.result.data, 'base64'))
} finally { cdp.close() }
