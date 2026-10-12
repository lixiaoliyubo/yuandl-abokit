/**
 * 音乐播放器「切页不丢状态」—— 验证
 * ----------------------------------------------------------------------------
 *   node tools/verify-music-state.mjs [CDP端口] [--shot 输出png]
 *
 * 背景（用户 2026-10-12 反馈）："当我打开了音乐播放器后，搜索了云音乐，
 * 再切换其它页面再切换到播放器后被初始化了"。
 *
 * 根因：`MusicView` 没挂 `keep-alive`（**也不能挂** —— 宿主靠 `pageUnmounted`
 * 决定离开页面时是否弹小窗口 / 存播放进度），组件一 unmount 局部 `ref` 就清空。
 * 修法：把"用户看得见的数据"提到 `stores/music.ts`（模块级，随应用存活）。
 *
 * 本脚本验证的是**机制**（同一 store 里的其他字段同理存活），做法：
 *   1. 进音乐页 → 切到「云音乐」→ 往搜索框里打字（`cloudKeyword` 是 store 字段）；
 *   2. 跳到别的路由再跳回来（**真的 unmount 一次**）；
 *   3. 断言：左侧菜单仍停在「云音乐」（`activeMenu`）、搜索框里的字还在（`cloudKeyword`）。
 *
 * 🔴 刻意**不发起真实搜索**：那需要云音乐服务在线（`verify-music-cloud.mjs` 负责那段）。
 *    也不需要服务在线 —— `cloudConfigured` 只取决于配置里有没有写接口地址，
 *    所以本脚本前置条件是配置里 `Music:CloudApiBaseUrl` 非空。
 *
 * 退出码：有失败项 → 1。
 */

import { writeFileSync } from 'node:fs'
import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'
const shotIndex = process.argv.indexOf('--shot')
const shotPath = shotIndex >= 0 ? process.argv[shotIndex + 1] : null

let passed = 0
const failures = []
function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected)
  if (ok) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

const cdp = await connectCdp(port)
const { ev, send, close } = cdp

/** 点左侧菜单里文案含 label 的那一项（返回是否点到）。 */
async function clickMenu(label) {
  return ev(`(function(){
    var li = Array.prototype.slice.call(document.querySelectorAll('.menu-card .el-menu-item'))
      .find(function(x){ return (x.textContent || '').indexOf(${JSON.stringify(label)}) >= 0 })
    if (!li) return false
    li.click()
    return true
  })()`)
}

/** 当前高亮的菜单项文案（EP 的选中项带 is-active）。 */
async function activeMenuText() {
  return ev(`(function(){
    var li = document.querySelector('.menu-card .el-menu-item.is-active')
    return li ? (li.textContent || '').trim() : ''
  })()`)
}

/** 往云搜索框里输入（走原生 setter + input 事件，绕开 EP 的 v-model 包装）。 */
async function typeKeyword(text) {
  return ev(`(function(){
    var input = document.querySelector('.cloud-search input')
    if (!input) return false
    var setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set
    setter.call(input, ${JSON.stringify(text)})
    input.dispatchEvent(new Event('input', { bubbles: true }))
    return true
  })()`)
}

const readKeyword = () => ev(`(document.querySelector('.cloud-search input') || {}).value ?? ''`)

/** 跳到别的路由，保证真的触发一次 unmount。 */
async function goAwayAndBack() {
  await ev(`location.hash = '#/settings'; 'ok'`)
  await sleep(900)
  await ev(`location.hash = '#/mediaing/music'; 'ok'`)
  await sleep(1500)
}

try {
  /* ---- 起跑线：先离开再进入，拿到一个干净的组件实例 ---- */
  await ev(`location.hash = '#/settings'; 'ok'`)
  await sleep(600)
  await ev(`location.hash = '#/mediaing/music'; 'ok'`)
  await sleep(1600)

  const pageText = await ev('document.body.innerText')
  check('音乐页已挂载（看到左侧菜单）', String(pageText).includes('云音乐'), true)

  /* ---- 1. 切到「云音乐」 ---- */
  check('点到「云音乐」菜单项', await clickMenu('云音乐'), true)
  await sleep(500)
  check('左侧菜单停在「云音乐」', (await activeMenuText()).includes('云音乐'), true)

  const hasSearchInput = await ev(`!!document.querySelector('.cloud-search input')`)
  check(
    '云音乐面板已配置（有搜索框）—— 前置条件：配置里 Music:CloudApiBaseUrl 非空',
    hasSearchInput,
    true,
  )

  /* ---- 2. 打字（cloudKeyword 是 store 字段） ---- */
  const keyword = '切页保持-e2e'
  if (hasSearchInput) {
    check('输入关键字成功', await typeKeyword(keyword), true)
    await sleep(200)
    check('输入框回读到关键字（打字的 v-model 生效）', await readKeyword(), keyword)
  }

  /* ---- 3. 真的离开一次再回来 ---- */
  await goAwayAndBack()

  check('回来时仍在音乐页', String(await ev('document.body.innerText')).includes('云音乐'), true)
  check(
    '🔴 左侧菜单仍停在「云音乐」（activeMenu 跨路由存活）',
    (await activeMenuText()).includes('云音乐'),
    true,
  )
  check(
    '🔴 搜索框里的关键字还在（cloudKeyword 跨路由存活 —— 同 store 里的搜索结果同机制）',
    await readKeyword(),
    keyword,
  )

  /* ---- 顺带看一眼左侧菜单的几何：收窄 + 向左对齐（用户 2026-10-12 晚，推翻白天的"居中"） ---- */
  const geo = await ev(`(function(){
    var card = document.querySelector('.menu-card')
    var item = document.querySelector('.menu-card .el-menu-item')
    if (!card || !item) return null
    var cs = getComputedStyle(item)
    var icon = item.querySelector('.el-icon')
    return {
      cardWidth: Math.round(card.getBoundingClientRect().width),
      justify: cs.justifyContent,
      iconLeft: icon ? Math.round(icon.getBoundingClientRect().left - item.getBoundingClientRect().left) : null,
      countMarginLeft: (function(){
        var c = item.querySelector('.menu-count')
        return c ? getComputedStyle(c).marginLeft : null
      })(),
      menuBorderRight: (function(){
        var m = document.querySelector('.menu-card .el-menu')
        return m ? getComputedStyle(m).borderRightWidth : null
      })(),
      itemWidth: Math.round(item.getBoundingClientRect().width),
    }
  })()`)
  check('取到左侧菜单几何', geo != null, true)
  if (geo) {
    check('🔴 菜单卡片已收窄（140px，原 180px）', geo.cardWidth, 140)
    check('🔴 菜单项向左对齐（不再 justify-content: center）', geo.justify === 'center', false)
    check('🔴 图标贴近 item 左缘（左对齐生效，只留 8px 内边距）', geo.iconLeft !== null && geo.iconLeft <= 12, true)
    check('计数靠右（margin-left 为 auto，成一列对齐）', geo.countMarginLeft, 'auto')
    check('菜单右竖线已去掉', geo.menuBorderRight, '0px')
  }

  if (shotPath) {
    const res = await send('Page.captureScreenshot', { format: 'png' })
    writeFileSync(shotPath, Buffer.from(res.result.data, 'base64'))
    console.log(`已截图 → ${shotPath}`)
  }
} catch (error) {
  failures.push(`脚本异常：${error.message}`)
} finally {
  close()
}

console.log(
  `\n✅ 通过 ${passed} 项` +
    (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`),
)
process.exit(failures.length === 0 ? 0 : 1)
