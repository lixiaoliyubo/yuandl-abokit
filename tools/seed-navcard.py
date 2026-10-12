#!/usr/bin/env python3
"""造一份 NavigationCard 种子 SQLite，供概览页离线截图/验证。

SqlSugar 默认命名策略：列名 = 属性名（PascalCase），枚举存 int。
基类 DateEntityTkey<int> 含 Id(自增)/CreateBy/CreateTime/ModifyBy/ModifyTime。
"""
import sqlite3
import sys
import os

out = sys.argv[1] if len(sys.argv) > 1 else r"E:\Yuandl.ToolsApp.Vue\bin\navcard-seed.db"
if os.path.exists(out):
    os.remove(out)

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

# (Name, Icon, Title, Description, ToolType, Shortcut, KeyboardValue)
# ToolType 枚举：Encoding=0 String=1 DataFormat=2 Converters=3 Utility=4 Debugging=5 Management=6 Mediaing=7 Node=8
cards = [
    ("Base64Page", "ImageAltText24", "Base64 加密/解密", "将数据编码为 Base64 格式，便于在文本环境中传输和存储，支持解码操作", 0, '{"Win":false,"Ctrl":true,"Alt":false,"Shift":false,"Code":68,"Key":""}', "Ctrl + D"),
    ("UrlEncoderDecoderPage", "Link24", "URL 编码/解码", "对 URL 中的特殊字符进行编码，以确保 URL 的有效性，支持解码操作以还原原始字符串", 0, "{}", None),
    ("HtmlEncoderDecoderPage", "DocumentEndnote24", "Html 编码/解码", "将 HTML 特殊字符转换为对应的 HTML 实体，或将 HTML 实体转换回字符，确保网页内容的正确显示", 0, "{}", None),
    ("JsonFormatPage", "Braces28", "Json 格式化", "将 JSON 数据进行格式化，便于阅读和调试，支持压缩和美化操作", 2, '{"Win":false,"Ctrl":true,"Alt":false,"Shift":false,"Code":70,"Key":""}', "Ctrl + F"),
    ("UUIDGeneratorPage", "Likert24", "UUID 生成", "通用唯一识别码（UUID）生成工具", 4, "{}", None),
    ("PasswordGeneratorPage", "Password24", "密码生成", "生成随机密码，支持自定义长度和复杂度，增强账户安全性", 4, "{}", None),
    ("ApiClientPage", "Pin24", "Htttp模拟请求", "HTTP POST/GET 模拟请求工具", 5, "{}", None),
    ("PingPage", "Pin24", "Ping 检测", "检测本地计算机与目标主机之间的连通性和网络通信质量", 5, "{}", None),
    ("SocketPage", "PhoneTablet24", "Socket 调试", "调试网络 Socket 通信，支持数据的发送和接收，便于网络应用的测试", 5, "{}", None),
    ("TranslatePage", "Translate24", "文本翻译", "多语言文本翻译工具（该页尚未迁移到新工程）", 6, "{}", None),
    ("FrontEnvDevPage", "DeveloperBoard20", "环境部署", "一键配置 Node.js 开发环境，包括 pnpm、TypeScript 等工具", 5, "{}", None),
    ("FFConverterPage", "LearningApp24", "媒体格式转换", "支持多种音频和视频格式之间的转换，便于媒体文件的使用和播放", 3, "{}", None),
    ("MusicPage", "MusicNote2Play20", "音乐播放器", "本地音乐播放与在线歌词", 7, "{}", None),
]

now = "2026-10-12 09:00:00"
for i, (name, icon, title, desc, tool, sc, kv) in enumerate(cards, 1):
    cur.execute(
        "INSERT INTO NavigationCard (Name, Icon, Title, Description, Status, IsFollow, ToolType, isSystem, Shortcut, KeyboardValue, CreateTime) "
        "VALUES (?,?,?,?,1,0,?,0,?,?,?)",
        (name, icon, title, desc, tool, sc, kv, now),
    )

conn.commit()
conn.close()
print(f"已生成 {len(cards)} 张卡片 → {out}")
