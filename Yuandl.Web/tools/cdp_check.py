"""通过 CDP 驱动 WebView2 做前端端到端自查。

用法：
    python cdp_check.py <route-fragment> [<route-fragment> ...]

对每个路由：导航 → 等渲染 → 收集控制台错误 → 检查关键 DOM 是否出现。
"""
import json
import sys
import time

import requests
import websocket

CDP_LIST = "http://127.0.0.1:9222/json/list"


class Cdp:
    def __init__(self):
        pages = requests.get(CDP_LIST, timeout=10).json()
        # 🔴 只认真正的应用页：F11 打开 DevTools 后，调试器本身也是一个
        #    type=page 的目标（devtools://devtools/bundled/...），排在应用页前面。
        #    直接取第一个 page 会把整个脚本接到 DevTools 上 —— 于是所有断言
        #    都在读 DevTools 的界面，全部显示"页面空白"（实机踩过这个坑，
        #    白白排查了半天）。这里按 URL 前缀严格过滤。
        candidates = [
            p
            for p in pages
            if p["type"] == "page"
            and p["url"].startswith("http://localhost:8868")
        ]
        if not candidates:
            raise RuntimeError(
                "没有找到应用页面目标；请确认宿主已启动且 dev server 在 8868。"
                " 当前目标：" + ", ".join(f"{p['type']}:{p['url'][:40]}" for p in pages)
            )
        page = candidates[0]
        self.ws = websocket.create_connection(page["webSocketDebuggerUrl"], timeout=30)
        self.seq = 0
        self.errors = []
        self.console = []

    def call(self, method, **params):
        self.seq += 1
        self.ws.send(json.dumps({"id": self.seq, "method": method, "params": params}))
        while True:
            msg = json.loads(self.ws.recv())
            if msg.get("id") == self.seq:
                if "error" in msg:
                    raise RuntimeError(msg["error"])
                return msg.get("result", {})
            self._record(msg)

    def drain(self, seconds=1.0):
        """读取一段时间内的事件（收集控制台/异常）。"""
        end = time.time() + seconds
        self.ws.settimeout(0.2)
        while time.time() < end:
            try:
                self._record(json.loads(self.ws.recv()))
            except Exception:
                pass
        self.ws.settimeout(30)

    def _record(self, msg):
        method = msg.get("method")
        params = msg.get("params", {})
        if method == "Runtime.consoleAPICalled":
            level = params.get("type")
            text = " ".join(
                str(a.get("value", a.get("description", ""))) for a in params.get("args", [])
            )
            if level in ("error", "warning"):
                self.errors.append(f"[console.{level}] {text[:300]}")
        elif method == "Runtime.exceptionThrown":
            detail = params.get("exceptionDetails", {})
            exc = detail.get("exception", {}) or {}
            desc = exc.get("description") or detail.get("text") or "(no message)"
            # 普通对象型异常的 description 只是 "Object"，看不出源头 ——
            # 拼上栈顶三帧，直接指到出错文件与行号。
            frames = (detail.get("stackTrace") or {}).get("callFrames", [])[:3]
            where = " <- ".join(
                "%s:%s:%s" % (f.get("url", "?").rsplit("/", 1)[-1], f.get("lineNumber"), f.get("columnNumber"))
                for f in frames
            )
            # 🔴 about:blank + 无调用栈 = 子框架（iframe）里的注入脚本。
            #    WebView2 对每个新文档执行 AddScriptToExecuteOnDocumentCreated 注册的
            #    脚本；Vditor 的导出 iframe 在宿主对象卸载后 resolve，就会留下这种
            #    无栈 Object 拒绝。带上标记，测试侧才能与真实缺陷区分开。
            src = detail.get("url") or ""
            if not frames and ("about:blank" in src or not src):
                where = "about:blank(iframe, no-stack)"
            self.errors.append(f"[exception] {str(desc)[:400]}" + (f" @ {where}" if where else ""))
        elif method == "Log.entryAdded":
            entry = params.get("entry", {})
            if entry.get("level") in ("error", "warning"):
                url = entry.get("url") or ""
                self.errors.append(
                    f"[log.{entry.get('level')}] {entry.get('text', '')[:300]} {url}".strip()
                )

    def evaluate(self, expression, await_promise=False):
        result = self.call(
            "Runtime.evaluate",
            expression=expression,
            returnByValue=True,
            awaitPromise=await_promise,
        )
        return result.get("result", {}).get("value")

    def goto(self, url, wait=3.0):
        self.call("Page.navigate", url=url)
        time.sleep(wait)
        self.drain(0.5)

    def close(self):
        self.ws.close()
