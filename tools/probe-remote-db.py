#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
只读探测旧工程运行期真实落库点（远程 TiDB）—— 为 D2「回归远程 DB」取权威 schema 基线。

安全约定：
  * 连接串不硬编码，运行时从旧工程 `SqlSugarSetup.cs` 解析（避免口令二次落盘）。
  * 每条语句经 `q()` 白名单把关，只允许 SELECT / SHOW / DESC / EXPLAIN；不做任何写操作。
  * TiDB 未实现 `SET SESSION TRANSACTION READ ONLY`（1235 noop），故以白名单替代。
  * 输出不含账号与口令。

用法：
  python tools/probe-remote-db.py
产出：
  docs/_ledger/07-remote-baseline.md
"""
import io
import os
import re
import sys
import datetime

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8", errors="replace")

try:
    import pymysql
except ImportError:
    sys.exit("缺少 pymysql：pip install pymysql")

OLD_SETUP = r"E:/开发工具集/Yuandl.Extensions/ServiceExtensions/SqlSugarSetup.cs"
OUT_MD = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
                      "docs", "_ledger", "07-remote-baseline.md")

# 总账 §2 期望的 24 张表（用于比对）
EXPECTED = [
    "PortProxy", "DatabaseSync_Info", "Bookmark_Info", "BookmarkCategory_Info",
    "ClipboardHistory_Info", "Color_Info", "CheckedItem",
    "RdpConnection_Info", "RdpConnectionGroup_Info",
    "ChatSession_Info", "ChatMessage_Info",
    "Mock_Acttion", "Keyboard_Info",
    "video_info", "video_keywords", "video_names", "keywords_info",
    "Music_Config", "Music_Info", "BarCode_Info", "NavigationCard",
    "Request_info", "RequestGroup_info", "DotNet_Version", "HeaderParamsModel",
]

READONLY_PREFIX = ("select", "show", "desc", "describe", "explain")


def conn_params():
    with open(OLD_SETUP, "r", encoding="utf-8", errors="replace") as f:
        text = f.read()
    m = re.search(r'Connection\s*=\s*"([^"]+)"', text)
    if not m:
        sys.exit("未能从 SqlSugarSetup.cs 解析出 Connection 字面量")
    cfg = {}
    for part in m.group(1).split(";"):
        if "=" not in part:
            continue
        k, v = part.split("=", 1)
        cfg[k.strip().lower()] = v.strip()
    return {
        "host": cfg.get("server") or cfg.get("host"),
        "port": int(cfg.get("port", 3306)),
        "user": cfg.get("uid") or cfg.get("user"),
        "password": cfg.get("pwd") or cfg.get("password"),
        "database": cfg.get("database"),
        "connect_timeout": 20,
        "read_timeout": 60,
        "charset": "utf8mb4",
        "cursorclass": pymysql.cursors.Cursor,
    }


def main():
    p = conn_params()
    print(f"[conn] {p['host']}:{p['port']}  db={p['database']}")

    conn = pymysql.connect(**p)
    cur = conn.cursor()

    def q(sql, args=None):
        """只读闸门：非 SELECT/SHOW/DESC/EXPLAIN 一律拦截。"""
        s = sql.strip().lower()
        if not s.startswith(READONLY_PREFIX):
            raise RuntimeError(f"非只读语句被拦截：{sql[:80]}")
        cur.execute(sql, args)

    ro_note = "TiDB 未实现 SET SESSION TRANSACTION READ ONLY（1235 noop）→ 以语句白名单保证只读"
    try:
        cur.execute("SET SESSION TRANSACTION READ ONLY")
        ro_note = "SET SESSION TRANSACTION READ ONLY 已生效"
    except Exception as e:  # noqa: BLE001
        conn.rollback()
        print(f"[warn] 只读会话不可用：{e}")

    q("SELECT VERSION()")
    server_version = cur.fetchone()[0]
    q("SELECT DATABASE()")
    dbname = cur.fetchone()[0]
    q("SELECT CURRENT_USER()")
    current_user = cur.fetchone()[0]
    print(f"[ok] server={server_version} db={dbname} user={current_user}")
    print(f"[ok] 只读保障：{ro_note}")

    q("SHOW TABLES")
    tables = [r[0] for r in cur.fetchall()]
    print(f"[ok] 共 {len(tables)} 张表")

    lines = []
    lines.append("# 远程 TiDB 权威基线（只读探测）\n")
    lines.append(f"> 生成时间：{datetime.datetime.now():%Y-%m-%d %H:%M:%S}\n")
    lines.append(f"> 目标：`{p['host']}:{p['port']}`　`Database={p['database']}`　server `{server_version}`。"
                 f"**本文件不记录账号与口令。**\n")
    lines.append(f"> 只读保障：{ro_note}；实际执行的语句全部以 `SELECT`/`SHOW`/`DESC` 开头，由脚本内 `q()` 白名单逐条把关。\n")
    lines.append("")

    # 1. 表清单与行数
    lines.append("## 1. 表清单与行数\n")
    lines.append("| # | 表名 | 行数 |")
    lines.append("| --- | --- | --- |")
    for i, t in enumerate(tables, 1):
        try:
            q(f"SELECT COUNT(*) FROM `{t}`")
            n = cur.fetchone()[0]
        except Exception as e:  # noqa: BLE001
            n = f"ERR:{e}"
        lines.append(f"| {i} | `{t}` | {n} |")
    lines.append("")

    # 2. 逐表 DDL
    lines.append("## 2. 逐表 DDL（`SHOW CREATE TABLE`）\n")
    for t in tables:
        try:
            q(f"SHOW CREATE TABLE `{t}`")
            ddl = cur.fetchone()[1]
        except Exception as e:  # noqa: BLE001
            ddl = f"-- 读取失败：{e}"
        lines.append(f"### `{t}`\n")
        lines.append("```sql")
        lines.append(ddl)
        lines.append("```\n")

    # 3. 列摘要
    lines.append("## 3. 列摘要（名称 / 类型 / 可空 / 默认 / 键）\n")
    lines.append("| 表 | 列 | 类型 | NULL 允许 | 默认 | 键 |")
    lines.append("| --- | --- | --- | --- | --- | --- |")
    for t in tables:
        try:
            q("SELECT COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE, COLUMN_DEFAULT, COLUMN_KEY, EXTRA "
              "FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=%s AND TABLE_NAME=%s "
              "ORDER BY ORDINAL_POSITION", (dbname, t))
            for name, ctype, nullable, default, key, extra in cur.fetchall():
                d = "" if default is None else str(default).replace("|", "\\|")
                suffix = f"/{extra}" if extra else ""
                lines.append(f"| `{t}` | `{name}` | `{ctype}` | {nullable} | {d} | {key}{suffix} |")
        except Exception as e:  # noqa: BLE001
            lines.append(f"| `{t}` | -- | 读取失败：{e} | | | |")
    lines.append("")

    cur.close()
    conn.close()

    os.makedirs(os.path.dirname(OUT_MD), exist_ok=True)
    with open(OUT_MD, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    print(f"[done] 已写出 {OUT_MD}（{len(lines)} 行）")

    lower = {t.lower(): t for t in tables}
    missing = [e for e in EXPECTED if e.lower() not in lower]
    exp_lower = {e.lower() for e in EXPECTED}
    extra = [t for t in tables if t.lower() not in exp_lower]
    print(f"[cmp] 期望 {len(EXPECTED)} 张 / 实际 {len(tables)} 张")
    print(f"[cmp] 缺失（实体有、远程库无）：{missing or '无'}")
    print(f"[cmp] 额外（远程库有、不在期望清单）：{extra or '无'}")


if __name__ == "__main__":
    main()
