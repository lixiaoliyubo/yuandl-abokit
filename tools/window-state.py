#!/usr/bin/env python3
"""读取某个顶层窗口的扩展样式（含 WS_EX_TOPMOST）与矩形，供钉图窗 e2e 断言。

用法：
    python tools/window-state.py 钉图

为什么需要它：钉图窗的「置顶/取消置顶」按钮只改 `Window.Topmost`，
外部唯一的客观判据就是 `GWL_EXSTYLE & WS_EX_TOPMOST`（0x00000008）。
"""

from __future__ import annotations

import ctypes
import sys
from ctypes import wintypes

USER32 = ctypes.WinDLL("user32", use_last_error=True)

GWL_EXSTYLE = -20
WS_EX_TOPMOST = 0x00000008
WS_EX_TOOLWINDOW = 0x00000080

DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = ctypes.c_void_p(-4)


class RECT(ctypes.Structure):
    _fields_ = [
        ("left", wintypes.LONG),
        ("top", wintypes.LONG),
        ("right", wintypes.LONG),
        ("bottom", wintypes.LONG),
    ]


WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)


def window_text(hwnd: int) -> str:
    length = USER32.GetWindowTextLengthW(hwnd)
    buf = ctypes.create_unicode_buffer(length + 2)
    USER32.GetWindowTextW(hwnd, buf, length + 2)
    return buf.value


def find(keyword: str) -> int:
    found = 0

    def callback(hwnd, _):
        nonlocal found
        if USER32.IsWindowVisible(hwnd) and keyword in window_text(hwnd):
            found = hwnd
            return False
        return True

    USER32.EnumWindows(WNDENUMPROC(callback), 0)
    return found


def main() -> int:
    try:
        USER32.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)
    except Exception:
        pass

    keyword = sys.argv[1] if len(sys.argv) > 1 else "钉图"
    hwnd = find(keyword)
    if not hwnd:
        print(f"未找到标题含「{keyword}」的可见窗口")
        return 1

    # 🔴 GetWindowLongPtrW 才是 64 位正确入口（GetWindowLongW 在 x64 上会截断）
    get_style = getattr(USER32, "GetWindowLongPtrW", USER32.GetWindowLongW)
    get_style.restype = ctypes.c_ssize_t
    ex = get_style(hwnd, GWL_EXSTYLE)

    rect = RECT()
    USER32.GetWindowRect(hwnd, ctypes.byref(rect))

    print(f"hwnd={hwnd}")
    print(f"title={window_text(hwnd)}")
    print(f"rect=({rect.left},{rect.top})-({rect.right},{rect.bottom}) "
          f"size={rect.right - rect.left}x{rect.bottom - rect.top}")
    print(f"topmost={'true' if ex & WS_EX_TOPMOST else 'false'}")
    print(f"toolwindow={'true' if ex & WS_EX_TOOLWINDOW else 'false'}")
    print(f"exstyle=0x{ex & 0xFFFFFFFF:08X}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
