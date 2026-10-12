#!/usr/bin/env python3
"""量宿主窗体的「圆角 + 系统投影」—— 截图 + 像素读数。

为什么需要它：这两样都是 **DWM 在窗口之外/边缘画的**，既不在 WPF 可视化树里、
也不在 WebView2 页面里 —— CDP 截图只看得到页面，`tasklist`/`list-windows.py`
只知道矩形，都判不了"有没有投影""角是不是圆的"。只能抓真实屏幕像素来读。

用法：
    python tools/probe-window-effects.py [标题关键字] [--out 路径.png]

输出：
    ① 窗体矩形与窗口样式（GWL_STYLE 里 WS_CAPTION / WS_THICKFRAME 的有无）
    ② 四角对角线扫描 —— 圆角时起点若干像素应为桌面/投影色，而非窗体内容色
    ③ 四边向外 24px 的亮度剖面 —— 有投影时应在窗体边缘外形成"暗 → 渐亮"的梯度

🔴 全程按物理像素算：先 SetProcessDpiAwareness(2)，否则 GetWindowRect 与
   ImageGrab 都会落在被系统虚拟化过的坐标上，两边对不齐。
"""

from __future__ import annotations

import ctypes
import sys
from ctypes import wintypes

USER32 = ctypes.WinDLL("user32", use_last_error=True)

GA_ROOT = 2
GWL_STYLE = -16
WS_CAPTION = 0x00C00000
WS_THICKFRAME = 0x00040000

WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)


class RECT(ctypes.Structure):
    _fields_ = [
        ("left", wintypes.LONG),
        ("top", wintypes.LONG),
        ("right", wintypes.LONG),
        ("bottom", wintypes.LONG),
    ]


def enable_dpi_awareness() -> None:
    """必须在取任何坐标之前调用（进程级，只能设一次）。"""
    try:
        ctypes.WinDLL("shcore").SetProcessDpiAwareness(2)  # PER_MONITOR_DPI_AWARE
    except Exception:
        try:
            USER32.SetProcessDPIAware()
        except Exception:
            pass


def window_text(hwnd: int) -> str:
    length = USER32.GetWindowTextLengthW(hwnd)
    if length <= 0:
        return ""
    buf = ctypes.create_unicode_buffer(length + 1)
    USER32.GetWindowTextW(hwnd, buf, length + 1)
    return buf.value


def find_window(keyword: str) -> int:
    found: list[int] = []

    def callback(hwnd, _):
        if USER32.IsWindowVisible(hwnd) and keyword in window_text(hwnd):
            found.append(hwnd)
            return False
        return True

    USER32.EnumWindows(WNDENUMPROC(callback), 0)
    return found[0] if found else 0


def style_bits(hwnd: int) -> str:
    style = USER32.GetWindowLongW(hwnd, GWL_STYLE)
    names = []
    if style & WS_CAPTION == WS_CAPTION:
        names.append("WS_CAPTION")
    if style & WS_THICKFRAME:
        names.append("WS_THICKFRAME")
    return f"0x{style & 0xFFFFFFFF:08X} [{'|'.join(names) or '-'}]"


def luminance(px: tuple[int, int, int]) -> float:
    return 0.2126 * px[0] + 0.7152 * px[1] + 0.0722 * px[2]


def hexs(px: tuple[int, int, int]) -> str:
    return f"#{px[0]:02X}{px[1]:02X}{px[2]:02X}"


def main() -> int:
    enable_dpi_awareness()

    args = sys.argv[1:]
    out_path = "bin/probe-window-effects.png"
    if "--out" in args:
        i = args.index("--out")
        out_path = args[i + 1]
        del args[i : i + 2]
    keyword = args[0] if args else "Yuandl"

    hwnd = find_window(keyword)
    if not hwnd:
        print(f"[失败] 找不到标题含「{keyword}」的可见顶层窗口 —— 宿主没在跑？")
        return 1

    rect = RECT()
    USER32.GetWindowRect(hwnd, ctypes.byref(rect))
    left, top, right, bottom = rect.left, rect.top, rect.right, rect.bottom
    width, height = right - left, bottom - top

    print(f"窗口: hwnd={hwnd} 标题=「{window_text(hwnd)}」")
    print(f"  style = {style_bits(hwnd)}")
    print(f"  rect  = ({left},{top})-({right},{bottom})  {width}x{height} 物理像素")

    from PIL import ImageGrab

    vx = USER32.GetSystemMetrics(76)  # SM_XVIRTUALSCREEN
    vy = USER32.GetSystemMetrics(77)  # SM_YVIRTUALSCREEN
    shot = ImageGrab.grab(all_screens=True).convert("RGB")
    print(f"  虚拟屏原点 = ({vx},{vy})  抓屏尺寸 = {shot.width}x{shot.height}")

    # 🔴 最大化时窗口四周会比屏幕各多出约 7px（WS_THICKFRAME 的边框被顶出屏幕外），
    #    按 GetWindowRect 取样会落到负坐标/屏幕外 —— PIL 的 getpixel 对负下标是
    #    **绕回**取色（不是报错），会拿到完全无关的颜色污染读数。必须显式剔除。
    def in_screen(x: int, y: int) -> bool:
        return 0 <= x - vx < shot.width and 0 <= y - vy < shot.height

    def px(x: int, y: int) -> tuple[int, int, int]:
        return shot.getpixel((x - vx, y - vy))

    # ---------------------------------------------------------------
    # ① 窗体内容参考色（取标题栏内部，避开字形与按钮）
    # ---------------------------------------------------------------
    content = px(left + 40, max(top, vy) + 6)
    print(f"\n[内容参考色] ({left + 40},{max(top, vy) + 6}) = {hexs(content)} 亮度 {luminance(content):.1f}")

    # ---------------------------------------------------------------
    # ② 四角对角线扫描：圆角时前若干像素不是内容色
    # ---------------------------------------------------------------
    corners = {
        "左上": (lambda i: (left + i, top + i), 1),
        "右上": (lambda i: (right - 1 - i, top + i), -1),
        "左下": (lambda i: (left + i, bottom - 1 - i), 1),
        "右下": (lambda i: (right - 1 - i, bottom - 1 - i), -1),
    }

    print("\n[角对角线扫描] 从角点向内每 1px 取色（首列是偏移；'出屏'=该点在屏幕外）")
    for name, (point, _sign) in corners.items():
        row = []
        for i in range(0, 12):
            x, y = point(i)
            row.append(f"{i}:{hexs(px(x, y)) if in_screen(x, y) else '出屏'}")
        print(f"  {name}: " + " ".join(row))

    # ---------------------------------------------------------------
    # ③ 四边向外亮度剖面：有投影 → 边缘外形成"暗 → 渐亮"
    # ---------------------------------------------------------------
    print("\n[投影剖面] 向外每 2px 的亮度（k=距离；ref=k60 作远处基准）")
    mid_y = top + height // 2
    mid_x = left + width // 2

    samples = {
        "上边": [(mid_x, top - k) for k in range(1, 25)],
        "下边": [(mid_x, bottom + k) for k in range(1, 25)],
        "左边": [(left - k, mid_y) for k in range(1, 25)],
        "右边": [(right + k, mid_y) for k in range(1, 25)],
    }
    reference = {
        "上边": (mid_x, top - 80),
        "下边": (mid_x, bottom + 80),
        "左边": (left - 80, mid_y),
        "右边": (right + 80, mid_y),
    }

    for name, points in samples.items():
        prof = []
        for k, (x, y) in enumerate(points, start=1):
            if k % 2 == 1:
                prof.append(f"{k}:{luminance(px(x, y)):.0f}" if in_screen(x, y) else f"{k}:出屏")
        far_x, far_y = reference[name]
        if in_screen(far_x, far_y):
            far = px(far_x, far_y)
            far_text = f"远处80px={luminance(far):.0f} {hexs(far)}"
        else:
            far_text = "远处80px=出屏"
        print(f"  {name}: " + " ".join(prof) + f"   | {far_text}")

    # ---------------------------------------------------------------
    # ④ 落盘一张带余量的裁剪图（肉眼复核）
    # ---------------------------------------------------------------
    margin = 48
    crop_box = (
        max(left - margin - vx, 0),
        max(top - margin - vy, 0),
        min(right + margin - vx, shot.width),
        min(bottom + margin - vy, shot.height),
    )
    crop = shot.crop(crop_box)
    crop.save(out_path)
    print(f"\n[截图] {out_path}  (窗口外各留 {margin}px 余量，便于看投影)")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
