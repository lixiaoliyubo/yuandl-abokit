#!/usr/bin/env python3
"""枚举顶层可见窗口（按类名/标题/矩形过滤），供钉图窗 e2e 断言。

用法：
    python tools/list-windows.py                 # 列出全部可见顶层窗口
    python tools/list-windows.py 钉图            # 标题含「钉图」的窗口
    python tools/list-windows.py --pixel 100 200 # 该物理点下方的窗口（自顶向下）

为什么需要它：钉图窗 ShowInTaskbar=False（无边框悬浮窗），tasklist 看不到，
CDP 更够不着（它是 WPF 窗口不是 WebView2 页面）。只能走 Win32 枚举。

🔴 GetWindowRect 返回的是**物理像素**；本脚本先 SetThreadDpiAwarenessContext(-4)
   （per-monitor v2），否则拿到的是被系统 DPI 虚拟化过的坐标。
"""

from __future__ import annotations

import ctypes
import sys
from ctypes import wintypes

USER32 = ctypes.WinDLL("user32", use_last_error=True)

DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = ctypes.c_void_p(-4)

WNDENUMPROC = ctypes.WINFUNCTYPE(
    wintypes.BOOL, wintypes.HWND, wintypes.LPARAM
)


class RECT(ctypes.Structure):
    _fields_ = [
        ("left", wintypes.LONG),
        ("top", wintypes.LONG),
        ("right", wintypes.LONG),
        ("bottom", wintypes.LONG),
    ]


def window_text(hwnd: int) -> str:
    length = USER32.GetWindowTextLengthW(hwnd)
    if length <= 0:
        return ""
    buf = ctypes.create_unicode_buffer(length + 1)
    USER32.GetWindowTextW(hwnd, buf, length + 1)
    return buf.value


def class_name(hwnd: int) -> str:
    buf = ctypes.create_unicode_buffer(256)
    USER32.GetClassNameW(hwnd, buf, 256)
    return buf.value


def collect(predicate_title: str | None) -> list[tuple[int, str, str, RECT]]:
    rows: list[tuple[int, str, str, RECT]] = []

    def callback(hwnd, _):
        if not USER32.IsWindowVisible(hwnd):
            return True
        title = window_text(hwnd)
        cls = class_name(hwnd)
        if predicate_title is not None and predicate_title not in title:
            return True
        rect = RECT()
        if USER32.GetWindowRect(hwnd, ctypes.byref(rect)):
            rows.append((hwnd, cls, title, rect))
        return True

    USER32.EnumWindows(WNDENUMPROC(callback), 0)
    return rows


def main() -> int:
    try:
        USER32.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)
    except Exception:
        pass

    args = sys.argv[1:]

    if args and args[0] == "--pixel":
        x, y = int(args[1]), int(args[2])
        pt = wintypes.POINT(x, y)
        hwnd = USER32.WindowFromPoint(pt)
        if not hwnd:
            print("(该点下没有窗口)")
            return 1
        root = USER32.GetAncestor(hwnd, 2)  # GA_ROOT
        target = root or hwnd
        rect = RECT()
        USER32.GetWindowRect(target, ctypes.byref(rect))
        print(f"hwnd={target} class={class_name(target)} title={window_text(target)}")
        print(f"rect=({rect.left},{rect.top})-({rect.right},{rect.bottom}) "
              f"size={rect.right - rect.left}x{rect.bottom - rect.top}")
        return 0

    keyword = args[0] if args else None
    rows = collect(keyword)
    print(f"可见顶层窗口 {len(rows)} 个" + (f"（标题含「{keyword}」）" if keyword else ""))
    for hwnd, cls, title, rect in rows:
        print(f"  hwnd={hwnd} [{cls}] \"{title}\" "
              f"({rect.left},{rect.top})-({rect.right},{rect.bottom}) "
              f"size={rect.right - rect.left}x{rect.bottom - rect.top}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
