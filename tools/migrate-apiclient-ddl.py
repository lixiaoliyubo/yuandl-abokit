#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
API 客户端页面（ApiClientPage）所需的**最小 DDL 扩展** —— 针对远程 TiDB 的两张既有表。

背景（为什么必须扩）：
  `Request_info` 的 `Raw` / `Url` 都是 `varchar(255)`，请求体只要超过 255 字符就报
  `1406 Data too long`；`Request_group_info` 没有 `ParentId`，四层资源树（工作区/集合/
  文件夹/请求）无处表达。基线见 `docs/_ledger/07-remote-baseline.md`。

安全约定：
  * 连接串不硬编码，运行时从旧工程 `SqlSugarSetup.cs` 解析（与 probe 脚本同源）。
  * 默认 **dry-run**，只打印计划 DDL 与影响面；必须显式传 `--apply` 才写库。
  * 执行前先把两张表的**全量行**与 `SHOW CREATE TABLE` 备份到 `.workbuddy/tmp/`。
  * 只做 ADD COLUMN / MODIFY COLUMN，不删列、不改名、不动既有行的既有列值。
      - Request_info 0 行；RequestGroup_info 2 行（两张空分组）。
  * 幂等：每步先查 information_schema，已存在的跳过；可反复重跑。

用法：
  python tools/migrate-apiclient-ddl.py            # dry-run，只打印
  python tools/migrate-apiclient-ddl.py --apply    # 真正执行（先备份）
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

GROUP_TABLE = "RequestGroup_info"
REQUEST_TABLE = "Request_info"

# ---------------------------------------------------------------------------
# 计划变更（顺序即执行顺序；ADD 在前、MODIFY 在后）
# ---------------------------------------------------------------------------
# 节点类型：0=Folder（与旧数据兼容：旧版"新建目录"就是文件夹）1=Collection 2=Workspace 3=Global(全局配置单例)
GROUP_ADDS = [
    ("ParentId", "`ParentId` int NOT NULL DEFAULT 0 COMMENT '父节点 Id；0=顶层'"),
    ("NodeType", "`NodeType` int NOT NULL DEFAULT 0 COMMENT '0=Folder 1=Collection 2=Workspace 3=Global'"),
    ("Sort", "`Sort` int NOT NULL DEFAULT 0 COMMENT '同级排序，越小越靠前'"),
    ("VarsJson", "`VarsJson` text NULL COMMENT '节点级变量（Typed：string/number/boolean）JSON'"),
    ("AuthJson", "`AuthJson` text NULL COMMENT '节点级认证配置 JSON，子节点可继承'"),
    ("EnvJson", "`EnvJson` text NULL COMMENT '节点级环境集合 JSON，支持 inherits 指向父环境'"),
    ("CookieJson", "`CookieJson` text NULL COMMENT '集合级 Cookie 存储 JSON'"),
    ("HistoryJson", "`HistoryJson` mediumtext NULL COMMENT '集合级请求历史 JSON'"),
    ("Doc", "`Doc` text NULL COMMENT '节点级 Markdown 文档'"),
]

REQUEST_ADDS = [
    ("Protocol", "`Protocol` int NOT NULL DEFAULT 0 COMMENT '0=REST 1=GraphQL 2=SOAP 3=WebSocket 4=gRPC'"),
    ("Sort", "`Sort` int NOT NULL DEFAULT 0 COMMENT '同组排序，越小越靠前'"),
    ("AuthJson", "`AuthJson` text NULL COMMENT '请求级认证配置 JSON'"),
    ("OptionsJson", "`OptionsJson` text NULL COMMENT '引擎选项 JSON：超时/重定向/代理/SSL/客户端证书'"),
    ("VarsJson", "`VarsJson` text NULL COMMENT '请求级变量 JSON（作用域最高）'"),
    ("Doc", "`Doc` text NULL COMMENT '请求级 Markdown 文档'"),
    ("MockJson", "`MockJson` text NULL COMMENT 'Mock 响应配置 JSON'"),
]

# 需要放宽长度的列：varchar(255) → text（NOT NULL 保持不变）
REQUEST_WIDEN = [
    ("Url", "text", "请求地址：带签名的长 URL / 长查询串会超 255"),
    ("Raw", "text", "请求体：JSON/GraphQL/SOAP 报文远超 255"),
]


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


def row_count(cur, table):
    cur.execute(f"SELECT COUNT(*) FROM `{table}`")
    return cur.fetchone()[0]


def backup(cur, dbname, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    payload = {"takenAt": datetime.datetime.now().isoformat(), "database": dbname, "tables": {}}
    md = [f"# API 客户端 DDL 迁移前备份\n", f"> {datetime.datetime.now():%Y-%m-%d %H:%M:%S}　库 `{dbname}`\n"]
    for t in (GROUP_TABLE, REQUEST_TABLE):
        cur.execute(f"SHOW CREATE TABLE `{t}`")
        ddl = cur.fetchone()[1]
        cur.execute(f"SELECT * FROM `{t}`")
        cols = [d[0] for d in cur.description]
        rows = []
        for r in cur.fetchall():
            row = {}
            for k, v in zip(cols, r):
                if isinstance(v, (datetime.datetime, datetime.date)):
                    v = v.isoformat(sep=" ")
                row[k] = v
            rows.append(row)
        payload["tables"][t] = {"ddl": ddl, "rows": rows}
        md.append(f"## `{t}`（{len(rows)} 行）\n")
        md.append("```sql")
        md.append(ddl)
        md.append("```\n")
        md.append("```json")
        md.append(json.dumps(rows, ensure_ascii=False, indent=2, default=str))
        md.append("```\n")

    json_path = os.path.join(out_dir, f"apiclient-ddl-backup-{stamp}.json")
    md_path = os.path.join(out_dir, f"apiclient-ddl-backup-{stamp}.md")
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

    plan = []
    for table, adds in ((GROUP_TABLE, GROUP_ADDS), (REQUEST_TABLE, REQUEST_ADDS)):
        existing = column_map(cur, dbname, table)
        for name, ddl in adds:
            if name in existing:
                plan.append(("skip", table, name, f"已存在（{existing[name][0]}）"))
            else:
                plan.append(("add", table, name, f"ALTER TABLE `{table}` ADD COLUMN {ddl}"))

    req_cols = column_map(cur, dbname, REQUEST_TABLE)
    for name, want_type, why in REQUEST_WIDEN:
        if name not in req_cols:
            plan.append(("error", REQUEST_TABLE, name, "列不存在，需人工确认"))
            continue
        cur_type = req_cols[name][0]
        if cur_type.lower() == want_type:
            plan.append(("skip", REQUEST_TABLE, name, f"已是 {cur_type}"))
        else:
            plan.append(("modify", REQUEST_TABLE, name,
                         f"ALTER TABLE `{REQUEST_TABLE}` MODIFY COLUMN `{name}` {want_type} NOT NULL",
                         f"原 {cur_type}；{why}"))

    print("\n=== 计划 ===")
    todo = 0
    for step in plan:
        kind, table, name, desc = step[0], step[1], step[2], step[3]
        mark = {"add": "+", "modify": "~", "skip": ".", "error": "!"}[kind]
        note = f"　（{step[4]}）" if len(step) > 4 else ""
        print(f" {mark} [{kind:6}] {table}.{name}: {desc}{note}")
        if kind in ("add", "modify"):
            todo += 1
    print(f"=== 需执行 {todo} 步，跳过 {sum(1 for x in plan if x[0]=='skip')} 步 ===")

    if any(x[0] == "error" for x in plan):
        sys.exit("[abort] 存在 error 项，需人工确认")

    if todo == 0:
        print("[done] 无须变更（结构与目标一致）")
        cur.close()
        conn.close()
        return

    print(f"\n[info] 影响面：{GROUP_TABLE}={row_count(cur, GROUP_TABLE)} 行，"
          f"{REQUEST_TABLE}={row_count(cur, REQUEST_TABLE)} 行")

    if not apply_mode:
        print("\n[dry-run] 未写库。确认无误后加 --apply 执行。")
        cur.close()
        conn.close()
        return

    jp, mp = backup(cur, dbname, BACKUP_DIR)
    print(f"[backup] {jp}")
    print(f"[backup] {mp}")

    for step in plan:
        kind, table, name, desc = step[0], step[1], step[2], step[3]
        if kind not in ("add", "modify"):
            continue
        cur.execute(desc)
        conn.commit()
        print(f"[ok] {kind} {table}.{name}")

    print("\n=== 执行后校验 ===")
    for table in (GROUP_TABLE, REQUEST_TABLE):
        cols = column_map(cur, dbname, table)
        print(f"[{table}] {len(cols)} 列，{row_count(cur, table)} 行")
        for name, (ctype, nullable) in cols.items():
            print(f"   {name:<14} {ctype:<12} {'NULL' if nullable == 'YES' else 'NOT NULL'}")

    cur.close()
    conn.close()
    print("\n[done] 迁移完成。请重跑 tools/probe-remote-db.py 刷新 07-remote-baseline.md。")


if __name__ == "__main__":
    main()
