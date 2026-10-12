// 侧边菜单「手风琴」验收：同时至多一个分组展开 + 搜索态例外 + 折叠往返恢复。
//
// 为什么必须真跑：`unique-opened` 的互斥发生在 Element Plus 内部
// （`openMenu` 会把不在同一路径上的分组从 `openedMenus` 里过滤掉），
// 而 `default-openeds` 又**没有 watch** —— 只读代码判不出"改折叠态/改路由后
// 展开的到底是哪一组"。这些只能从真实 DOM 的 `is-opened` 类上读回来。
//
// 用法：先启宿主（带 --webview2-debug-port=9222），再
//   node tools/verify-menu-accordion.mjs [端口]

import { connectCdp } from './lib/cdp.mjs'

const port = Number(process.argv[2] || 9222)
const wait = (ms) => new Promise((r) => setTimeout(r, ms))

const SCOPE = '.shell__aside .shell__menu'

/** 读取侧栏菜单的展开状态快照 */
const SNAPSHOT = `(function () {
  const menu = document.querySelector('${SCOPE}');
  if (!menu) return null;
  const groups = Array.from(menu.querySelectorAll(':scope > .el-sub-menu')).map((sm) => ({
    title: (sm.querySelector(':scope > .el-sub-menu__title .shell__menu-group') || {}).textContent || '',
    opened: sm.classList.contains('is-opened'),
    items: Array.from(sm.querySelectorAll('.el-menu-item')).map((it) => ({
      title: (it.querySelector('.shell__menu-item') || {}).textContent || '',
      active: it.classList.contains('is-active'),
    })),
  }));
  return { groups, route: location.hash };
})()`

let failures = 0

function check(label, ok, detail = '') {
  console.log(`${ok ? '  PASS' : '  FAIL'}  ${label}${detail ? '  —— ' + detail : ''}`)
  if (!ok) failures += 1
}

function summary(snap) {
  if (!snap) return '(菜单不存在)'
  return snap.groups.map((g) => `${g.opened ? '[开]' : '[关]'}${g.title}`).join(' ')
}

function openedTitles(snap) {
  return snap.groups.filter((g) => g.opened).map((g) => g.title)
}

async function clickGroupTitle(cdp, index) {
  await cdp.ev(
    `(function(){ const sm = document.querySelectorAll('${SCOPE} > .el-sub-menu')[${index}];` +
      ` if (!sm) return false; sm.querySelector(':scope > .el-sub-menu__title').click(); return true })()`,
  )
  await wait(350)
}

async function setSearch(cdp, text) {
  await cdp.ev(
    `(function(){ const input = document.querySelector('.shell__aside .shell__search-input input');` +
      ` if (!input) return false;` +
      ` const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set;` +
      ` setter.call(input, ${JSON.stringify(text)});` +
      ` input.dispatchEvent(new Event('input', { bubbles: true })); return true })()`,
  )
  await wait(450)
}

const cdp = await connectCdp(port)

try {
  // ---------------------------------------------------------------
  // 基线：全局布局是否就绪
  // ---------------------------------------------------------------
  console.log('== 0. 等待菜单 ==')
  let snap = null
  for (let i = 0; i < 40; i += 1) {
    snap = await cdp.ev(SNAPSHOT)
    if (snap && snap.groups.length > 0) break
    await wait(500)
  }

  if (!snap || snap.groups.length === 0) {
    console.log('  FAIL  菜单没有渲染出来（宿主/前端未就绪）')
    process.exit(1)
  }

  check('菜单分组数 > 1（才谈得上互斥）', snap.groups.length > 1, `${snap.groups.length} 组`)
  check(
    '首屏恰好展开 1 组',
    openedTitles(snap).length === 1,
    summary(snap),
  )
  const initialOpened = openedTitles(snap)[0]
  const openedGroup = snap.groups.find((g) => g.title === initialOpened)
  check(
    '展开的那一组包含当前路由项（is-active）',
    !!openedGroup && openedGroup.items.some((it) => it.active),
    `路由 ${snap.route}`,
  )

  // ---------------------------------------------------------------
  // ① 点开 A → B 自动收起
  // ---------------------------------------------------------------
  console.log('\n== 1. 点开另一组，前一组应自动收起 ==')
  const initialIndex = snap.groups.findIndex((g) => g.title === initialOpened)
  const otherIndex = initialIndex === 0 ? 1 : 0
  const otherTitle = snap.groups[otherIndex].title

  await clickGroupTitle(cdp, otherIndex)
  snap = await cdp.ev(SNAPSHOT)
  let opened = openedTitles(snap)
  check('恰好 1 组展开', opened.length === 1, summary(snap))
  check(`展开的是被点的那组「${otherTitle}」`, opened[0] === otherTitle)
  check(`原展开组「${initialOpened}」已收起`, !opened.includes(initialOpened))

  // ---------------------------------------------------------------
  // ② 再点一次同一标题 → 全部收起
  // ---------------------------------------------------------------
  console.log('\n== 2. 再点同一标题，应全部收起 ==')
  await clickGroupTitle(cdp, otherIndex)
  snap = await cdp.ev(SNAPSHOT)
  check('0 组展开', openedTitles(snap).length === 0, summary(snap))

  // ---------------------------------------------------------------
  // ③ 侧栏折叠 → 展开，应恢复（且仍只有 1 组）
  // ---------------------------------------------------------------
  console.log('\n== 3. 侧栏折叠 → 展开 ==')
  await clickGroupTitle(cdp, otherIndex)
  await cdp.ev(`document.querySelector('.shell__aside-toggle').click(); 'ok'`)
  await wait(600)
  await cdp.ev(`document.querySelector('.shell__aside-toggle').click(); 'ok'`)
  await wait(900)
  snap = await cdp.ev(SNAPSHOT)
  opened = openedTitles(snap)
  check('折叠往返后仍是至多 1 组展开', opened.length <= 1, summary(snap))
  check(
    '折叠往返后展开的是当前路由所在组',
    opened.length === 1 &&
      snap.groups.find((g) => g.title === opened[0])?.items.some((it) => it.active),
    summary(snap),
  )

  // ---------------------------------------------------------------
  // ④ 搜索态：允许跨组并存
  // ---------------------------------------------------------------
  console.log('\n== 4. 搜索态应放开互斥 ==')
  const allTitles = snap.groups.map((g) => ({ title: g.title, items: g.items.map((i) => i.title) }))
  const chars = [...new Set(allTitles.flatMap((g) => g.items).join('').split(''))]
  let keyword = ''
  for (const ch of chars) {
    const hits = allTitles.filter((g) => g.title.includes(ch) || g.items.some((t) => t.includes(ch)))
    if (hits.length >= 2) {
      keyword = ch
      break
    }
  }

  if (!keyword) {
    console.log('  SKIP  找不到能命中 ≥2 个分组的关键词')
  } else {
    await setSearch(cdp, keyword)
    snap = await cdp.ev(SNAPSHOT)
    opened = openedTitles(snap)
    const hitCount = snap.groups.length
    check(
      `搜索「${keyword}」时展开数 > 1（放开互斥）`,
      opened.length > 1,
      `命中 ${hitCount} 组，展开 ${opened.length} 组`,
    )

    // -------------------------------------------------------------
    // ⑤ 搜索中点一个结果 → 退出搜索后应只剩该结果所在组展开
    //
    // 🔴 必须挑一个「与当前展开组不同」的目标组：跳回原组的话即使不重建菜单
    //    也是对的，测不出 `menuKey` 里 activeGroupTitle 那一维是否真的生效。
    // -------------------------------------------------------------
    console.log('\n== 5. 搜索中跳转 → 退出搜索后只留目标组（须跨组）==')
    // 搜索态下几乎全是展开的，故"当前组"要按 is-active 找，不能取第一个展开的
    const currentGroup = snap.groups.find((g) => g.items.some((it) => it.active))?.title || ''
    const targetIndex = snap.groups.findIndex(
      (g) => g.items.length > 0 && g.title !== currentGroup,
    )
    const targetGroup = snap.groups[targetIndex]?.title ?? ''
    const beforeRoute = snap.route

    if (targetIndex < 0) {
      console.log('  SKIP  没有别的分组含子项')
    } else {
      await cdp.ev(
        `(function(){ const sm = document.querySelectorAll('${SCOPE} > .el-sub-menu')[${targetIndex}];` +
          ` const it = sm && sm.querySelector('.el-menu-item'); if (!it) return false; it.click(); return true })()`,
      )
      await wait(900)

      await setSearch(cdp, '')
      snap = await cdp.ev(SNAPSHOT)
      opened = openedTitles(snap)
      check('路由确实变了', snap.route !== beforeRoute, `${beforeRoute} → ${snap.route}`)
      check('目标组与原展开组不同（跨组用例成立）', targetGroup !== currentGroup, `原 ${currentGroup} → 目标 ${targetGroup}`)
      check('回到至多 1 组展开', opened.length === 1, summary(snap))
      check(
        `展开的是跳转目标所在组「${targetGroup}」`,
        opened[0] === targetGroup,
        summary(snap),
      )
    }
  }
} finally {
  cdp.close()
}

console.log(`\n${failures === 0 ? '全部通过' : failures + ' 项失败'}`)
process.exit(failures === 0 ? 0 : 1)
