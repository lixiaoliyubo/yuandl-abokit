/**
 * 侧边导航常量 —— 菜单结构的**唯一权威**。
 * 🔴 这里**只有结构**（分组标识 / 路由 / 图标码位），**没有任何界面文案**：
 *    - 分组标题 → 词条 `pages.routeTitles.group.<groupKey>`
 *    - 菜单项标题 → 词条 `pages.routeTitles.<titleKey>`（由路由名派生，见 App.vue `routeTitle()`）
 *
 * 结构与文案分开的理由：界面语言由前端切换，宿主不该参与；
 * 而菜单结构只在前端维护一份，避免"宿主 NavItems + 前端常量"双源漂移。
 *
 * 图标码位沿用宿主 `Models/NavItem.cs` 里已验证过 cmap 的 Segoe MDL2 码位
 * （每个码位都经 fontTools 读 cmap + PIL 实绘核实存在，非豆腐块），
 * 格式为**十六进制串**（如 `E80F`），由 `glyphFromHex()` 还原成字形。
 */

/** 侧边菜单项定义 —— 不含任何界面文案 */
export interface MenuItemDef {
  /** 前端路由 path，如 `/encoding/base64` */
  route: string;
  /** Segoe MDL2 字形码位（十六进制串） */
  icon: string;
  /**
   * 桌面专属：web 端折进「桌面专属」分组（默认收起，点击提示需桌面版）。
   *
   * 🔴 登记口径是「**浏览器里跑不了**」，不是「还没迁移」：
   *    页面还依赖 Win32 / 子进程 / 宿主原生算法（直接引 `@/api/host`、
   *    `@/api/drop`、`@/api/appData`）就必须标；已改走 `@/api/web` 能力层
   *    （宿主可用则走宿主、浏览器自动降级）的页面一律不标。
   *    门禁 `tools/check-menu-hostonly.cjs` 会重扫源码交叉校验，漏标 / 错标都会拦下。
   */
  hostOnly?: boolean;
}

/** 侧边菜单分组定义 —— 不含任何界面文案 */
export interface MenuGroupDef {
  /** 分组稳定标识，对应词条 `pages.routeTitles.group.<groupKey>` */
  groupKey: string;
  /** Segoe MDL2 字形码位（十六进制串） */
  icon: string;
  /** 组内菜单项（顺序即展示顺序，不做二次排序） */
  items: MenuItemDef[];
}

/**
 * web 端「桌面专属」折叠分组。
 *
 * 浏览器直开（无宿主）时，`hostOnly` 的菜单项不在原分组里渲染，而是统一收进这一组
 * （默认收起、项置灰）。**不隐藏**：用户要能看到「桌面版还有这些工具」，
 * 这也是唯一的下载引导位。宿主环境下本分组不出现。
 *
 * 🔴 分组标题走词条 `pages.routeTitles.group.desktopOnly` —— 结构与文案分家。
 */
export const DESKTOP_ONLY_GROUP: MenuGroupDef = {
  groupKey: "desktopOnly",
  // E7F8 = Laptop：桌面端语义（与「远程桌面」同码位，此处按「本机桌面版」用）
  icon: "E7F8",
  items: [],
};

/**
 * 置顶的**独立**菜单项：不属于任何分组，直接渲染成一级菜单。
 *
 * 🔴 用户 2026-11-01：原来「首页」藏在「常用」分组里，而应用启动后第一眼就是首页，
 *    分组反而多出一层折叠动作。现在把它提到一级，并删掉「常用」分组：
 *      · 首页 → 一级项（本常量）
 *      · 设置 → 窗口右上角齿轮（`components/TitleBar.vue`）
 *      · 宿主桥接自检 / CSS 变量管理 → 从菜单隐藏（路由保留，仅调试直达）
 */
export const HOME_MENU_ITEM: MenuItemDef = { route: "/", icon: "E80F" };

/**
 * 全部菜单分组。
 *
 * 🔴 顺序即使用频率：编码 → 字符串 → 数据格式 → 转换 → 工具 → 调试 → 管理 → 媒体处理。
 * 与 `src/router/index.ts` 的路由表成对维护（门禁脚本会交叉校验）。
 */
export const menuGroups: readonly MenuGroupDef[] = [
  {
    // E99A = Robot：AI 工具分组
    groupKey: "ai",
    icon: "E99A",
    items: [
      // E8A5 复用（Page）：代码审查是"逐页读代码"语义
      { route: "/ai/code-review", icon: "E8A5", hostOnly: true },
      // E943 复用（代码括号）：正则生成"写表达式"语义
      { route: "/ai/regex", icon: "E943", hostOnly: true },
      // EB51 = Health（心跳/急救）：报错诊断"排查故障"语义
      { route: "/ai/diagnose", icon: "EB51", hostOnly: true },
      // E9D2 = Diagnostic：SQL 优化的"性能诊断"语义
      { route: "/ai/sql-optimize", icon: "E9D2", hostOnly: true },
      // E8BD = Message：代码解释"讲清楚"语义
      { route: "/ai/explain", icon: "E8BD", hostOnly: true },
      // E9F9 复用（清单卡片）：提示词模板"可复用清单"语义
      { route: "/ai/prompts", icon: "E9F9" },
      // E6B2 复用（Promotion 纸飞机）：翻译"送出去转一圈回来"语义
      { route: "/ai/translate", icon: "E6B2", hostOnly: true },
    ],
  },
  {
    groupKey: "encoding",
    icon: "E943",
    items: [
      { route: "/encoding/base64", icon: "E8A5" },
      // E8EF = Calculator（计算器）：Base 族"进制换算"语义
      { route: "/encoding/base-family", icon: "E8EF" },
      { route: "/encoding/url", icon: "E774", hostOnly: true },
      { route: "/encoding/html", icon: "E943", hostOnly: true },
      // E8A5 复用（Page）：HTML 清理是"文档净化"语义
      { route: "/encoding/html-sanitize", icon: "E8A5" },
      { route: "/encoding/gzip", icon: "E74D" },
      { route: "/encoding/jwt", icon: "E72E" },
      // E70B = Edit（铅笔）：签发器"写 token"语义
      { route: "/encoding/jwt-issue", icon: "E70B" },
      { route: "/encoding/char-code", icon: "E943" },
      // E8EF 复用（Calculator 计算器）：Unicode 码位口径换算语义
      { route: "/encoding/unicode-convert", icon: "E8EF" },
      { route: "/encoding/fix", icon: "E895" },
      // E8F1 = 并排两块（对照）：批量分段探测的"逐段对照"语义
      { route: "/encoding/detect", icon: "E8F1" },
      { route: "/encoding/certificate", icon: "E72E", hostOnly: true },
      // E7EF = Admin（盾牌）：签发与信任管理属于"管理员动作"语义
      { route: "/encoding/dev-cert", icon: "E7EF", hostOnly: true },
      // E662 = Key（钥匙）：签名/密钥语义
      { route: "/encoding/signature", icon: "E662" },
      // ED14 = QRCode 字形
      { route: "/encoding/qrcode", icon: "ED14" },
      { route: "/encoding/qr-batch", icon: "ED14" },
      { route: "/utility/uuid", icon: "E8C8" },
      { route: "/utility/password", icon: "E72E" },
      // E72E = Lock 复用：加解密同属"锁住数据"语义
      { route: "/utility/crypto-toolbox", icon: "E72E" },
      { route: "/utility/hash", icon: "E8A5" },
      // E8FD = List：哈希清单"逐文件勾选单"语义
      { route: "/management/hash-list", icon: "E8FD", hostOnly: true },
    ],
  },
  {
    groupKey: "string",
    icon: "E8A1",
    items: [
      { route: "/string/utilities", icon: "E8A1" },
      { route: "/string/regex", icon: "E7A7" },
      // E964 = 芯片（Processor）：正则"编译成目标语言代码"语义
      { route: "/string/regex-codegen", icon: "E964" },
      // E8AB = 双向箭头分叉：正则"铁路图分叉"语义
      { route: "/string/regex-viz", icon: "E8AB" },
      // E70B = Edit（铅笔）：花样字"美化文字"语义
      { route: "/string/fancy-text", icon: "E70B" },
      // E8D9 = Font（字）：拼音与简繁同为"文字处理"语义
      { route: "/string/pinyin", icon: "E8D9" },
      { route: "/string/text-replace", icon: "E8AB", hostOnly: true },
      { route: "/string/escape", icon: "E8CB", hostOnly: true },
      // E8FD = List（三行清单）："逐行对比"语义
      { route: "/string/text-diff", icon: "E8FD" },
      // E15E = Wrench（扳手）："打补丁/修补"语义
      { route: "/string/patch", icon: "E15E" },
      // E720 = Microphone（麦克风）
      { route: "/string/texttospeech", icon: "E720", hostOnly: true },
      // E9D2 = AreaChart（折线图）：文本统计"数据画像"语义
      { route: "/string/text-stats", icon: "E9D2" },
      // E8CB = TwoBars ascending（阶梯条）：文本排序/统计语义
      { route: "/utility/text-sort", icon: "E8CB" },
    ],
  },
  {
    groupKey: "dataformat",
    icon: "E8A5",
    items: [
      { route: "/dataformat/json", icon: "E8A5" },
      // ECAA = Layout（拼块布局）：GraphQL"字段拼块选择集"语义
      { route: "/dataformat/graphql", icon: "ECAA" },
      // E8FD = List："JSONPath 命中列表"语义
      { route: "/dataformat/json-path", icon: "E8FD" },
      { route: "/dataformat/xml", icon: "E8A5" },
      { route: "/dataformat/html", icon: "E8A5" },
      // E9D9 = Diagnostic（带脉搏线的文档）：接口文档"体检"语义
      { route: "/dataformat/openapi", icon: "E9D9" },
      { route: "/dataformat/sql", icon: "E7C3" },
      // E8AB = 双向箭头：方言互转语义
      { route: "/dataformat/sql-dialect", icon: "E8AB" },
      { route: "/dataformat/css", icon: "E790" },
      { route: "/dataformat/css-gradient", icon: "E790" },
      // E916 = Play（播放）：动画预览语义
      { route: "/dataformat/css-anim", icon: "E916" },
      // E9D2 = AreaChart（折线）：缓动曲线语义
      { route: "/dataformat/easing", icon: "E9D2" },
      // E8FD = List：目录即"条目清单"语义
      { route: "/dataformat/md-toc", icon: "E8FD" },
      // ECAA = Layout（拼块布局）：断点布局语义
      { route: "/dataformat/media-query", icon: "ECAA" },
      // ECAA 复用：可视化布局生成同为"拼块布局"语义
      { route: "/dataformat/css-layout", icon: "ECAA" },
      // E9A6 复用（相框取景角）：阴影与圆角都是"边缘效果"语义
      { route: "/dataformat/box-shadow", icon: "E9A6" },
      // E7A8 = Crop（裁剪）：形状裁剪语义
      { route: "/dataformat/clip-path", icon: "E7A8" },
      // E706 = Brightness（亮度）：磨砂玻璃"透光"语义
      { route: "/dataformat/glass", icon: "E706" },
      // E9A6 复用（相框取景角）：文字阴影与阴影生成同属"边缘效果"语义
      { route: "/dataformat/text-shadow", icon: "E9A6" },
      // E790 复用（Color 调色板）：调色板就是配色本身
      { route: "/dataformat/palette", icon: "E790" },
      // ECAA 复用（Layout 拼块）：按钮是界面控件拼块语义
      { route: "/dataformat/css-button", icon: "ECAA" },
      // E8E5 = Page（单页文档）：HTML 文档转 Markdown 语义
      { route: "/dataformat/html-to-md", icon: "E8E5" },
      // E8E9 = Document（文档）：Markdown 转 Word 文档语义
      { route: "/dataformat/md-to-docx", icon: "E8E9" },
      // E943 复用（Code 尖括号）：TOML/INI 同属"结构化配置源码"语义
      { route: "/dataformat/toml", icon: "E943" },
      // E943 = Code（尖括号）："源码"语义
      { route: "/dataformat/js", icon: "E943" },
      // E70B = Edit（铅笔）：Markdown 编辑语义
      { route: "/dataformat/markdown", icon: "E70B", hostOnly: true },
      { route: "/dataformat/md-table", icon: "E8FD" },
      // E8E5 = Page（单页文档）：PDF 文档处理语义
      { route: "/dataformat/pdf-toolbox", icon: "E8E5", hostOnly: true },
      // 两 Tab：JSON 转代码 / SQL 转实体
      { route: "/converters/json-to-code", icon: "E943" },
      { route: "/converters/json-yaml", icon: "E8AB" },
      // E8A5 = Page：Schema 是"数据的说明书"
      { route: "/converters/json-schema", icon: "E8A5" },
      // E7C3 = 空白文档：YAML 格式化"重排版"语义
      { route: "/converters/yaml-format", icon: "E7C3" },
      // E80A = Table（网格表）：表格数据语义
      { route: "/converters/xml-json", icon: "E80A" },
      { route: "/converters/csv-json", icon: "E9F9" },
      // E8FD = List：差异清单语义
      { route: "/dataformat/json-diff", icon: "E8FD" },
    ],
  },
  {
    groupKey: "converters",
    icon: "E8AB",
    items: [
      { route: "/converters/number-base", icon: "E8EF" },
      // E8EF 复用：浮点位模式同为"数字底层表示"语义
      { route: "/converters/float754", icon: "E8EF" },
      // E8D7 = Calculator：单位换算"按计算器"语义
      { route: "/converters/unit-convert", icon: "E8D7", hostOnly: true },
      // E8AB = 双向箭头：类名与声明"互转"语义
      { route: "/converters/tailwind", icon: "E8AB" },
      // E8EF 复用（计算器）：单位换算同为"按计算器算数"语义
      { route: "/converters/css-units", icon: "E8EF" },
      // E774 = Globe：接口文档到客户端代码的"跨端"语义
      { route: "/converters/openapi-client", icon: "E774" },
      // E80F = GridView：schema 到表单栅格的"结构映射"语义
      { route: "/converters/schema-form", icon: "E80F" },
      // E80A 复用（Table 网格）：Excel 表格数据"互转"语义
      { route: "/converters/excel", icon: "E80A" },
      // E8B9 = Picture（图片）
      { route: "/converters/ico", icon: "E8B9", hostOnly: true },
      // EB9F = Photo（相片）：Base64 图片互转语义
      { route: "/utility/base64-image", icon: "EB9F" },
      // E8E5 = 文件+上箭头：图片格式转换"换一种文件格式"
      { route: "/mediaing/image-convert", icon: "E8E5", hostOnly: true },
      // E8A5 = Document：Word/PDF/图片 互转的"文档"语义
      { route: "/converters/doc-convert", icon: "E8A5", hostOnly: true },
    ],
  },
  {
    groupKey: "time",
    icon: "E121",
    items: [
      { route: "/encoding/cron", icon: "E823", hostOnly: true },
      { route: "/utility/timestamp", icon: "E823", hostOnly: true },
      // E8BF = Calendar（日历带周条）：日期区间计算语义
      { route: "/utility/date-calc", icon: "E8BF" },
      // E823 = Clock（时钟）：世界时钟语义
      { route: "/utility/world-clock", icon: "E823" },
      { route: "/utility/pomodoro", icon: "E823" },
      // E787 = Calendar（日历）：日历信息语义
      { route: "/utility/calendar", icon: "E787" },
    ],
  },
  {
    groupKey: "files",
    icon: "E8B7",
    items: [
      // E8EF = Switch（双向）：数字 ↔ rwxr-xr-x 双向换算语义
      { route: "/utility/permission-calc", icon: "E8EF" },
      { route: "/management/file-search", icon: "E721", hostOnly: true },
      // E70B = Edit（铅笔）：批量改名语义
      { route: "/management/batch-rename", icon: "E70B", hostOnly: true },
      // E80A 复用（Table 网格）：十六进制网格视图语义
      { route: "/management/hex-viewer", icon: "E80A", hostOnly: true },
      // E9C8 复用（DataAnalysis 图表）：产物体积占比语义
      { route: "/management/bundle-analyzer", icon: "E9C8", hostOnly: true },
      // E8E9 复用（Document 单文档）：许可证清单"逐包文档"语义
      { route: "/management/licenses", icon: "E8E9", hostOnly: true },
      // E6E0 复用（Lock 锁）：文件占用语义
      { route: "/management/file-lock", icon: "E6E0", hostOnly: true },
      // E8AB = 双向箭头：两棵目录树互比语义
      { route: "/management/directory-diff", icon: "E8AB", hostOnly: true },
      // EB05 = 饼图：磁盘占用占比语义
      { route: "/management/disk-usage", icon: "EB05", hostOnly: true },
      // F0E2 = GridTiles（田字格）：同内容"多份副本"语义
      { route: "/management/duplicate-files", icon: "F0E2", hostOnly: true },
      { route: "/management/junk-cleaner", icon: "E74D", hostOnly: true },
      // E823 = Timer（时钟）：时间戳批量改写语义
      { route: "/management/file-time", icon: "E823", hostOnly: true },
      // E9C8 复用（DataAnalysis 图表）：仓库体积与对象构成"体检报告"语义
      { route: "/management/git-health", icon: "E9C8", hostOnly: true },
      // E81D 复用（Eye 视图）：目录变更"盯梢"语义
      { route: "/management/file-watcher", icon: "E81D", hostOnly: true },
      // F022 复用（DocumentCopy）：代码审查"逐份文档对照"语义
      { route: "/management/git-review", icon: "F022", hostOnly: true },
    ],
  },
  {
    groupKey: "network",
    icon: "E968",
    items: [
      // E774 = Globe（地球）：域名注册信息查询语义
      { route: "/debugging/whois", icon: "E774", hostOnly: true },
      // F156 = LayerDiagonal（层叠片）：HTTP 头逐层体检语义
      { route: "/dataformat/http-headers", icon: "F156" },
      // E9D9 = 折线统计图：压测"吞吐/延迟曲线"语义
      { route: "/debugging/stress-test", icon: "E9D9", hostOnly: true },
      // E724 = Send（纸飞机）："发出请求"语义
      { route: "/debugging/api-client", icon: "E724", hostOnly: true },
      // E8AB = Switch（双向箭头）：curl 与代码"来回转换"语义
      { route: "/debugging/curl-convert", icon: "E8AB", hostOnly: true },
      { route: "/debugging/ping", icon: "E968", hostOnly: true },
      // E7F4 = NetworkServer（服务器节点）：扫端口语义
      { route: "/debugging/port-scan", icon: "E7F4", hostOnly: true },
      // E7BA = Send (filled)：HTTP 报文收发语义
      { route: "/debugging/http-message", icon: "E7BA" },
      { route: "/debugging/socket", icon: "E839", hostOnly: true },
      { route: "/debugging/mqtt", icon: "E71B", hostOnly: true },
      // E945 = Globe（地球仪）：DNS 域名解析语义
      { route: "/debugging/dns-query", icon: "E945" },
      // E968 复用："网络探测"语义
      { route: "/debugging/ip-lookup", icon: "E968" },
      // E7E8 = PowerButton（电源键）：远程开机语义
      { route: "/debugging/wake-on-lan", icon: "E7E8", hostOnly: true },
      // E81E = Layers（三层叠片）：拆分子网语义
      { route: "/debugging/ip-calc", icon: "E81E" },
      // E839 = Ethernet：与 Socket 调试同"链路收发"语义
      { route: "/debugging/ws-debug", icon: "E839" },
      { route: "/debugging/serial", icon: "E839", hostOnly: true },
      // E8AB = Switch（交换机）：交换机端口面板语义
      { route: "/debugging/port-manager", icon: "E8AB", hostOnly: true },
      // E704 = InternetSharing（连接共享）：端口转发语义
      { route: "/debugging/port-proxy", icon: "E704", hostOnly: true },
      // E770 = SetUp（齿轮加号）："安装/配置"语义
      { route: "/debugging/front-env", icon: "E770", hostOnly: true },
      // E70F = Edit（铅笔）：编辑系统 Hosts 文件语义
      { route: "/debugging/hosts-editor", icon: "E70F", hostOnly: true },
      // E7F4 = MapLayers（多层）：Mock 规则前缀匹配分发语义
      { route: "/debugging/mock-server", icon: "E7F4", hostOnly: true },
      // E756 = CMD（命令行窗口）：SSH 远程终端语义
      { route: "/debugging/ssh", icon: "E756", hostOnly: true },
      // E704 复用（连接共享）：SSH config 是"连接参数配置文件"
      { route: "/debugging/ssh-config", icon: "E704" },
      { route: "/management/remote-desktop", icon: "E7F8", hostOnly: true },
    ],
  },
  {
    groupKey: "database",
    icon: "E9D9",
    items: [
      // E753 = Database：连接串是"连数据库的钥匙"
      { route: "/utility/conn-string", icon: "E753" },
      // E895 = Sync（环状双向箭头）："同步"语义
      { route: "/debugging/database-sync", icon: "E895", hostOnly: true },
      // E968 = Server（服务器机架）：数据库管理语义
      { route: "/debugging/db-browse", icon: "E968", hostOnly: true },
      // E80A = Table（网格表）：IN 列表是"列的取值清单"
      { route: "/debugging/sql-in", icon: "E80A" },
      // E8AB = 双向箭头：DDL 与实体关系图"来回映射"语义
      { route: "/debugging/sql-er", icon: "E8AB", hostOnly: true },
      // E968 复用（服务器机架）：Redis 也是"连一台服务"
      { route: "/debugging/redis", icon: "E968", hostOnly: true },
    ],
  },
  {
    groupKey: "media",
    icon: "E714",
    items: [
      // E786 = Video（带播放键的画面框）："录制的活动画面"语义
      { route: "/mediaing/gif", icon: "E786", hostOnly: true },
      // E80A 复用（Table 网格）：逐帧拉片"一格一帧"语义
      { route: "/mediaing/gif-frames", icon: "E80A", hostOnly: true },
      // E9A6 = PhotoCollection（相框取景角）：压缩/裁剪"框住再收"语义
      { route: "/mediaing/image-compress", icon: "E9A6", hostOnly: true },
      // E8D6 = MusicNote（双音符）
      { route: "/mediaing/music", icon: "E8D6", hostOnly: true },
      // E722 = Camera（照相机）
      { route: "/mediaing/screencut", icon: "E722", hostOnly: true },
      { route: "/mediaing/code-shot", icon: "E722" },
      // E714 = Video（摄像机）：与 GIF 录制的 E786 区分，本项是视频录制
      { route: "/mediaing/recorder", icon: "E714", hostOnly: true },
      // E768 复用（Play 播放键）：视频直链解析"取源地址"语义
      { route: "/mediaing/video-link", icon: "E768", hostOnly: true },
      // E8B9 = Picture（相片）：矢量图形语义
      { route: "/mediaing/svg-tool", icon: "E8B9" },
      // E8B9 复用：SVG 优化同为"矢量图形"语义
      { route: "/mediaing/svg-optimize", icon: "E8B9" },
      // E8AB 复用（双向箭头）：多个 SVG 合并为一个精灵图"归一"语义
      { route: "/mediaing/svg-sprite", icon: "E8AB" },
      // EB9F = Photo：人像照片语义
      { route: "/mediaing/id-photo", icon: "EB9F" },
      // E9A6 复用：打码同属"框选后处理图片"语义
      { route: "/mediaing/image-mask", icon: "E9A6" },
      // E80A 复用（Table 网格）：九宫格切图"网格切分"语义
      { route: "/mediaing/nine-slice", icon: "E80A", hostOnly: true },
      // E8B9 复用（Picture）：EXIF 是"图片元数据"语义
      { route: "/mediaing/exif", icon: "E8B9", hostOnly: true },
      // E786 = Photo：图片拼接"多图合成一张"语义
      { route: "/mediaing/image-splice", icon: "E786", hostOnly: true },
      // E8B9 复用（Picture）：按宽度出多档图片"同一张图的多个尺寸"语义
      { route: "/mediaing/srcset", icon: "E8B9", hostOnly: true },
      // E8B9 复用（Picture）：网站图标同为"位图生成"语义
      { route: "/mediaing/favicon", icon: "E8B9", hostOnly: true },
      // E714 = Video：音视频转码本质是媒体处理，放在本组
      { route: "/converters/ffmpeg", icon: "E714", hostOnly: true },
      // E714 复用（Video）：HTML 动画录成视频，同属"把画面产出成视频"语义
      { route: "/mediaing/html-video", icon: "E714", hostOnly: true },
      // E720 复用（Microphone）：SRT 字幕合成配音，与视频导出链路配套
      { route: "/mediaing/subtitle-tts", icon: "E720", hostOnly: true },
      // E714 复用（Video）：从视频里提取口播文案，同为视频处理语义
      { route: "/mediaing/video-transcript", icon: "E714", hostOnly: true },
    ],
  },
  {
    groupKey: "system",
    icon: "E713",
    items: [
      // E799 = Keyboard（键盘）：快捷键速查语义
      { route: "/utility/shortcuts", icon: "E799" },
      { route: "/management/system-tool", icon: "E713", hostOnly: true },
      { route: "/management/win-startup", icon: "E8AB", hostOnly: true },
      // E8E5 = Page（单页文档）：事件日志条目语义
      { route: "/management/event-log", icon: "E8E5", hostOnly: true },
      // E823 复用（Timer 时钟）：计划任务定时触发语义
      { route: "/management/task-scheduler", icon: "E823", hostOnly: true },
      { route: "/management/registry-scan", icon: "E7A7", hostOnly: true },
      { route: "/management/process", icon: "E7C8", hostOnly: true },
      // E7C9 = TouchPointer（触摸指针）："指针设备"语义
      { route: "/management/mouse-key", icon: "E7C9", hostOnly: true },
      { route: "/management/soft-manage", icon: "E74C", hostOnly: true },
      // E713 = Settings（齿轮）：系统服务与计划任务语义
      { route: "/management/win-services", icon: "E713", hostOnly: true },
      // E81E = Layers（三层叠片）：三层环境变量语义
      { route: "/management/env-vars", icon: "E81E", hostOnly: true },
      { route: "/management/wins-optimizer", icon: "E945", hostOnly: true },
      // E770 = SetUp（齿轮加号）：SDK / 运行时"安装与切换"语义
      { route: "/management/runtimes", icon: "E770", hostOnly: true },
      // E8A9 = ViewAll（全部窗口总览）：窗口探测器语义
      { route: "/management/window-spy", icon: "E8A9", hostOnly: true },
      // EA42 复用（Sunny 太阳）：屏幕明暗"亮度"语义
      { route: "/management/screen-adjust", icon: "EA42", hostOnly: true },
      // E71B = Link（链环）：句柄即"内核对象引用"语义
      { route: "/management/handles", icon: "E71B", hostOnly: true },
      // E8F1 = Branch（分支）：依赖树的分叉结构语义
      { route: "/management/dep-tree", icon: "E8F1", hostOnly: true },
      { route: "/management/assembly-inspect", icon: "E7B8", hostOnly: true },
      // E72E 复用（Lock）：防火墙"访问控制"语义
      { route: "/management/firewall", icon: "E72E", hostOnly: true },
      // E7F4 复用（NetworkServer）：IIS 站点/应用池"服务器节点"语义
      { route: "/management/iis", icon: "E7F4", hostOnly: true },
      // E72E = Lock：敏感信息"泄露/防护"语义
      { route: "/management/secret-scan", icon: "E72E", hostOnly: true },
      // E916 = Stopwatch（秒表）：多份日志同轴对齐语义
      { route: "/management/log-timeline", icon: "E916", hostOnly: true },
    ],
  },
  {
    groupKey: "utility",
    icon: "E9F5",
    items: [
      // E71D = 带勾多行清单：URL 拆成参数表逐项核对语义
      { route: "/utility/url-parser", icon: "E71D" },
      // E9F9 = Document with chart（速查卡片）："查表"语义
      { route: "/utility/cheat-sheet", icon: "E9F9" },
      // E82D = ReadingList（清单本）：模板清单语义
      { route: "/utility/scaffold", icon: "E82D" },
      // E943 复用（Code 尖括号）：Git 命令速查同为"敲命令"语义
      { route: "/utility/git-cheat", icon: "E943" },
      // E943 复用：Git 命令构建器同样输出"敲进终端的命令"
      { route: "/utility/git-command", icon: "E943" },
      // E15E = Wrench（扳手）：代码规范"修补格式与质量"语义
      { route: "/utility/lint-config", icon: "E15E" },
      // E770 复用（齿轮加号）：从零生成工程骨架"创建"语义
      { route: "/utility/vite-scaffold", icon: "E770", hostOnly: true },
      // E8AB 复用：Vite 配置生成同为"表单 → 配置文件"语义
      { route: "/utility/vite-config", icon: "E8AB" },
      // E15E 复用（扳手）：环境变量"补全配置"语义
      { route: "/utility/env-config", icon: "E15E" },
      // E8AB 复用（双向箭头）：.gitignore / .editorconfig 同为"按选项生成配置文件"语义
      { route: "/utility/dev-config-gen", icon: "E8AB" },
      // E713 = Settings（齿轮）：多容器编排即"配置一份 compose 文件"语义
      { route: "/utility/docker-compose", icon: "E713" },
      // E77F 复用（剪贴板）：智能识别同样以"剪贴板内容"为入口
      { route: "/utility/smart-paste", icon: "E77F" },
      // E8AB = 双向箭头：配置生成"表单 ↔ 配置文件"语义
      { route: "/utility/gh-actions", icon: "E8AB" },
      // E8AB 复用：K8s 清单生成同为"表单 → 配置"语义
      { route: "/utility/k8s-yaml", icon: "E8AB" },
      // EC21 复用（Connection 连线）：反代配置"上游 ↔ 域名"语义
      { route: "/utility/web-server-config", icon: "EC21", hostOnly: true },
      // E756 = CommandPrompt：Linux 命令速查"进终端敲命令"语义
      { route: "/utility/linux-cheat", icon: "E756" },
      // E707 = MapPin（地图定位针）：邮编查询"按地区定位"语义
      { route: "/utility/postal-code", icon: "E707" },
      // E706 复用（Brightness 太阳）：天气查询"晴雨"语义
      { route: "/utility/weather", icon: "E706" },
      { route: "/utility/clipboard", icon: "E77F" },
      { route: "/utility/android-keytool", icon: "E72E", hostOnly: true },
      // E8EA = CellPhone（手机）：Android 设备语义
      { route: "/utility/adb", icon: "E8EA", hostOnly: true },
      // E8D2 = Font（"A"字偶）：字体预览语义
      { route: "/utility/font-zoom", icon: "E8D2", hostOnly: true },
      { route: "/debugging/color", icon: "E790", hostOnly: true },
      // EF3C = Eyedropper（吸管）
      { route: "/debugging/color-picker", icon: "EF3C", hostOnly: true },
      // E790 = Color（调色板）：无障碍对比度配色语义
      { route: "/debugging/a11y-color", icon: "E790" },
      // E8BD = Message（对话气泡）："消息"语义
      { route: "/management/chat", icon: "E8BD", hostOnly: true },
      { route: "/management/bookmark", icon: "E71B", hostOnly: true },
      // E6E0 = Lock（锁）：密钥加密存放语义
      { route: "/utility/vault", icon: "E6E0", hostOnly: true },
    ],
  },
];

/**
 * 无路由落点的旧页面 → 标题词条 key。
 *
 * 🔴 为什么需要：这三个页面在宿主 `LegacyPageCatalog` 里有登记、可收藏、
 *    卡片墙要显示，但**尚未迁移到前端路由**，因此宿主下发的 `titleKey` 为空。
 *    前端用 `NavigationCard.Name`（页面类名）查这张小表，仍能按语言显示标题。
 *    页面迁移后，宿主会直接给出 `titleKey`，本表条目可删。
 */
export const legacyPageTitleKeys: Readonly<Record<string, string>> = {
  MouseKeyPage: "pages.routeTitles.managementMouseKey",
  VideoCropPage: "pages.routeTitles.mediaingVideoCrop",
  DotNetInstallPage: "pages.routeTitles.utilityDotnetInstall",
};

