#!/usr/bin/env python3
"""核查 Segoe MDL2 Assets 字形码位是否存在（避免导航出现豆腐块）。

用法：
    python tools/check-glyphs.py                # 默认核查 NavItem.cs 里已用到的全部码位
    python tools/check-glyphs.py E943 E774      # 核查指定码位（十六进制，可带 0x 前缀）
    python tools/check-glyphs.py --scan E900-EA00   # 扫一段区间，列出存在的码位

为什么要有这个脚本：
    原生侧边导航的图标是 Segoe MDL2 Assets 的私有区字形（``\\uE7xx`` 一带）。
    私有区的码位**没有**统一语义表，给错码位不会报错、只会显示成方框（豆腐块）。
    此前几个导航项是靠人工记录"已核过 cmap"来保证的，不可复现。
    这里直接把字体里的 cmap 读出来做权威判定。

实现说明：
    不依赖 fontTools（本机没装）。只解析 cmap 表的 format 4 / format 12 两种子表
    —— 系统字体的 BMP 映射都用这两种，足够。两者都是 big-endian。
"""

from __future__ import annotations

import re
import struct
import sys
from pathlib import Path

FONT_CANDIDATES = [
    Path("C:/Windows/Fonts/segmdl2.ttf"),
    Path("C:/Windows/Fonts/SegoeIcons.ttf"),
]


def find_font() -> Path:
    for path in FONT_CANDIDATES:
        if path.is_file():
            return path
    raise SystemExit("找不到 Segoe MDL2 Assets 字体（segmdl2.ttf）")


def read_table_directory(data: bytes) -> dict[str, tuple[int, int]]:
    """读 sfnt 表目录 → {表名: (偏移, 长度)}"""
    (num_tables,) = struct.unpack_from(">H", data, 4)
    tables: dict[str, tuple[int, int]] = {}
    for index in range(num_tables):
        base = 12 + index * 16
        tag = data[base : base + 4].decode("latin-1")
        offset, length = struct.unpack_from(">II", data, base + 8)
        tables[tag] = (offset, length)
    return tables


def parse_format4(data: bytes, offset: int) -> set[int]:
    """cmap format 4（BMP 分段映射）"""
    (length,) = struct.unpack_from(">H", data, offset + 2)
    (seg_count_x2,) = struct.unpack_from(">H", data, offset + 6)

    end_base = offset + 14
    start_base = end_base + seg_count_x2 + 2
    delta_base = start_base + seg_count_x2
    range_base = delta_base + seg_count_x2
    glyph_base = offset + length

    codepoints: set[int] = set()
    for segment in range(seg_count_x2 // 2):
        end = struct.unpack_from(">H", data, end_base + segment * 2)[0]
        start = struct.unpack_from(">H", data, start_base + segment * 2)[0]
        delta = struct.unpack_from(">h", data, delta_base + segment * 2)[0]
        range_offset = struct.unpack_from(">H", data, range_base + segment * 2)[0]
        if start > end:
            continue

        for code in range(start, end + 1):
            if code == 0xFFFF:
                continue
            if range_offset == 0:
                codepoints.add(code)
                continue
            # 段的 glyphIdArray 用不完（这里只需要"是否存在字形"，非 0 即可）
            addr = range_base + segment * 2 + range_offset + (code - start) * 2
            if addr + 2 > glyph_base:
                continue
            (glyph,) = struct.unpack_from(">H", data, addr)
            if glyph != 0 or delta != 0:
                codepoints.add(code)
    return codepoints


def parse_format12(data: bytes, offset: int) -> set[int]:
    """cmap format 12（分组变长映射）"""
    (num_groups,) = struct.unpack_from(">I", data, offset + 12)
    codepoints: set[int] = set()
    for index in range(num_groups):
        base = offset + 16 + index * 12
        start, end, start_glyph = struct.unpack_from(">III", data, base)
        # 组内 glyph 连续；start_glyph 非 0 即代表这一整段有字形
        if start_glyph == 0:
            continue
        codepoints.update(range(start, min(end, start + 0x10000) + 1))
    return codepoints


def load_codepoints(font: Path) -> set[int]:
    data = font.read_bytes()
    tables = read_table_directory(data)
    if "cmap" not in tables:
        raise SystemExit("字体里没有 cmap 表")

    cmap_offset = tables["cmap"][0]
    (num_subtables,) = struct.unpack_from(">H", data, cmap_offset + 2)

    codepoints: set[int] = set()
    for index in range(num_subtables):
        base = cmap_offset + 4 + index * 8
        platform, encoding, sub_offset = struct.unpack_from(">HHI", data, base)
        # 只要 Unicode 平台（0）或 Windows BMP（3/1）与全 Unicode（3/10）
        if platform not in (0, 3):
            continue
        if platform == 3 and encoding not in (1, 10):
            continue

        absolute = cmap_offset + sub_offset
        (fmt,) = struct.unpack_from(">H", data, absolute)
        if fmt == 4:
            codepoints |= parse_format4(data, absolute)
        elif fmt == 12:
            codepoints |= parse_format12(data, absolute)
    return codepoints


def parse_nav_codepoints(nav_file: Path) -> list[str]:
    """从 NavItem.cs 里抓出 ``"\\uE7F8"`` 形式的码位字面量"""
    if not nav_file.is_file():
        return []
    text = nav_file.read_text(encoding="utf-8", errors="replace")
    return sorted(set(re.findall(r'"\\u([0-9A-Fa-f]{4})"', text)))


def parse_arg(raw: str) -> int:
    return int(raw.replace("0x", "").replace("\\u", ""), 16)


def main() -> int:
    args = sys.argv[1:]
    font = find_font()
    available = load_codepoints(font)

    print(f"字体：{font}")
    print(f"可用码位：{len(available)} 个\n")

    if args and args[0] == "--scan":
        if len(args) < 2 or "-" not in args[1]:
            raise SystemExit("用法：--scan E900-EA00")
        low, high = (parse_arg(part) for part in args[1].split("-", 1))
        present = sorted(code for code in available if low <= code <= high)
        for code in present:
            print(f"U+{code:04X}")
        print(f"\n区间 U+{low:04X}~U+{high:04X} 内共 {len(present)} 个码位")
        return 0

    if args:
        wanted = [parse_arg(item) for item in args]
        source = "命令行"
    else:
        nav = Path(__file__).resolve().parent.parent / "Yuandl.DevTools" / "Models" / "NavItem.cs"
        wanted = [parse_arg(item) for item in parse_nav_codepoints(nav)]
        source = f"NavItem.cs（{nav.name}）"
        if not wanted:
            raise SystemExit("NavItem.cs 里没抓到码位，请用命令行显式传入")

    print(f"来源：{source}")
    missing: list[int] = []
    for code in sorted(set(wanted)):
        ok = code in available
        if not ok:
            missing.append(code)
        print(f"  U+{code:04X}  {'OK' if ok else '缺失（会显示成豆腐块）'}")

    print(f"\n合计 {len(set(wanted))} 个，缺失 {len(missing)} 个")
    return 1 if missing else 0


if __name__ == "__main__":
    raise SystemExit(main())
