<div align="center">

# Yuandl.DevTools · 源动力开发者工具箱

**WPF 原生外壳 + WebView2 + Vue 3 混合架构的 Windows 桌面开发者工具集**

[官网 yuandl.cn](https://yuandl.cn) · [English](./README.en.md) · 

![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)

 · 

![Platform](https://img.shields.io/badge/platform-Windows%2010%2B-blue)

 · 

![.NET](https://img.shields.io/badge/.NET-8.0-purple)

 · 

![Vue](https://img.shields.io/badge/Vue-3.x-brightgreen)

</div>

---

## 简介

Yuandl.DevTools（源动力开发者工具箱）是一款开源、**可商用**的 Windows 桌面开发者工具集，将日常开发中常用的 75+ 个工具聚合到一个轻量应用里：编解码、格式化、正则、网络调试、键鼠自动化、剪贴板历史、进程管理……无需再为每个小需求找一个在线工具。

- **官网**：<https://yuandl.cn>
- **问题反馈**：<https://gitee.com/lixiaoliyubo/yuandl-devtools/issues> 或邮件 <127341626@qq.com>

## 架构

```
┌────────────────────────────────────────────────────┐
│  WPF 宿主 (.NET 8)                                  │
│  ├─ 原生窗口 / 托盘 / 全局热键 / 低层钩子             │
│  ├─ C# 服务层（数据库 · 文件 · 剪贴板 · SendInput）  │
│  └─ 桥接层 Bridge（按域注册，BridgeResult 统一契约） │
│            │  WebView2                              │
│  ┌─────────▼──────────────────────────────┐         │
│  │  Vue 3 + TypeScript + Element Plus     │         │
│  │  141 个工具页面（Vite 构建）             │         │
│  └────────────────────────────────────────┘         │
└────────────────────────────────────────────────────┘
```

**分工原则**：纯逻辑在 Vue 前端实现；触达系统边界（剪贴板、窗口、钩子、SendInput）由 C# 服务实现；第三方 HTTP + 密钥在宿主侧保管，密钥永不进入渲染进程。

## 功能总览（141 页）

| 分组 | 工具                                                                                                                                                                 |
| -- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 编码 | 字符编码对照（逐字符列出码点/\u 转义/HTML 实体/URL/UTF-8 字节/GBK 字节数，整串转义与反向还原、码点反查、ASCII 全表可搜索）、编码识别与修复（「浣犲ソ」「ä½ å¥½」类乱码自动诊断并按可信度排序给出修复候选，编码互转、BOM 检测/增删、十六进制字节透视与编码猜测）、Base64 加密/解密、URL 编码/解码、HTML 编码/解码、GZip 压缩/解压、Cron 表达式解析（两 Tab：反解——中文描述 + 下 N 次执行时间；构建——点选 秒/分/时/日/月/周 四种模式正向生成表达式 + 预览，日周互斥自动补 ?）、JWT 工具（两 Tab：验签——对称 HS256/384/512 与非对称 RS/PS/ES 全系列，支持 PEM 公钥 / JWK / JWKS、声明检查表 exp/nbf/iat/iss/aud + 时钟偏移容忍、头部风险提示 alg:none / 内嵌 jwk、可生成 RSA 密钥对演示；签发——HS 系列按 payload 生成 token，nbf/exp/iat 自动补（exp = 当前 + 1 小时），密钥长度不足时明确提示；token 三段异色预览，签发结果直接写回验签输入框，原「JWT 验签」页已并入此页、旧路由 /encoding/jwt-verify 自动跳转）、证书解析、JSON 格式化、JSON 差异对比（按键路径深比较：对象按键数组按索引，新增/删除/修改/类型变化四色差异树）、实体类生成（两 Tab：JSON 转代码 7 种目标语言；SQL 转实体——四种方言 CREATE TABLE 自动识别，生成 C#(SqlSugar)/Java/TypeScript/Go/Python）、JSONPath 查询（jsonpath-plus，输入即查询、命中列表 + 选中详情、常用表达式速查）、JSON/YAML 互转、XML/JSON 互转（fast-xml-parser：属性前缀/文本键/类型保持/标签名净化）、CSV/JSON 互转（手写 RFC 4180 状态机：引号内分隔符与换行、CRLF/LF/CR、类型推断、多分隔符）、文本对比（行级 + 字符级 LCS 双层 diff：并排/统一两种视图、只看差异、忽略行尾空白、统计条）、补丁生成与应用（标准 unified diff：LCS 生成 ± 上下文可调、解析任意 git diff 为 hunk 表、应用补丁带模糊定位与偏移报告、失败给出可读原因、一键反向补丁用于撤销）、OpenAPI 解析（Swagger v2 与 OpenAPI v3 双路归一：$ref/allOf 解引用、接口列表按 tag 筛选/搜索/隐藏废弃、参数/请求体/响应三视图 + 一键 cURL、数据模型展开、导出 Markdown）、HTTP 头诊断（CORS 全规则：ACAO/凭据/Allow-Methods/Vary/Max-Age，缓存语义 no-store vs no-cache/max-age/ETag，安全头 8 项 CSP/HSTS/X-Content-Type-Options… 各带建议与理由，Set-Cookie 的 Secure/HttpOnly/SameSite，技术栈泄露头扫描，可复制诊断报告）、SQL 方言互转（MySQL/PostgreSQL/SQL Server/Oracle 四方言：引号/分页/函数/布尔字面量互转，LIMIT↔OFFSET FETCH 自动补 ORDER BY，改动与警告双栏；WHERE 条件转 MongoDB 查询）、CSS 格式化、SQL 格式化、JS 格式化（Prettier：JS/TS/JSON 三种语言，缩进/引号/分号/行宽/尾逗号可调，语法错误带行列号与代码帧，拖入文件按扩展名自动切语言）、字符串工具、正则表达式、正则可视化（railroad 语法图：自写解析器 + SVG 布局，输入即渲染——序列/或分支/量词回环与旁路/分组框/锚点配色区分；分组前缀解析器不做语法警察，命名组 (?&lt;n&gt;/(?P&lt;n&gt;、前瞻后顾 (?= (?! (?&lt;= (?&lt;!、原子组 (?&gt;、内联标志 (?i)/(?i:…)、.NET 条件组、\p{…}/\P{…} 与无法归类的扩展分组一律照常出图而不报「无法解析」）、花样字转换（18 种 Unicode 变体：粗斜体/花体/空心体/哥特体/等宽/小型大写/全角/上下标/删除线等，输入即转换单击复制）、文本批量替换、UUID/密码生成器、开发者速查（四 Tab：HTTP 状态码 40+ 条 / User-Agent 12 条 / Content-Type 24 条 / MIME 类型查询，共用搜索、单击整行复制；原「MIME 类型查询」页已并入，旧路由 /utility/mime 自动跳转）、脚手架文件生成（.gitignore 按技术栈勾选合并去重；.env / .env.example 按服务分组勾选）、哈希生成器、加解密工具箱（WebCrypto 纯前端：AES-GCM/CBC 口令加密（PBKDF2 派生，轮次可调，盐/IV 自动输出带回解密）、RSA-OAEP 密钥对生成（1024-4096 位，SPKI/PKCS#8，Base64/Hex）与公钥加密私钥解密、SHA-1/256/384/512 文本哈希；口令与明文不出网不落盘）、UUID 生成器（两 Tab：UUID v1/v4/v7；假数据生成——姓名/手机号/邮箱/身份证（校验位正确仅测试用）/地址/公司/IPv4/日期，JSON/CSV/SQL INSERT 三种输出）、TOTP 动态验证码（哈希生成器页内 Tab：RFC 6238 + WebCrypto HMAC-SHA1/256/512，多账号圆环倒计时一键复制，密钥仅存本机）、IP 地址查询（本机公网 IP 一键获取 + 任意 IPv4 归属地/运营商/ASN/时区查询，三源自动回退 ipwho.is → ip-api.com → ipapi.co，全部免费无密钥）、网络唤醒（Wake-on-LAN：宿主 UDP 广播魔术包（6×FF+16×MAC，兼容三种 MAC 分隔写法），全网广播 + 各网卡定向广播、每地址连发 3 包抗丢包，常用机器列表本地保存一键唤醒，页面内附 BIOS/网卡开启条件说明）、Ping 网络测试（三 Tab：单次 Ping / 持续监控——复用宿主 ICMP 逐次探测，实时折线 + 丢包标红 + min/avg/max/丢包率统计 + CSV 导出；网速测试——Cloudflare speed 端点纯前端测速，202px 白色 SVG 三层圆环仪表盘分阶段推进（环外呼吸光晕缓慢发光、加速外环 + 空格键启停），延迟/抖动/下载/上传四指标 + 历史记录）、DNS 查询（DoH 直连公共解析器，四家自动回退 阿里 DNS → DNSPod → Cloudflare → Google：每家先 fetch，被 CORS/CSP 挡住时自动切 JSONP 独立通道，单条链路失败不影响出结果；查 A/AAAA/CNAME/MX/TXT/NS/SRV/SOA/CAA/PTR/HTTPS 记录，快捷类型标签一键查询、本次会话历史可点重查、结果标注实际生效的解析器，不经本机 DNS 便于排查解析与 CDN 生效）、IP 子网计算器（IPv4/CIDR：网络地址、掩码/反掩码、广播地址、可用范围与数量、私网/回环判定、按新前缀拆分子网预览，附 IP↔整数↔掩码位数换算小工具）、WebSocket 调试（默认 echo 地址 wss://echo.websocket.org；浏览器原生 WS 客户端：收发文本/JSON、消息时间轴方向配色、二进制 HEX 查看、心跳定时器、断线原因 code/reason 展示、最近地址快捷复连）、Markdown 编辑器（所见即所得/即时渲染/分屏预览三种模式，分屏预览下代码块 One Dark 卡片：三色圆点/语言标签/一键复制 + highlight.js 高亮，编辑态保持纯文本编辑外观，拖入 .md/.txt 载入，导出 .md / .html / PNG 图片）。以上文本类工具页（含 Base64、GZip、JWT、URL/HTML 编码、字符串工具、正则表达式、JS/CSS/SQL 格式化、JSON 格式化、JSON/YAML、JSON 转代码）均支持文件一键拖入载入（`v-drop-load` 全局指令：按扩展名过滤、悬停高亮遮罩、宿主内走 C# 读文件保证编码正确）。JS/CSS/SQL/XML/JSON 五个格式化页，以及 JSON/YAML 互转、实体类生成页（JSON 转代码 / SQL 转实体）、单位换算大全（长度/重量/面积/体积/速度/压力/功率/能量/存储/角度/时间 11 域系数表换算 + 人民币数字大写（负数/零/角分处理）+ 英文大小写八种命名风格互转 + 在线汇率（frankfurter.app 免费无密钥，离线缓存上次汇率））、Unix 权限计算器（755 ↔ rwxr-xr-x 双向换算、setuid/setgid/sticky、chmod 数字与符号两种命令输出、常用权限速查点选回填）、连接串解析器（URL 式与 Server=...;Uid=... 键值式两类格式，识别 MySQL/PostgreSQL/SQL Server/MongoDB/Redis 等，密码自动打码一键显示，附加参数表，支持反向拼装复制）、JWT 页的头部/负载框，输入与输出编辑器均为 CodeMirror 6（`CodeEditor` 组件：语法高亮按语言懒加载共 12 种（JS/TS/JSON/YAML/CSS/XML/SQL/C#/Java/C++/Go/PHP）、行号、括号匹配、代码折叠、Ctrl+F 搜索，暗色 One Dark / 亮色 GitHub 双色板跟随主题）、Hosts 编辑器（读写 System32\drivers\etc\hosts：条目表格启停开关（行前 #）/备注、注释行原样保留、保存确认后可选 ipconfig /flushdns，非管理员走临时文件 + cmd copy + runas 弹 UAC，另有「保存上方原文」直改模式）、HTTP Mock 服务（宿主 TcpListener 手写 HTTP 仅绑回环：规则 CRUD（方法/路径/状态码/延迟/响应头/响应体）、前缀最长匹配分发、规则 JSON 导入导出与 localStorage 持久化、请求日志 2s 轮询环形 200 条、一键复制 BaseURL，联调第三方回调/模拟接口用）、番茄计时器（专注/短休/长休循环 SVG 圆环倒计时，基于时间戳防休眠漂移，WebAudio 提示音 + 弹层提醒 + 标题栏 (MM:SS) 倒计时；圆环按阶段取渐变（专注橙/短休绿/长休蓝紫）、60 段刻度环缓慢自转、进度弧带弧头高光跟随、运行中双层呼吸波纹，最后 60 秒整体脉冲提醒并转红，圆心显示今日已完成轮数，尊重 prefers-reduced-motion；每日完成数与时长设置本地保存）、二维码批量生成（多条内容循环走宿主 ZXing 出 QR 网格预览，尺寸/边距/纠错级别可调，一键导出所选目录逐张落 PNG，支持从剪贴板多行导入）、服务与计划任务（Windows 服务 ServiceController 全量列表搜索 + 启动/停止/重启确认执行；计划任务走 schtasks CSV 解析，立即运行/结束/启用/禁用/删除）、IEEE754 浮点查看（float32/64 十进制 ↔ 位模式互拆：符号/指数/尾数三段可视化、十六进制位串、规格化/非规格化/NaN/±∞ 判定，位模式或 HEX 反解十进制）、九宫格切图（Canvas 四边切割线 + 3×3 网格预览实时出片，均分/居中方形预设，JSZip 打包下载或导出到宿主所选目录）、EXIF 查看/隐私清除（自写 JPEG EXIF 解析：相机/时间/GPS（度分秒转十进制坐标）/作者等逐条列出，敏感项标红，清除=重写字节流剥离 APP1(EXIF/XMP)/APPn/COM 无损保存）、日历信息（lunar-typescript 月历：农历/干支/生肖星座/节气/法定节假日调休班休标记/宜忌/彭祖百忌/五行值神，点选任意日看详情）、PDF 工具箱（pdf-lib 纯前端：多文件按列表顺序合并、单文件拆单页、勾选页导出/另存到宿主目录、逐页旋转 90°、上下移排序，全程本机处理）、拼音/简繁转换（pinyin-pro 整句多音字匹配：声调符号/数字/无声调、ü→v、首字母模式、逐字分段对齐；opencc-js 大陆/台湾/香港简繁互转含词汇级转换）、快捷键速查（Windows 系统/通用编辑/VS Code/Visual Studio（含 2022·2026）/WPF DataGrid/浏览器/终端 Cmd/Office WPS/SqlSugar SQL 九组 170+ 条静态数据，搜索跨全部组并标注命中来源分组、单击行复制，按键列 sticky 固定、超宽可左右滚动）、CSS 渐变生成器（线性/径向/圆锥三种：色标增删拖位、透明度、角度/圆心/形状、自动按位置排序，输出 CSS 与 Tailwind 任意值，六套预设）、CSS 动画生成器（淡入/滑入/缩放/旋转/弹跳/抖动/脉冲/翻转/模糊聚焦 10 种预设：时长/延迟/贝塞尔曲线/重复/方向/填充可调，实时预览 + @keyframes 与 animation 简写输出）、图片拼接（纵向长图/横向/九宫格三种排版，统一宽高/间距/边距/圆角/背景可调，实时预览，导出 PNG 或另存宿主目录）、域名 Whois 查询（宿主 TCP 43 直连：先问 whois.iana.org 拿权威服务器再查一次，支持域名与 IP，自动剥离 http:// 与路径；结果按「键: 值」结构化，注册商/创建/到期（含剩余天数）/状态/DNS/注册人国家等高亮，可切原文视图。浏览器发不出裸 TCP 故必须走宿主）、HTML 富文本清理（DOMParser 惰性文档 + 白名单清洗：删除 script/style/iframe/object/embed/form/svg，剥离 on* 事件与 srcdoc/formaction，URL 协议白名单拒 javascript:/data:，外链自动 noopener noreferrer；三档模式（基础白名单/保留安全标签/仅文本）+ 保留链接/图片/style 开关，输出安全 HTML、纯文本、Markdown 近似与清洗量统计）、Git 命令速查（初始化/提交/分支/历史/撤销/冲突/标签/配置八组 70+ 条，跨组搜索、危险命令标红、单击复制）、Linux 命令速查（文件目录/查找搜索/文本处理/权限用户/进程作业/磁盘系统/网络/压缩传输/Shell 技巧九组 130+ 条，跨组搜索、危险命令标红、单击复制）、邮编查询（内嵌地级市中心局码表：6 位码反查省/市/区并对未收录码按前缀就近归判、地区名正查（省/市/区任一命中）、按省份浏览，附六位编码规则说明，纯前端离线可用）、浏览器书签读写（已并入「管理 → 书签管理」的第二个 Tab：只读解析 Edge/Chrome/Brave/Vivaldi/Opera/360 极速/QQ 七种 Chromium 系浏览器的原生 Bookmarks JSON（同一份格式，差别只在安装目录与 profile 目录名），书签栏/其它/移动端三层树、按文件夹分组、搜索、复制 URL、导出 CSV、重复 URL 检测、域名 Top 12，并支持一键导入到「我的书签」；Profile 自动枚举，不写入浏览器自己的书签库）、图片格式转换（等尺寸不缩放不加水印，批量 PNG/JPEG/WebP 互转，复用压缩页 Canvas 链路：EXIF 方向自动修正、转 JPEG 透明底色可选，拖入或宿主选图、按新参数一键重转、导出到目录或浏览器下载，GIF 仅取首帧）、大文件切分/合并（已下线：宿主按字节切块 .part001… + splitinfo.json 清单、SHA-256 校验那套方案定稿后决定不做，路由 /utility/file-split 与导航入口一并移除，代码保留在 git 历史中可随时捡回）、网站压力测试（宿主 SocketsHttpHandler 并发池突破浏览器每域 6 连接限制：并发/时长/超时/自定义头与请求体可调，实时快照 QPS·成功失败·平均延迟，报告含 P50/P90/P99 分位、延迟直方图、状态码与错误类型分布；强制「仅压测自有服务」确认，不跟重定向不带 Cookie，页面卸载自动停止）、SSH/SFTP 客户端（宿主 SSH.NET：密码/私钥登录、known_hosts 指纹校验（首次信任/变化拒绝可 forceTrust 覆盖）、xterm.js 终端 500ms 轮询增量输出、SFTP 惰性独立通道——浏览/上传/下载/新建目录/删除（非空目录拒删）、页面卸载自动断开）、数据库浏览（连接串粘贴即用自动识别六种数据库（复用 SqlSugar 与同步页同一套 DbType 映射）：表/视图列表筛选（斑马纹行、悬停生成 SELECT 模板）、表与字段注释自动从 information_schema/sys.extended_properties/USER_TAB_COMMENTS 补全、表数据方言分页预览（LIMIT/OFFSET FETCH/ROWNUM）、字段结构表、SQL 控制台（CodeMirror 语法高亮 + 表名/字段名/关键字补全）：只读模式白名单 SELECT/WITH/SHOW/DESCRIBE/EXPLAIN，读写模式额外放行 INSERT/UPDATE/DELETE/REPLACE/CREATE/ALTER/RENAME 并显示影响行数，DROP/TRUNCATE/GRANT 等始终拒绝、多语句拒绝，结果 500 默认/5000 硬上限截断、结果导出 CSV（UTF-8 BOM）、页面铺满自适应、全局字号设置（五档基准 12–16px：data-yd-font 档位由令牌层整体重算 --ydl-font-* 与 --el-font-size-*，层级关系人工定标不因放大而拉平，index.html 内联脚本防首帧跳变，localStorage 持久化，设置页实时预览所见即所得）、Base 家族编解码（Base32(RFC 4648 填充、容错忽略空白)/Base58(Bitcoin 字母表大数除法、前导零映射)/Base62(短链 ID)/Base85(Ascii85、z 压缩全零组、末尾截短)四族零依赖手写实现，UTF-8 严格解码兜底中文，美化⇄压缩双向、输出换到输入侧一键反转方向，实时转换显示膨胀率）、文本统计（Word 口径字数=汉字+英文词、字符/句子/段落/行、平均句长词长、空格数字标点分布、阅读时长（中 300 字英 200 词每分钟）、最长最短句、字符 Top 12（按码点聚合、悬停看 Unicode 码位），统计报告纯文本/Markdown/JSON 三格式一键复制）、GraphQL 格式化（零依赖手写分词：字符串/块串/注释整体保留，美化 2 空格缩进与压缩互转，结构校验（括号配对、字符串未闭合，报错带行号），操作/变量声明/Fragment/指令/别名五类信息自动提取，附六组语法速查卡）、CSS 变量管理（读取本应用当前主题下生效的全部 --el-*/--ydl-* 自定义属性：扫样式表规则枚举，色值项色块预览、点击行复制声明，关键字过滤，整组导出为 :root CSS 文本，切换主题后重新读取即得另一套值——做自己的主题当变量速查+取色板用） |
| 管理 | 进程管理、磁盘空间分析（squarified treemap 下钻 + 驱动器容量条 + 扫描中实时进度卡）、重复文件扫描（选目录只回填路径、须点「开始扫描」；按大小分组 → 首尾 64KB 哈希 → 全量 SHA-256 三层过滤，跳过系统/缓存目录与符号链接，扫描中实时显示当前目录/已扫文件数/进度条，建议保留正本一键选择，清理走回收站 SHFileOperation + FOF_ALLOWUNDO）、文件校验批量生成（选目录 → 宿主流式哈希（1MB 缓冲顺序读，MD5/SHA1/SHA256/SHA512 多算法可组合，文件数上限 2 万、单文件超限跳过不中断）→ 清单表格按算法切换 + 导出 CSV（UTF-8 BOM，可选仅单算法列或全部算法列）/ 复制 sha256sum 校验格式，发布安装包随包发布核对用）、环境变量可视化（进程/用户/系统三层分开列出、生效层标注与被覆盖提示、注册表读原始未展开值保留 %VAR% 引用、PATH 逐条体检：目录不存在/重复/含空格未加引号/非 ASCII/相对路径，同名命令冲突按 PATH 顺序标出生效项）、鼠标键盘录制（全局钩子录制 + SendInput 回放）、剪贴板历史、书签管理（两 Tab：我的书签——分类树 CRUD 与本地库维护；浏览器书签——读七种 Chromium 系浏览器并一键导入，详见编码类工具末尾说明）、启动项管理、注册表扫描、远程桌面、端口管理/转发、端口扫描（宿主三段式 PortScanStart/Status/Stop，不再触发 10s 桥超时，前端 450ms 轮询实时显示当前端口与进度）、数据库同步、二维码/条形码、时间戳工具、Android 证书生成、系统工具、取色工具、屏幕截图、GIF 录制、图片压缩与格式转换（WebP/JPEG/PNG/原图四档输出、参数变化 260ms 防抖自动重算预览（含水印实时呈现）、质量/最大边/水印（六位置 + 平铺）可调、EXIF 方向自动修正、批量处理、多张打包 zip 保存，全程本机 Canvas 不上传）、录屏、音乐播放器、音视频格式转换（已归入「媒体处理」组）、SVG 工具（三 Tab：可视化绘制——矩形/圆/椭圆/直线/自由画/文字六种工具，选中后拖动移动、8 向控制点缩放（Shift 等比）、Delete 删除、Ctrl+Z/Y 撤销重做，一键导出为 SVG 代码；预览——棋盘格底、缩放、img 隔离与内联双模式渲染；代码——手改源码并导出净化 SVG 与 1-4x PNG，自动去除 script 与事件属性防注入）、证件照制作（拖入照片拖拽/滚轮对齐、一寸/二寸/小二寸/签证等规格预设、白蓝红/自定义底色、简易纯色换底（容差可调）、一键抠除背景（从画面边缘 BFS 漫水扩散，纯前端不联网）、导出单张 PNG 与六寸排版照（一行四张含裁切虚线），全程本机 Canvas 不上传）、图片打码（Canvas 框选 + 画笔自由涂抹双工具（笔刷粗细 6-120px 可调），马赛克按块取均值/降采样模糊/纯色遮盖三种模式参数可调，撤销/清空/查看原图，导出 PNG 或复制剪贴板，敏感信息建议纯色遮盖）、世界时钟（IANA 时区卡片墙实时刷新、昼夜标识、按区域轮换六套淡背景色（跟随主题自动适配）、与北京时差、任意时区增删本地保存、时差换算按当地墙上时间正确处理夏令时）、代码截图（CodeShot：CodeMirror 高亮预览 + macOS 风格深色窗口卡，html2canvas 导出 PNG 可下载/复制剪贴板，1x-3x 清晰度）、AI 助手                       |
| 常用 | 概览、宿主桥接自检、设置（`appsettings.json` 唯一读写通道）                                                                                                                            |

更多能力：多开检测、系统托盘、全局热键、拖拽文件路径回填、自动更新、配置持久化（远程 TiDB / 本地 SQLite 可切换）。

**桌面化交互**：整体按桌面应用而非网页的规则交互 —— WebView2 已关闭缩放（Ctrl+滚轮 / 双指捏合 / Ctrl±）与触控板轻扫后退；前端补齐「外壳不可选中、内容可选中」的选择策略（输入框 / 代码 / 结果输出 / 表格单元格可选，侧栏、页头、按钮拖不蓝，Ctrl+A 只在内容区生效），文件拖到任何页面都不会触发「导航到文件」，右键交给 WebView2 原生菜单（自带「检查」，可直接定位到鼠标处元素；页面自有的右键菜单仍然优先）。列表数据统一奇偶行淡色斑马纹：`el-table` 全局生效，自绘列表给容器加 `.yd-zebra`（数据库同步任务列表、垃圾清理类别/明细、会话列表、按键脚本列表、部署步骤）；表格与列表的悬停色统一为比斑马纹深/亮一档的 `--el-fill-color`，四套主题下都是「底 < 斑马纹 < 悬停」。

## 快速开始

### 环境要求

- Windows 10 1809+ / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Node.js 18+（仅构建前端需要）

### 一键脚本

仓库根目录提供 4 个双击即用的批处理脚本（cmd 窗口全程中文提示，出错会暂停显示原因）：

| 脚本 | 作用 |
| -- | -- |
| `一键启动前端.bat` | 按需 `npm install` + 启动 Vite dev server（http://localhost:8868） |
| `一键启动宿主.bat` | `dotnet run`（Debug），宿主直连 dev server，探测不可达时自动回退到 web\ 产物 |
| `一键发布宿主.bat` | `dotnet publish -c Release -r win-x64 --self-contained false -p:WebBuildEnabled=true`，产物在 `publish\win-x64` |
| `一键发布前端.bat` | 按需 `npm install` + `npm run build`（颜色检查 + 类型检查 + vite build），产物在 `Yuandl.Web\dist` |

> 日常开发组合：先双击「一键启动前端」再「一键启动宿主」，改前端即保存即热更新；对外发包用「一键发布宿主」。

### 构建

```bash
# 1. 构建前端（产物复制进宿主）
cd Yuandl.Web
npm install
npm run build

# 2. 构建并运行宿主（仓库根目录）
dotnet build Yuandl.DevTools.sln -p:WebBuildEnabled=true
dotnet run --project Yuandl.DevTools
```

> 仅改动 C# 时可直接 `dotnet build Yuandl.DevTools/Yuandl.DevTools.csproj`（默认跳过前端以加速）。  
> 前端热更新：`npm run dev` 后以 `-p:SpaDevServerUrl=http://localhost:8868` 启动宿主。

### Markdown 编辑器的运行时资源（`.gitignore` 有例外）

Vditor 不是纯 npm 模块：i18n 文案、工具栏图标、lute 编译器、highlight.js 都在
**运行时**用 `addScript(cdn + '/dist/js/…')` 动态插入 `<script>`，默认指向
`https://unpkg.com`。外网不可达时初始化会静默卡住，Markdown 页整块空白。

本项目因此把这些文件随包发布：`Yuandl.Web/public/vditor/dist/`（约 7 MB，
排除 mathjax / mermaid / graphviz 三套重资源）。`npm run dev` 与 `npm run build`
都会先跑 `npm run vditor:assets`（`tools/sync-vditor-assets.mjs`）从
`node_modules/vditor/dist` **只覆盖不删除**地同步，前端再用
`src/utils/vditorAssets.ts` 拼出基于 `import.meta.env.BASE_URL` 的本地 cdn。

> `.gitignore` 的 `dist/` 规则会误伤这个目录，故显式加了
> `!Yuandl.Web/public/vditor/dist/` 例外 —— 该目录必须入库，否则 clone 下来
> Markdown 页会白屏。

### 前端自查工具（`Yuandl.Web/tools/`）

宿主带 `--webview2-debug-port=9222` 时可以用 CDP 驱动真实 WebView2 做端到端自查：

| 脚本 | 用途 |
| -- | -- |
| `cdp_check.py` | CDP 连接与事件收集（自动过滤 DevTools 目标，异常带栈顶帧与来源标记） |
| `check_all_pages.py [--skip N] [--limit N]` | 全站路由巡检：逐页导航，检查内容渲染 / 兜底页 / 致命错误 |
| `check_markdown_full.py` | Markdown 页深度自检：挂载、工具栏、输入统计、三模式切换、本地资源、控制台零错误 |

### 数据库配置

配置落点是 **`Yuandl.DevTools/appsettings.json`**（项目根目录，也是设置页读写的那一份）：设置页是它的唯一视图，数据库连接串、AI 密钥、工具路径、云音乐接口都在这里改。文件不存在时首次运行会从输出目录的种子自动补齐，也可以直接手写。

未配置数据库时应用回退为不可用态提示（不崩溃）。也可用环境变量 `YUANDL_DB_CONNECTION` / `YUANDL_DB_TYPE` 覆盖，避免密钥落盘；`YUANDL_CONFIG_DIR` 可整体接管配置落点（供 e2e 隔离实例使用）。

⚠️ **`appsettings.json` 已被 `.gitignore` 排除，请勿提交真实密钥。**

## 目录结构

```
Yuandl.ToolsApp.Vue/
├── Yuandl.DevTools/      # WPF 宿主（窗口/托盘/桥接/服务层）
│   ├── Bridge/           # 桥接域：shell / file / native / data / settings
│   ├── Services/         # 数据库、配置、键鼠会话、取色等服务
│   └── appsettings.json  # 配置（设置页的唯一视图，git-ignored）
├── Yuandl.Web/           # Vue 3 前端（141 个工具页面）
│   └── src/
│       ├── views/        # *View.vue 页面组件
│       ├── directives/   # 全局指令（v-drop-load 文件拖入载入等）
│       └── utils/        # 通用工具（codeBlockCard 代码块卡片装饰等）
├── Yuandl.Entity/        # 实体模型（SqlSugar）
├── Yuandl.Extensions/    # 扩展库（热键、合成输入、钩子）
├── Yuandl.Common/        # 公共基础库
├── tools/                # e2e 验证脚本（node --experimental-strip-types）
└── docs/                 # 架构设计文档
```

## 技术栈

| 层    | 技术                                                                     |
| ---- | ---------------------------------------------------------------------- |
| 宿主   | .NET 8 (WPF, x64) · WebView2 · SqlSugar ORM · NLog · Serilog           |
| 前端   | Vue 3 · TypeScript · Vite · Element Plus · Prettier（JS 格式化）· CodeMirror 6（代码编辑器）            |
| 桌面能力 | Win32 低层钩子 · SendInput · PaddleOCR · FFmpeg.NET · NAudio · OpenCvSharp |

## 自动发版

每次 push 到 `master`（含 PR 合并）自动构建并发行一个版本，配置在 `.workflow/master-pipeline.yml`。

**版本规则**

| 项             | 规则                                       | 示例        |
| ------------- | ---------------------------------------- | --------- |
| Tag / Release | `v0.1.<构建号>`                             | `v0.1.37` |
| 附件            | `yuandl-devtools-v0.1.<构建号>-win-x64.zip` | 解压即用的发布目录 |
| 版本说明          | 自动生成的 `CHANGELOG.md`（含最近提交记录）            | —         |

**启用步骤**

1. 开通 Gitee Go：仓库页 →「流水线」→ 开通（账号需绑定手机号）。免费额度：单仓库 200 分钟（永久）+ 个人/组织每月 500 分钟。
2. 纳管一台 **Windows** 构建机为执行机，并安装 .NET 8 SDK 与 Node.js 20+。
3. 在 Gitee Go 流水线编辑页给「构建与校验」阶段添加**代码源**（分支选 `master`）。
4. 提交任意改动到 `master`，流水线会自动构建 → 创建 Tag → 发行 Release 并上传 zip。

**为什么必须要 Windows 执行机**

本项目宿主是 WPF（`net8.0-windows`），属于 Windows 专有目标框架；而 Gitee Go 官方构建环境只有 Linux，官方 `.NET 构建` 插件无法编译 WPF 工程。因此要么自建 Windows 构建机接入 Gitee Go，要么改用下面的本地发版方式。

**降级方案（无 Windows 构建机时）**

在自有 Windows 机器上推送后执行同样的命令链发版：

```bash
git push origin master
dotnet publish Yuandl.DevTools/Yuandl.DevTools.csproj -c Release -r win-x64 ^
  --self-contained false -p:WebBuildEnabled=true -p:Version=0.1.<构建号> -o publish/win-x64
# 再用 Gitee OpenAPI 创建 Release：POST https://gitee.com/api/v5/repos/{owner}/{repo}/releases
```

> 说明：私有仓库的 Release 无法通过匿名 API 读取（Gitee 对私有仓库返回 404），客户端内自动更新需依赖公开仓库或用户手动下载 Release 包。

**故障绕行：`dotnet restore` 报 `Value cannot be null. (Parameter 'path1')`**

部分环境下 restore 会在 `NuGet.targets` 的 `_GetRestoreSettings` 目标上直接失败（实测 Git Bash 与 cmd 均复现，8.0.403 与 10.0.401 SDK 同样如此；覆盖 `TMP`/`TEMP`/`HOME`/`APPDATA`/`DOTNET_CLI_HOME`/`RestorePackagesPath`/`RestoreRootConfigDirectory` 均无效），而 `--no-restore` 编译完全正常。此时带 `-r win-x64` 的 publish 会因 `NETSDK1047`（资产文件没有 win-x64 目标）失败。可按下列步骤产出等价发布包：

1. `dotnet publish Yuandl.DevTools\Yuandl.DevTools.csproj -c Release --no-restore --self-contained false -p:WebBuildEnabled=false -o <临时目录>`（**不带 `-r`**）
2. 以现有 `publish/win-x64` 为基底，覆盖其中的 `Yuandl.*.dll` 与 `.pdb`（业务代码全在这里）
3. 把临时目录中「基底目录没有的托管 dll」补进基底，并把它们的 `libraries` / `targets` 条目从临时目录的 `deps.json` 注入基底的 `deps.json`
4. **保留基底的原生 dll**（`WebView2Loader.dll`、`e_sqlite3.dll`、`OpenCvSharpExtern.dll`、`opencv_videoio_ffmpeg4100_64.dll`、`Microsoft.Data.SqlClient.SNI.dll`）与 apphost `exe` —— 它们只出现在带 RID 的产物里
5. 校验：`deps.json` 引用的文件全部存在，且 `Yuandl.DevTools.exe --selftest` 输出以「能读到这一行说明全程未崩溃」结束

> `deps.json` 里登记的库与实际目录必须一致，否则运行期会出现「找不到程序集」。新增 NuGet 引用后务必走这条流程补齐。

## 参与贡献

1. Fork 本仓库并新建分支
2. 提交前运行 `vue-tsc --noEmit` 与 `npm run gate:menu`
3. 新增页面请同步更新 `router/index.ts`、`src/navigation/menu.ts` 与 `src/locales/pages/routeTitles.ts`（三者的 route / titleKey / groupKey 由门禁脚本交叉校验）
4. 发起 Pull Request

## 赞助支持

如果这个工具箱对你有帮助，欢迎请作者喝杯咖啡 ☕（开发持续进行中）

| 微信   | 支付宝   |
| ---- | ----- |
| 微信赞助 | 支付宝赞助 |

## 许可证

[MIT License](./LICENSE) —— 可自由用于个人与商业项目，请保留版权声明。
