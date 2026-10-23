"""全站页面巡检：逐个路由导航，检查是否渲染成功、有无 404 / 致命错误。

用法：python check_all_pages.py [--limit N]
"""
import json
import re
import sys
import time

sys.path.insert(0, r"E:\Yuandl.ToolsApp.Vue\Yuandl.Web\tools")
from cdp_check import Cdp  # noqa: E402

ROUTER_FILE = r"E:\Yuandl.ToolsApp.Vue\Yuandl.Web\src\router\index.ts"


def read_routes():
    text = open(ROUTER_FILE, encoding="utf-8").read()
    paths = re.findall(r"path:\s*'([^']+)'", text)
    return [p for p in paths if ":" not in p]  # 跳过动态路由与通配


def main():
    limit = None
    skip = 0
    if "--limit" in sys.argv:
        limit = int(sys.argv[sys.argv.index("--limit") + 1])
    if "--skip" in sys.argv:
        skip = int(sys.argv[sys.argv.index("--skip") + 1])

    routes = read_routes()[skip:]
    if limit:
        routes = routes[:limit]
    print(f"共 {len(routes)} 个静态路由待查（skip={skip}）\n")

    cdp = Cdp()
    for d in ("Runtime.enable", "Log.enable", "Page.enable", "Network.enable"):
        cdp.call(d)

    cdp.call("Page.reload", ignoreCache=True)
    time.sleep(4)

    bad = []
    for i, path in enumerate(routes, 1):
        cdp.errors.clear()
        # 🔴 必须用 hash 赋值触发 vue-router 的 hashchange，且每个页面给足时间：
        #    页面都是懒加载，首个访问的 chunk 还要现编译（dev 模式），1.6s 不够。
        cdp.evaluate(f"location.hash = '#{path}'")
        time.sleep(2.8)

        state = cdp.evaluate(
            """(() => {
          const main = document.querySelector('.shell__main');
          return {
            len: main ? main.innerHTML.length : 0,
            textLen: main ? main.textContent.trim().length : 0,
            fallback: !!document.querySelector('.shell__route-error'),
            editorFallback: !!document.querySelector('.markdown-editor__fallback'),
            hash: location.hash
          };
        })()"""
        )

        # 找 404 与致命错误。favicon.ico 是宿主没配图标，与页面无关，排除。
        fatal = [
            e
            for e in cdp.errors
            if "favicon" not in e.lower()
            and "Tracking Prevention" not in e
            and (
                ("Failed to load resource" in e and "404" in e)
                or "模块" in e
                or "dynamically imported" in e
                or "Cannot read properties" in e
            )
        ]

        empty = state["len"] < 40
        problem = empty or state["fallback"] or fatal
        mark = "FAIL" if problem else "ok  "
        if problem:
            bad.append((path, state, fatal[:2]))
        print(
            f"{mark} [{i:3}/{len(routes)}] {path:38} "
            f"html={state['len']:6} text={state['textLen']:5}"
            + (f"  fallback={state['fallback']}" if state["fallback"] else "")
            + (f"  edFallback={state['editorFallback']}" if state["editorFallback"] else "")
        )

    print(f"\n===== {len(routes) - len(bad)} 正常 / {len(bad)} 异常 =====")
    for path, st, errs in bad:
        print(f"\n[{path}] html={st['len']} text={st['textLen']} fallback={st['fallback']}")
        for e in errs:
            print("   ", e[:200])
    cdp.close()
    return 0 if not bad else 1


if __name__ == "__main__":
    sys.exit(main())
