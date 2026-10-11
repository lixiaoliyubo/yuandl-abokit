#!/usr/bin/env python3
"""真鼠标注入（SendInput），供截图覆盖层的端到端驱动。

用法：
    python tools/sendinput-mouse.py drag <x1> <y1> <x2> <y2>
    python tools/sendinput-mouse.py click <x> <y>
    python tools/sendinput-mouse.py dblclick <x> <y>

🔴 与 tools/press-hotkey.py 同一条铁律：MOUSEINPUT 是 INPUT union 里最大的成员，
`INPUT.cbSize` 必须按它算（x64 = 40），否则 SendInput 直接报 GetLastError=87。
🔴 坐标是**物理屏幕像素**：先 SetThreadDpiAwarenessContext(-4)（per-monitor v2），
否则系统会按"系统 DPI 虚拟化"把坐标缩放一遍，拖出来的框就对不上。
🔴 单序列一次跑完（move/down/move…/up 不能拆多次进程调用，
   中途让出会让别的窗口抢走捕获）。
"""

from __future__ import annotations

import ctypes
import sys
import time
from ctypes import wintypes

USER32 = ctypes.WinDLL("user32", use_last_error=True)

MOUSEEVENTF_MOVE = 0x0001
MOUSEEVENTF_LEFTDOWN = 0x0002
MOUSEEVENTF_LEFTUP = 0x0004
MOUSEEVENTF_ABSOLUTE = 0x8000
INPUT_MOUSE = 0

# DPI 感知：per-monitor v2（-4），使 SendInput 的坐标就是物理像素
DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = ctypes.c_void_p(-4)


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [
        ("dx", wintypes.LONG),
        ("dy", wintypes.LONG),
        ("mouseData", wintypes.DWORD),
        ("dwFlags", wintypes.DWORD),
        ("time", wintypes.DWORD),
        ("dwExtraInfo", ctypes.POINTER(wintypes.ULONG)),
    ]


class _INPUTUNION(ctypes.Union):
    _fields_ = [("mi", MOUSEINPUT), ("padding", ctypes.c_byte * 32)]


class INPUT(ctypes.Structure):
    _fields_ = [("type", wintypes.DWORD), ("union", _INPUTUNION)]


def _send(flags: int, dx: int = 0, dy: int = 0) -> None:
    item = INPUT()
    item.type = INPUT_MOUSE
    item.union.mi.dwFlags = flags
    item.union.mi.dx = dx
    item.union.mi.dy = dy
    if USER32.SendInput(1, ctypes.byref(item), ctypes.sizeof(INPUT)) != 1:
        raise OSError(f"SendInput 失败（flags={flags:#x}），GetLastError={ctypes.get_last_error()}")


def _to_absolute(x: int, y: int) -> tuple[int, int]:
    screen_w = USER32.GetSystemMetrics(0)  # SM_CXSCREEN
    screen_h = USER32.GetSystemMetrics(1)  # SM_CYSCREEN
    return (int(x * 65535 / (screen_w - 1)), int(y * 65535 / (screen_h - 1)))


def _move_to(x: int, y: int) -> None:
    ax, ay = _to_absolute(x, y)
    _send(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE, ax, ay)


def drag(x1: int, y1: int, x2: int, y2: int, steps: int = 24) -> None:
    _move_to(x1, y1)
    time.sleep(0.08)
    _send(MOUSEEVENTF_LEFTDOWN)
    time.sleep(0.08)
    for i in range(1, steps + 1):
        x = round(x1 + (x2 - x1) * i / steps)
        y = round(y1 + (y2 - y1) * i / steps)
        _move_to(x, y)
        time.sleep(0.012)
    time.sleep(0.08)
    _send(MOUSEEVENTF_LEFTUP)


def click(x: int, y: int) -> None:
    """单击，故意带 1~2px 的人手抖动 —— 真实鼠标几乎不可能零位移按下抬起。
    这是截图覆盖层「误点击清空吸附选区」缺陷的复现关键（README §6.61）。"""
    _move_to(x, y)
    time.sleep(0.08)
    _send(MOUSEEVENTF_LEFTDOWN)
    time.sleep(0.04)
    _move_to(x + 2, y + 1)
    time.sleep(0.04)
    _send(MOUSEEVENTF_LEFTUP)


def dblclick(x: int, y: int) -> None:
    _move_to(x, y)
    time.sleep(0.08)
    for _ in range(2):
        _send(MOUSEEVENTF_LEFTDOWN)
        time.sleep(0.03)
        _send(MOUSEEVENTF_LEFTUP)
        time.sleep(0.06)


def main() -> None:
    if len(sys.argv) < 2:
        raise SystemExit(__doc__)

    action = sys.argv[1]
    USER32.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)

    if action == "drag":
        x1, y1, x2, y2 = (int(v) for v in sys.argv[2:6])
        drag(x1, y1, x2, y2)
    elif action == "click":
        x, y = (int(v) for v in sys.argv[2:4])
        click(x, y)
    elif action == "dblclick":
        x, y = (int(v) for v in sys.argv[2:4])
        dblclick(x, y)
    else:
        raise SystemExit(f"未知动作：{action}")

    print(f"ok {action}")


if __name__ == "__main__":
    main()
