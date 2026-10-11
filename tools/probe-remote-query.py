#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""远程库只读单条查询（排障/对账用）
------------------------------------------------------------------------------
用途：迁移过程中核对远程库的真实数据形态（枚举取值分布、真实字段值），
避免「凭猜测写适配代码」。

用法：
    python tools/probe-remote-query.py "SELECT FilterType, COUNT(*) FROM CheckedItem GROUP BY FilterType"

安全：
- 连接串不硬编码：直接**复用** `probe-remote-db.py` 的 `conn_params()`（它运行时从旧工程
  `SqlSugarSetup.cs` 解析），避免两份解析逻辑各自漂移；
- 语句白名单（只允许 SELECT/SHOW/DESC/EXPLAIN 开头）；
- 输出中遮蔽疑似敏感列（列名含 pass/pwd/secret/token/connection）。
"""

from __future__ import annotations

import importlib.util
import sys
from pathlib import Path

import pymysql

READONLY_PREFIX = ("select", "show", "desc", "describe", "explain")
MASK_HINTS = ("pass", "pwd", "secret", "token", "connection")
MAX_ROWS = 500

# 通过 importlib 加载带连字符的兄弟脚本，复用其连接解析（唯一权威来源）
_spec = importlib.util.spec_from_file_location(
    "probe_remote_db", Path(__file__).resolve().parent / "probe-remote-db.py"
)
probe_remote_db = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(probe_remote_db)


def mask(col: str, value: object) -> str:
    """疑似敏感列只打长度，不打印内容。"""
    if any(h in (col or "").lower() for h in MASK_HINTS):
        return f"<masked len={len(str(value))}>" if value is not None else "NULL"
    return "NULL" if value is None else str(value)


def main() -> None:
    if len(sys.argv) < 2:
        sys.exit('用法：python tools/probe-remote-query.py "<SELECT ...>"')

    sql = " ".join(sys.argv[1:]).strip().rstrip(";")
    if not sql.lower().startswith(READONLY_PREFIX):
        sys.exit(f"只允许 SELECT/SHOW/DESC/EXPLAIN：{sql[:80]}")

    params = probe_remote_db.conn_params()
    conn = pymysql.connect(**params)
    try:
        cur = conn.cursor()
        cur.execute(sql)
        cols = [d[0] for d in (cur.description or [])]
        rows = cur.fetchall()
    finally:
        conn.close()

    print(f"[conn] {params['host']}:{params['port']}  db={params['database']}")
    print(f"[sql] {sql}")
    print(f"[rows] {len(rows)}" + ("（已截断）" if len(rows) > MAX_ROWS else ""))
    print(" | ".join(str(c) for c in cols))
    print("-" * 60)
    for row in rows[:MAX_ROWS]:
        print(" | ".join(mask(str(c), v) for c, v in zip(cols, row)))


if __name__ == "__main__":
    main()
