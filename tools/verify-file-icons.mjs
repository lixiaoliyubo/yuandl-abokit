// 图标列验收：软件管理 / 进程管理 的图标列必须**真拿到像素**，不是只有个空壳列。
//
// 为什么必须真跑：图标是"宿主提取 → base64 → 前端 img"三段拼起来的，
// 任何一段断掉都表现为"列在、但全是空白/兜底图"，静态看代码看不出来。
// 判据里最关键的一条是 `naturalWidth > 0` —— 只看 `src` 非空会把
// "src 有值但解码失败（空图/坏 base64）"判成通过。
//
// 用法：宿主需带 --webview2-debug-port=9222
//   NO_PROXY='127.0.0.1,localhost' node tools/verify-file-icons.mjs [端口]

import { connectCdp } from './lib/cdp.mjs'

const port = Number(process.argv[2] || 9222)
const wait = (ms) => new Promise((r) => setTimeout(r, ms))

let failures = 0

function check(label, ok, detail = '') {
  console.log(`${ok ? '  PASS' : '  FAIL'}  ${label}${detail ? '  —— ' + detail : ''}`)
  if (!ok) failures += 1
}

/** 在页面里统计图标列的渲染情况。 */
const PROBE = `(function () {
  const table = document.querySelector('.el-table');
  if (!table) return { error: 'no-table' };

  // 表头首列必须是「图标」
  const headers = Array.from(table.querySelectorAll('thead th')).map((th) => th.innerText.trim());

  const bodyRows = Array.from(table.querySelectorAll('tbody tr')).filter(
    (tr) => !tr.classList.contains('el-table__row--striped-none'),
  );
  const firstCells = bodyRows.map((tr) => tr.querySelector('td'));

  const imgCount = firstCells.filter((td) => td && td.querySelector('img.file-icon')).length;
  const phCount = firstCells.filter((td) => td && td.querySelector('.file-icon--empty')).length;

  const imgs = Array.from(table.querySelectorAll('td img.file-icon'));
  // naturalWidth>0 = 浏览器真的解码出了位图（空 base64 / 坏格式会是 0）
  const decoded = imgs.filter((im) => im.naturalWidth > 0).length;
  const broken = imgs.filter((im) => im.complete && im.naturalWidth === 0).length;

  // 抽样看是不是"每行都是同一张兜底图"——兜底图一律相同，全同说明提取基本都失败了。
  // 🔴 指纹必须用**整串** src：PNG 的文件头 + IHDR 是定长的，前 96 个字符对
  // 所有同尺寸 PNG 都一模一样 —— 用 slice 当指纹会把"每张都不同"判成"全都相同"（假失败）。
  const distinct = new Set(imgs.map((im) => im.getAttribute('src') || ''));
  const pngCount = imgs.filter((im) => (im.getAttribute('src') || '').indexOf('data:image/') === 0).length;

  return {
    headers: headers,
    rows: bodyRows.length,
    imgCount: imgCount,
    phCount: phCount,
    decoded: decoded,
    broken: broken,
    pngCount: pngCount,
    distinct: distinct.size,
    sample: imgs.slice(0, 3).map((im) => ({
      w: im.naturalWidth,
      h: im.naturalHeight,
      head: (im.getAttribute('src') || '').slice(0, 30),
    })),
  };
})()`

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
  // 1. 软件管理
  // =================================================================
  console.log('== 1. 软件管理 ==')
  await cdp.ev(`location.hash = '#/management/soft-manage'; 'ok'`)
  await wait(2500)

  // 列表可能还在加载：等首行出现（最多 15s）
  let rows = 0
  for (let i = 0; i < 30; i += 1) {
    rows = await cdp.ev(`document.querySelectorAll('.el-table tbody tr').length`)
    if (rows > 0) break
    await wait(500)
  }
  check('列表已渲染出行', rows > 0, `${rows} 行`)

  // 图标是异步批量取回的，等到位（最多 20s）
  let soft = null
  for (let i = 0; i < 40; i += 1) {
    soft = await cdp.ev(PROBE)
    if (soft && !soft.error && soft.imgCount >= Math.min(5, rows)) break
    await wait(500)
  }

  if (!soft || soft.error) {
    check('页面结构可读', false, soft ? soft.error : 'null')
  } else {
    check('首列表头 = 图标', soft.headers[0] === '图标', `表头: ${soft.headers.slice(0, 3).join(' | ')}`)
    check('图标列已渲染出 <img>', soft.imgCount > 0, `${soft.imgCount} img / ${soft.phCount} 占位 / ${soft.rows} 行`)
    check('> 半数行拿到图标', soft.imgCount * 2 > soft.rows, `${soft.imgCount}/${soft.rows}`)
    check('全部 img 都真的解码出像素（naturalWidth>0）', soft.broken === 0 && soft.decoded === soft.imgCount,
      `解码 ${soft.decoded} / 破图 ${soft.broken}`)
    check('图标是 data URI', soft.pngCount === soft.imgCount, `${soft.pngCount}/${soft.imgCount}`)
    // 全同 = 全都落到了宿主兜底图，说明提取链路其实没通
    check('不是"全行同一张兜底图"', soft.distinct >= 3, `${soft.distinct} 种不同的 src / ${soft.imgCount} 张`)
    const s0 = soft.sample[0] || {}
    check('样本图标尺寸合理（16–48px）', !!s0.w && s0.w >= 16 && s0.w <= 48, `${s0.w}×${s0.h} ${s0.head}`)
  }

  // =================================================================
  // 2. 进程管理
  // =================================================================
  console.log('\n== 2. 进程管理 ==')
  await cdp.ev(`location.hash = '#/management/process'; 'ok'`)
  await wait(2500)

  rows = 0
  for (let i = 0; i < 30; i += 1) {
    rows = await cdp.ev(`document.querySelectorAll('.el-table tbody tr').length`)
    if (rows > 0) break
    await wait(500)
  }
  check('列表已渲染出行', rows > 0, `${rows} 行`)

  let proc = null
  for (let i = 0; i < 60; i += 1) {
    proc = await cdp.ev(PROBE)
    // 进程数多，全部到位慢一些；有 20 张以上就足以判定链路通了
    if (proc && !proc.error && proc.imgCount >= 20) break
    await wait(500)
  }

  if (!proc || proc.error) {
    check('页面结构可读', false, proc ? proc.error : 'null')
  } else {
    check('首列表头 = 图标', proc.headers[0] === '图标', `表头: ${proc.headers.slice(0, 3).join(' | ')}`)
    check('图标列已渲染出 <img>', proc.imgCount > 0, `${proc.imgCount} img / ${proc.phCount} 占位 / ${proc.rows} 行`)
    check('过半行拿到图标', proc.imgCount * 2 > proc.rows, `${proc.imgCount}/${proc.rows}`)
    check('全部 img 都真的解码出像素', proc.broken === 0 && proc.decoded === proc.imgCount,
      `解码 ${proc.decoded} / 破图 ${proc.broken}`)
    check('不是"全行同一张兜底图"', proc.distinct >= 10, `${proc.distinct} 种不同的 src / ${proc.imgCount} 张`)
    const s0 = proc.sample[0] || {}
    check('样本图标尺寸合理', !!s0.w && s0.w >= 16 && s0.w <= 48, `${s0.w}×${s0.h}`)
  }

  // =================================================================
  // 3. 宿主侧缓存：二次刷新应显著更快（说明缓存真的生效）
  // =================================================================
  console.log('\n== 3. 二次刷新走缓存 ==')
  const timing = await cdp.ev(`(async function () {
    const t0 = performance.now();
    const r = await window.chrome.webview.hostObjects.native.GetFileIcons(
      JSON.stringify(['C:\\\\Windows\\\\explorer.exe', 'C:\\\\Windows\\\\System32\\\\notepad.exe'])
    );
    const t1 = performance.now();
    return { ms: Math.round(t1 - t0), len: r.length };
  })()`)
  check('重复路径命中宿主缓存（< 150ms）', timing.ms < 150, `${timing.ms}ms, 返回长度 ${timing.len}`)

  // =================================================================
  // 3b. 确定性判据：已知不同的两个 exe 必须给出**不同**的图标
  //     （不依赖"当前机器恰好装了什么"，也不受上面页面统计口径影响）
  // =================================================================
  console.log('\n== 3b. 不同 exe 得到不同图标（确定性）==')
  const pair = await cdp.ev(`(async function () {
    const a = 'C:\\\\Windows\\\\explorer.exe';
    const b = 'C:\\\\Windows\\\\System32\\\\notepad.exe';
    const res = await window.chrome.webview.hostObjects.native.GetFileIcons(JSON.stringify([a, b]));
    const data = JSON.parse(res).data;
    return {
      len: data.map((d) => (d.dataUri || '').length),
      same: data[0].dataUri === data[1].dataUri,
      bothData: data.every((d) => (d.dataUri || '').indexOf('data:image/') === 0),
    };
  })()`)
  check('两个 exe 都拿到 data URI', pair.bothData === true)
  check('两个 exe 图标不相同', pair.same === false, `长度 ${pair.len.join(' / ')}`)

  // =================================================================
  // 5. 兜底图质量：必须是"设计过的占位块"，不能是破图 / 全透明 / 意外的杂图
  //     （曾用旧工程内嵌 PNG 当兜底，渲染出来近乎全白 —— 用户会以为图挂了）
  // =================================================================
  console.log('\n== 5. 兜底图是有效占位块 ==')
  const quality = await cdp.ev(`(async function () {
    const H = window.chrome.webview.hostObjects.native;
    const def = JSON.parse(await H.GetFileIcons(JSON.stringify(['Z:\\\\nope\\\\def.exe']))).data[0].dataUri;

    // 解码兜底图：必须是可解码的 32×32、非全透明、低色数的平面占位
    const info = await new Promise(function (res) {
      const im = new Image();
      im.onload = function () {
        const c = document.createElement('canvas');
        c.width = im.naturalWidth; c.height = im.naturalHeight;
        const g = c.getContext('2d');
        g.drawImage(im, 0, 0);
        const px = g.getImageData(0, 0, c.width, c.height).data;
        const colors = new Set();
        let opaque = 0;
        for (let i = 0; i < px.length; i += 4) {
          colors.add(px[i] + ',' + px[i + 1] + ',' + px[i + 2]);
          if (px[i + 3] > 0) opaque += 1;
        }
        res({ w: im.naturalWidth, h: im.naturalHeight, colors: colors.size, opaque: opaque, total: px.length / 4 });
      };
      im.onerror = function () { res(null) };
      im.src = def;
    });

    // 页面里落到兜底图的占比（提取链路坏了的话这个数会接近 1）
    const imgs = Array.from(document.querySelectorAll('.el-table td img.file-icon'));
    const fallbackCount = imgs.filter((im) => (im.getAttribute('src') || '') === def).length;

    return { info: info, total: imgs.length, fallbackCount: fallbackCount };
  })()`)
  check('兜底图能解码', !!quality.info, quality.info ? `${quality.info.w}×${quality.info.h}` : '解码失败')
  if (quality.info) {
    check('兜底图尺寸 = 32×32', quality.info.w === 32 && quality.info.h === 32, `${quality.info.w}×${quality.info.h}`)
    check('兜底图非全透明', quality.info.opaque > 0, `${quality.info.opaque}/${quality.info.total} 像素有值`)
    check('兜底图是低色数平面占位（2–24 色）',
      quality.info.colors >= 2 && quality.info.colors <= 24, `${quality.info.colors} 种颜色`)
  }
  check('页面里落到兜底图的占比 < 5%',
    quality.fallbackCount / Math.max(1, quality.total) < 0.05,
    `${quality.fallbackCount}/${quality.total}`)

  // =================================================================
  // 6. 空路径 / 不存在的路径不能把桥接打挂
  // =================================================================
  console.log('\n== 6. 异常输入仍返回兜底图 ==')
  const edge = await cdp.ev(`(async function () {
    const r = await window.chrome.webview.hostObjects.native.GetFileIcons(
      JSON.stringify(['', '   ', 'Z:\\\\不存在的目录\\\\nope.exe', 'C:\\\\Windows'])
    );
    const parsed = JSON.parse(r);
    return {
      ok: parsed.ok,
      paths: parsed.data.map((x) => x.path),
      allHaveData: parsed.data.every((x) => (x.dataUri || '').indexOf('data:image/') === 0),
      emptyExcluded: parsed.data.every((x) => x.path.trim().length > 0),
    };
  })()`)
  check('桥接未抛错（ok=true）', edge.ok === true)
  check('空/纯空白路径被剔除', edge.emptyExcluded === true, JSON.stringify(edge.paths))
  check('每条都带 data URI（含不存在的路径）', edge.allHaveData === true)
} finally {
  cdp.close()
}

console.log(`\n${failures === 0 ? '全部通过' : failures + ' 项失败'}`)
process.exit(failures === 0 ? 0 : 1)
