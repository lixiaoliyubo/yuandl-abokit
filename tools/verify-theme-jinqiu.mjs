// 「金秋龙狮」(jinqiu) 主题验收：从真实下拉切过去，读回 CSS 变量与实绘颜色。
//
// 为什么必须真跑：主题是**四份定义手工同步**的产物（_themes.scss / stores/theme.ts /
// index.html 内联脚本 / App.vue 的切换器文案 + 宿主两份配色表）。
// 少同步一处不会报错，只会表现为"切过去没反应"或"原生壳与页面有色差缝"——
// 只有把值从运行时的 getComputedStyle 里读回来才能判定。
//
// 用法：先启宿主（带 --webview2-debug-port=9222），再
//   node tools/verify-theme-jinqiu.mjs [端口]
//
// 🔴 坑：判据「变量值对不对」不能拿 getPropertyValue 的原文去比 rgb() ——
// 自定义属性返回的是作者原文（#3966ac），不是规范化结果。两侧必须同口径解析。

import { connectCdp } from './lib/cdp.mjs'

const port = Number(process.argv[2] || 9222)
const wait = (ms) => new Promise((r) => setTimeout(r, ms))

/**
 * 期望值 —— **按 _themes.scss 里的原文写**（十六进制），这里不做任何归一化。
 *
 * 🔴 上一版把这里写成 `rgb(57, 102, 172)` 导致 14 条假失败：自定义属性经
 * `getComputedStyle().getPropertyValue()` 返回的是**作者书写的原文**，`#3966ac`
 * 不会替你展开成 `rgb(...)`。所以两侧都交给浏览器用同一个探针解析，再比归一化结果，
 * 期望表就能与 SCSS 一一照抄、肉眼可校对。
 */
const EXPECTED = {
  '--el-color-primary': '#3966ac',
  '--el-color-primary-dark-2': '#2e528a',
  '--el-color-warning': '#9a7b06',
  '--el-color-warning-light-9': '#fbf1c9',
  '--el-bg-color-page': '#f5f9ff',
  '--el-bg-color': '#ffffff',
  '--el-fill-color-lighter': '#f4f8ff',
  '--el-border-color': '#dce8ff',
  '--el-text-color-secondary': '#5b7396',
  '--yd-aside-bg': '#ecf3ff',
  '--yd-menu-group-bg': '#e1ebfb',
  '--yd-mark-bg': '#fbe38a',
}

/** 未在 Jinqiu 段覆盖、应**继承 Light**（:root）的项 —— 用它们证明"只改该改的" */
const INHERITED_FROM_LIGHT = {
  '--yd-code-keyword': '#a626a4',
  '--yd-jwt-segment-1': '#fb015b',
}

const READ_VARS = `(function () {
  const cs = getComputedStyle(document.documentElement);
  const names = ${JSON.stringify([...Object.keys(EXPECTED), ...Object.keys(INHERITED_FROM_LIGHT)])};

  // 任意 CSS 颜色写法（#3966ac / #fff / rgb(0 31 79 / 6%)）→ 统一的 rgb()/rgba() 文本。
  // 探针用 position:fixed，不进布局流，也不受页面继承干扰。
  const probe = document.createElement('span');
  probe.style.cssText = 'position:fixed;left:-9999px;top:0;width:0;height:0;visibility:hidden';
  document.body.appendChild(probe);
  const norm = (v) => {
    const s = String(v == null ? '' : v).trim();
    if (!s) return s;
    probe.style.color = '';
    probe.style.color = s;
    // 非法颜色赋值会被浏览器丢弃（style.color 保持空）→ 原样返回，便于暴露真问题
    return probe.style.color ? getComputedStyle(probe).color : s;
  };

  const out = {};
  for (const n of names) out[n] = cs.getPropertyValue(n).trim();
  out.__norm = {};
  for (const n of names) out.__norm[n] = norm(out[n]);

  // 同一解析器处理期望值 → 两侧同口径，Node 侧不再做颜色数学
  out.__expect = {};
  const want = ${JSON.stringify(EXPECTED)};
  for (const n of Object.keys(want)) out.__expect[n] = norm(want[n]);
  out.__expectInherit = {};
  const wantInherit = ${JSON.stringify(INHERITED_FROM_LIGHT)};
  for (const n of Object.keys(wantInherit)) out.__expectInherit[n] = norm(wantInherit[n]);

  // 结构性证据：jinqiu 规则体**声明**了哪些自定义属性 —— 用来证明"没有多改"。
  // 变量值相等还不够：同名变量可能在别的选择器里被改，恰好改成了同色。
  // 🔴 选择器不能按带引号的形式匹配：产物经压缩后会变成 html[data-yd-theme=jinqiu]
  //（引号被去掉），照 './jinqiu' 找会拿到 0 条，表现为"规则体为空"的假失败。
  out.__sheets = 0;
  out.__readable = 0;
  out.__walked = 0;
  out.__declared = (function () {
    const found = [];
    const targets = [];
    const walk = (rules) => {
      for (const r of rules) {
        out.__walked += 1;
        // 🔴 必须先判样式规则。CSS Nesting 之后 CSSStyleRule **也有** cssRules 属性
        // （返回空的 CSSRuleList，但对象是 truthy）—— 写成"有 cssRules 就往下走并 continue"
        // 会把所有顶层样式规则全部跳过，表现为"命中 0 条"的假失败。
        if (r.selectorText !== undefined && r.style) {
          // 去引号后再比对，兼容压缩前后的 html[data-yd-theme=jinqiu] / ="jinqiu"
          const sel = r.selectorText.split('"').join('').split("'").join('');
          if (sel.indexOf('data-yd-theme=jinqiu') !== -1) {
            targets.push(r.selectorText);
            for (let i = 0; i < r.style.length; i += 1) found.push(r.style[i]);
          }
          if (r.cssRules) walk(r.cssRules);   // 嵌套子规则继续下探
          continue;
        }
        if (r.cssRules) walk(r.cssRules);
      }
    };
    const sheets = document.styleSheets;
    out.__sheets = sheets.length;
    for (let i = 0; i < sheets.length; i += 1) {
      let rules = null;
      try { rules = sheets[i].cssRules } catch (e) { continue }   // 跨域表读不到
      if (!rules) continue;
      out.__readable += 1;
      walk(rules);
    }
    out.__jinqiuSelectors = targets;
    return out.__readable > 0 ? found : null;
  })();

  out.__theme = document.documentElement.getAttribute('data-yd-theme');
  out.__darkClass = document.documentElement.classList.contains('dark');
  out.__stored = (function () { try { return localStorage.getItem('yd-theme') } catch (e) { return null } })();
  probe.remove();
  return out;
})()`

let failures = 0

function check(label, ok, detail = '') {
  console.log(`${ok ? '  PASS' : '  FAIL'}  ${label}${detail ? '  —— ' + detail : ''}`)
  if (!ok) failures += 1
}

const cdp = await connectCdp(port)

try {
  // ---------------------------------------------------------------
  // 0. 等外壳就绪
  // ---------------------------------------------------------------
  let ready = false
  for (let i = 0; i < 40; i += 1) {
    ready = await cdp.ev(`!!document.querySelector('.shell__theme-btn')`)
    if (ready) break
    await wait(500)
  }
  if (!ready) {
    console.log('  FAIL  外壳未就绪（找不到主题切换按钮）')
    process.exit(1)
  }

  // ---------------------------------------------------------------
  // 1. 下拉里应出现第 4 项，且带字形
  // ---------------------------------------------------------------
  console.log('== 1. 主题下拉的四项 ==')
  await cdp.ev(`document.querySelector('.shell__theme-btn').click(); 'ok'`)
  await wait(600)

  const options = await cdp.ev(`(function () {
    return Array.from(document.querySelectorAll('.el-dropdown-menu__item')).map((li) => ({
      label: (li.querySelector('.theme-opt__label') || {}).textContent || '',
      hint: (li.querySelector('.theme-opt__hint') || {}).textContent || '',
      glyph: (li.querySelector('.theme-opt__glyph') || {}).textContent || '',
      code: ((li.querySelector('.theme-opt__glyph') || {}).textContent || '').codePointAt(0) || 0,
    }));
  })()`)

  check('下拉项数 = 4', options.length === 4, options.map((o) => o.label).join(' / '))
  const target = options.find((o) => o.label === '金秋龙狮')
  check('存在「金秋龙狮」项', !!target, target ? target.hint : '')
  check('该项字形 = U+E735 且已渲染', !!target && target.code === 0xe735, target ? `U+${target.code.toString(16).toUpperCase()}` : '')

  // ---------------------------------------------------------------
  // 2. 点它 → DOM 属性 / dark 类 / localStorage 三处都要对
  // ---------------------------------------------------------------
  console.log('\n== 2. 切换后的三处状态 ==')
  const clicked = await cdp.ev(`(function () {
    const li = Array.from(document.querySelectorAll('.el-dropdown-menu__item'))
      .find((el) => ((el.querySelector('.theme-opt__label') || {}).textContent || '') === '金秋龙狮');
    if (!li) return false;
    li.click();
    return true;
  })()`)
  check('成功点到「金秋龙狮」', clicked)
  await wait(800)

  let vars = await cdp.ev(READ_VARS)
  check("data-yd-theme = 'jinqiu'", vars.__theme === 'jinqiu', String(vars.__theme))
  check('未挂 dark 类（浅色系主题的关键判据）', vars.__darkClass === false)
  check("localStorage['yd-theme'] = 'jinqiu'", vars.__stored === 'jinqiu', String(vars.__stored))

  // ---------------------------------------------------------------
  // 3. 变量实际生效（不是"定义了但没被选中"）
  // ---------------------------------------------------------------
  console.log('\n== 3. Jinqiu 段变量值生效 ==')
  for (const name of Object.keys(EXPECTED)) {
    const got = vars.__norm[name]
    const want = vars.__expect[name]
    check(`${name} = ${EXPECTED[name]}`, got === want, got === want ? '' : `实际 ${vars[name]} → ${got}`)
  }

  // ---------------------------------------------------------------
  // 4. 未覆盖项应继承 Light（语义相等 + 作者原文未被子规则改写）
  // ---------------------------------------------------------------
  console.log('\n== 4. 未覆盖项应继承 Light ==')
  for (const name of Object.keys(INHERITED_FROM_LIGHT)) {
    const got = vars.__norm[name]
    const want = vars.__expectInherit[name]
    check(`${name} 继承 Light = ${INHERITED_FROM_LIGHT[name]}`, got === want, got === want ? '' : `实际 ${got}`)
  }

  // ---------------------------------------------------------------
  // 4b. 结构性证据：jinqiu 段到底声明了哪些变量
  //     （值相等还不够 —— 要证明"该覆盖的覆盖了、不该碰的没碰"）
  // ---------------------------------------------------------------
  console.log('\n== 4b. jinqiu 规则体的声明清单 ==')
  const declared = vars.__declared
  if (!declared) {
    check('可读取样式表（CSSOM）', false, `${vars.__sheets} 张表 / 0 张可读`)
  } else {
    const set = new Set(declared)
    check('样式表可读', true, `${vars.__sheets} 张表 / ${vars.__readable} 张可读 / 遍历 ${vars.__walked} 条规则`)
    check('命中 jinqiu 规则体', declared.length > 0,
      `${(vars.__jinqiuSelectors || []).join(' | ')} → ${declared.length} 条声明`)
    const missing = Object.keys(EXPECTED).filter((n) => !set.has(n))
    check('EXPECTED 中的变量都在声明清单里', missing.length === 0,
      missing.join(', ') || `${Object.keys(EXPECTED).length} 项齐备`)
    const leaked = Object.keys(INHERITED_FROM_LIGHT).filter((n) => set.has(n))
    check('继承项未被 jinqiu 段声明（没有多改）', leaked.length === 0, leaked.join(', ') || '未越界')
  }

  // ---------------------------------------------------------------
  // 5. 真实绘制：侧栏与主区的实际底色
  // ---------------------------------------------------------------
  console.log('\n== 5. 真实绘制色（消费端，非变量本身）==')
  const painted = await cdp.ev(`(function () {
    const aside = document.querySelector('.shell__aside');
    const main = document.querySelector('.shell__main');
    return {
      aside: aside ? getComputedStyle(aside).backgroundColor : null,
      main: main ? getComputedStyle(main).backgroundColor : null,
      header: (function(){
        const h = document.querySelector('.shell__header');
        return h ? getComputedStyle(h).color : null;
      })(),
    };
  })()`)
  check('侧栏实绘底色 = #ECF3FF', painted.aside === 'rgb(236, 243, 255)', String(painted.aside))
  check('主区实绘底色 = #F5F9FF', painted.main === 'rgb(245, 249, 255)', String(painted.main))

  // ---------------------------------------------------------------
  // 6. 切回深色，确认不是单向生效
  // ---------------------------------------------------------------
  console.log('\n== 6. 切回深色 ==')
  await cdp.ev(`(function () {
    const li = Array.from(document.querySelectorAll('.el-dropdown-menu__item'))
      .find((el) => ((el.querySelector('.theme-opt__label') || {}).textContent || '') === '深色');
    if (li) li.click();
  })()`)
  await wait(200)
  if (!(await cdp.ev(`!document.querySelector('.el-dropdown__popper')?.classList.contains('is-visible')`))) {
    await cdp.ev(`document.querySelector('.shell__theme-btn').click(); 'ok'`)
    await wait(500)
    await cdp.ev(`(function () {
      const li = Array.from(document.querySelectorAll('.el-dropdown-menu__item'))
        .find((el) => ((el.querySelector('.theme-opt__label') || {}).textContent || '') === '深色');
      if (li) li.click();
    })()`)
  }
  await wait(700)
  vars = await cdp.ev(READ_VARS)
  check("回到 data-yd-theme = 'dark'", vars.__theme === 'dark', String(vars.__theme))
  check('重新挂上 dark 类', vars.__darkClass === true)
} finally {
  cdp.close()
}

console.log(`\n${failures === 0 ? '全部通过' : failures + ' 项失败'}`)
process.exit(failures === 0 ? 0 : 1)
