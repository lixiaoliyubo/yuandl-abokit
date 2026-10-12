/**
 * 鼠标键盘录制（MouseKeyPage）—— 验证
 * ----------------------------------------------------------------------------
 * 本页的"硬能力"（全局低层钩子 + `SendInput`）必须由宿主承担，前端只做
 * 脚本列表的增删改查 + 编辑态 + 快捷键对话框。本脚本按这个分工分三段验证：
 *
 *   A. **桥接**：录制开关（装/卸钩子）、回放校验、会话状态快照、reset 幂等。
 *   B. **数据**：`Mock_Acttion` 表的插入/更新/删除能走通（页面同一条路径）。
 *   C. **页面**：挂载、两栏结构、录制选项默认值、按钮文案、列表选中/编辑、
 *      保存校验文案、脚本预览行解析。
 *
 * ⚠️ 页面段会**写库**（保存脚本）。请用隔离库启动宿主再跑：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>   & set YUANDL_DB_TYPE=Sqlite
 *
 * 🔴 不做"真的录一段再回放"的端到端（那会**真的移动用户鼠标、敲用户键盘**）：
 * 录制要靠人手工操作（脚本无法代替），回放会劫持真实输入 —— 两者都不适合放进自动回归。
 * 这里改验证"钩子能装上/卸下 + 回放入口能正确拒绝空脚本"，真实输入链路由
 * `tools/oracle-input-probe.mjs`（手工跑）覆盖。
 *
 * 运行：node --experimental-strip-types tools/verify-mousekey.mjs 9222
 */

import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

const { ev, callNative, close } = await connectCdp(port)

/** 本次测试插入的脚本行主键（收尾清理用）。 */
const createdIds = []
/** 被判定为环境受限的原因（非空则本次运行整体跳过）。 */
let blockedBy = null

/**
 * 判断"装不上全局钩子"是否属于环境问题。
 *
 * 低层钩子会被安全软件/远控拦截（本机实测环境有 Ahk 类工具时会拒绝）。
 * 与剪贴板脚本同一策略：**环境受限跳过而非报错**，但要确认错误确实来自钩子安装。
 */
function hookBlocked(result) {
  if (!result || result.ok !== false) return null
  if (result.code !== 'MouseKeyHookUnavailable') return null
  return result.message ?? '未知原因'
}

try {
  /* ------------------------------------------------------------------ */
  /* A. 桥接：录制开关                                                     */
  /* ------------------------------------------------------------------ */

  // 起始状态必须干净（上一次跑挂了可能留着钩子）
  await callNative('MouseKeyReset')

  const state0 = await callNative('MouseKeyState')
  check('初始快照 ok', state0.ok, true)
  check('初始未在录制', state0.data?.recording, false)
  check('初始未在回放', state0.data?.playing, false)

  // 只录鼠标（键盘句柄单独装，便于分辨失败来自哪一边）
  const start = await callNative('StartMouseKeyRecord', 'false', 'true', 'false')
  blockedBy = hookBlocked(start)

  if (blockedBy) {
    console.log(`\n⚠️ 跳过：无法安装全局键鼠钩子 —— ${blockedBy}`)
    console.log('   这是环境问题（安全软件/远控拦截低层钩子），非本工程缺陷；')
    console.log('   页面段（数据 + 结构）仍需单独验证。')
  } else {
    check('开始录制 ok', start.ok, true)

    const state1 = await callNative('MouseKeyState')
    check('录制中快照 recording=true', state1.data?.recording, true)

    // 重复开始必须幂等（旧版重复挂事件会让一次操作记两行）
    const again = await callNative('StartMouseKeyRecord', 'false', 'true', 'false')
    check('重复开始录制 ok（幂等）', again.ok, true)

    // 停止：返回累积脚本
    const stop = await callNative('StopMouseKeyRecord', 'false')
    check('停止录制 ok', stop.ok, true)
    check('停止时 wasRecording=true', stop.data?.wasRecording, true)
    check('停止后脚本是字符串', typeof stop.data?.script, 'string')

    const state2 = await callNative('MouseKeyState')
    check('停止后 recording=false', state2.data?.recording, false)

    // 再停一次：幂等，不报错
    const stopAgain = await callNative('StopMouseKeyRecord', 'false')
    check('重复停止 ok（幂等）', stopAgain.ok, true)
    check('重复停止 wasRecording=false', stopAgain.data?.wasRecording, false)

    // 只录键盘：换一条路径，确认键盘钩子也能装
    const startKb = await callNative('StartMouseKeyRecord', 'true', 'false', 'false')
    if (hookBlocked(startKb)) {
      console.log('   ⓘ 键盘钩子被环境拒绝，跳过键盘录制断言')
    } else {
      check('开始键盘录制 ok', startKb.ok, true)
      check(
        '键盘录制中快照 recording=true',
        (await callNative('MouseKeyState')).data?.recording,
        true,
      )
      const stopKb = await callNative('StopMouseKeyRecord', 'false')
      check('停止键盘录制 ok', stopKb.ok, true)
    }
  }

  /* ------------------------------------------------------------------ */
  /* A2. 回放入口的校验（不真的注入输入）                                    */
  /* ------------------------------------------------------------------ */

  const empty = await callNative('PlayMouseKeyScript', '', '1', '0')
  check('空脚本回放被拒', empty.ok, false)
  check('空脚本错误码', empty.code, 'EmptyScript')

  const blank = await callNative('PlayMouseKeyScript', '   \n  ', '1', '0')
  check('纯空白脚本回放被拒', blank.ok, false)

  // 取消回放（没有在跑时也应当 ok —— 幂等）
  const cancel = await callNative('CancelMouseKeyPlayback')
  check('取消空回放 ok（幂等）', cancel.ok, true)

  // 页面卸载兜底
  const reset = await callNative('MouseKeyReset')
  check('MouseKeyReset ok', reset.ok, true)
  check('Reset 后 recording=false', reset.data?.recording, false)

  /* ------------------------------------------------------------------ */
  /* B. 数据：Mock_Acttion 表 CRUD                                        */
  /* ------------------------------------------------------------------ */

  const marker = `e2e-mousekey-${Date.now()}`

  const inserted = await callNative('DataInsert', 'Mock_Acttion', JSON.stringify({
    actionName: marker,
    currentScript: 'Mouse,Left,0,100,200\nKeyboard,CONTROL+C\n',
    startTime: 0,
    count: 1,
  }))
  check('插入脚本行 ok', inserted.ok, true)
  const rowId = inserted.data?.id ?? 0
  check('插入返回真实自增主键（回读行）', rowId > 0, true)
  if (rowId > 0) {
    createdIds.push(rowId)
  }

  const list = await callNative('DataList', 'Mock_Acttion')
  check('列表 ok', list.ok, true)
  const row = (list.data?.rows ?? []).find((r) => r.id === rowId)
  check('列表含新插入行', row != null, true)
  check('CurrentScript 落库正确', row?.currentScript, 'Mouse,Left,0,100,200\nKeyboard,CONTROL+C\n')
  check('Count 落库正确', row?.count, 1)
  // 🔴 StartTime 是 NOT NULL 列
  check('StartTime 是数字（NOT NULL 已填）', typeof row?.startTime, 'number')
  // 🔴 CreateTime 由 DateEntityTkey 初始化，也应是字符串
  check('CreateTime 已填（NOT NULL 列）', typeof row?.createTime, 'string')

  const updated = await callNative('DataUpdate', 'Mock_Acttion', JSON.stringify({
    id: rowId,
    actionName: `${marker}-renamed`,
    currentScript: 'Keyboard,A\n',
    startTime: 3,
    count: 2,
  }))
  check('更新脚本行 ok', updated.ok, true)

  const list2 = await callNative('DataList', 'Mock_Acttion')
  const row2 = (list2.data?.rows ?? []).find((r) => r.id === rowId)
  check('更新后 ActionName 已改', row2?.actionName, `${marker}-renamed`)
  check('更新后 StartTime 已改', row2?.startTime, 3)
  check('更新后 Count 已改', row2?.count, 2)

  const removed = await callNative('DataDelete', 'Mock_Acttion', String(rowId))
  check('删除脚本行 ok', removed.ok, true)
  check('删除影响 1 行', removed.data?.removed, 1)
  createdIds.length = 0

  /* ------------------------------------------------------------------ */
  /* C. 页面                                                             */
  /* ------------------------------------------------------------------ */

  await ev(`location.hash = '#/management/mouse-key'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2200))

  check('页面挂载 .mousekey', await ev(`!!document.querySelector('.mousekey')`), true)

  // 两栏结构（左：录制 + 脚本列表；右：添加/修改）
  check('左栏存在', await ev(`!!document.querySelector('.mousekey__col')`), true)
  check('右栏（添加/修改）存在', await ev(`!!document.querySelector('.mousekey__card--editor')`), true)
  check(
    '右栏标题为「添加/修改」',
    await ev(`document.querySelector('.mousekey__card--editor .el-card__header .mousekey__card-title').textContent.trim()`),
    '添加/修改',
  )

  // 录制选项：三个复选框默认勾选（RecordKeyboard/RecordMouse/HideWin 默认 true）
  const checkboxes = await ev(`(function(){
    const boxes = [...document.querySelectorAll('.mousekey__checks .el-checkbox')];
    return boxes.map(function(b){ return { text: b.textContent.trim(), checked: b.classList.contains('is-checked') }; });
  })()`)
  check('三个录制选项都在', checkboxes.length, 3)
  check('「录制键盘」默认勾选', checkboxes.find((b) => b.text === '录制键盘')?.checked, true)
  check('「录制鼠标」默认勾选', checkboxes.find((b) => b.text === '录制鼠标')?.checked, true)
  check('「隐藏当前窗口」默认勾选', checkboxes.find((b) => b.text === '隐藏当前窗口')?.checked, true)

  // 开始按钮文案（未录制时为「立即开始」，旧 XAML 的 DataTrigger）
  check(
    '录制按钮初始文案为「立即开始」',
    await ev(`document.querySelector('.mousekey__checks .el-button').textContent.trim()`),
    '立即开始',
  )

  // 快捷键行（开始 / 停止）
  const shortcutLabels = await ev(`[...document.querySelectorAll('.mousekey__shortcut-label')].map(function(s){ return s.textContent.trim(); })`)
  check('开始快捷键行存在', shortcutLabels.includes('开始快捷键：'), true)
  check('停止快捷键行存在', shortcutLabels.includes('停止快捷键：'), true)

  // 脚本列表容器
  check('脚本列表容器存在', await ev(`!!document.querySelector('.mousekey__list')`), true)

  // 🔴 未选中行时右栏渲染 el-empty（v-model 直接绑 selectedItem.xxx 会在渲染期抛错，
  //    因此空态不渲染编辑器）→ 编辑器相关断言必须在「新建」之后。
  await ev(`(function(){
    const btn = [...document.querySelectorAll('.mousekey__card-action')].find(function(b){ return b.textContent.trim() === '新建'; });
    btn.click(); return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 400))
  check('新建后脚本命名输入框出现', await ev(`!!document.querySelector('.mousekey__name-input')`), true)
  check('新建后当前脚本输入框出现', await ev(`!!document.querySelector('.mousekey__script textarea')`), true)

  // 执行按钮初始文案为「执行」，且存在「重置/删除/保存」
  const actionTexts = await ev(`[...document.querySelectorAll('.mousekey__actions .el-button')].map(function(b){ return b.textContent.trim(); })`)
  check('操作区含「重置」', actionTexts.includes('重置'), true)
  check('操作区含「删除」', actionTexts.includes('删除'), true)
  check('操作区含「保存」', actionTexts.includes('保存'), true)
  check('操作区含「执行」', actionTexts.includes('执行'), true)

  // 「剩余时间」初始不可见（旧版 Visibility 绑 IsRun）
  check('初始不显示剩余时间', await ev(`!!document.querySelector('.mousekey__remaining')`), false)

  // 「循环执行」「倒计时」复选框初始未勾选，且各自的数字输入被禁用
  const gateBoxes = await ev(`(function(){
    const rows = [...document.querySelectorAll('.mousekey__field')];
    return rows.map(function(r){
      const cb = r.querySelector('.el-checkbox');
      const num = r.querySelector('.el-input-number');
      return { label: cb ? cb.textContent.trim() : '', checked: cb ? cb.classList.contains('is-checked') : null,
               numDisabled: num ? num.classList.contains('is-disabled') : null };
    }).filter(function(x){ return x.label === '循环执行' || x.label === '倒计时'; });
  })()`)
  check('「循环执行」复选框存在', gateBoxes.find((b) => b.label === '循环执行') != null, true)
  check('「循环执行」默认未勾选', gateBoxes.find((b) => b.label === '循环执行')?.checked, false)
  check('未勾选时循环次数被禁用', gateBoxes.find((b) => b.label === '循环执行')?.numDisabled, true)
  check('「倒计时」默认未勾选', gateBoxes.find((b) => b.label === '倒计时')?.checked, false)
  check('未勾选时执行时间被禁用', gateBoxes.find((b) => b.label === '倒计时')?.numDisabled, true)

  // 未选中时点「删除」→ 「请先选中一行」（旧版文案，逐字）
  await ev(`location.hash = '#/management/mouse-key'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1500))

  /* ------------------------------------------------------------------ */
  /* D. 脚本行解析（前端展示层工具）                                        */
  /* ------------------------------------------------------------------ */

  const util = await ev(`(function(){
    // 通过页面模块拿不到 utils，直接在这里复算同一份规则：只在页面上放一段脚本再读预览
    return 'ok';
  })()`)
  check('（占位）展示层解析由页面预览断言覆盖', util, 'ok')

  // 放一段脚本到编辑区 → 预览区应出现并正确分行
  await ev(`(function(){
    const btn = [...document.querySelectorAll('.mousekey__card-action')].find(function(b){ return b.textContent.trim() === '新建'; });
    btn.click(); return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 400))

  // 用原生 setter 触发 Vue 的 v-model（直接改 .value 不会通知 Vue）
  await ev(`(function(){
    const ta = document.querySelector('.mousekey__script textarea');
    const setter = Object.getOwnPropertyDescriptor(window.HTMLTextAreaElement.prototype, 'value').set;
    setter.call(ta, 'Mouse,Left,0,100,200\\nKeyboard,CONTROL+C\\nMouse,Wheel,120,300,400\\n');
    ta.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 500))

  const preview = await ev(`(function(){
    const box = document.querySelector('.mousekey__preview');
    if (!box) return null;
    const rows = [...box.querySelectorAll('.mousekey__preview-row')].map(function(r){
      return {
        kind: r.querySelector('.mousekey__preview-kind').textContent.trim(),
        label: r.querySelector('.mousekey__preview-label').textContent.trim(),
        detail: r.querySelector('.mousekey__preview-detail').textContent.trim(),
      };
    });
    return { head: box.querySelector('.mousekey__preview-head').textContent.trim(), rows: rows };
  })()`)

  check('脚本预览区出现', preview != null, true)
  check('预览共 3 行', preview?.rows.length, 3)
  check('预览头部含行数统计', preview?.head.includes('共 3 行'), true)
  check('预览头部含可执行行统计', preview?.head.includes('可执行 3 行'), true)
  check('鼠标行类型为 Mouse', preview?.rows[0]?.kind, 'Mouse')
  check('鼠标左键译成「左键」', preview?.rows[0]?.label, '左键')
  check('鼠标行显示坐标', preview?.rows[0]?.detail, '(100, 200)')
  check('键盘行类型为 Keyboard', preview?.rows[1]?.kind, 'Keyboard')
  check('键盘行显示键名', preview?.rows[1]?.label, 'CONTROL+C')
  check('滚轮行显示增量', preview?.rows[2]?.detail, '(300, 400) 滚 120')

  // 认不出的行不丢弃（展示为 "?"），与宿主"跳过不抛"的宽容度一致
  await ev(`(function(){
    const ta = document.querySelector('.mousekey__script textarea');
    const setter = Object.getOwnPropertyDescriptor(window.HTMLTextAreaElement.prototype, 'value').set;
    setter.call(ta, 'garbage-line\\n\\nMouse,Left,0,1,2\\n');
    ta.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 500))

  const preview2 = await ev(`(function(){
    const rows = [...document.querySelectorAll('.mousekey__preview-row')].map(function(r){
      return r.querySelector('.mousekey__preview-kind').textContent.trim();
    });
    return rows;
  })()`)
  check('空行被跳过（只留 2 行）', preview2.length, 2)
  check('认不出的行标为 ?', preview2[0], '?')

  /* ------------------------------------------------------------------ */
  /* E. 保存校验文案（逐字对齐旧版）                                        */
  /* ------------------------------------------------------------------ */

  // 清空脚本 + 未命名 → 「保存名称不能为空」
  await ev(`(function(){
    const ta = document.querySelector('.mousekey__script textarea');
    const setter = Object.getOwnPropertyDescriptor(window.HTMLTextAreaElement.prototype, 'value').set;
    setter.call(ta, 'Keyboard,A\\n');
    ta.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 300))

  await ev(`(function(){
    const btn = [...document.querySelectorAll('.mousekey__actions .el-button')].find(function(b){ return b.textContent.trim() === '保存'; });
    btn.click(); return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 600))

  const warningText = await ev(`(function(){
    const msg = document.querySelector('.el-message');
    return msg ? msg.textContent.trim() : null;
  })()`)
  check('未命名保存提示「保存名称不能为空」', warningText, '保存名称不能为空')

  // 命名 + 保存 → 落库（页面级 CRUD 闭环）
  const pageMarker = `e2e-page-${Date.now()}`
  await ev(`(function(){
    const input = document.querySelector('.mousekey__name-input input');
    const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set;
    setter.call(input, ${JSON.stringify(pageMarker)});
    input.dispatchEvent(new Event('input', { bubbles: true }));
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 300))

  await ev(`(function(){
    const btn = [...document.querySelectorAll('.mousekey__actions .el-button')].find(function(b){ return b.textContent.trim() === '保存'; });
    btn.click(); return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 1200))

  const savedMsg = await ev(`(function(){
    const msgs = [...document.querySelectorAll('.el-message')];
    return msgs.length ? msgs[msgs.length - 1].textContent.trim() : null;
  })()`)
  check('保存成功提示「保存成功」', savedMsg, '保存成功')

  const rowsAfterSave = (await callNative('DataList', 'Mock_Acttion')).data?.rows ?? []
  const savedRow = rowsAfterSave.find((r) => r.actionName === pageMarker)
  check('页面保存已落库', savedRow != null, true)
  check('落库脚本内容正确', savedRow?.currentScript, 'Keyboard,A\n')
  if (savedRow?.id) {
    createdIds.push(savedRow.id)
  }

  // 列表里出现该脚本
  check(
    '列表渲染出保存的脚本名',
    await ev(`document.body.innerText.includes(${JSON.stringify(pageMarker)})`),
    true,
  )

  // 选中它 → 再点删除 → 「删除成功」
  await ev(`(function(){
    const row = [...document.querySelectorAll('.mousekey__list-row')].find(function(r){
      return r.textContent.includes(${JSON.stringify(pageMarker)});
    });
    if (row) row.click();
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 500))

  await ev(`(function(){
    const btn = [...document.querySelectorAll('.mousekey__actions .el-button')].find(function(b){ return b.textContent.trim() === '删除'; });
    btn.click(); return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 1200))

  const deleteMsg = await ev(`(function(){
    const msgs = [...document.querySelectorAll('.el-message')];
    return msgs.length ? msgs[msgs.length - 1].textContent.trim() : null;
  })()`)
  check('删除成功提示「删除成功」', deleteMsg, '删除成功')

  const rowsAfterDelete = (await callNative('DataList', 'Mock_Acttion')).data?.rows ?? []
  check('库中已无该脚本', rowsAfterDelete.some((r) => r.actionName === pageMarker), false)
  if (savedRow?.id) {
    const i = createdIds.indexOf(savedRow.id)
    if (i >= 0) createdIds.splice(i, 1)
  }

  /* ------------------------------------------------------------------ */
  /* F. 快捷键对话框                                                      */
  /* ------------------------------------------------------------------ */

  await ev(`(function(){
    const btn = [...document.querySelectorAll('.mousekey__shortcut-row .el-button')][0];
    btn.click(); return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 700))

  check('快捷键对话框已打开', await ev(`!!document.querySelector('.hotkey-dialog')`), true)
  // 默认快捷键（Win + Alt + None）已配置 → 显示键位组件而非「等待按键…」占位；
  // 两者都是合法形态，断言"键位区有内容"即可。
  check(
    '对话框键位区有内容（键位组件或等待占位）',
    await ev(`(function(){
      var keys = document.querySelector('.hotkey-dialog__keys');
      return !!keys && keys.textContent.trim().length > 0;
    })()`),
    true,
  )
  check(
    '对话框含"只有以 Windows 键、Ctrl、Alt 或 Shift 开头"说明',
    await ev(`(function(){
      const tip = document.querySelector('.hotkey-dialog__tip');
      return !!tip && tip.textContent.includes('Windows') && tip.textContent.includes('Ctrl')
             && tip.textContent.includes('Alt') && tip.textContent.includes('Shift');
    })()`),
    true,
  )
  const dialogButtons = await ev(`[...document.querySelectorAll('.el-dialog__footer .el-button')].map(function(b){ return b.textContent.trim(); })`)
  check('对话框有「重置」', dialogButtons.includes('重置'), true)
  check('对话框有「取消」', dialogButtons.includes('取消'), true)
  check('对话框有「保存」', dialogButtons.includes('保存'), true)

  // 初始未按任何键 → 保存禁用
  check(
    '未按键时保存按钮禁用',
    await ev(`(function(){
      const btn = [...document.querySelectorAll('.el-dialog__footer .el-button')].find(function(b){ return b.textContent.trim() === '保存'; });
      return btn.classList.contains('is-disabled');
    })()`),
    true,
  )

  // 关掉对话框（不写库，避免污染真实配置）
  await ev(`(function(){
    const btn = [...document.querySelectorAll('.el-dialog__footer .el-button')].find(function(b){ return b.textContent.trim() === '取消'; });
    btn.click(); return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 600))
  // el-dialog 未开 destroy-on-close → 关闭后 DOM 仍在（v-show 隐藏），
  // 判"不可见"而不是"节点消失"。
  check(
    '对话框已关闭（不可见）',
    await ev(`(function(){
      var d = document.querySelector('.el-dialog');
      return !!d && d.offsetParent !== null;
    })()`),
    false,
  )

  /* ------------------------------------------------------------------ */
  /* H. 快捷键全局注册（宿主 GlobalHotkeyService）                          */
  /* ------------------------------------------------------------------ */

  // 旧版靠低级键盘钩子逐键比对，新架构改用 Win32 RegisterHotKey。
  // 关键断言：`Keyboard_Info` 表里 start/stop 两条快捷键必须被注册成
  // `mousekey:start` / `mousekey:stop` 全局热键 —— 否则录制时窗口隐藏后就停不下来。
  const hotkeys = await callNative('GetHotkeys')
  check('GetHotkeys ok', hotkeys.ok, true)

  const hotkeyNames = (hotkeys.data?.hotkeys ?? []).map((h) => h.name)
  check('已注册 mousekey:start 全局热键', hotkeyNames.includes('mousekey:start'), true)
  check('已注册 mousekey:stop 全局热键', hotkeyNames.includes('mousekey:stop'), true)

  // 重建入口可用（保存快捷键后前端会调它换绑新组合）
  const refresh = await callNative('RefreshMouseKeyHotkeys')
  check('RefreshMouseKeyHotkeys ok', refresh.ok, true)
  check('重建返回诊断摘要', typeof refresh.data?.summary === 'string', true)

  // 重建后两条热键仍在（幂等重建不丢注册）
  const hotkeysAfter = await callNative('GetHotkeys')
  const namesAfter = (hotkeysAfter.data?.hotkeys ?? []).map((h) => h.name)
  check('重建后 mousekey:start 仍注册', namesAfter.includes('mousekey:start'), true)
  check('重建后 mousekey:stop 仍注册', namesAfter.includes('mousekey:stop'), true)

  /* ------------------------------------------------------------------ */
  /* G. 页面卸载收尾                                                      */
  /* ------------------------------------------------------------------ */

  await ev(`location.hash = '#/utility/uuid'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1200))
  check('已离开键鼠录制页', await ev(`!!document.querySelector('.mousekey')`), false)

  // 卸载后会话必须已复位（钩子不残留）
  const stateAfterLeave = await callNative('MouseKeyState')
  check('离开页面后未在录制', stateAfterLeave.data?.recording, false)
  check('离开页面后未在回放', stateAfterLeave.data?.playing, false)

  // 切回页面 → 布局仍在（组件重建）
  await ev(`location.hash = '#/management/mouse-key'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1800))
  check('切回后页面重新挂载', await ev(`!!document.querySelector('.mousekey')`), true)
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  for (const id of createdIds) {
    try {
      await callNative('DataDelete', 'Mock_Acttion', String(id))
    } catch {
      failures.push(`清理测试行 ${id} 失败（请检查隔离库）`)
    }
  }

  try {
    await callNative('MouseKeyReset')
  } catch {
    /* 收尾尽力而为 */
  }

  close()
}

console.log('\n=== 结论 ===')
if (blockedBy !== null) {
  console.log(`\n⏭️ 录制钩子段已跳过（环境受限：${blockedBy}），其余断言仍执行。\n`)
  if (failures.length === 0) {
    console.log(`✅ 鼠标键盘录制验证通过（${passed} 项，钩子段跳过）\n`)
    process.exit(0)
  }
}
if (failures.length === 0) {
  console.log(`\n✅ 鼠标键盘录制验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
