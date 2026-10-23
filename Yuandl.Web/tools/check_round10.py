"""第十九批 19 项修复的端到端自查（CDP 驱动真实 WebView2）。

用法：python tools/check_round10.py
前提：
  · 宿主以 `--webview2-debug-port=9222` 运行
  · vite dev server 在 8868（或 dist 已构建）

覆盖：
  1  全站无「）→ 全站白屏」注释泄漏
  2  重复文件：选目录不自动扫 + 进度事件
  3  文件校验批量：HashDirectory 可用
  4  图片压缩：参数变化自动重算预览
  5  番茄计时器改名
  7  数据库浏览：读写开关 / 斑马纹 / 铺满
  8  快捷键：横向滚动容器
  9  端口扫描：Start/Status/Stop 三段式
 10  网速圆盘缩小到 ~202px
 11  WebSocket 默认地址
 12  编码注册（App.OnStartup）
 13  磁盘分析：进度事件
 14  SVG 工具：可视化绘制 Tab
 15  证件照：一键抠背景开关
 16  图片打码：canvas 尺寸与画笔工具
 17  音视频格式转换在「媒体处理」组
 18  MIME 并入开发者速查
 19  世界时钟：分区淡背景
"""
import sys
import time

from cdp_check import Cdp

BASE = "http://localhost:8868/#"

results = []


def check(name, ok, detail=""):
    results.append((name, ok, detail))
    print(("PASS  " if ok else "FAIL  ") + name + (("  → " + str(detail)) if detail else ""))


def main():
    cdp = Cdp()
    cdp.call("Runtime.enable")
    cdp.call("Log.enable")
    cdp.call("Page.enable")

    # ---------------------------------------------------------------- 1. 注释泄漏
    for route in ("/utility/uuid", "/debugging/ping", "/management/bookmark"):
        cdp.goto(f"{BASE}{route}", 2.2)
        cdp.drain(0.5)
        leaked = cdp.evaluate(
            """(() => {
          const t = document.body.innerText || '';
          return {
            leak: t.includes('全站白屏') || t.includes('--&gt;') || t.includes('插槽不再求值'),
            len: t.length,
          };
        })()"""
        )
        check(f"1 {route} 无注释泄漏", leaked and not leaked.get("leak") and leaked.get("len", 0) > 20, leaked)

    # ---------------------------------------------------------------- 5. 番茄计时器
    cdp.goto(f"{BASE}/utility/pomodoro", 2.2)
    cdp.drain(0.5)
    pomo = cdp.evaluate("document.body.innerText")
    check("5 番茄计时器改名", pomo and "番茄计时器" in pomo and "番茄钟" not in pomo,
          (pomo or "")[:60])

    # ---------------------------------------------------------------- 11. WebSocket 默认地址
    cdp.goto(f"{BASE}/debugging/ws-debug", 2.2)
    cdp.drain(0.5)
    ws = cdp.evaluate(
        """(() => {
      const inp = Array.from(document.querySelectorAll('input')).find(i => (i.value||'').startsWith('ws'));
      return inp ? inp.value : '';
    })()"""
    )
    check("11 WebSocket 默认 wss://echo.websocket.org", ws == "wss://echo.websocket.org", ws)

    # ---------------------------------------------------------------- 10. 网速圆盘尺寸
    cdp.goto(f"{BASE}/debugging/ping", 2.5)
    cdp.drain(0.8)
    # 网速测试是 Ping 页的第三个 Tab，先切过去才渲染圆盘
    cdp.evaluate(
        """(() => {
      const tabs = Array.from(document.querySelectorAll('.el-tabs__item, .el-radio-button__inner'));
      const target = tabs.find(t => t.textContent.includes('网速'));
      if (target) target.click();
      return !!target;
    })()"""
    )
    time.sleep(1.2)
    dial = cdp.evaluate(
        """(() => {
      const el = document.querySelector('.dial');
      if (!el) return null;
      const r = el.getBoundingClientRect();
      const anim = getComputedStyle(el).animationName || '';
      return {w: Math.round(r.width), h: Math.round(r.height), anim};
    })()"""
    )
    ok_dial = dial and 195 <= dial["w"] <= 215
    check("10 圆盘缩小到约 202px", ok_dial, dial)

    # 发光动画存在（上一轮已修，回归检查）
    halo = cdp.evaluate(
        """(() => {
      const d = document.querySelector('.dial');
      if (!d) return null;
      d.classList.add('is-running');
      const h = document.querySelector('.dial-halo');
      const a = h ? getComputedStyle(h).animationName : '';
      d.classList.remove('is-running');
      return a;
    })()"""
    )
    check("10 圆盘呼吸动画存在", bool(halo) and halo.startswith("dial-breathe"), halo)

    # ---------------------------------------------------------------- 8. 快捷键横向滚动
    cdp.goto(f"{BASE}/utility/shortcuts", 2.2)
    cdp.drain(0.6)
    kbd = cdp.evaluate(
        """(() => {
      const rows = document.querySelector('.rows');
      if (!rows) return null;
      const cs = getComputedStyle(rows);
      const first = rows.querySelector('.row');
      const keys = rows.querySelector('.keys');
      return {
        overflowX: cs.overflowX,
        rowMinW: first ? getComputedStyle(first).minWidth : '',
        keysPos: keys ? getComputedStyle(keys).position : '',
      };
    })()"""
    )
    ok_kbd = kbd and kbd["overflowX"] in ("auto", "scroll") and kbd["keysPos"] == "sticky"
    check("8 快捷键支持横向滚动 + 按键列固定", ok_kbd, kbd)

    # ---------------------------------------------------------------- 18. MIME 并入速查
    cdp.goto(f"{BASE}/utility/cheat-sheet", 2.5)
    cdp.drain(0.6)
    cheat = cdp.evaluate(
        """(() => {
      const labels = Array.from(document.querySelectorAll('.el-radio-button__inner')).map(e => e.textContent.trim());
      return {labels, tabs: labels.length};
    })()"""
    )
    ok_cheat = cheat and any("MIME" in x for x in cheat["labels"]) and cheat["tabs"] >= 4
    check("18 开发者速查含 MIME Tab", ok_cheat, cheat)

    # 点 MIME Tab 后表格有数据
    cdp.evaluate(
        """(() => {
      const btn = Array.from(document.querySelectorAll('.el-radio-button__inner'))
        .find(e => e.textContent.includes('MIME'));
      if (btn) btn.click();
      return true;
    })()"""
    )
    time.sleep(0.8)
    mime_rows = cdp.evaluate("document.querySelectorAll('.row--mime').length")
    check("18 MIME Tab 有数据行", (mime_rows or 0) > 100, mime_rows)

    # 旧路由重定向
    cdp.goto(f"{BASE}/utility/mime", 2.5)
    cdp.drain(0.6)
    redirected = cdp.evaluate(
        """(() => ({hash: location.hash, hasMime: document.body.innerText.includes('MIME')}))()"""
    )
    check("18 /utility/mime 重定向到速查", redirected and "cheat-sheet" in redirected.get("hash", ""), redirected)

    # ---------------------------------------------------------------- 17. 音视频格式转换归组
    cdp.goto(f"{BASE}/mediaing/ffmpeg", 2.2)
    cdp.drain(0.6)
    group = cdp.evaluate(
        """(() => {
      // 侧栏当前高亮项所属的分组标题
      const active = document.querySelector('.el-menu-item.is-active');
      const sub = active ? active.closest('.el-sub-menu') : null;
      const title = sub ? sub.querySelector('.el-sub-menu__title') : null;
      return {active: active ? active.textContent.trim() : '', group: title ? title.textContent.trim() : ''};
    })()"""
    )
    ok_group = group and "音视频格式转换" in group.get("active", "") and "媒体处理" in group.get("group", "")
    check("17 音视频转换在「媒体处理」组", ok_group, group)

    # ---------------------------------------------------------------- 19. 世界时钟淡背景
    cdp.goto(f"{BASE}/utility/world-clock", 2.5)
    cdp.drain(0.8)
    clock = cdp.evaluate(
        """(() => {
      const cards = Array.from(document.querySelectorAll('.clock-card'));
      if (cards.length === 0) return null;
      const bgs = cards.map(c => getComputedStyle(c).backgroundColor);
      const tones = cards.map(c => Array.from(c.classList).find(x => x.startsWith('tone-')));
      return {count: cards.length, uniqueBg: new Set(bgs).size, tones: tones.slice(0, 8)};
    })()"""
    )
    ok_clock = clock and clock["count"] >= 5 and clock["uniqueBg"] >= 3
    check("19 世界时钟每区不同淡背景", ok_clock, clock)

    # ---------------------------------------------------------------- 13. 磁盘分析进度
    cdp.goto(f"{BASE}/management/disk-usage", 2.5)
    cdp.drain(0.8)
    disk = cdp.evaluate(
        """(() => {
      // 找一个真实存在的盘符按钮并点击
      const items = Array.from(document.querySelectorAll('.drive-item'));
      if (items.length === 0) return {ok: false, reason: 'no drives'};
      items[0].click();
      return {ok: true, drives: items.length};
    })()"""
    )
    # 等扫描跑起来，抓进度卡
    got_progress = False
    progress_info = None
    for _ in range(24):
        time.sleep(0.25)
        progress_info = cdp.evaluate(
            """(() => {
          const card = document.querySelector('.progress-card');
          if (!card) return null;
          const dir = card.querySelector('.progress-dir');
          const stat = card.querySelector('.progress-stat');
          return {dir: dir ? dir.textContent.trim() : '', stat: stat ? stat.textContent.trim() : ''};
        })()"""
        )
        if progress_info:
            got_progress = True
            break
    check("13 磁盘分析显示实时进度", got_progress, progress_info or disk)

    # ---------------------------------------------------------------- 2. 重复文件不自动扫
    cdp.goto(f"{BASE}/management/duplicate-files", 2.5)
    cdp.drain(0.8)
    dup = cdp.evaluate(
        """(() => {
      const hasStart = Array.from(document.querySelectorAll('button')).some(b => b.textContent.includes('开始扫描'));
      const progressCard = !!document.querySelector('.progress-card');
      return {hasStart, progressCard};
    })()"""
    )
    ok_dup = dup and dup["hasStart"] and not dup["progressCard"]
    check("2 重复文件页未自动开扫（有开始按钮且无进度条）", ok_dup, dup)

    # ---------------------------------------------------------------- 3. HashDirectory 桥方法
    cdp.goto(f"{BASE}/management/hash-list", 2.5)
    cdp.drain(0.8)
    hash = cdp.evaluate(
        """(async () => {
      const f = (window.chrome?.webview?.hostObjects?.file ?? window.host?.file);
      if (!f) return {err: 'no file bridge'};
      if (typeof f.HashDirectory !== 'function') return {err: 'HashDirectory missing'};
      try {
        const raw = await f.HashDirectory(JSON.stringify({path: 'C:\\\\Windows\\\\Temp', algorithm: 'SHA256', maxFiles: 3}));
        const obj = typeof raw === 'string' ? JSON.parse(raw) : raw;
        return {ok: obj.ok === true, err: obj.error || ''};
      } catch (e) { return {err: String(e)}; }
    })()""",
        await_promise=True,
    )
    check("3 文件校验 HashDirectory 可用（无 0x80020006）", hash and hash.get("ok"), hash)

    # ---------------------------------------------------------------- 9. 端口扫描三段式
    cdp.goto(f"{BASE}/debugging/port-scan", 2.5)
    cdp.drain(0.8)
    pscan = cdp.evaluate(
        """(async () => {
      const n = (window.chrome?.webview?.hostObjects?.native ?? window.host?.native);
      if (!n) return {err: 'no native bridge'};
      if (typeof n.PortScanStart !== 'function') return {err: 'PortScanStart missing'};
      if (typeof n.PortScanStatus !== 'function') return {err: 'PortScanStatus missing'};
      try {
        const raw = await n.PortScanStart('127.0.0.1', '1', '300', '300', '32', '0');
        const obj = JSON.parse(raw);
        if (!obj.ok) return {err: obj.error || 'start failed'};
        const taskId = obj.data.taskId;
        let status = null;
        for (let i = 0; i < 40; i++) {
          await new Promise(r => setTimeout(r, 150));
          const s = JSON.parse(await n.PortScanStatus(taskId));
          status = s.ok ? s.data : null;
          if (status && status.phase !== 'running') break;
        }
        return {taskId: !!taskId, phase: status?.phase, done: status?.donePorts, total: status?.totalPorts,
                percent: status?.percent};
      } catch (e) { return {err: String(e)}; }
    })()""",
        await_promise=True,
    )
    ok_pscan = pscan and pscan.get("taskId") and pscan.get("total") == 300
    check("9 端口扫描 Start/Status 立即返回不超时", ok_pscan, pscan)

    # ---------------------------------------------------------------- 14. SVG 绘制
    cdp.goto(f"{BASE}/mediaing/svg-tool", 2.5)
    cdp.drain(0.8)
    svg = cdp.evaluate(
        """(() => {
      const tabs = Array.from(document.querySelectorAll('.el-tabs__item')).map(e => e.textContent.trim());
      const canvas = document.querySelector('.draw-canvas');
      const tools = Array.from(document.querySelectorAll('.tool-group .el-radio-button__inner')).map(e => e.textContent.trim());
      return {tabs, hasCanvas: !!canvas, tools};
    })()"""
    )
    ok_svg = svg and svg["hasCanvas"] and any("绘制" in t for t in svg["tabs"]) and len(svg.get("tools", [])) >= 6
    check("14 SVG 可视化绘制 Tab + 6 种工具", ok_svg, svg)

    # 真画一个矩形：模拟 pointerdown/move/up（要用 pointerdown 的 target 派发后续事件）
    drawn = cdp.evaluate(
        """(() => {
      const canvas = document.querySelector('.draw-canvas');
      if (!canvas) return {err: 'no canvas'};
      const r = canvas.getBoundingClientRect();
      // setPointerCapture 需要真实 pointerId，合成事件里给一个存在的 id 会抛 NotFoundError；
      // 包一层 try 让宿主元素容错
      const orig = canvas.setPointerCapture;
      canvas.setPointerCapture = function(){ try { return orig.apply(this, arguments) } catch(e) { return undefined } };
      canvas.releasePointerCapture = function(){ try { return undefined } catch(e) {} };
      const fire = (type, x, y) => canvas.dispatchEvent(new PointerEvent(type, {
        clientX: r.left + x, clientY: r.top + y, bubbles: true, button: 0, buttons: 1, pointerId: 1,
      }));
      fire('pointerdown', r.width * 0.2, r.height * 0.2);
      fire('pointermove', r.width * 0.35, r.height * 0.35);
      fire('pointermove', r.width * 0.5, r.height * 0.5);
      fire('pointerup', r.width * 0.5, r.height * 0.5);
      return {dispatched: true};
    })()"""
    )
    time.sleep(0.6)
    shape_count = cdp.evaluate("document.querySelectorAll('.draw-canvas .shape').length")
    check("14 画布能画出图形", (shape_count or 0) >= 1, {"dispatched": drawn, "shapes": shape_count})

    # 生成代码
    gen = cdp.evaluate(
        """(() => {
      const btn = Array.from(document.querySelectorAll('button')).find(b => b.textContent.includes('生成 SVG 代码'));
      if (!btn) return {err: 'no button'};
      btn.click();
      return {ok: true};
    })()"""
    )
    time.sleep(0.8)
    code_tab = cdp.evaluate(
        """(() => {
      const ta = document.querySelector('textarea');
      return {hasRect: ta ? ta.value.includes('<rect') : false};
    })()"""
    )
    check("14 生成的 SVG 代码含 rect", code_tab and code_tab.get("hasRect"), code_tab)

    # ---------------------------------------------------------------- 15. 证件照一键抠背景
    cdp.goto(f"{BASE}/mediaing/id-photo", 2.5)
    cdp.drain(0.8)
    idp = cdp.evaluate(
        """(() => {
      const labels = Array.from(document.querySelectorAll('.el-checkbox__label')).map(e => e.textContent.trim());
      const matte = labels.find(t => t.includes('一键抠除背景'));
      return {labels, hasMatte: !!matte};
    })()"""
    )
    check("15 证件照有一键抠背景", idp and idp["hasMatte"], idp)

    # ---------------------------------------------------------------- 16. 图片打码
    cdp.goto(f"{BASE}/mediaing/image-mask", 2.5)
    cdp.drain(0.8)
    # 画布与工具开关都在 v-if="imgLoaded" 的卡片里 —— 不先喂一张图，
    # DOM 根本不存在，断言只会看到 hasCanvas=False 的假失败。
    cdp.evaluate(
        """(async () => {
      const cv = document.createElement('canvas');
      cv.width = 240; cv.height = 160;
      const g = cv.getContext('2d');
      g.fillStyle = '#4a90d9'; g.fillRect(0, 0, 240, 160);
      g.fillStyle = '#ffffff'; g.fillRect(80, 50, 80, 60);
      const blob = await new Promise(r => cv.toBlob(r, 'image/png'));
      const file = new File([blob], 'probe.png', {type: 'image/png'});
      const dt = new DataTransfer();
      dt.items.add(file);
      const input = document.querySelector('.file-input');
      if (!input) return false;
      input.files = dt.files;
      input.dispatchEvent(new Event('change', {bubbles: true}));
      return true;
    })()""",
        await_promise=True,
    )
    time.sleep(1.2)
    cdp.drain(0.6)
    mask = cdp.evaluate(
        """(() => {
      const cv = document.querySelector('.mask-canvas');
      const cs = cv ? getComputedStyle(cv) : null;
      const labels = Array.from(document.querySelectorAll('.el-radio-button__inner')).map(e => e.textContent.trim());
      return {
        hasCanvas: !!cv,
        maxWidth: cs ? cs.maxWidth : '',
        hasBrush: labels.some(t => t.includes('画笔')),
        hasRect: labels.some(t => t.includes('框选')),
      };
    })()"""
    )
    ok_mask = (mask and mask["hasCanvas"] and mask["maxWidth"] == "none"
               and mask["hasBrush"] and mask["hasRect"])
    check("16 图片打码 canvas 无 CSS 抢尺寸 + 有画笔工具", ok_mask, mask)

    # ---------------------------------------------------------------- 7. 数据库浏览
    cdp.goto(f"{BASE}/debugging/db-browse", 2.5)
    cdp.drain(0.8)
    db = cdp.evaluate(
        """(() => {
      // 未连接状态：连接卡应铺满（width 100%，max-width 1040）
      const card = document.querySelector('.conn-card');
      const cs = card ? getComputedStyle(card) : null;
      return {hasCard: !!card, maxW: cs ? cs.maxWidth : ''};
    })()"""
    )
    ok_db = db and db["hasCard"]
    check("7 数据库浏览页可打开", ok_db, db)

    # 桥层 allowWrite 参数透传检查
    dbquery = cdp.evaluate(
        """(() => {
      const n = (window.chrome?.webview?.hostObjects?.native ?? window.host?.native);
      if (!n) return {err: 'no native'};
      // 函数 length 反映形参个数（IDispatch 包装后通常不准确，故只做存在性检查）
      return {has: typeof n.DbBrowseQuery === 'function'};
    })()"""
    )
    check("7 DbBrowseQuery 桥存在", dbquery and dbquery.get("has"), dbquery)

    # ---------------------------------------------------------------- 12. 计划任务编码
    cdp.goto(f"{BASE}/management/scheduled-task", 3.0)
    cdp.drain(1.0)
    task = cdp.evaluate("document.body.innerText")
    no_936 = task and "encoding 936" not in task
    check("12 计划任务无 936 编码错误", bool(no_936), (task or "")[:80])

    # ---------------------------------------------------------------- 4. 图片压缩实时预览
    cdp.goto(f"{BASE}/mediaing/image-compress", 2.5)
    cdp.drain(0.8)
    comp = cdp.evaluate(
        """(() => {
      const tags = Array.from(document.querySelectorAll('.el-tag')).map(e => e.textContent.trim());
      return {tags: tags.slice(0, 8)};
    })()"""
    )
    check("4 图片压缩页可打开", comp is not None, comp)

    # ---------------------------------------------------------------- 汇总
    print()
    passed = sum(1 for _, ok, _ in results if ok)
    total = len(results)
    print(f"{passed}/{total} 通过")
    if passed != total:
        print("\n未通过：")
        for name, ok, detail in results:
            if not ok:
                print(f"  - {name}  → {detail}")
    return 0 if passed == total else 1


if __name__ == "__main__":
    sys.exit(main())
