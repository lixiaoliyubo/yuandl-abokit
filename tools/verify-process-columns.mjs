// 请求 U 验收：① 进程管理「命令行」列真的读到了命令行文本；② 名称 / ID / 内存表头排序真的生效。
//
// 为什么必须真跑：
//   - 命令行走的是宿主 PEB 读法（`ProcessCommandLine.Read`），对受保护进程会**静默返回空串**。
//     代码"有这一列"不等于"读到内容"——必须量非空占比与文本形态。
//   - el-table 的 `sortable` 只看表头有没有箭头是假通过：必须**点一下表头**再看行序。
//     而且内置排序对字符串用 UTF-16 码元序（中文会排乱），名称列已改走
//     `sort-method` → `compareZhName`（zh-CN 拼音序），判据要按同一规则比。
//
// 用法：宿主需带 --webview2-debug-port=9222
//   NO_PROXY='127.0.0.1,localhost' node tools/verify-process-columns.mjs [端口]

import { connectCdp } from './lib/cdp.mjs'

const port = Number(process.argv[2] || 9222)
const wait = (ms) => new Promise((r) => setTimeout(r, ms))

let failures = 0

function check(label, ok, detail = '') {
  console.log(`${ok ? '  PASS' : '  FAIL'}  ${label}${detail ? '  —— ' + detail : ''}`)
  if (!ok) failures += 1
}

/** 读表格结构 + 行文本。 */
const READ_TABLE = `(function () {
  const table = document.querySelector('.el-table');
  if (!table) return { error: 'no-table' };
  const headers = Array.from(table.querySelectorAll('thead th')).map((th) => th.innerText.trim());
  const rows = Array.from(table.querySelectorAll('tbody tr')).map((tr) =>
    Array.from(tr.children).map((td) => td.innerText.trim()),
  );
  return { headers: headers, rows: rows };
})()`

/** 点某个表头，返回点击后的表格快照。 */
function clickHeaderAndRead(label, times = 1) {
  return `(async function () {
    const wait = (ms) => new Promise((r) => setTimeout(r, ms));
    const table = document.querySelector('.el-table');
    const th = Array.from(table.querySelectorAll('thead th')).find(
      (h) => h.innerText.trim().indexOf(${JSON.stringify(label)}) === 0,
    );
    if (!th) return { error: 'no-th' };
    for (let i = 0; i < ${times}; i += 1) {
      th.click();
      await wait(350);
    }
    const heads = Array.from(table.querySelectorAll('thead th'));
    const idx = heads.indexOf(th);
    const rows = Array.from(table.querySelectorAll('tbody tr')).map((tr) =>
      Array.from(tr.children).map((td) => td.innerText.trim()),
    );
    return {
      index: idx,
      // 排序方向类名挂在 th 上（EP 把 column.order 作为 class 加到 th）
      order: ['ascending', 'descending'].find((c) => th.classList.contains(c)) || null,
      column: rows.map((r) => r[idx]),
    };
  })()`
}

/** 按 zh-CN 拼音序判断非递减 / 非递增。 */
function monoZh(values) {
  let asc = true
  let desc = true
  for (let i = 0; i + 1 < values.length; i += 1) {
    const c = values[i].localeCompare(values[i + 1], 'zh-CN')
    if (c > 0) asc = false
    if (c < 0) desc = false
  }
  return { asc, desc }
}

function monoNum(values) {
  let asc = true
  let desc = true
  for (let i = 0; i + 1 < values.length; i += 1) {
    if (values[i] > values[i + 1]) asc = false
    if (values[i] < values[i + 1]) desc = false
  }
  return { asc, desc }
}

/** '12.3 MB' → 字节数（与 ProcessView.formatMemory 的分档对应）。 */
function parseMemory(text) {
  const m = /^([\d.]+)\s*(GB|MB|KB|B)$/.exec(text)
  if (!m) return NaN
  const n = Number(m[1])
  const unit = { B: 1, KB: 1024, MB: 1024 * 1024, GB: 1024 * 1024 * 1024 }[m[2]]
  return n * unit
}

const cdp = await connectCdp(port)

try {
  let ready = false
  for (let i = 0; i < 40; i += 1) {
    if (await cdp.ev(`!!document.querySelector('.shell__aside')`)) {
      ready = true
      break
    }
    await wait(500)
  }
  if (!ready) {
    console.log('  FAIL  外壳未就绪')
    process.exit(1)
  }

  // =================================================================
  // 0. 宿主接口直测：命令行真的读到了文本
  // =================================================================
  console.log('== 0. native.ListProcesses 原始返回 ==')
  const raw = await cdp.ev(`(async function () {
    const res = await window.chrome.webview.hostObjects.native.ListProcesses();
    const data = JSON.parse(res).data || [];
    const nonEmpty = data.filter((d) => (d.commandLine || '').trim().length > 0);
    const empty = data.filter((d) => !(d.commandLine || '').trim().length);
    // 形态判据：命令行里通常含引号/路径分隔符/可执行文件后缀
    const looksLikeCmd = nonEmpty.filter((d) => /[\\\\/]|\\.exe/i.test(d.commandLine)).length;
    // 强判据：命令行首段几乎总含该进程名
    const nameInCmd = nonEmpty.filter((d) =>
      d.commandLine.toLowerCase().includes((d.name || '').toLowerCase()),
    ).length;
    return {
      total: data.length,
      nonEmpty: nonEmpty.length,
      empty: empty.length,
      anyNull: data.filter((d) => d.commandLine === null || d.commandLine === undefined).length,
      looksLikeCmd: looksLikeCmd,
      nameInCmd: nameInCmd,
      samples: nonEmpty.slice(0, 5).map((d) => ({ name: d.name, cmd: (d.commandLine || '').slice(0, 90) })),
      emptySamples: empty.slice(0, 3).map((d) => d.name),
    };
  })()`)

  if (raw.anyNull !== undefined) {
    check('进程列表非空', raw.total > 0, `${raw.total} 个进程`)
    check(
      'commandLine 字段恒为字符串（无 null/undefined，前端才好判空）',
      raw.anyNull === 0,
      `null/undefined ${raw.anyNull} 个`,
    )
    check(
      '读到非空命令行的进程占比过半',
      raw.nonEmpty * 2 > raw.total,
      `${raw.nonEmpty}/${raw.total}（空 ${raw.empty}）`,
    )
    check(
      '非空值形态像命令行（含路径分隔符或 .exe）',
      raw.nonEmpty > 0 && raw.looksLikeCmd * 10 >= raw.nonEmpty * 8,
      `${raw.looksLikeCmd}/${raw.nonEmpty}`,
    )
    check(
      '非空值首段含对应进程名（证明不是串了别人的命令行）',
      raw.nonEmpty > 0 && raw.nameInCmd * 10 >= raw.nonEmpty * 8,
      `${raw.nameInCmd}/${raw.nonEmpty}`,
    )
    console.log('    样本：')
    for (const s of raw.samples) console.log(`      ${s.name.padEnd(22)} ${s.cmd}`)
    if (raw.emptySamples.length) console.log(`    读到空命令行的（受保护进程）：${raw.emptySamples.join(', ')}`)
  } else {
    check('native.ListProcesses 可读', false, JSON.stringify(raw).slice(0, 200))
  }

  // =================================================================
  // 1. 进程管理页：命令行列渲染
  // =================================================================
  console.log('\n== 1. 进程管理 · 命令行列 ==')
  await cdp.ev(`location.hash = '#/management/process'; 'ok'`)
  await wait(2500)

  let snap = null
  for (let i = 0; i < 40; i += 1) {
    snap = await cdp.ev(READ_TABLE)
    if (snap && !snap.error && snap.rows.length > 0) break
    await wait(500)
  }

  if (!snap || snap.error) {
    check('页面结构可读', false, snap ? snap.error : 'null')
  } else {
    const cmdIdx = snap.headers.indexOf('命令行')
    check('表头存在「命令行」列', cmdIdx >= 0, `表头: ${snap.headers.join(' | ')}`)
    check('表头顺序 = 图标/ID/名称/内存/路径/命令行/操作', snap.headers.join(',') === '图标,ID,名称,内存,路径,命令行,操作', snap.headers.join(','))

    if (cmdIdx >= 0) {
      const col = snap.rows.map((r) => r[cmdIdx] || '')
      const filled = col.filter((v) => v && v !== '—')
      check('命令行列渲染出行数据', snap.rows.length > 0, `${snap.rows.length} 行`)
      check('过半行的命令行非空（值不是占位符）', filled.length * 2 > col.length, `${filled.length}/${col.length}`)

      // 占位符只在读不到时才出现，且必须带 cmdline--empty 类（不是纯空白）
      const placeholderInfo = await cdp.ev(`(function () {
        const table = document.querySelector('.el-table');
        const heads = Array.from(table.querySelectorAll('thead th'));
        const idx = heads.findIndex((h) => h.innerText.trim().indexOf('命令行') === 0);
        const cells = Array.from(table.querySelectorAll('tbody tr')).map((tr) => tr.children[idx]);
        const blank = cells.filter((td) => !(td.innerText || '').trim().length).length;
        const dashed = cells.filter((td) => (td.innerText || '').trim() === '—').length;
        const styled = cells.filter((td) => td.querySelector('.cmdline--empty')).length;
        return { total: cells.length, blank: blank, dashed: dashed, styled: styled };
      })()`)
      check('没有"空单元格"（读不到时显示占位符）', placeholderInfo.blank === 0, `空 ${placeholderInfo.blank}/${placeholderInfo.total}`)
      check('占位符单元格带 cmdline--empty 样式类', placeholderInfo.dashed === 0 || placeholderInfo.styled === placeholderInfo.dashed,
        `占位 ${placeholderInfo.dashed} / 带类 ${placeholderInfo.styled}`)
      check('列上挂了溢出省略 + tooltip', await cdp.ev(`(function () {
        const table = document.querySelector('.el-table');
        const heads = Array.from(table.querySelectorAll('thead th'));
        const idx = heads.findIndex((h) => h.innerText.trim().indexOf('命令行') === 0);
        const td = document.querySelectorAll('.el-table tbody tr td')[idx];
        if (!td) return false;
        const cell = td.querySelector('.cell');
        // show-overflow-tooltip 会给单元格加 is-truncated / 单行省略
        return !!cell && getComputedStyle(cell).whiteSpace === 'nowrap';
      })()`))
    }
  }

  // =================================================================
  // 2. 进程管理 · 排序（点表头，看行序）
  // =================================================================
  console.log('\n== 2. 进程管理 · 表头排序 ==')

  // 名称：升序 → 降序 → 取消（EP 默认循环 ascending → descending → null）
  const nameAsc = await cdp.ev(clickHeaderAndRead('名称', 1))
  const nameDesc = await cdp.ev(clickHeaderAndRead('名称', 1))
  const nameThird = await cdp.ev(clickHeaderAndRead('名称', 1))
  if (nameAsc.error || nameDesc.error) {
    check('名称表头可点', false, nameAsc.error || nameDesc.error)
  } else {
    const a = monoZh(nameAsc.column)
    const d = monoZh(nameDesc.column)
    check('名称第 1 次点击 = 升序（按 zh-CN 拼音序）', nameAsc.order === 'ascending' && a.asc && !a.desc,
      `order=${nameAsc.order} 单调升=${a.asc} 降=${a.desc} 首行=${nameAsc.column[0]}`)
    check('名称第 2 次点击 = 降序', nameDesc.order === 'descending' && d.desc && !d.asc,
      `order=${nameDesc.order} 首行=${nameDesc.column[0]}`)
    check('名称排序真的调换了行序（不是没反应）', nameAsc.column[0] !== nameDesc.column[0],
      `${nameAsc.column[0]} ↔ ${nameDesc.column[0]}`)
    // 🔴 关键回归：EP 默认第三态是「取消排序」（order=null，表头箭头消失、顺序却不变），
    //    用户会以为点击没生效。列上已限制 sort-orders 为两态，第三次点击必须回到升序。
    check('名称第 3 次点击回到升序（没有"取消排序"第三态）', nameThird.order === 'ascending',
      `order=${nameThird.order} 首行=${nameThird.column[0]}`)
  }

  // ID：数字升 / 降（状态跨调用累积：idAsc 已点 1 次 → 再点 1 次即降序）
  const idAsc = await cdp.ev(clickHeaderAndRead('ID', 1))
  const idDesc = await cdp.ev(clickHeaderAndRead('ID', 1))
  if (idAsc.error || idDesc.error) {
    check('ID 表头可点', false, idAsc.error || idDesc.error)
  } else {
    const nums = idAsc.column.map(Number)
    const na = monoNum(nums)
    check('ID 第 1 次点击 = 数字升序', idAsc.order === 'ascending' && na.asc && !na.desc,
      `order=${idAsc.order} 首行=${nums[0]} 末行=${nums[nums.length - 1]}`)
    const nd = monoNum(idDesc.column.map(Number))
    check('ID 第 2 次点击 = 数字降序', idDesc.order === 'descending' && nd.desc && !nd.asc,
      `order=${idDesc.order} 首行=${idDesc.column[0]} 末行=${idDesc.column[idDesc.column.length - 1]}`)
  }

  // 内存：按数值（显示的是格式化文本，必须换算成字节再比）
  const memAsc = await cdp.ev(clickHeaderAndRead('内存', 1))
  if (memAsc.error) {
    check('内存表头可点', false, memAsc.error)
  } else {
    const bytes = memAsc.column.map(parseMemory)
    const bad = bytes.filter((b) => Number.isNaN(b)).length
    const m = monoNum(bytes)
    check('内存列文本都能解析成字节', bad === 0, `${bad} 个解析失败，样本 ${memAsc.column.slice(0, 3).join(' / ')}`)
    check('内存升序 = 按字节数值升序', memAsc.order === 'ascending' && m.asc && !m.desc,
      `order=${memAsc.order} 首行=${memAsc.column[0]} 末行=${memAsc.column[memAsc.column.length - 1]}`)
  }

  // =================================================================
  // 3. 软件管理 · 名称排序口径与进程页一致
  // =================================================================
  console.log('\n== 3. 软件管理 · 名称排序 ==')
  await cdp.ev(`location.hash = '#/management/soft-manage'; 'ok'`)
  await wait(2500)
  for (let i = 0; i < 40; i += 1) {
    const n = await cdp.ev(`document.querySelectorAll('.el-table tbody tr').length`)
    if (n > 0) break
    await wait(500)
  }

  const softFirst = await cdp.ev(`(function () {
    const table = document.querySelector('.el-table');
    if (!table) return { error: 'no-table' };
    const heads = Array.from(table.querySelectorAll('thead th')).map((th) => th.innerText.trim());
    const idx = heads.indexOf('名称');
    return {
      headers: heads,
      index: idx,
      column: Array.from(table.querySelectorAll('tbody tr')).map((tr) => (tr.children[idx] || {}).innerText || ''),
      order: null,
    };
  })()`)

  if (softFirst.error) {
    check('软件管理列表可读', false, softFirst.error)
  } else {
    const before = monoZh(softFirst.column)
    check('软件管理默认按名称降序（与上线前行为一致）', before.desc && !before.asc,
      `首行=${softFirst.column[0]} 末行=${softFirst.column[softFirst.column.length - 1]}`)

    // 两态循环：默认降序 → 点 1 次升序 → 再点 1 次降序
    const softAsc = await cdp.ev(clickHeaderAndRead('名称', 1))
    const sa = monoZh(softAsc.column)
    check('软件管理名称第 1 次点击 = 升序（zh-CN 拼音序）', softAsc.order === 'ascending' && sa.asc && !sa.desc,
      `order=${softAsc.order} 首行=${softAsc.column[0]}`)

    const softDesc = await cdp.ev(clickHeaderAndRead('名称', 1))
    const sd = monoZh(softDesc.column)
    check('软件管理名称第 2 次点击 = 降序', softDesc.order === 'descending' && sd.desc && !sd.asc,
      `order=${softDesc.order} 首行=${softDesc.column[0]}`)
    check(
      '软件管理名称列不会进入"取消排序"第三态（sort-orders 已限制两态）',
      softAsc.order !== null && softDesc.order !== null,
      `${softAsc.order} → ${softDesc.order}`,
    )
  }
} finally {
  cdp.close()
}

console.log('')
if (failures === 0) {
  console.log('全部通过')
} else {
  console.log(`${failures} 项未通过`)
  process.exitCode = 1
}
