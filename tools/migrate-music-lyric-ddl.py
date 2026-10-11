#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
音乐播放器歌词功能所需的**最小 DDL** —— 针对远程 TiDB 的 `Music_Info`。

背景：
  `Lyric` 列是 `nvarchar(2000)`（≈2000 字符）。常见中文 LRC 1~2k 字符，长歌
  （多段/日文罗马音/双语）轻松超 2000，`STRICT_TRANS_TABLES` 下直接 1406。
  歌词功能（同名 .lrc 关联 / 内嵌标签 / 在线获取 / 手动粘贴）落地后，
  完整歌词入库是常态 —— 列宽必须放宽。

处置（经用户确认 2026-10-11）：
  只做 **MODIFY COLUMN**：`Lyric` → `text`（可空性不变）。
  不改列名、不删列、不动既有行的既有列值。表内 13 行均为短元数据，MODIFY 无数据风险。

安全约定（与 tools/migrate-barcode-ddl.py 同款）：
  * 连接串从新工程 `appsettings.json` 的 `Database.ConnectionString` 解析（D2 口径）。
  * 默认 **dry-run**，只打印计划 DDL 与影响面；必须显式传 `--apply` 才写库。
  * 执行前把该表的**全量行**与 `SHOW CREATE TABLE` 备份到 `.workbuddy/tmp/`。
  * 幂等：先查 information_schema，已是 text 系的跳过；可反复重跑。
  * 🔴 TiDB 的 MODIFY COLUMN：CHARACTER SET/COLLATE 必须紧跟类型、在 NOT NULL 之前。

用法：
  python tools/migrate-music-lyric-ddl.py            # dry-run，只打印
  python tools/migrate-music-lyric-ddl.py --apply    # 真正执行（先备份）
"""
import io
import json
import os
import re
import sys
import datetime

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8", errors="replace")

try:
    import pymysql
except ImportError:
    sys.exit("缺少 pymysql：请用托管 venv 的 python 运行")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SETTINGS = os.path.join(ROOT, "Yuandl.DevTools", "appsettings.json")
BACKUP_DIR = os.path.join(ROOT, ".workbuddy", "tmp")

TABLE = "Music_Info"
COLUMN = "Lyric"

# 已是这些类型就视为"够宽"，直接跳过。
TEXT_RANK = {"tinytext": 1, "text": 2, "mediumtext": 3, "longtext": 4}


def conn_params():
    with open(SETTINGS, "r", encoding="utf-8-sig") as f:
        cfg = json.load(f)
    raw = cfg["Database"]["ConnectionString"]
    parsed = {}
    for part in raw.split(";"):
        if "=" not in part:
            continue
        k, v = part.split("=", 1)
        parsed[k.strip().lower()] = v.strip()
    return {
        "host": parsed.get("server") or parsed.get("host"),
        "port": int(parsed.get("port", 3306)),
        "user": parsed.get("uid") or parsed.get("user"),
        "password": parsed.get("pwd") or parsed.get("password"),
        "database": parsed.get("database"),
        "connect_timeout": 20,
        "read_timeout": 120,
        "charset": "utf8mb4",
        "cursorclass": pymysql.cursors.Cursor,
    }


def column_map(cur, dbname, table):
    cur.execute(
        "SELECT COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE FROM information_schema.COLUMNS "
        "WHERE TABLE_SCHEMA=%s AND TABLE_NAME=%s",
        (dbname, table),
    )
    return {r[0]: (r[1], r[2]) for r in cur.fetchall()}


def table_collation(cur, dbname, table):
    """取表默认排序规则，MODIFY 时显式带上（🔴 必须紧跟类型、在 NULL 之前）。"""
    cur.execute(
        "SELECT TABLE_COLLATION FROM information_schema.TABLES "
        "WHERE TABLE_SCHEMA=%s AND TABLE_NAME=%s",
        (dbname, table),
    )
    row = cur.fetchone()
    return row[0] if row and row[0] else "utf8mb4_bin"


def row_count(cur, table):
    cur.execute(f"SELECT COUNT(*) FROM `{table}`")
    return cur.fetchone()[0]


def backup(cur, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    payload = {"takenAt": datetime.datetime.now().isoformat(), "database": cur.execute("SELECT DATABASE()") and None,
               "tables": {}}

    cur.execute(f"SELECT DATABASE()")
    payload["database"] = cur.fetchone()[0]

    cur.execute(f"SHOW CREATE TABLE `{TABLE}`")
    ddl = cur.fetchone()[1]
    cur.execute(f"SELECT * FROM `{TABLE}`")
    cols = [d[0] for d in cur.description]
    rows = []
    for r in cur.fetchall():
        row = {}
        for k, v in zip(cols, r):
            if isinstance(v, (datetime.datetime, datetime.date)):
                v = v.isoformat(sep=" ")
            row[k] = v
        rows.append(row)
    payload["tables"][TABLE] = {"ddl": ddl, "rows": rows}

    out = os.path.join(out_dir, f"backup-{TABLE}-{stamp}.json")
    with open(out, "w", encoding="utf-8") as f:
        json.dump(payload, f, ensure_ascii=False, indent=1, default=str)
    return out


def main():
    apply = "--apply" in sys.argv
    conn = conn_params()
    db = conn["database"]
    print(f"目标：{db}.{TABLE}.{COLUMN}  模式：{'**APPLY**' if apply else 'dry-run'}")

    conn_obj = pymysql.connect(**conn)
    try:
        with conn_obj.cursor() as cur:
            cols = column_map(cur, db, TABLE)
            if COLUMN not in cols:
                sys.exit(f"列不存在：{TABLE}.{COLUMN}（基线异常，中止）")
            col_type, nullable = cols[COLUMN]
            print(f"当前：{COLUMN} {col_type} {'NULL' if nullable == 'YES' else 'NOT NULL'}；表行数 {row_count(cur, TABLE)}")

            if col_type.lower() in TEXT_RANK:
                print("已是 text 系，无需变更（幂等跳过）")
                return

            collation = table_collation(cur, db, TABLE)
            charset = collation.split("_", 1)[0] if "_" in collation else collation
            # 🔴 TiDB：CHARACTER SET/COLLATE 必须紧跟类型、在 NULL 声明之前
            ddl = (f"ALTER TABLE `{TABLE}` MODIFY COLUMN `{COLUMN}` "
                   f"text CHARACTER SET {charset} COLLATE {collation} "
                   f"{'NULL' if nullable == 'YES' else 'NOT NULL'}")
            print(f"计划 DDL：\n  {ddl}")
            print(f"排序规则：{collation}")

            if not apply:
                print("\ndry-run 结束（未写库）。加 --apply 执行（会先备份全表）。")
                return

            out = backup(cur, BACKUP_DIR)
            print(f"已备份 → {out}")
            cur.execute(ddl)
            conn_obj.commit()
            print("DDL 已执行")

            cols = column_map(cur, db, TABLE)
            print(f"复核：{COLUMN} → {cols[COLUMN][0]}")
    finally:
        conn_obj.close()


if __name__ == "__main__":
    main()
