"""抓取页面所有网络请求，找出 404 的具体 URL。"""
import sys
import time

sys.path.insert(0, r"E:\Yuandl.ToolsApp.Vue\Yuandl.Web\tools")
from cdp_check import Cdp  # noqa: E402


def main():
    cdp = Cdp()
    cdp.call("Runtime.enable")
    cdp.call("Log.enable")
    cdp.call("Page.enable")
    cdp.call("Network.enable")

    cdp.call("Page.navigate", url="http://localhost:8868/#/dataformat/markdown")
    time.sleep(7)

    # 收集 Network 事件
    cdp.ws.settimeout(0.3)
    failed = []
    all_reqs = []
    end = time.time() + 3
    while time.time() < end:
        try:
            msg = __import__("json").loads(cdp.ws.recv())
        except Exception:
            continue
        if msg.get("method") == "Network.responseReceived":
            r = msg["params"]["response"]
            all_reqs.append((r["status"], r["url"]))
            if r["status"] >= 400:
                failed.append((r["status"], r["url"]))
        elif msg.get("method") == "Network.loadingFailed":
            failed.append(("FAILED", msg["params"].get("errorText", "") + " " + msg["params"].get("requestId", "")))

    print("== 4xx/5xx ==")
    for s, u in failed:
        print(f"  {s} {u}")
    print("\n== vditor 相关请求 ==")
    for s, u in all_reqs:
        if "vditor" in u.lower():
            print(f"  {s} {u}")
    print("\n== 页面内 script 标签 ==")
    print(
        cdp.evaluate(
            """JSON.stringify(Array.from(document.querySelectorAll('script[src]'))
                 .map(s => s.src).filter(s => s.includes('vditor') || s.includes('unpkg')))"""
        )
    )
    print("\n== VditorI18n 是否就绪 ==", cdp.evaluate("!!window.VditorI18n"))
    print("== hljs 是否就绪 ==", cdp.evaluate("!!window.hljs"))
    print("== Vditor 是否就绪 ==", cdp.evaluate("!!window.Vditor"))
    print("\n== 控制台 ==")
    for e in cdp.errors:
        print("  ", e)
    cdp.close()


if __name__ == "__main__":
    main()
