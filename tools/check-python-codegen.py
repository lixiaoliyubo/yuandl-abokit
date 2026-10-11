"""用 Python 的 ast.parse 校验生成的 Python 代码片段（真正解释器，非启发式）。

由 verify-apiclient.mjs 生成变体输出后手工/CI 调用：
    node --experimental-strip-types tools/_dump-codegen.mjs > tools/_tmp-py-out.txt
    python tools/check-python-codegen.py tools/_tmp-py-out.txt

存在的理由：Node 侧执行沙箱禁止起子进程（spawnSync EBUSY），所以 JS 里的
`pythonSyntaxOk` 只能降级为跳过。这个脚本把真正的语法校验补上。
"""

from __future__ import annotations

import ast
import re
import sys
from pathlib import Path

HEADER = re.compile(r"^===(PY|JS):(\w+)===\s*$")


def main() -> int:
    path = Path(sys.argv[1] if len(sys.argv) > 1 else "tools/_tmp-py-out.txt")
    text = path.read_text(encoding="utf-8")

    blocks: list[tuple[str, str]] = []
    current: str | None = None
    buffer: list[str] = []
    for line in text.split("\n"):
        hit = HEADER.match(line)
        if hit:
            if current is not None:
                blocks.append((current, "\n".join(buffer)))
            current = f"{hit.group(1)}:{hit.group(2)}"
            buffer = []
            continue
        if current is not None:
            buffer.append(line)
    if current is not None:
        blocks.append((current, "\n".join(buffer)))

    if not blocks:
        print("没有解析到任何代码块（输出格式是否变了？）")
        return 1

    failures = 0
    for name, code in blocks:
        if not name.startswith("PY:"):
            print(f"  {name:16s} 跳过（Python 校验器不看 JS）")
            continue
        try:
            ast.parse(code)
        except SyntaxError as error:
            failures += 1
            print(f"  {name:16s} ✗ 语法错误：{error}")
        else:
            print(f"  {name:16s} OK（{len(code.splitlines())} 行）")

    total = sum(1 for name, _ in blocks if name.startswith("PY:"))
    print(f"\nPython 变体 {total} 个，语法错误 {failures} 个")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
