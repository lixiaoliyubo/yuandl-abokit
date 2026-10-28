// tools/check-extension-boundary.cjs
// ---------------------------------------------------------------------------
// 分层边界门禁（方案 19.12：原「Extensions 单库」已拆成三层）。
//
// 目标依赖方向（只允许自上而下，禁止反向）：
//
//     Yuandl.DevTools            （可执行壳：Bridge / Web / App / MainWindow）
//        ↓
//     Yuandl.Services.Desktop    （需要窗口的桌面服务：录制/截图/音乐/键鼠/主题）
//        ↓
//     Yuandl.Services            （业务服务，无 WPF：网络/数据库/文件/设备/编解码）
//        ↓
//     Yuandl.Platform            （操作系统 / WPF 能力：P/Invoke、窗口、热键常量）
//        ↓
//     Yuandl.Common / Yuandl.Entity（契约、日志、模型）
//
// 校验项：
//   ① C# 里不得 `using` 到「比自己更上层」的命名空间；
//   ② XAML 里不得出现上层命名空间（clr-namespace / x:Class）；
//   ③ csproj 不得 ProjectReference 到上层工程。
//
// 用法：node tools/check-extension-boundary.cjs   （退出码非 0 表示越界）
// ---------------------------------------------------------------------------
const { readdirSync, readFileSync, statSync, existsSync } = require('node:fs')
const { join, relative } = require('node:path')

const ROOT = join(__dirname, '..', '..')

/** 分层定义：name → 该层允许引用的上层命名空间前缀黑名单 */
const LAYERS = [
  {
    name: 'Yuandl.Platform',
    // Platform 是最底层（只许 Common / Entity）
    forbidden: ['Yuandl.Services.', 'Yuandl.Services.Desktop.', 'Yuandl.DevTools.'],
  },
  {
    name: 'Yuandl.Services',
    // Services 可用 Platform，但不能碰 Desktop / 宿主
    forbidden: ['Yuandl.Services.Desktop.', 'Yuandl.DevTools.'],
  },
  {
    name: 'Yuandl.Services.Desktop',
    forbidden: ['Yuandl.DevTools.'],
  },
]

/**
 * 逐层收集目录下的文件（跳过编译产物目录）。
 * @param {string} dir 起始目录
 * @param {RegExp} pattern 文件名匹配
 * @param {string[]} out 累积结果
 * @returns {string[]} 命中的绝对路径
 */
function walk(dir, pattern, out = []) {
  if (!existsSync(dir)) return out
  for (const name of readdirSync(dir)) {
    if (name === 'obj' || name === 'bin' || name === 'node_modules') continue
    const p = join(dir, name)
    if (statSync(p).isDirectory()) walk(p, pattern, out)
    else if (pattern.test(name)) out.push(p)
  }
  return out
}

const violations = []

for (const layer of LAYERS) {
  const dir = join(ROOT, layer.name)

  // ① C# using
  for (const file of walk(dir, /\.cs$/)) {
    const rel = relative(ROOT, file).replaceAll('\\', '/')
    readFileSync(file, 'utf8')
      .split(/\r?\n/)
      .forEach((line, i) => {
        const trimmed = line.trim()
        if (!trimmed.startsWith('using ')) return
        for (const bad of layer.forbidden) {
          if (trimmed.includes(bad)) {
            violations.push(`${rel}:${i + 1}  →  ${trimmed}（${layer.name} 不得引用 ${bad}*）`)
          }
        }
      })
  }

  // ② XAML 命名空间
  for (const file of walk(dir, /\.xaml$/)) {
    const rel = relative(ROOT, file).replaceAll('\\', '/')
    const text = readFileSync(file, 'utf8')
    for (const bad of layer.forbidden) {
      if (text.includes(bad)) {
        violations.push(`${rel}  →  XAML 里出现 ${bad}*（${layer.name} 不得引用上层）`)
      }
    }
  }

  // ③ csproj 工程引用
  const csproj = join(dir, `${layer.name}.csproj`)
  if (existsSync(csproj)) {
    const text = readFileSync(csproj, 'utf8')
    for (const bad of layer.forbidden) {
      const projName = bad.replace(/\.$/, '')
      if (new RegExp(`ProjectReference[^>]*${projName.replaceAll('.', '\\.')}`, 'i').test(text)) {
        violations.push(`${layer.name}/${layer.name}.csproj  →  不得 ProjectReference 到 ${projName}`)
      }
    }
  }
}

if (violations.length) {
  console.error(`\n❌ 检出 ${violations.length} 处分层越界（方案 19.12）：\n`)
  for (const v of violations) console.error('  ' + v)
  console.error(
    '\n依赖方向必须单向：DevTools → Services.Desktop → Services → Platform → Common / Entity。\n',
  )
  process.exit(1)
}

console.log('✅ 分层边界正常（Platform / Services / Services.Desktop 均无反向依赖）。')
