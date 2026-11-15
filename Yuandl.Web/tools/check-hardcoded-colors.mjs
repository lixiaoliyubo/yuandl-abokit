// tools/check-hardcoded-colors.mjs
// ---------------------------------------------------------------------------
// 硬编码色闸门：业务样式里出现裸色值 = 缺陷。
//
// 用法：node tools/check-hardcoded-colors.mjs    （退出码非 0 表示有违规）
//
// 判据（见 docs/design/03-前端落地.md §1.3）：
//   ① 原始色板层   —— 唯一定义处，允许 HEX
//   ② 主题语义层   —— 允许 var() 与「半透明叠加」（如 rgb(0 0 0 / 28%)，本身就是叠加语义）
//   ③ 组件桥接层   —— 允许 var()
//   业务样式（components/views/*.vue）—— 一律 var(--ydl-*) / var(--el-*)，禁止裸色值
//
// 豁免（ALLOW）分三类，每类都必须在注释里写明理由：
//   - 单点定义：_palette.scss / _themes.scss
//   - 运行时算色：用户数据的颜色计算工具（值来自用户输入，不是主题色）
//   - 示例字符串 / 数据契约：展示样例 CSS、ARGB 契约字段
// ---------------------------------------------------------------------------
import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join, relative } from 'node:path'
import { fileURLToPath } from 'node:url'

const SRC = fileURLToPath(new URL('../src/', import.meta.url))

/** 允许出现裸色值的文件（相对 SRC 的 posix 路径），附豁免理由 */
const ALLOW = new Map([
  // — 单点定义（三层 token 架构的定义处）—
  ['styles/_palette.scss', '原始色板层：全局唯一 HEX 出处'],
  ['styles/_themes.scss', '语义层：允许半透明叠加色（叠加语义本身）'],
  // — 运行时算色：值来自用户数据 / 计算，不是主题色 —
  ['components/ColorPaletteEditor.vue', '渐变与色板的运行时计算（用户数据）'],
  ['views/ColorPickerView.vue', '取色器的运行时计算（用户选色）'],
  [
    'views/FontZoomView.vue',
    '字体预览的浅/深底色样张：**刻意固定的对照底色**（模拟白纸与深色 IDE 两种环境看字体效果），不是主题色，不随主题切换',
  ],
  ['views/ColorView.vue', '色卡文字的可读性兜底阴影（随用户选色变化，非主题色）'],
  [
    'views/media/HtmlVideoView.vue',
    '页面背景色默认值：作为任务参数下发给宿主并写进成片（用户可改的数据，不是界面配色）',
  ],
  [
    'views/A11yColorView.vue',
    '无障碍对比度的默认前景/背景初值：进入用户输入、对比度计算与色觉模拟（用户数据 + 计算结果），不是主题样式色',
  ],
  // — 标准色名表 / 格式模板（纯数据，非 UI 配色）—
  ['utils/colorData.ts', 'WPF 命名颜色清单（141 条 #AARRGGBB，oracle 基准生成）'],
  ['utils/tailwindMap.ts', 'Tailwind 官方默认调色板的字典数据（类名 → HEX 映射表，不是界面配色）'],
  ['utils/colorFormats.ts', '格式串模板（rgb(%Re,…) 里的 %Re 是占位符，非色值）'],
  [
    'views/RecorderView.vue',
    'ARGB 数据契约：鼠标点击高亮的 #AARRGGBB 是**用户可配置的录制参数**（写进 mp4 的画面叠加色），随用户选色变化，不是主题色',
  ],
  // — 示例字符串 / 数据契约 —
  ['views/CssFormatView.vue', 'SAMPLE_CSS 示例字符串（格式化样例，非样式）'],
  [
    'views/converters/TailwindView.vue',
    'SAMPLE_CSS 示例字符串：演示 background/border 简写与颜色的反向识别，是待转换的「用户数据」，不是本页样式',
  ],
  [
    'views/SshView.vue',
    'xterm.js 终端主题：ANSI 16 色与暗底是**终端仿真协议的固定契约**（对应远端程序的配色输出），不是主题色；终端区域刻意保持类 IDE 暗底（与 FontZoomView 同理）',
  ],
  ['views/JsonFormatView.vue', 'SAMPLE 示例 JSON 数据里的 colors 数组（演示数据字符串，非样式）'],
  ['views/CharCodeView.vue', 'placeholder 里的 HTML 实体示例文本（&#20320; 等，是教学字符串，非 CSS 颜色）'],
  ['utils/barcode.ts', 'ARGB 数据契约字段（foreground/background），非 CSS'],
  [
    'api/web/barcode.ts',
    '出图能力层：`#AARRGGBB` 是 Barcode_Info 表的数据契约（与 utils/barcode.ts 同一套值），`rgba(...)` 是把用户选的颜色喂进 canvas 的运行时算色；都不参与界面主题',
  ],
  // — 运行时算色 —
  [
    'composables/useTitlebarParticles.ts',
    '页眉点阵 canvas 兜底色：正常路径取 getComputedStyle(host).color 与 --el-color-primary（换肤自动跟随），字面量只是「CSS 变量读不到」时的防御性初值，不参与界面主题',
  ],
  [
    'utils/imageCompress.ts',
    '画布像素色（水印描边/默认白底）：写入导出图片的像素值，与页面 UI 主题无关。白底是 JPEG 无透明通道时的**图片内容**，不是界面配色',
  ],
  [
    'views/MarkdownEditorView.vue',
    '导出图片的画布底色/前景色（#1e1e1e/#ffffff/#c9d1d9/#24292e）：写入导出 PNG 的像素值，按明暗主题运行时选择，不参与页面 UI 主题',
  ],
  [
    'styles/code-block-card.scss',
    '代码块卡片配色：与官网 portal（markdown.scss / index.scss）同源的 One Dark 真源，固定深色「物件」配色，刻意不随应用主题切换',
  ],
  [
    'components/net/SpeedTestPanel.vue',
    '网速测试仪表盘的阶段配色（延迟蓝/下载绿/上传橙）与 SVG 渐变：画在 SVG 圆环里的「物件」配色，语义上分阶段固定（蓝=延迟、绿=下载、橙=上传），不随主题语义层切换； CSS 变量在 SVG 属性里不可靠',
  ],
  [
    'views/CodeShotView.vue',
    '代码截图卡：导出 PNG 的固定深色「物件」配色（macOS 三色圆点 + One Dark 语法 token），与 code-block-card.scss 同源，刻意不随应用主题切换',
  ],
  [
    'styles/code-editor.scss',
    '代码编辑器语法高亮 token 色板（亮=GitHub 系 / 暗=One Dark 系）：语法语义色（关键字/字符串/注释…）与主题语义层没有对应关系，单独成表；外壳仍全用主题变量',
  ],
  [
    'views/SvgToolView.vue',
    'SVG 工具：#fff 出现在示例 SVG 代码字符串（演示内容而非 UI 样式）；#409EFF/#303133 是 SVG 绘制的默认填充/描边色，画到导出文件里的「物件」配色，需固定不随主题',
  ],
  [
    'views/IdPhotoView.vue',
    '证件照：底色白/蓝/红是证件照行业标准固定色（含裁切虚线 #BBBBBB），属导出成图的「物件」配色，不随应用主题',
  ],
  [
    'views/ImageMaskView.vue',
    '图片打码：#000000 是纯色遮盖默认色（画进导出成图）；rgb(...) 是马赛克块运行时平均色；#FF4D4F 是画在图上的框选指示色，均为「物件」配色不随主题',
  ],
  [
    'views/QrBatchView.vue',
    '二维码批量生成：#FF000000/#FFFFFFFF 是宿主 ZXing BarcodeGenerate 的 #AARRGGBB 接口参数——二维码标准黑底白块（画进导出成图的「物件」配色，不随主题）',
  ],
  [
    'views/system/ScreenAdjustView.vue',
    '色温滑杆轨道的橙→蓝渐变：物理色温的示意刻度（暖=低K 冷=高K），是「仪表刻度」而非主题色，语义上必须固定不随主题切换',
  ],
  [
    'island/island.scss',
    '灵动岛挂件：悬浮在任意桌面壁纸上的**恒亮色卡片**（不随应用深浅主题切换），与日历挂件 XAML 硬编码色是同一条产品决策；独立 WebView2 入口，不与主应用界面共存',
  ],
  [
    'views/CssGradientView.vue',
    'CSS 渐变生成器：#FFFFFF 是新增色标默认色（写进用户复制的 CSS 代码，属生成产物而非 UI 样式）',
  ],
  [
    'views/ImageSpliceView.vue',
    '图片拼接：#FFFFFF 是拼接画布背景默认色（画进导出 PNG 的「物件」配色，不随应用主题）',
  ],
  [
    'views/ImageConvertView.vue',
    '图片格式转换：#ffffff 是转 JPEG/WebP 时透明区域的默认底色（画进导出成图的「物件」配色，不随应用主题，用户可改）',
  ],
  [
    'views/PomodoroView.vue',
    '番茄钟圆环的渐变端点与呼吸波纹圈色：画在 SVG 里按阶段固定（黄=专注/绿=短休/蓝=长休），<linearGradient>/<stop> 的 stop-color 与动画关键帧内的 box-shadow 无法可靠使用 var()（渐变属性对 var 的支持在不同渲染路径下不一致，动画关键帧里的自定义属性不会参与插值）；圆环内的白色高光与黑色柔和投影是「物件」的立体感描边，同理固定',
  ],
  [
    'components/EnergyRing.vue',
    '能量环：按阶段固定的渐变端点（蓝=扫描 / 绿=清理）、SVG 描边与发光 drop-shadow。这些值写在 SVG 属性与动画关键帧里，var() 在 <stop>/关键帧内的支持不一致；环体本身是「物件」而非界面底色，故固定色板',
  ],
  [
    'views/JunkCleanerView.vue',
    '清理运行态的环形动画光效（白色高光/投影/发光）与阶段强调色：与 EnergyRing 同源，写在 SVG 与动画关键帧里，var() 不可靠；页面其余结构样式仍全部使用主题 token',
  ],
  ['locales/pages/charCode.ts', '词条里的 HTML 实体示例文本（&#20320; 等，教学字符串，非 CSS 颜色）'],
  [
    'views/BoxShadowView.vue',
    '阴影 / 描边的默认颜色：写进用户复制的 CSS 与预览框的内联样式（生成产物 + 用户输入初值），不是本页配色；页面自身样式全部走主题 token',
  ],
  [
    'views/dataformat/CssClipPathView.vue',
    '阴影默认色：写进用户复制的 filter: drop-shadow(...) 与预览内联 filter（生成产物 + 用户输入初值），不是本页配色；页面自身样式全部走主题 token',
  ],
  [
    'views/dataformat/CssGlassView.vue',
    '毛玻璃生成器：玻璃底色/描边/投影是生成产物与用户输入初值；三张预览背景渐变是演示道具（展示磨砂效果必须有彩色底），均非本页界面配色',
  ],
  [
    'views/dataformat/TextShadowView.vue',
    '文字阴影默认色与预设色（霓虹/描边/长阴影/立体字）：全部写进用户复制的 text-shadow（生成产物），不是本页配色',
  ],
  [
    'views/dataformat/PaletteView.vue',
    '调色板主色初值（#409eff）：写进生成产物的输入数据；非法输入兜底色同理。页面自身样式全部走主题 token',
  ],
  [
    'views/dataformat/CssButtonView.vue',
    '按钮默认配色与五个预设配色（主题/渐变/描边/胶囊/幽灵）：全部写进用户复制的 CSS（生成产物），不是本页配色；预览文字色 var() 走 token',
  ],
  [
    'locales/pages/cssGradient.ts',
    '词条里的 CSS 语法示例文本（rgba() 写法说明，教学字符串，非 UI 配色）',
  ],
])

const HEX = /#[0-9a-fA-F]{3,8}\b/g
const FUNC = /\b(?:rgba?|hsla?)\s*\(/g

function walk(dir, out = []) {
  for (const name of readdirSync(dir)) {
    const p = join(dir, name)
    if (statSync(p).isDirectory()) walk(p, out)
    else if (/\.(vue|scss|ts)$/.test(name)) out.push(p)
  }
  return out
}

/**
 * 去掉行内注释与块注释里的色值，避免误报文档注释。
 * 说明：块注释做单行内的简单剥离（`/* ... *\/`），跨行块注释靠「行首是 *」判定。
 */
function stripComments(line) {
  return line
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/\/\/.*$/, '')
    .replace(/^\s*\*.*$/, '')
    .replace(/^\s*\/\*.*$/, '')
}

const violations = []

/**
 * 判断文件是否在白名单里。
 *
 * 🔴 白名单键按「分类目录无关」的形式登记（`views/Xxx.vue` / `locales/pages/xxx.ts`），
 * 因为页面与词条已按 A-I 分类放进子目录（`views/encoding/Xxx.vue`）。
 * 这里在比较时去掉分类这一层，避免每次移动文件都要改一遍白名单。
 * @param {string} rel 相对 src 的 posix 路径
 * @returns {boolean} 是否豁免
 */
function isAllowed(rel) {
  if (ALLOW.has(rel)) return true
  const normalized = rel
    .replace(/^views\/(?:common|encoding|string|dataformat|converters|time|files|network|database|media|system|utility)\//, 'views/')
    .replace(/^locales\/pages\/(?:common|encoding|string|dataformat|converters|time|files|network|database|media|system|utility)\//, 'locales/pages/')
  return normalized !== rel && ALLOW.has(normalized)
}

for (const file of walk(SRC)) {
  const rel = relative(SRC, file).replaceAll('\\', '/')
  if (isAllowed(rel)) continue

  const text = readFileSync(file, 'utf8')
  text.split(/\r?\n/).forEach((line, i) => {
    const code = stripComments(line)
    for (const hit of [...code.matchAll(HEX), ...code.matchAll(FUNC)]) {
      violations.push(`${rel}:${i + 1}  ${hit[0]}  →  ${line.trim()}`)
    }
  })
}

if (violations.length) {
  console.error(
    `\n❌ 检出 ${violations.length} 处硬编码色（业务样式必须走 --ydl-* / --el-* token）：\n`,
  )
  for (const v of violations) console.error('  ' + v)
  console.error(
    '\n若属「示例字符串 / 运行时算色 / 单点定义」，请在脚本 ALLOW 白名单登记并写明理由。\n',
  )
  process.exit(1)
}

console.log('✅ 未检出硬编码色（白名单外）。')
