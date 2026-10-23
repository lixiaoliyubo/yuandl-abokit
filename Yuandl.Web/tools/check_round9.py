"""本轮 9 项修复的端到端自查（CDP 驱动真实 WebView2）。

用法：python tools/check_round9.py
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

    # ---------------------------------------------------------------- 9. hosts
    cdp.goto(f"{BASE}/debugging/hosts-editor", 3.0)
    cdp.drain(1.0)
    # 页面上所有 type=file 的 input 必须完全在视口内、且不超过它所属按钮的尺寸
    host_file_inputs = cdp.evaluate(
        """(() => {
      const out = [];
      document.querySelectorAll('input[type=file]').forEach(el => {
        const r = el.getBoundingClientRect();
        out.push({w: Math.round(r.width), h: Math.round(r.height),
                  cls: el.className || '', opacity: getComputedStyle(el).opacity});
      });
      return out;
    })()"""
    )
    check("9 hosts 页无 file input", host_file_inputs == [], host_file_inputs)

    # 全站扫描：所有 file input 的尺寸不得超过 320x60（早期 bug 是铺满整页 ~1400x800）
    pages_with_file_input = [
        ("/mediaing/id-photo", "证件照"),
        ("/mediaing/image-mask", "图片打码"),
        ("/debugging/mock-server", "Mock 服务"),
    ]
    oversized = []
    for route, label in pages_with_file_input:
        cdp.goto(f"{BASE}{route}", 2.5)
        cdp.drain(0.6)
        boxes = cdp.evaluate(
            """(() => Array.from(document.querySelectorAll('input[type=file]')).map(el => {
          const r = el.getBoundingClientRect();
          return {w: Math.round(r.width), h: Math.round(r.height),
                  pos: getComputedStyle(el).position};
        }))()"""
        )
        big = [b for b in (boxes or []) if b["w"] > 320 or b["h"] > 60]
        # 隐藏的 pick-btn 版本 w/h 应该等于按钮尺寸
        if big:
            oversized.append((label, big))
    check("9 全站 file input 不越界", not oversized, oversized)

    # ---------------------------------------------------------------- 6. 正则可视化
    cdp.goto(f"{BASE}/string/regex-viz", 2.5)
    cdp.drain(0.6)
    rr = cdp.evaluate(
        """(() => {
      const alert = document.querySelector('.el-alert__title');
      const svg = document.querySelector('.diagram-card svg');
      return {hasError: !!alert && alert.textContent.includes('无法解析'),
              hasSvg: !!svg, svgW: svg ? Math.round(svg.getBoundingClientRect().width) : 0};
    })()"""
    )
    check("6 默认 URL 正则能画图", rr and rr.get("hasSvg") and not rr.get("hasError"), rr)

    # 逐个灌入 20 条刁钻正则，全部不应出现「无法解析」
    patterns = [
        "(?:https?://)?([\\w-]+\\.)+[a-z]{2,6}",
        "(?<year>\\d{4})-(?<month>\\d{2})",
        "(?P<name>\\w+)",
        "(?<=@)\\w+",
        "(?<!@)\\w+",
        "(?>a+)b",
        "(?i:abc)",
        "(?=.*\\d)(?=.*[a-z]).{8,}",
        "(?!.*admin)\\w+",
        "\\p{Lu}+",
        "\\P{Han}",
        "a|b|c",
        "[a-zA-Z0-9_-]{3,16}",
        "(?:abc)*",
        "(?i)abc",
        "((?=\\d)\\d)+",
    ]
    failed = []
    for p in patterns:
        cdp.evaluate(
            """(() => {
          const input = document.querySelector('.pattern-input input');
          input.value = %s;
          input.dispatchEvent(new Event('input', {bubbles: true}));
          return true;
        })()"""
            % repr_js(p)
        )
        time.sleep(0.45)
        state = cdp.evaluate(
            """(() => {
          const t = document.querySelector('.el-alert__title');
          return {err: !!t, text: t ? t.textContent.trim() : '',
                  svg: !!document.querySelector('.diagram-card svg')};
        })()"""
        )
        if state and state.get("err"):
            desc = cdp.evaluate("document.querySelector('.el-alert__description')?.textContent || ''")
            failed.append((p, desc))
    check(f"6 {len(patterns)} 条正则全部可渲染", not failed, failed[:4])

    # ---------------------------------------------------------------- 7. 快捷键
    cdp.goto(f"{BASE}/utility/shortcuts", 2.5)
    cdp.drain(0.6)
    tabs = cdp.evaluate(
        "(() => Array.from(document.querySelectorAll('.el-tabs__item')).map(e => e.textContent.trim()))()"
    )
    has_vs = any("Visual Studio" in (t or "") for t in (tabs or []))
    has_dg = any("DataGrid" in (t or "") for t in (tabs or []))
    check("7 存在 Visual Studio 分组", has_vs, tabs)
    check("7 存在 WPF DataGrid 分组", has_dg, tabs)

    # 跨分组搜索：搜 F12 应同时命中 VS / VS Code / 浏览器
    cdp.evaluate(
        """(() => {
      const input = document.querySelector('.head input');
      input.value = 'F12';
      input.dispatchEvent(new Event('input', {bubbles: true}));
      return true;
    })()"""
    )
    time.sleep(0.6)
    search_hits = cdp.evaluate(
        "(() => Array.from(document.querySelectorAll('.list .row .from')).map(e => e.textContent.trim()))()"
    )
    check("7 搜索跨分组并标注来源", len(set(search_hits or [])) >= 2, sorted(set(search_hits or [])))

    # ---------------------------------------------------------------- 8. 书签合并
    cdp.goto(f"{BASE}/management/bookmark", 3.0)
    cdp.drain(0.8)
    tabs8 = cdp.evaluate(
        "(() => Array.from(document.querySelectorAll('.main-tabs > .el-tabs__header .el-tabs__item')).map(e => e.textContent.trim()))()"
    )
    check("8 书签管理有两个 Tab", tabs8 == ["我的书签", "浏览器书签"], tabs8)

    # 切到浏览器书签 Tab
    cdp.evaluate(
        """(() => {
      const t = Array.from(document.querySelectorAll('.main-tabs > .el-tabs__header .el-tabs__item'))
        .find(e => e.textContent.includes('浏览器书签'));
      t && t.click();
      return true;
    })()"""
    )
    time.sleep(3.0)
    cdp.drain(1.0)
    browser_opts = cdp.evaluate(
        """(() => {
      const sel = document.querySelector('.browser-select');
      if (!sel) return null;
      sel.click();
      return true;
    })()"""
    )
    time.sleep(0.6)
    opts = cdp.evaluate(
        "(() => Array.from(document.querySelectorAll('.el-select-dropdown__item')).map(e => e.textContent.trim()))()"
    )
    check("8 浏览器下拉包含 ≥7 种浏览器", opts is not None and len(opts) >= 7, opts)
    cdp.evaluate("document.body.click()")

    # 旧路由应已下线
    cdp.goto(f"{BASE}/utility/browser-bookmarks", 2.0)
    old1 = cdp.evaluate("(() => document.querySelector('.shell__main')?.innerText.slice(0, 60) || '')()")
    cdp.goto(f"{BASE}/utility/file-split", 2.0)
    old2 = cdp.evaluate("(() => document.querySelector('.shell__main')?.innerText.slice(0, 60) || '')()")
    check("8 旧 /utility/browser-bookmarks 已下线", "浏览器书签浏览" not in (old1 or ""), old1)
    check("5 旧 /utility/file-split 已下线", "大文件切分" not in (old2 or ""), old2)

    # ---------------------------------------------------------------- 1. 网速测试
    cdp.goto(f"{BASE}/debugging/ping", 3.0)
    cdp.drain(0.8)
    cdp.evaluate(
        """(() => {
      const t = Array.from(document.querySelectorAll('.el-tabs__item')).find(e => e.textContent.includes('网速测试'));
      t && t.click();
      return true;
    })()"""
    )
    time.sleep(2.5)
    dial = cdp.evaluate(
        """(() => {
      const d = document.querySelector('.dial');
      if (!d) return null;
      const r = d.getBoundingClientRect();
      const val = document.querySelector('.dial-value');
      return {w: Math.round(r.width), h: Math.round(r.height),
              bg: getComputedStyle(d).backgroundColor,
              color: val ? getComputedStyle(val).color : '',
              hasHalo: !!document.querySelector('.dial-halo')};
    })()"""
    )
    check("1 圆盘已缩小到 ≤300px", dial is not None and dial["w"] <= 300, dial)
    check("1 圆盘背景为白色", dial is not None and dial["bg"] in ("rgb(255, 255, 255)", "rgba(0, 0, 0, 0)"), dial)
    check("1 存在发光环元素", dial is not None and dial["hasHalo"], dial)
    check("1 圆内数值为深色（非主题浅色）", dial is not None and dial["color"].startswith("rgb(31"), dial)

    # 点击开始后应进入 is-running（发光动画生效）
    cdp.evaluate("(() => { document.querySelector('.dial')?.click(); return true })()")
    time.sleep(1.0)
    running = cdp.evaluate(
        "(() => { const d = document.querySelector('.dial'); return d ? d.className : '' })()"
    )
    halo_anim = cdp.evaluate(
        """(() => {
      const h = document.querySelector('.dial-halo');
      return h ? getComputedStyle(h).animationName : '';
    })()"""
    )
    check("1 测速时圆盘进入 running 态", "is-running" in (running or ""), running)
    # ⚠️ scoped 样式会把 @keyframes 名改成 `dial-breathe-<hash>`，只能比前缀
    check("1 发光环正在播放呼吸动画", (halo_anim or "").startswith("dial-breathe"), halo_anim)
    # 停掉测速，避免长时间占用网络
    cdp.evaluate("(() => { document.querySelector('.dial')?.click(); return true })()")
    time.sleep(0.6)

    # ---------------------------------------------------------------- 3. 番茄钟
    cdp.goto(f"{BASE}/utility/pomodoro", 2.5)
    cdp.drain(0.6)
    pomo = cdp.evaluate(
        """(() => {
      const wrap = document.querySelector('.ring-wrap');
      if (!wrap) return null;
      const pulses = document.querySelectorAll('.pulse');
      const grad = document.querySelector('linearGradient stop');
      return {pulses: pulses.length,
              hasProgress: !!document.querySelector('.ring-progress'),
              hasHead: !!document.querySelector('.ring-head'),
              gradColor: grad ? grad.getAttribute('stop-color') : ''};
    })()"""
    )
    check("3 番茄钟有呼吸波纹与渐变进度弧", pomo is not None and pomo["pulses"] == 2 and pomo["hasProgress"] and pomo["hasHead"], pomo)
    check("3 渐变端点使用阶段色", pomo is not None and pomo["gradColor"] == "#f7ba2a", pomo)

    cdp.evaluate("(() => { const b = Array.from(document.querySelectorAll('.btn-row button')).find(x => x.textContent.includes('开始')); b && b.click(); return true })()")
    time.sleep(1.4)
    running_cls = cdp.evaluate("(() => document.querySelector('.ring-wrap')?.className || '')()")
    pulse_anim = cdp.evaluate("(() => { const p = document.querySelector('.pulse'); return p ? getComputedStyle(p).animationName : '' })()")
    check("3 运行时波纹动画启动", "is-running" in (running_cls or "") and (pulse_anim or "").startswith("pomo-pulse"), (running_cls, pulse_anim))
    cdp.evaluate("(() => { const b = Array.from(document.querySelectorAll('.btn-row button')).find(x => x.textContent.includes('暂停')); b && b.click(); return true })()")

    # ---------------------------------------------------------------- 2. DNS
    # 逐家探活：只要**有一家**能在当前 WebView2 环境里取到应答，DNS 页就该查出记录。
    # 不能钉死 doh.pub —— 实测国内网络下 doh.pub 的 CORS 头时有时无，
    # 钉死单家会把「回退机制正常工作」误判成「功能坏了」。
    doh_endpoints = [
        ("DNSPod", "https://doh.pub/dns-query?name=example.com&type=1"),
        ("阿里", "https://dns.alidns.com/resolve?name=example.com&type=1"),
        ("阿里IP", "https://223.5.5.5/resolve?name=example.com&type=1"),
        ("Cloudflare", "https://cloudflare-dns.com/dns-query?name=example.com&type=1"),
        ("Google", "https://dns.google/resolve?name=example.com&type=1"),
    ]
    reachable = []
    probes = {}
    for label, url in doh_endpoints:
        ok, detail = probe_fetch(cdp, url)
        probes[label] = detail
        if ok:
            reachable.append(label)
    check("2 至少一家 DoH 通道可达", bool(reachable), f"可达={reachable} 全部={probes}")

    cdp.goto(f"{BASE}/debugging/dns-query", 2.5)
    cdp.drain(0.5)
    cdp.evaluate(
        """(() => {
      const input = document.querySelector('.domain-input input');
      input.value = 'example.com';
      input.dispatchEvent(new Event('input', {bubbles: true}));
      return true;
    })()"""
    )
    time.sleep(0.4)
    cdp.evaluate("(() => { const b = Array.from(document.querySelectorAll('.query-bar button')).find(x => x.textContent.includes('查询')); b && b.click(); return true })()")
    time.sleep(8.0)
    cdp.drain(1.0)
    dns_state = cdp.evaluate(
        """(() => ({
      rows: document.querySelectorAll('.result-card .el-table__row').length,
      err: document.querySelector('.el-alert__title')?.textContent || '',
      provider: document.querySelector('.result-card .el-tag')?.textContent || ''
    }))()"""
    )
    check("2 DNS 查询返回记录", dns_state is not None and dns_state["rows"] > 0, dns_state)
    check("2 DNS 显示实际解析器", bool(dns_state and dns_state.get("provider")), dns_state)

    # ---------------------------------------------------------------- 4. IP
    cdp.goto(f"{BASE}/debugging/ip-lookup", 2.5)
    time.sleep(6.0)
    cdp.drain(1.0)
    ip_state = cdp.evaluate(
        """(() => ({
      ip: document.querySelector('.self-bar .big')?.textContent || '',
      err: document.querySelector('.el-alert__title')?.textContent || '',
      sources: document.querySelector('.sources')?.textContent || ''
    }))()"""
    )
    check("4 拿到本机公网 IP", bool(ip_state and ip_state.get("ip")), ip_state)
    check("4 显示多源回退链", bool(ip_state and "→" in (ip_state.get("sources") or "")), ip_state)

    # ---------------------------------------------------------------- 汇总
    print()
    failed_all = [r for r in results if not r[1]]
    print(f"合计 {len(results)} 项，通过 {len(results) - len(failed_all)} 项，失败 {len(failed_all)} 项")
    print("控制台错误数：", len(cdp.errors))
    for e in cdp.errors[:12]:
        print("  ", e[:220])
    cdp.close()
    return 1 if failed_all else 0


def repr_js(s):
    return "'" + s.replace("\\", "\\\\").replace("'", "\\'") + "'"


def probe_fetch(cdp, url):
    """在页面里发起 fetch，确认该 DoH 端点在当前 WebView2 环境可达。"""
    out = cdp.evaluate(
        """(async () => {
      try {
        const r = await fetch(%s, {headers: {accept: 'application/dns-json'}});
        const j = await r.json();
        return {ok: true, status: j.Status, answers: (j.Answer || []).length};
      } catch (e) { return {ok: false, message: String(e)}; }
    })()"""
        % repr_js(url),
        await_promise=True,
    )
    if not out:
        return False, "无返回"
    return bool(out.get("ok")), out


if __name__ == "__main__":
    sys.exit(main())
