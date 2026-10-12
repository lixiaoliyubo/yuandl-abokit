#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""从**远程真库**抓取 `NavigationCard` 快照，写入 `tools/navcard-snapshot.json`。

为什么要有它
------------------------------------------------------------------------------
概览页的离线验证需要一个隔离的 SQLite 夹具，而这个夹具**必须是真库的忠实快照**：
被验证的字段形状、图标映射、"Shortcut 有值但 KeyboardValue 为 NULL" 这类存量怪癖、
以及"卡片指向的旧页在新工程里有没有对应路由"，全都是**真数据本身的性质**。
手写一份近似数据（早先的 `seed-navcard.py` 就是手写的）测出来的是编造的世界 ——
2026-10-12 就因此让 `verify-navcard.mjs` 长期对不上（夹具 13 行、标题全是自拟的
"Base64 加密/解密" / "Ping 检测"，真库里根本没有这些标题）。

什么时候跑
------------------------------------------------------------------------------
只在**真库的卡片确实变了**、需要把离线夹具重新对齐时手动跑一次：

    python tools/navcard-snapshot.py            # 抓取并覆盖快照
    python tools/seed-navcard.py                # 再用新快照重建 SQLite 夹具

平时不要跑：夹具漂移会表现为 `verify-navcard.mjs` 的计数断言失败，那正是我们希望
被暴露出来的信号，而不是靠"每次重新抓一遍"把它盖掉。

安全
------------------------------------------------------------------------------
- 连接串不硬编码，复用 `probe-remote-db.py` 的 `conn_params()`（唯一权威来源）；
- 只做 SELECT；
- 输出的 JSON 会检查一遍：任何列名含 pass/pwd/secret/token/connection 就报错退出，
  避免把凭据写进版本库。
"""

from __future__ import annotations

import importlib.util
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

import pymysql

HERE = Path(__file__).resolve().parent
SNAPSHOT = HERE / "navcard-snapshot.json"

#: 快照要保留的列（与 `Models/NavigationCard.cs` 的映射一致；Id 必须保留，
#: 因为验证脚本按 Id 定位临时卡片，且真实 Id 是稀疏的（30001 / 90001 / 300011…））。
COLUMNS = [
    "Id",
    "Name",
    "Icon",
    "Title",
    "Description",
    "Status",
    "IsFollow",
    "ToolType",
    "isSystem",
    "Shortcut",
    "KeyboardValue",
]

MASK_HINTS = ("pass", "pwd", "secret", "token", "connection")

# 复用兄弟脚本的连接解析（唯一权威来源），避免两份解析各自漂移
_spec = importlib.util.spec_from_file_location(
    "probe_remote_db", HERE / "probe-remote-db.py"
)
probe_remote_db = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(probe_remote_db)


def main() -> int:
    for col in COLUMNS:
        if any(hint in col.lower() for hint in MASK_HINTS):
            print(f"拒绝导出疑似敏感列：{col}", file=sys.stderr)
            return 2

    params = probe_remote_db.conn_params()
    conn = pymysql.connect(
        host=params["host"],
        port=int(params["port"]),
        user=params["user"],
        password=params["password"],
        database=params["database"],
        charset="utf8mb4",
        cursorclass=pymysql.cursors.DictCursor,
    )

    try:
        with conn.cursor() as cur:
            cur.execute(
                "SELECT " + ", ".join(f"`{c}`" for c in COLUMNS) + " FROM NavigationCard ORDER BY Id"
            )
            rows = list(cur.fetchall())
    finally:
        conn.close()

    # JSON 里不能有 datetime 之类不可序列化的类型；统一转成 str / int
    normalized = []
    for row in rows:
        item = {}
        for col in COLUMNS:
            value = row.get(col)
            if value is None or isinstance(value, (int, str)):
                item[col] = value
            else:
                item[col] = str(value)
        normalized.append(item)

    payload = {
        "//": (
            "远程 NavigationCard 的真实快照，供概览页离线验证使用。"
            "由 tools/navcard-snapshot.py 生成，请勿手改。"
        ),
        "source": f"{params['host']}:{params['port']}/{params['database']}.NavigationCard",
        "capturedAt": datetime.now(timezone.utc).astimezone().isoformat(timespec="seconds"),
        "rowCount": len(normalized),
        "rows": normalized,
    }

    SNAPSHOT.write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(f"已写入快照 {len(normalized)} 行 → {SNAPSHOT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
