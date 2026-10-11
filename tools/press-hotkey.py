#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""向操作系统发送一次组合键（真键盘输入，e2e 用）
------------------------------------------------------------------------------
用途：验证**宿主侧 Win32 `RegisterHotKey` 注册的全局热键**是否真的能命中。

为什么不能只用 CDP 的 `Input.dispatchKeyEvent`：那条路把事件直接注入**渲染进程**，
系统级热键（`WM_HOTKEY`）根本不会触发 —— 用它"验证全局热键"是自证。
本脚本通过 `SendInput` 打进系统的输入队列，与用户真按键盘等价。

用法：
    python tools/press-hotkey.py "Ctrl + D"
    python tools/press-hotkey.py "Ctrl + Alt + NumPad3"

支持的主键名：A-Z、0-9、F1-F12、NumPad0-9、方向键、Tab、Enter、Space、Escape…（见 VK 表）。
组合键文本约定与 C# `HotkeyCode.ToString()` 一致（`Win + Ctrl + Alt + Shift + 主键`）。
"""

from __future__ import annotations

import ctypes
import sys
import time
from ctypes import wintypes

# ---- Win32 SendInput 结构（x64 布局） --------------------------------------
INPUT_KEYBOARD = 1
KEYEVENTF_KEYUP = 0x0002
KEYEVENTF_EXTENDEDKEY = 0x0001

ULONG_PTR = ctypes.c_ulonglong if ctypes.sizeof(ctypes.c_void_p) == 8 else ctypes.c_ulong

# 🔴 `INPUT` 的 union 必须按**最大的那个成员**（MOUSEINPUT）补齐，否则
# `cbSize` 传小了，`SendInput` 直接回 `ERROR_INVALID_PARAMETER(87)`：
#   x64：MOUSEINPUT = 4+4+4+4+4(+4 pad)+8 = 32 → INPUT 共 40 字节
#   x86：MOUSEINPUT = 4*5+4 = 24             → INPUT 共 28 字节
# KEYBDINPUT 自己只有 24(x64)/16(x86) 字节，**不能**拿它当 union 的大小。
_UNION_SIZE = 32 if ctypes.sizeof(ctypes.c_void_p) == 8 else 24


class KEYBDINPUT(ctypes.Structure):
    _fields_ = [
        ("wVk", wintypes.WORD),
        ("wScan", wintypes.WORD),
        ("dwFlags", wintypes.DWORD),
        ("time", wintypes.DWORD),
        ("dwExtraInfo", ULONG_PTR),
    ]


class _INPUTUNION(ctypes.Union):
    _fields_ = [("ki", KEYBDINPUT), ("padding", ctypes.c_byte * _UNION_SIZE)]


class INPUT(ctypes.Structure):
    _fields_ = [("type", wintypes.DWORD), ("u", _INPUTUNION)]


assert ctypes.sizeof(INPUT) == (40 if _UNION_SIZE == 32 else 28), (
    f"INPUT 结构体大小不符：{ctypes.sizeof(INPUT)}"
)


user32 = ctypes.WinDLL("user32", use_last_error=True)

VK_SHIFT = 0x10
VK_CONTROL = 0x11
VK_MENU = 0x12  # Alt
VK_LWIN = 0x5B
VK_RWIN = 0x5C

# 修饰键名 → 虚拟码（与 C# HotkeyCode 的键名字符串对应）
MODIFIERS = {
    "win": VK_LWIN,
    "windows": VK_LWIN,
    "ctrl": VK_CONTROL,
    "control": VK_CONTROL,
    "alt": VK_MENU,
    "shift": VK_SHIFT,
}

# 主键名 → 虚拟码（只覆盖本地验证需要的部分；缺什么补什么）
MAIN_KEYS: dict[str, int] = {chr(c): c for c in range(ord("A"), ord("Z") + 1)}
MAIN_KEYS.update({str(d): ord(str(d)) for d in range(10)})
MAIN_KEYS.update({f"NumPad{d}": 0x60 + d for d in range(10)})
MAIN_KEYS.update({f"F{i}": 0x6F + i for i in range(1, 13)})
MAIN_KEYS.update(
    {
        "Tab": 0x09,
        "Enter": 0x0D,
        "Return": 0x0D,
        "Escape": 0x1B,
        "Space": 0x20,
        "Left": 0x25,
        "Up": 0x26,
        "Right": 0x27,
        "Down": 0x28,
        "Insert": 0x2D,
        "Delete": 0x2E,
        "Home": 0x24,
        "End": 0x23,
        "PageUp": 0x21,
        "PageDown": 0x22,
        "OemMinus": 0xBD,
        "OemPlus": 0xBB,
        "OemComma": 0xBC,
        "OemPeriod": 0xBE,
    }
)

# 需要 KEYEVENTF_EXTENDEDKEY 的键（小键盘与方向键；漏了会被解释成主键盘区同名键）
EXTENDED = {0x25, 0x26, 0x27, 0x28, 0x21, 0x22, 0x23, 0x2D, 0x2E} | set(
    range(0x60, 0x6A)
) | {0x6F + i for i in range(1, 13)}


def send(vk: int, key_up: bool) -> None:
    """把一次按键投进系统输入队列。"""
    flags = KEYEVENTF_KEYUP if key_up else 0
    if vk in EXTENDED:
        flags |= KEYEVENTF_EXTENDEDKEY

    item = INPUT(type=INPUT_KEYBOARD, u=_INPUTUNION(ki=KEYBDINPUT(vk, 0, flags, 0, 0)))
    sent = user32.SendInput(1, ctypes.byref(item), ctypes.sizeof(INPUT))
    if sent != 1:
        raise OSError(f"SendInput 失败（vk=0x{vk:02X}），GetLastError={ctypes.get_last_error()}")


def parse(text: str) -> tuple[list[int], int]:
    """解析组合键文本 → (修饰键虚拟码列表, 主键虚拟码)。"""
    parts = [p.strip() for p in text.split("+") if p.strip()]
    if not parts:
        raise ValueError("组合键文本为空")

    modifiers: list[int] = []
    main = 0
    for part in parts:
        low = part.lower()
        if low in MODIFIERS:
            modifiers.append(MODIFIERS[low])
            continue
        if main:
            raise ValueError(f"出现了多个主键：{text}")
        if part not in MAIN_KEYS:
            raise ValueError(f"未知主键名：{part}（可补进 MAIN_KEYS）")
        main = MAIN_KEYS[part]

    if main == 0:
        raise ValueError(f"组合键缺少主键（全局热键必须有主键）：{text}")

    return modifiers, main


def press(text: str) -> None:
    modifiers, main = parse(text)

    # 修饰键 → 主键 → 抬起主键 → 抬起修饰键（顺序与真人一致；
    # 顺序错了 RegisterHotKey 匹配不上，这一点曾被误判为"热键没注册"）
    for vk in modifiers:
        send(vk, key_up=False)
    time.sleep(0.02)
    send(main, key_up=False)
    time.sleep(0.05)
    send(main, key_up=True)
    time.sleep(0.02)
    for vk in reversed(modifiers):
        send(vk, key_up=True)


def main() -> None:
    if len(sys.argv) < 2:
        sys.exit('用法：python tools/press-hotkey.py "Ctrl + D"')

    text = " ".join(sys.argv[1:])
    try:
        press(text)
    except ValueError as exc:
        sys.exit(f"[参数错误] {exc}")

    print(f"[ok] 已发送组合键：{text}")


if __name__ == "__main__":
    main()
