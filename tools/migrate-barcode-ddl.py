#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
二维码/条形码页面（QRCodePage）所需的**最小 DDL 扩展** —— 针对远程 TiDB 的 `BarCode_Info`。

背景（为什么必须扩）：
  1) `Content` 是 `varchar(255) NOT NULL`。二维码里放长文本/长 URL 极常见，一超 255 字符
     就抛 `1406 Data too long` → 历史行写不进去。旧工程 `App.xaml.cs` 的全局异常处理器
     有一句 `e.Handled = true`，这个异常被静默吞掉 —— 所以旧版"保存/识别入库从未成功"
     这件事一直没人发现（该表至今 0 行）。
  2) `LogoSource` / `PicUrl` 存的是**用户通过文件对话框选的本地绝对路径**，
     深层目录下超过 255 字符虽然不常见但确实可能，一旦超了与 (1) 同样静默失败。
     两者与 `Content` 是同一类风险，故一并放宽（如不同意可删掉对应行后再跑）。

处置（经用户确认）：
  1) 只做 **MODIFY COLUMN 放宽长度**：`varchar(255)` → `text`。
  2) **ADD COLUMN** 补 `BarcodeType`（旧实体的同名成员是"字段"而非属性，SqlSugar 从不映射它，
     但 `BarCodeModelConverter` 的两个方向都在读写它 → 作者本意是要持久化的，是笔误漏了 `{ get; set; }`）。
     后果：旧版三个历史表里的「类型」列恒显示字段初始值 `CODE_128`，
     选中条形码历史项也只能还原成 CODE_128（无法"点历史行再生成出同一张码"）。

  不改列名、不删列、不改可空性、不动既有行的既有列值。
  两次变更都属于总账已授权的例外类别（§6.50 的"最小加列" + 本次的"最小改类型"）。
  本表当前 **0 行**，MODIFY/ADD 都是元数据级操作，无数据迁移风险。

安全约定（与 tools/migrate-apiclient-ddl.py 同款）：
  * 连接串不硬编码，运行时从旧工程 `SqlSugarSetup.cs` 解析（与 probe 脚本同源）。
  * 默认 **dry-run**，只打印计划 DDL 与影响面；必须显式传 `--apply` 才写库。
  * 执行前把该表的**全量行**与 `SHOW CREATE TABLE` 备份到 `.workbuddy/tmp/`。
  * 幂等：先查 information_schema，已是目标类型的跳过；可反复重跑。

用法：
  python tools/migrate-barcode-ddl.py            # dry-run，只打印
  python tools/migrate-barcode-ddl.py --apply    # 真正执行（先备份）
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
OLD_SETUP = r"E:/开发工具集/Yuandl.Extensions/ServiceExtensions/SqlSugarSetup.cs"
BACKUP_DIR = os.path.join(ROOT, ".workbuddy", "tmp")

TABLE = "BarCode_Info"

# 需要新增的列：(列名, 列定义, 原因)。默认值取旧实体字段的初始值 CODE_128，
# 保证"老行升级后"与"旧版内存里那个恒定值"显示一致。
ADDS = [
    ("BarcodeType", "`BarcodeType` varchar(50) NOT NULL DEFAULT 'CODE_128' COMMENT '条码格式名（BarcodeFormat）'",
     "旧实体误写成字段导致从不落库；三个历史表的「类型」列因此恒显示 CODE_128"),
]

# 需要放宽的列：(列名, 目标类型, 是否保留 NOT NULL, 原因)
# 目标类型 / 可空性都必须与 docs/_ledger/07-remote-baseline.md 的基线逐字一致。
WIDEN = [
    ("Content", "text", True, "条码内容：长文本/长 URL 远超 255（旧版静默 1406 的根因）"),
    ("LogoSource", "text", False, "Logo 图片的本地绝对路径，深层目录可能超 255"),
    ("PicUrl", "text", False, "待识别图片的本地绝对路径，深层目录可能超 255"),
]

# 已是这些类型就视为"够宽"，直接跳过（容忍手工改过库的情形）。
# 用"容量档位"而不是简单比较字符串：tinytext 比 text 更小，字面量更长，直接比长度会误判。
TEXT_RANK = {"tinytext": 1, "text": 2, "mediumtext": 3, "longtext": 4}
WIDE_ENOUGH = tuple(TEXT_RANK)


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
    """取表默认排序规则，MODIFY 时显式带上，避免依赖隐式继承。"""
    cur.execute(
        "SELECT TABLE_COLLATION FROM information_schema.TABLES "
        "WHERE TABLE_SCHEMA=%s AND TABLE_NAME=%s",
        (dbname, table),
    )
    row = cur.fetchone()
    return row[0] if row and row[0] else "utf8mb4_bin"


def charset_of(collation):
    """由排序规则名推字符集名（utf8mb4_bin → utf8mb4）。"""
    return collation.split("_", 1)[0] if "_" in collation else collation


def row_count(cur, table):
    cur.execute(f"SELECT COUNT(*) FROM `{table}`")
    return cur.fetchone()[0]


def backup(cur, dbname, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    payload = {"takenAt": datetime.datetime.now().isoformat(), "database": dbname, "tables": {}}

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

    md = [
        "# 二维码页 DDL 迁移前备份\n",
        f"> {datetime.datetime.now():%Y-%m-%d %H:%M:%S}　库 `{dbname}`\n",
        f"## `{TABLE}`（{len(rows)} 行）\n",
        "```sql",
        ddl,
        "```\n",
        "```json",
        json.dumps(rows, ensure_ascii=False, indent=2, default=str),
        "```\n",
    ]

    json_path = os.path.join(out_dir, f"barcode-ddl-backup-{stamp}.json")
    md_path = os.path.join(out_dir, f"barcode-ddl-backup-{stamp}.md")
    with open(json_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(payload, f, ensure_ascii=False, indent=2, default=str)
    with open(md_path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(md) + "\n")
    return json_path, md_path


def main():
    apply_mode = "--apply" in sys.argv

    p = conn_params()
    print(f"[conn] {p['host']}:{p['port']}  db={p['database']}")
    conn = pymysql.connect(**p)
    cur = conn.cursor()
    cur.execute("SELECT DATABASE()")
    dbname = cur.fetchone()[0]

    collation = table_collation(cur, dbname, TABLE)
    charset = charset_of(collation)
    clause = f"CHARACTER SET {charset} COLLATE {collation}"
    print(f"[table] {TABLE} 默认 {clause}")

    existing = column_map(cur, dbname, TABLE)
    if not existing:
        sys.exit(f"[abort] 表 {TABLE} 不存在")

    plan = []

    # ADD COLUMN 在前
    for name, ddl, why in ADDS:
        if name in existing:
            plan.append(("skip", name, f"已存在（{existing[name][0]}）"))
        else:
            plan.append(("add", name, f"ALTER TABLE `{TABLE}` ADD COLUMN {ddl}", why))

    # MODIFY COLUMN 在后（只放宽，不收紧）
    for name, want_type, keep_not_null, why in WIDEN:
        if name not in existing:
            plan.append(("error", name, "列不存在，需人工确认"))
            continue

        cur_type, cur_nullable = existing[name]
        base = cur_type.split("(", 1)[0].lower()
        if base in TEXT_RANK and TEXT_RANK[base] >= TEXT_RANK[want_type]:
            plan.append(("skip", name, f"已是 {cur_type}"))
            continue

        nullness = "" if cur_nullable == "YES" else " NOT NULL"
        # 🔴 子句顺序：TiDB 的解析器要求 CHARACTER SET/COLLATE 紧跟类型、在 NOT NULL 之前。
        #    写成 `text NOT NULL CHARACTER SET ...` 会报 1064（实测已踩）。
        sql = f"ALTER TABLE `{TABLE}` MODIFY COLUMN `{name}` {want_type} {clause}{nullness}"
        plan.append(("modify", name, sql, f"原 {cur_type} {cur_nullable}；{why}"))

    print("\n=== 计划 ===")
    todo = 0
    for step in plan:
        kind, name, desc = step[0], step[1], step[2]
        mark = {"add": "+", "modify": "~", "skip": ".", "error": "!"}[kind]
        note = f"　（{step[3]}）" if len(step) > 3 else ""
        print(f" {mark} [{kind:6}] {TABLE}.{name}: {desc}{note}")
        if kind in ("add", "modify"):
            todo += 1
    print(f"=== 需执行 {todo} 步，跳过 {sum(1 for x in plan if x[0] == 'skip')} 步 ===")

    if any(x[0] == "error" for x in plan):
        sys.exit("[abort] 存在 error 项，需人工确认")

    if todo == 0:
        print("[done] 无须变更（结构与目标一致）")
        cur.close()
        conn.close()
        return

    print(f"\n[info] 影响面：{TABLE}={row_count(cur, TABLE)} 行")

    if not apply_mode:
        print("\n[dry-run] 未写库。确认无误后加 --apply 执行。")
        cur.close()
        conn.close()
        return

    jp, mp = backup(cur, dbname, BACKUP_DIR)
    print(f"[backup] {jp}")
    print(f"[backup] {mp}")

    for step in plan:
        if step[0] not in ("add", "modify"):
            continue
        cur.execute(step[2])
        conn.commit()
        print(f"[ok] {step[0]} {TABLE}.{step[1]}")

    print("\n=== 执行后校验 ===")
    cols = column_map(cur, dbname, TABLE)
    print(f"[{TABLE}] {len(cols)} 列，{row_count(cur, TABLE)} 行")
    for name, (ctype, nullable) in cols.items():
        print(f"   {name:<14} {ctype:<12} {'NULL' if nullable == 'YES' else 'NOT NULL'}")

    cur.close()
    conn.close()
    print("\n[done] 迁移完成。请重跑 tools/probe-remote-db.py 刷新 07-remote-baseline.md。")


if __name__ == "__main__":
    main()
