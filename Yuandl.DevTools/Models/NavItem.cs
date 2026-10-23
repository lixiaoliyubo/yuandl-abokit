namespace Yuandl.DevTools.Models;

/// <summary>侧边导航项。</summary>
/// <param name="Title">显示文本。</param>
/// <param name="Route">前端路由（hash 路由的 path，如 <c>/bridge</c>）。</param>
/// <param name="Icon">Segoe MDL2 Assets 字形（十六进制 Unicode，如 <c>E80F</c>）。</param>
public sealed record NavItem(string Title, string Route, string Icon);

/// <summary>侧边导航分组（二级菜单的父节点）。</summary>
/// <param name="Title">分组标题。</param>
/// <param name="Icon">分组图标（Segoe MDL2 Assets 字形）。</param>
/// <param name="Items">子导航项。</param>
public sealed record NavGroup(string Title, string Icon, IReadOnlyList<NavItem> Items);

/// <summary>
/// 侧边导航集合（二级：分组 → 子项）。
/// </summary>
/// <remarks>
/// ⚠️ 当前**手工维护**，与前端 <c>src/router/index.ts</c> 必须成对更新
/// （漏改表现为"原生菜单点不到新页面"，但直接改 hash 仍能进入）。
/// 阶段 3 起按方案 §6.2 改为由前端路由表驱动，消除这处重复。
/// </remarks>
public static class NavItems
{
    public static readonly IReadOnlyList<NavGroup> Groups =
    [
        new NavGroup("常用", "\uE80F",
        [
            new NavItem("概览", "/", "\uE80F"),
            new NavItem("宿主桥接自检", "/bridge", "\uE71B"),
            new NavItem("设置", "/settings", "\uE713"),
            // E8AD = ArrowUpRight（指向箭头）：CSS 变量"引用/取值"语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("CSS 变量管理", "/utility/css-vars", "\uE8AD"),
        ]),
        new NavGroup("编码", "\uE943",
        [
            new NavItem("Base64 加密/解密", "/encoding/base64", "\uE8A5"),
            // E8EF = Calculator（计算器）：Base 族"进制换算"语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("Base 家族编解码", "/encoding/base-family", "\uE8EF"),
            new NavItem("URL 编码/解码", "/encoding/url", "\uE774"),
            new NavItem("HTML 编码/解码", "/encoding/html", "\uE943"),
            // E774 = Globe（地球）：域名注册信息查询语义；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("域名 Whois 查询", "/debugging/whois", "\uE774"),
            // E8A5 复用（Page）：HTML 清理是"文档净化"语义，与 JSON Schema 同码位复用。
            new NavItem("HTML 富文本清理", "/encoding/html-sanitize", "\uE8A5"),
            new NavItem("GZip 压缩/解压", "/encoding/gzip", "\uE74D"),
            new NavItem("Cron 表达式解析", "/encoding/cron", "\uE823"),
            new NavItem("JWT 解密/加密", "/encoding/jwt", "\uE72E"),
            // E895 = Sync（双向循环箭头）：取"编码来回转/修复"语义；
            // 码位已用 fontTools 核实存在于 segmdl2.ttf 的 cmap（非豆腐块）。
            new NavItem("字符编码对照", "/encoding/char-code", "\uE943"),
            new NavItem("编码识别与修复", "/encoding/fix", "\uE895"),
            // E8F1 = 并排两块（对照）：批量分段探测的"逐段对照"语义；码位已经 cmap + PIL 实绘核实存在。
            new NavItem("文本编码批量探测", "/encoding/detect", "\uE8F1"),
            new NavItem("证书解析", "/encoding/certificate", "\uE72E"),
            // \uED14 = Segoe MDL2 Assets 的 QRCode 字形（已用 tools/check-glyphs.py 核过 cmap）
            new NavItem("二维码/条形码", "/encoding/qrcode", "\uED14"),
            // ED14 复用（与二维码/条形码同码位）：批量生成同为"二维码"语义，换新码位有豆腐块风险。
            new NavItem("二维码批量生成", "/encoding/qr-batch", "\uED14"),
            // EA18 = Shield（盾牌）：验签是"证明没被篡改"语义；码位已经 cmap + PIL 实绘核实存在。
            new NavItem("JWT 验签", "/encoding/jwt-verify", "\uEA18"),
        ]),
        new NavGroup("字符串", "\uE8A1",
        [
            new NavItem("字符串工具", "/string/utilities", "\uE8A1"),
            new NavItem("正则表达式", "/string/regex", "\uE7A7"),
            // E964 = 芯片（Processor）：正则"编译成目标语言代码"语义；码位已经 cmap + 实绘核实存在。
            new NavItem("正则代码生成", "/string/regex-codegen", "\uE964"),
            // E8AB = 双向箭头拆成多分支的"分叉"形态，取"铁路图分叉"语义；码位已核实存在。
            new NavItem("正则可视化", "/string/regex-viz", "\uE8AB"),
            // E70B = Edit（铅笔）：花样字"美化文字"语义；码位经 cmap 核实存在（Markdown 编辑同码位复用）。
            new NavItem("花样字转换", "/string/fancy-text", "\uE70B"),
            // E8D9 = Font（字）：拼音与简繁同为"文字处理"语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("拼音/简繁转换", "/string/pinyin", "\uE8D9"),
            new NavItem("本文批量替换", "/string/text-replace", "\uE8AB"),
            new NavItem("字符串转义", "/string/escape", "\uE8CB"),
            // E8FD = List（三行清单）：取"逐行对比"语义；码位经 fontTools 核实存在。
            new NavItem("文本对比", "/string/text-diff", "\uE8FD"),
            // E15E = Wrench（扳手）：补丁"打补丁/修补"语义；码位已经 cmap + PIL 实绘核实存在。
            new NavItem("补丁生成与应用", "/string/patch", "\uE15E"),
            // \uE720 = Segoe MDL2 Assets 的 Microphone 字形（已用 tools/check-glyphs.py 核过 cmap）
            new NavItem("文本转语音", "/string/texttospeech", "\uE720"),
            // E9D2 = AreaChart（折线图）：文本统计"数据画像"语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("文本统计", "/string/text-stats", "\uE9D2"),
        ]),
        new NavGroup("数据格式", "\uE8A5",
        [
            new NavItem("JSON 格式化", "/dataformat/json", "\uE8A5"),
            // ECAA = Layout（拼块布局）：GraphQL 查询的"字段拼块选择集"语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("GraphQL 格式化", "/dataformat/graphql", "\uECAA"),
            // E8FD = List（带缩进的查询结果列表）：取"JSONPath 命中列表"语义。
            new NavItem("JSONPath 查询", "/dataformat/json-path", "\uE8FD"),
            new NavItem("XML 格式化", "/dataformat/xml", "\uE8A5"),
            // E9D9 = Diagnostic（带脉搏线的文档）：接口文档"给接口做体检"语义；
            // 码位已经 cmap + PIL 实绘核实存在（与"调试"分组图标同码位复用）。
            new NavItem("OpenAPI 解析", "/dataformat/openapi", "\uE9D9"),
            // F156 = LayerDiagonal（层叠片）：HTTP 头逐层（CORS/缓存/安全）体检语义；
            // 码位已经 cmap + PIL 实绘核实存在。
            new NavItem("HTTP 头诊断", "/dataformat/http-headers", "\uF156"),
            new NavItem("SQL 格式化", "/dataformat/sql", "\uE7C3"),
            // E8AB = 双向箭头：方言互转语义（目录对比 / JSON-YAML 互转同码位复用）；码位已核实存在。
            new NavItem("SQL 方言互转", "/dataformat/sql-dialect", "\uE8AB"),
            new NavItem("CSS 格式化", "/dataformat/css", "\uE790"),
            // E790 复用（Brush）：CSS 渐变/动画同为「样式生成」语义，换新码位有豆腐块风险。
            new NavItem("CSS 渐变生成器", "/dataformat/css-gradient", "\uE790"),
            // E916 = Play（播放）：动画预览语义；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("CSS 动画生成器", "/dataformat/css-anim", "\uE916"),
            // E943 = Code（尖括号）：取"源码"语义，与 HTML 编码共用码位（已核实存在）
            new NavItem("JS 格式化", "/dataformat/js", "\uE943"),
            // E70B = Edit（铅笔）：Markdown 编辑语义；码位经 cmap 核实存在（非豆腐块）
            new NavItem("Markdown 编辑器", "/dataformat/markdown", "\uE70B"),
            // E8FD = List（多行清单）：Markdown 表格行语义；码位已核实存在（文本对比同码位复用）。
            new NavItem("Markdown 表格生成", "/dataformat/md-table", "\uE8FD"),
            // E8E5 = Page（单页文档）：PDF 文档处理语义；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("PDF 工具箱", "/dataformat/pdf-toolbox", "\uE8E5"),
        ]),
        new NavGroup("转换", "\uE8AB",
        [
            new NavItem("数字进制转换", "/converters/number-base", "\uE8EF"),
            // E8EF 复用（与数字进制同码位）：浮点位模式同为"数字底层表示"语义，换新码位有豆腐块风险。
            new NavItem("IEEE754 浮点查看", "/converters/float754", "\uE8EF"),
            // E8D7 = Calculator：单位换算"按计算器"语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("单位换算大全", "/converters/unit-convert", "\uE8D7"),
            // 两 Tab：JSON 转代码 / SQL 转实体；标题从「JSON 转实体类」扩展为「实体类生成」
            new NavItem("实体类生成", "/converters/json-to-code", "\uE943"),
            new NavItem("JSON / YAML 互转", "/converters/json-yaml", "\uE8AB"),
            // E8A5 = Page（单页文档）：Schema 是"数据的说明书"；码位已核实存在（与 JSON 格式化复用）。
            new NavItem("JSON Schema 生成与校验", "/converters/json-schema", "\uE8A5"),
            // E7C3 = 空白文档：YAML 格式化"重排版"语义；码位已经 cmap + 实绘核实存在。
            new NavItem("YAML 格式化", "/converters/yaml-format", "\uE7C3"),
            // E80A = Table（网格表）：取"表格数据"语义；码位经 fontTools 核实存在。
            new NavItem("XML / JSON 互转", "/converters/xml-json", "\uE80A"),
            new NavItem("CSV / JSON 互转", "/converters/csv-json", "\uE9F9"),
            // E8B9 = Picture（图片）：码位已用 tools/check-glyphs.py 核实存在（非豆腐块）。
            new NavItem("Ico 转换", "/converters/ico", "\uE8B9"),
            // E714 = Video（视频）：取"视频"这一最近语义；
            // 码位已用 tools/check-glyphs.py E714 核实存在于 segmdl2.ttf 的 cmap（非豆腐块）。
            new NavItem("音视频格式转换", "/converters/ffmpeg", "\uE714"),
        ]),
        new NavGroup("工具", "\uE9F5",
        [
            new NavItem("UUID 生成器", "/utility/uuid", "\uE8C8"),
            new NavItem("密码生成器", "/utility/password", "\uE72E"),
            // E72E = Lock 复用（密码生成器/JWT 同码位）：加解密同属"锁住数据"语义。
            new NavItem("加解密工具箱", "/utility/crypto-toolbox", "\uE72E"),
            new NavItem("哈希生成器", "/utility/hash", "\uE8A5"),
            // EB9F = Photo（带山与太阳的相片）：Base64 图片互转语义；
            // 码位已用 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("Base64 图片转换", "/utility/base64-image", "\uEB9F"),
            // E8CB = TwoBars ascending（阶梯条）：文本排序/统计语义；
            // 码位已经 cmap 核实存在并实绘确认（非豆腐块）。
            new NavItem("文本排序去重", "/utility/text-sort", "\uE8CB"),
            // E71D = 带勾多行清单：URL 拆成"协议/主机/参数表"逐项核对语义；码位已经 cmap + 实绘核实存在。
            new NavItem("URL 解析与构建", "/utility/url-parser", "\uE71D"),
            new NavItem("MIME 类型查询", "/utility/mime", "\uE8A5"),
            // E9F9 = Document with chart（速查卡片）：取"查表"语义；码位经 fontTools 核实存在。
            new NavItem("开发者速查", "/utility/cheat-sheet", "\uE9F9"),
            // E8FD = List（多行清单）：取"差异清单"语义；码位已核实存在（文本对比同码位复用）。
            new NavItem("JSON 差异对比", "/dataformat/json-diff", "\uE8FD"),
            // E82D = ReadingList（清单本）：取"模板清单"语义；码位经 fontTools 核实存在。
            new NavItem("脚手架文件生成", "/utility/scaffold", "\uE82D"),
            new NavItem("时间戳工具", "/utility/timestamp", "\uE823"),
            // E8BF = Calendar（日历带周条）：日期区间计算语义；
            // 码位已经 cmap 核实存在并实绘确认（非豆腐块）。
            new NavItem("日期区间计算", "/utility/date-calc", "\uE8BF"),
            // E823 = Clock（时钟）：世界时钟语义（时间戳工具同码位复用）。
            new NavItem("世界时钟", "/utility/world-clock", "\uE823"),
            // E823 复用（Clock，与世界时钟同码位）：番茄钟同为"时间"语义，换新码位有豆腐块风险。
            new NavItem("番茄钟", "/utility/pomodoro", "\uE823"),
            // E787 = Calendar（日历）：日历信息语义；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("日历信息", "/utility/calendar", "\uE787"),
            // E799 = Keyboard（键盘）：快捷键速查语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("快捷键速查", "/utility/shortcuts", "\uE799"),
            // E943 复用（Code 尖括号）：Git 命令速查同为"敲命令"语义。
            new NavItem("Git 命令速查", "/utility/git-cheat", "\uE943"),
            // E756 = CommandPrompt（终端提示符窗口）：Linux 命令速查"进终端敲命令"语义；
            // 码位经 cmap + PIL 实绘核实存在（非豆腐块），与 E943（Code 尖括号）区分。
            new NavItem("Linux 命令速查", "/utility/linux-cheat", "\uE756"),
            // E707 = MapPin（地图定位针）：邮编查询"按地区定位"语义；
            // 码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("邮编查询", "/utility/postal-code", "\uE707"),
            // E728 = FavoriteStar（空心星标）：浏览器书签即"星标收藏"语义；
            // 码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("浏览器书签浏览", "/utility/browser-bookmarks", "\uE728"),
            // E8C6 = Cut（剪刀）：大文件切分"剪成多块"语义；
            // 码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("大文件切分/合并", "/files/file-split", "\uE8C6"),
            // E8E5 = 文件+上箭头（导出/转换语义）：图片格式转换"换一种文件格式"；
            // 码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("图片格式转换", "/mediaing/image-convert", "\uE8E5"),
            // E9D9 = 折线统计图：压测"吞吐/延迟曲线"语义；
            // 码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("网站压力测试", "/debugging/stress-test", "\uE9D9"),
            new NavItem("剪贴板历史", "/utility/clipboard", "\uE77F"),
            new NavItem("Android 证书生成", "/utility/android-keytool", "\uE72E"),
            // E8EA = CellPhone（手机）：取"Android 设备"这一最近语义；
            // 码位已用 tools/check-glyphs.py 核实存在于 segmdl2.ttf 的 cmap（非豆腐块）。
            new NavItem("ADB 工具", "/utility/adb", "\uE8EA"),
            // E8D2 = Font（"A"A 字偶）：字体预览语义；E81E = Layers（三层叠片）：放大镜像素网格语义。
            // 两个码位均已用 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("字体预览与放大镜", "/utility/font-zoom", "\uE8D2"),
            // E8EF = Switch（双向）：数字 755 ↔ rwxr-xr-x 双向换算语义（数字进制转换同码位复用）。
            new NavItem("Unix 权限计算器", "/utility/permission-calc", "\uE8EF"),
            // E753 = Database：连接串是"连数据库的钥匙"；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("连接串解析器", "/utility/conn-string", "\uE753"),
        ]),
        new NavGroup("调试", "\uE9D9",
        [
            // E724 = Send（纸飞机）：取"发出请求"的最近语义；码位已用 tools/check-glyphs.py E724 核实存在。
            new NavItem("API 客户端", "/debugging/api-client", "\uE724"),
            new NavItem("Ping 网络测试", "/debugging/ping", "\uE968"),
            // E7F4 = NetworkServer（服务器节点）：对目标主机扫端口语义；
            // 码位已经 cmap 核实存在并实绘确认（非豆腐块）。
            new NavItem("端口扫描", "/debugging/port-scan", "\uE7F4"),
            // E7BA = Send (filled)（实心纸飞机）：HTTP 报文收发语义，与 API 客户端的 E724 同源区分；
            // 码位已经 cmap 核实存在并实绘确认（非豆腐块）。
            new NavItem("HTTP 报文解析", "/debugging/http-message", "\uE7BA"),
            new NavItem("常用颜色", "/debugging/color", "\uE790"),
            // EF3C = Eyedropper（吸管）：渲染成吸管已用 PIL + segmdl2.ttf 实绘确认；码位已经 cmap 核实存在。
            new NavItem("取色工具", "/debugging/color-picker", "\uEF3C"),
            new NavItem("Socket 调试", "/debugging/socket", "\uE839"),
            new NavItem("MQTT 测试", "/debugging/mqtt", "\uE71B"),
            // E945 = Globe（地球仪）：DNS 域名解析语义；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("DNS 查询", "/debugging/dns-query", "\uE945"),
            // E968 复用（Ping 同码位）：IP 归属地查询同属"网络探测"语义。
            new NavItem("IP 地址查询", "/debugging/ip-lookup", "\uE968"),
            // E7E8 = PowerButton（电源键）：远程开机语义；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("网络唤醒", "/debugging/wake-on-lan", "\uE7E8"),            // E81E = Layers（三层叠片）：拆分子网语义；码位经 cmap + PIL 实绘核实存在。
            new NavItem("IP 子网计算器", "/debugging/ip-calc", "\uE81E"),
            // E839 = Ethernet：与 Socket 调试同"链路收发"语义复用（换新码位有豆腐块风险）。
            new NavItem("WebSocket 调试", "/debugging/ws-debug", "\uE839"),            // 字形沿用 E839（Ethernet）：两者同为"端口/链路"语义，
            // 且该码位已验证可在 Segoe MDL2 Assets 下正常渲染（换新码位有豆腐块风险）。
            new NavItem("串口调试", "/debugging/serial", "\uE839"),
            // E895 = Sync（环状双向箭头）：取"同步"语义；
            // 已核过 C:\Windows\Fonts\segmdl2.ttf 的 cmap 确认该码位存在（非豆腐块）。
            new NavItem("数据库同步", "/debugging/database-sync", "\uE895"),
            // E8AB = Switch（交换机）：取"交换机端口面板"这一最近语义；
            // 已核过 segmdl2.ttf 的 cmap 确认该码位存在（非豆腐块）。
            new NavItem("端口管理", "/debugging/port-manager", "\uE8AB"),
            // E704 = InternetSharing（连接共享）。转发即"把本地端口共享到远端"；
            // 同上一并经 cmap 核实存在。
            new NavItem("端口转发", "/debugging/port-proxy", "\uE704"),
            // E770 = SetUp（齿轮加号）：取"安装/配置"这一最近语义；
            // 码位已用 tools/check-glyphs.py E770 核实存在于 segmdl2.ttf 的 cmap（非豆腐块）。
            new NavItem("前端环境部署", "/debugging/front-env", "\uE770"),
            // E70F = Edit（铅笔）：编辑系统 Hosts 文件语义；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("Hosts 编辑器", "/debugging/hosts-editor", "\uE70F"),
            // E7F4 = MapLayers（多层）：Mock 规则前缀匹配分发语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("HTTP Mock 服务", "/debugging/mock-server", "\uE7F4"),
            // E756 = CMD（命令行窗口 "C://"）：SSH 远程终端语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("SSH/SFTP 客户端", "/debugging/ssh", "\uE756"),
            // E968 = Server（服务器机架）：数据库只读浏览语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("数据库只读浏览", "/debugging/db-browse", "\uE968"),
        ]),
        new NavGroup("管理", "\uE713",
        [
            new NavItem("系统工具", "/management/system-tool", "\uE713"),
            // E8BD = Message（对话气泡）：取"消息"这一最近语义；
            // 码位已用 tools/check-glyphs.py E8BD 核实存在于 segmdl2.ttf 的 cmap（非豆腐块）。
            new NavItem("AI 助手", "/management/chat", "\uE8BD"),
            new NavItem("启动项管理", "/management/win-startup", "\uE8AB"),
            new NavItem("注册表扫描", "/management/registry-scan", "\uE7A7"),
            new NavItem("进程管理", "/management/process", "\uE7C8"),
            // E7C9 = TouchPointer（触摸指针）：Segoe MDL2 Assets 无"鼠标指针"单字形，
            // 取"指针设备"这一最近语义；码位已用 tools/check-glyphs.py 核实存在（非豆腐块）。
            new NavItem("鼠标键盘录制", "/management/mouse-key", "\uE7C9"),
            new NavItem("远程桌面", "/management/remote-desktop", "\uE7F8"),
            new NavItem("软件管理", "/management/soft-manage", "\uE74C"),
            // E713 = Settings（齿轮）：系统服务与计划任务管理语义；码位经 fontTools 读 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("服务与计划任务", "/management/win-services", "\uE713"),
            new NavItem("文件搜索", "/management/file-search", "\uE721"),
            // E8AB = 双向箭头：两棵目录树互比语义（转换分组的 JSON/YAML 互转同码位复用）；码位已核实存在。
            new NavItem("目录对比", "/management/directory-diff", "\uE8AB"),
            // EB05 = 饼图：磁盘占用占比语义；码位已经 cmap + 实绘核实存在。
            new NavItem("磁盘空间分析", "/management/disk-usage", "\uEB05"),
            // F0E2 = GridTiles（田字格）：同内容"多份副本"语义；
            // 码位已经 cmap + PIL 实绘核实存在。
            new NavItem("重复文件扫描", "/management/duplicate-files", "\uF0E2"),
            // E81E = Layers（三层叠片）：进程/用户/系统三层环境变量语义；
            // 码位已经 cmap + PIL 实绘核实存在（与字体放大镜同码位复用）。
            new NavItem("环境变量", "/management/env-vars", "\uE81E"),
            // E8FD = List 复用（文本对比/JSON 差异同码位）：哈希清单是"逐文件勾选单"语义。
            new NavItem("文件校验批量生成", "/management/hash-list", "\uE8FD"),
            new NavItem("书签管理", "/management/bookmark", "\uE71B"),
            new NavItem("垃圾清理", "/management/junk-cleaner", "\uE74D"),
            new NavItem("系统优化", "/management/wins-optimizer", "\uE945"),
            // E9E9 = Slider（调节滑块）：全局字号档位调节语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("全局字号设置", "/management/font-scale", "\uE9E9"),
        ]),
        new NavGroup("媒体处理", "\uE714",
        [
            // E786 = Video（带播放键的画面框）：取"录制的活动画面"这一最近语义；
            // 两个码位均已用 tools/check-glyphs.py 核实存在，并经 PIL + segmdl2.ttf 实绘确认（非豆腐块）。
            new NavItem("GIF 录制", "/mediaing/gif", "\uE786"),
            // E9A6 = PhotoCollection（相框取景角）：压缩/裁剪"框住再收"语义；
            // 码位已经 cmap + PIL 实绘核实存在。
            new NavItem("图片压缩", "/mediaing/image-compress", "\uE9A6"),
            // E8D6 = MusicNote（双音符）：码位已经 cmap 核实存在并实绘确认（非豆腐块）。
            new NavItem("音乐播放器", "/mediaing/music", "\uE8D6"),
            // E722 = Camera（照相机）：码位已经 cmap 核实存在并实绘确认（非豆腐块）。
            new NavItem("截图工具", "/mediaing/screencut", "\uE722"),
            // E722 同码位复用：代码截图同为"截取画面成图"语义。
            new NavItem("代码截图", "/mediaing/code-shot", "\uE722"),
            // E714 = Video（摄像机）：取"摄像机"这一最近语义，与 GIF 录制的 E786（"活动画面框"）区分：
            // 本项是**视频录制**。码位已经 cmap 核实存在并实绘确认（非豆腐块）。
            new NavItem("录屏", "/mediaing/recorder", "\uE714"),
            // E8B9 = Picture（带山与太阳的相片）：矢量图形"画"语义（Ico 转换同码位复用）。
            new NavItem("SVG 工具", "/mediaing/svg-tool", "\uE8B9"),
            // EB9F = Photo：人像照片语义（Base64 图片转换同码位复用）。
            new NavItem("证件照制作", "/mediaing/id-photo", "\uEB9F"),
            // E9A6 复用（图片压缩同码位）：打码同属"框选后处理图片"语义；E733 经 cmap 核实不存在，弃用。
            new NavItem("图片打码", "/mediaing/image-mask", "\uE9A6"),
            // E80A 复用（Table 网格，与 XML/JSON 互转同码位）：九宫格切图同为"网格切分"语义。
            new NavItem("九宫格切图", "/mediaing/nine-slice", "\uE80A"),
            // E8B9 复用（Picture）：EXIF 是"图片元数据"语义，码位已核实存在。
            new NavItem("EXIF 查看/清除", "/mediaing/exif", "\uE8B9"),
            // E786 = Photo（照片）：图片拼接"多图合成一张"语义；码位经 cmap + PIL 实绘核实存在（非豆腐块）。
            new NavItem("图片拼接", "/mediaing/image-splice", "\uE786"),
        ]),
    ];

    /// <summary>平铺所有叶子导航项（供路由同步查找）。</summary>
    public static IEnumerable<NavItem> AllItems => Groups.SelectMany(group => group.Items);
}
