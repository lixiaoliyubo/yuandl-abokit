#!/usr/bin/env python3
"""造一份 NavigationCard 种子 SQLite —— 供概览页离线验证/截图，**忠于真库快照**。

数据来源
------------------------------------------------------------------------------
读 `tools/navcard-snapshot.json`（由 `tools/navcard-snapshot.py` 从远程真库抓取），
再追加 2 张验证脚本需要的**临时卡片**。夹具必须是真库的忠实快照：概览页被验证的
字段形状、图标映射、"Shortcut 有值但 KeyboardValue 为 NULL" 这类存量怪癖、以及
"卡片指向的旧页在新工程里有没有对应路由"，全都是**真数据本身的性质**。

🔴 早先本脚本是**手写** 13 行的近似数据（标题是自拟的「Base64 加密/解密」/「Ping 检测」，
真库里根本没有），于是 `verify-navcard.mjs` 一直对不上真实形态 —— 这是 2026-10-12
修掉的事。**不要再手写卡片数据**；真库变了就重跑 `navcard-snapshot.py` 再跑本脚本。

临时卡片（990001 / 990002）
------------------------------------------------------------------------------
`verify-navcard.mjs` 需要两张可控的卡片：

* **A**（990001）用来反复演练「保存快捷键 → 全局热键注册」与「激活快捷键」对话框。
  它在真库里必须**有可解析的旧页名**，否则 `migrated=false`、保存后不会注册热键
  （宿主 `hotkeyRegistered = route is not null && 已注册`），那条断言就永远过不去。
  这里借 `PortManagerPage`（真库那 17 行里没有任何卡片用它，不会与存量行撞路由）。
* **B**（990002）用来验证未知 Fluent 图标名走兜底字形。它必须**不给可解析的旧页名** ——
  `NavCardIcons.Resolve` 是路由级优先：路由一旦解析得出，图标名就不再参与映射，
  兜底分支永远走不到。

SqlSugar 默认命名策略：列名 = 属性名（PascalCase），枚举存 int。
基类 DateEntityTkey<int> 含 Id(自增)/CreateBy/CreateTime/ModifyBy/ModifyTime。
"""
import json
import os
import sqlite3
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
SNAPSHOT = HERE / "navcard-snapshot.json"

out = sys.argv[1] if len(sys.argv) > 1 else r"E:\Yuandl.ToolsApp.Vue\bin\navcard-seed.db"
if os.path.exists(out):
    os.remove(out)

if not SNAPSHOT.exists():
    sys.exit(f"缺少快照文件 {SNAPSHOT}；先跑 `python tools/navcard-snapshot.py` 抓取")


def truncate(text, limit):
    """旧列是有限长度的 varchar；超长会让 INSERT 失败，这里按旧表的粗口径截断而不是静默丢掉。"""
    if text is None:
        return None
    text = str(text)
    return text if len(text) <= limit else text[:limit]


snapshot = json.loads(SNAPSHOT.read_text(encoding="utf-8"))
real_rows = snapshot["rows"]

conn = sqlite3.connect(out)
cur = conn.cursor()

cur.execute("""
CREATE TABLE NavigationCard (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    Icon TEXT NOT NULL,
    Title TEXT NOT NULL,
    Description TEXT NOT NULL,
    Status INTEGER NOT NULL DEFAULT 1,
    IsFollow INTEGER NOT NULL DEFAULT 0,
    ToolType INTEGER NOT NULL DEFAULT 0,
    isSystem INTEGER NOT NULL DEFAULT 0,
    Shortcut TEXT NOT NULL DEFAULT '{}',
    KeyboardValue TEXT NULL,
    CreateBy TEXT NULL,
    CreateTime TEXT NOT NULL,
    ModifyBy TEXT NULL,
    ModifyTime TEXT NULL
)
""")

now = "2026-10-12 09:00:00"

# ---- 真库快照（Id 原样保留：真实 Id 是稀疏的，验证脚本按 Id 定位） ----
for row in real_rows:
    cur.execute(
        "INSERT INTO NavigationCard "
        "(Id, Name, Icon, Title, Description, Status, IsFollow, ToolType, isSystem, Shortcut, KeyboardValue, CreateTime) "
        "VALUES (?,?,?,?,?,?,?,?,?,?,?,?)",
        (
            row["Id"],
            truncate(row["Name"], 200),
            truncate(row["Icon"], 200),
            truncate(row["Title"], 200),
            truncate(row["Description"], 3000),
            row["Status"] if row["Status"] is not None else 1,
            row["IsFollow"] if row["IsFollow"] is not None else 0,
            row["ToolType"] if row["ToolType"] is not None else 0,
            row["isSystem"] if row["isSystem"] is not None else 0,
            row["Shortcut"] or "{}",
            row["KeyboardValue"],
            now,
        ),
    )

# ---- 验证脚本专用的 2 张临时卡片 ----
temp_rows = [
    # A：旧页名要能解析出路由（→ migrated），保存快捷键后才会注册全局热键。
    #    🔴 借的名字必须**同时**满足：① 在 LegacyPageRoutes 里能解析；
    #    ② 真库那 17 行没有用它；③ verify-hotkeys.mjs 的收藏目标（PortManagerPage）不是它
    #    —— 撞名会让那个脚本的「收藏/取消收藏」直接操作到这张卡上。
    (990001, "PortProxyPage", "TempFluentIconA24", "临时卡片A",
     "验证脚本临时卡片（保存快捷键 / 全局热键注册演练用），不属于产品数据", 0, None),
    # B：旧页名解析不出（→ migrated=false），未知图标名才会走兜底字形
    (990002, "TempNavigationCardB", "NoSuchFluentIconB24", "临时卡片B",
     "验证脚本临时卡片（未知 Fluent 图标名 → 兜底字形），不属于产品数据", 0, None),
]
for card_id, name, icon, title, desc, tool_type, keyboard_value in temp_rows:
    cur.execute(
        "INSERT INTO NavigationCard "
        "(Id, Name, Icon, Title, Description, Status, IsFollow, ToolType, isSystem, Shortcut, KeyboardValue, CreateTime) "
        "VALUES (?,?,?,?,?,1,0,?,0,'{}',?,?)",
        (card_id, name, icon, title, desc, tool_type, keyboard_value, now),
    )

conn.commit()

rows = cur.execute("SELECT COUNT(*) FROM NavigationCard").fetchone()[0]
shortcut_rows = cur.execute(
    "SELECT COUNT(*) FROM NavigationCard WHERE KeyboardValue IS NOT NULL AND TRIM(KeyboardValue) <> ''"
).fetchone()[0]
conn.close()

print(f"已生成 {rows} 张卡片 → {out}")
print(f"  真库快照 {len(real_rows)} 行（{snapshot['source']}，抓取于 {snapshot['capturedAt']}）")
print(f"  + 临时卡片 {len(temp_rows)} 张")
print(f"  其中带 KeyboardValue 的行 {shortcut_rows} 条（= 会被尝试注册的全局热键条数）")
