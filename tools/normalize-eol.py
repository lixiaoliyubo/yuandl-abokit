#!/usr/bin/env python3
"""把源码文件的换行与 BOM 归位到本工程约定。

为什么需要它：编辑器/AI 工具保存时经常把文件统一成 LF，而本工程对
`.xaml` / `.csproj` / `.sln` 要求 **BOM + CRLF**（否则 VS/MSBuild 的中文注释
在某些工具链下会乱码、diff 噪音巨大）。`.cs` 则统一 **无 BOM + LF**。

约定（2026-10-10 全量扫描得出）：
  · .cs                                  -> LF, 无 BOM
  · .xaml / .csproj / .sln              -> CRLF + BOM
  · MainWindow.xaml.cs / App.xaml.cs    -> CRLF + BOM（WPF 模板生成的例外）

用法：
  python tools/normalize-eol.py              # 全工程
  python tools/normalize-eol.py <路径> ...   # 指定文件/目录（目录递归）
  python tools/normalize-eol.py --check      # 只报告不修改
"""

from __future__ import annotations

import os
import sys

BOM = b"\xef\xbb\xbf"

# WPF 模板生成的例外：虽然后缀是 .cs，但与本工程手写文件的约定不同
CS_EXCEPTIONS = {
    os.path.join("Yuandl.DevTools", "MainWindow.xaml.cs"),
    os.path.join("Yuandl.DevTools", "App.xaml.cs"),
}

TARGET_SUFFIXES = (".cs", ".xaml", ".csproj", ".sln")

SKIP_DIRS = {"obj", "bin", ".vs", "node_modules", "dist", ".git", ".workbuddy"}


def want(path: str) -> tuple[bool, bool]:
    """返回 (需要 BOM, 需要 CRLF)。"""
    name = os.path.basename(path)
    rel = path.replace("\\", "/")
    is_cs = name.endswith(".cs")

    for exc in CS_EXCEPTIONS:
        if rel.endswith(exc.replace("\\", "/")):
            return True, True

    if is_cs:
        return False, False

    # tools/ 下的预言机工程是开发期脚本，保持 LF（不随主工程规范）
    if "/tools/" in rel:
        return False, False

    if name.endswith((".xaml", ".csproj", ".sln")):
        return True, True

    return False, False


def normalize(path: str, check: bool) -> bool:
    """就地修正；返回是否发生了变化。"""
    with open(path, "rb") as handle:
        raw = handle.read()

    body = raw[3:] if raw.startswith(BOM) else raw
    has_bom = raw.startswith(BOM)

    # 先统一成 LF，再按需转 CRLF（避免出现 CRCRLF）
    body = body.replace(b"\r\n", b"\n").replace(b"\r", b"\n")

    need_bom, need_crlf = want(path)
    out = body.replace(b"\n", b"\r\n") if need_crlf else body
    if need_bom:
        out = BOM + out

    if out == raw:
        return False

    if not check:
        with open(path, "wb") as handle:
            handle.write(out)

    return True


def iter_files(targets: list[str]):
    for target in targets:
        if os.path.isfile(target):
            yield target
            continue

        for root, dirs, files in os.walk(target):
            dirs[:] = [d for d in dirs if d not in SKIP_DIRS]
            for name in files:
                if name.endswith(TARGET_SUFFIXES):
                    yield os.path.join(root, name)


def main() -> int:
    args = sys.argv[1:]
    check = "--check" in args
    args = [a for a in args if a != "--check"]

    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    targets = args or [root]

    changed = []
    for path in iter_files(targets):
        if not path.endswith(TARGET_SUFFIXES):
            continue
        try:
            if normalize(path, check):
                changed.append(os.path.relpath(path, root))
        except OSError as exc:  # pragma: no cover
            print(f"!! {path}: {exc}", file=sys.stderr)

    verb = "需要修正" if check else "已修正"
    print(f"{verb} {len(changed)} 个文件")
    for path in changed:
        print(f"  {path}")

    return 1 if (check and changed) else 0


if __name__ == "__main__":
    raise SystemExit(main())
