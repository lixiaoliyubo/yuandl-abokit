#!/usr/bin/env python3
"""启动白闪探针：按 PID 跟踪宿主窗口，高频采样「窗口内若干采样点」的颜色，
输出一帧一帧的颜色时间线，用于判定白闪到底来自哪一层
（窗口自身 / 原生骨架屏 / WebView2 的 DefaultBackgroundColor / 页面首帧）。

用法：
    python tools/probe-startup-flash.py [采样毫秒] [总时长毫秒] [exe路径]
默认：35ms × 5000ms，exe = Yuandl.DevTools/bin/x64/Debug/net8.0-windows/Yuandl.DevTools.exe

为什么必须实测：宿主已经做了"原生骨架屏 + NavigationCompleted 后对调"，
静态读代码看不出白闪究竟发生在
  (a) 窗口出现到骨架屏首帧之间，
  (b) 骨架屏 → WebView 对调那一帧，
  (c) 页面 CSS 到达前的 WebView2 底色，
哪一段。只有帧级颜色序列能区分。

采样点（相对客户区比例）：
  0.02,0.03 = 左上（标题栏/侧栏顶）
  0.06,0.50 = 左侧栏中部
  0.50,0.50 = 内容区正中
  0.90,0.90 = 右下（内容区底部）
"""

from __future__ import annotations

import ctypes
import subprocess
import sys
import time
from ctypes import wintypes

from PIL import ImageGrab

USER32 = ctypes.WinDLL("user32", use_last_error=True)

DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = ctypes.c_void_p(-4)
WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)


class RECT(ctypes.Structure):
    _fields_ = [
        ("left", wintypes.LONG),
        ("top", wintypes.LONG),
        ("right", wintypes.LONG),
        ("bottom", wintypes.LONG),
    ]


USER32.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)

DPI = 96.0 * USER32.GetDpiForSystem() / 96.0
SETTINGS = ctypes.windll.user32


def find_window_for_pid(pid: int) -> int | None:
    found: list[int] = []

    def cb(hwnd, _lparam):
        wpid = wintypes.DWORD()
        USER32.GetWindowThreadProcessId(hwnd, ctypes.byref(wpid))
        if wpid.value == pid and USER32.IsWindowVisible(hwnd):
            r = RECT()
            USER32.GetWindowRect(hwnd, ctypes.byref(r))
            # 排除托盘/隐藏的小窗，取有实际尺寸的那个
            if r.right - r.left > 200 and r.bottom - r.top > 150:
                found.append(hwnd)
                return False
        return True

    USER32.EnumWindows(WNDENUMPROC(cb), 0)
    return found[0] if found else None


def rect_of(hwnd: int) -> tuple[int, int, int, int]:
    r = RECT()
    USER32.GetWindowRect(hwnd, ctypes.byref(r))
    return (r.left, r.top, r.right, r.bottom)


def main() -> int:
    step_ms = int(sys.argv[1]) if len(sys.argv) > 1 else 35
    total_ms = int(sys.argv[2]) if len(sys.argv) > 2 else 5000
    exe = sys.argv[3] if len(sys.argv) > 3 else (
        r"Yuandl.DevTools\bin\x64\Debug\net8.0-windows\Yuandl.DevTools.exe"
    )

    t0 = time.perf_counter()
    proc = subprocess.Popen([exe])
    print(f"已启动 pid={proc.pid}，采样 {step_ms}ms × {total_ms}ms")

    hwnd = None
    while (time.perf_counter() - t0) * 1000 < total_ms:
        hwnd = find_window_for_pid(proc.pid)
        if hwnd:
            break
        time.sleep(0.005)

    if not hwnd:
        print("未在时限内等到可见窗口")
        proc.kill()
        return 1

    appear_ms = (time.perf_counter() - t0) * 1000
    print(f"窗口出现 @ {appear_ms:.0f}ms  hwnd=0x{hwnd:X}")

    # 🔴 必须把自己这个实例置顶：ImageGrab 抓的是"屏幕该矩形上的像素"，
    #    若被测窗口在别的窗口后面，采到的是别人的颜色（假数据）。
    USER32.SetForegroundWindow(hwnd)
    USER32.BringWindowToTop(hwnd)
    time.sleep(0.05)

    # 采样点（相对客户区比例）
    points = [(0.02, 0.03), (0.06, 0.50), (0.50, 0.50), (0.90, 0.90)]
    labels = ["左上", "侧栏", "正中", "右下"]

    timeline: list[tuple[float, list[tuple[int, int, int]], tuple[int, int, int, int], str]] = []
    saved = 0
    prev_key: tuple | None = None
    while (time.perf_counter() - t0) * 1000 < total_ms:
        box = rect_of(hwnd)
        shot = ImageGrab.grab(bbox=box, all_screens=True)
        w, h = shot.size
        colors = [shot.getpixel((int(w * px), int(h * py)))[:3] for px, py in points]
        t = (time.perf_counter() - t0) * 1000

        # 🔴 变化帧必须**当场**存：等采样循环结束后再回存会存到"最终状态"的那一帧（假数据）
        path = ""
        key = tuple(colors)
        if key != prev_key:
            path = f"bin/flash-{saved:02d}-{int(t)}ms.png"
            try:
                shot.save(path)
                saved += 1
            except Exception as exc:  # noqa: BLE001
                print(f"（存帧失败：{exc}）")
                path = ""
            prev_key = key

        timeline.append((t, colors, box, path))
        time.sleep(step_ms / 1000)

    print(f"\n{'t(ms)':>7}  " + "  ".join(f"{lb:>10}" for lb in labels) + "   变化帧")
    for t, colors, _box, path in timeline:
        if path:
            marks = "  ".join(f"#{c[0]:02X}{c[1]:02X}{c[2]:02X}" for c in colors)
            print(f"{t:7.0f}  {marks}   {path}")
    print(f"\n（已存 {saved} 张变化帧到 bin/flash-*.png）")

    # 统计"偏白"帧（三点以上接近纯白）
    whites = [
        t for t, colors, _box, _path in timeline
        if sum(1 for c in colors if min(c) > 235) >= 3
    ]
    if whites:
        print(f"\n⚠️  疑似白底帧 {len(whites)} 帧：{whites[0]:.0f}ms → {whites[-1]:.0f}ms")
    else:
        print("\n未见明显白底帧")

    proc.kill()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
