/**
 * 配置持久化守卫（"每次重启设置就丢" 的回归网）
 * ----------------------------------------------------------------------------
 *   node tools/verify-config-persist.mjs [CDP端口]
 *
 * 背景（用户 2026-10-12 反馈："设置里面的各个配置项保存可以保存，读取配置可以使用
 * appsettings，不然每次重启就丢失了配置"）—— 真因是**可写落点选错了目录**：
 *
 *   · `appsettings.json` 在 csproj 里是 `<None Update=… CopyToOutputDirectory="PreserveNewest">`，
 *     并被写进 `obj/**​/Yuandl.DevTools.csproj.FileListAbsolute.txt`；
 *   · 于是 `Clean` / `重新生成` 会**先删掉输出目录那份、再从项目目录拷一份新的**进去；
 *   · 而旧代码把"第一个已存在的文件"当作可写落点 → 指向的就是输出目录那份 →
 *     用户保存的配置活不过一次重新生成（本项目还有 bin/Debug 与 bin/x64/Debug 两个输出目录，
 *     从哪个目录启动就看到哪一份，症状更乱）。
 *
 * 修法（用户 2026-10-12 二次定案）：**可写落点固定在源码树里** ——
 * `Yuandl.DevTools` 项目根目录下的 `appsettings.json`，靠"从 exe 目录向上找
 * `Yuandl.DevTools.csproj` 标记"定位（不写死绝对路径）。于是两个输出目录统一认同一份，
 * 构建永远不碰它，exe 目录那份退化成"随包分发的种子"（首次运行 `MigrateSeedIfNeeded()`
 * 一次性搬过去，已存在则**绝不覆盖**）。
 * 历史上短暂用过 `%APPDATA%\Yuandl.DevTools`，**现已废弃** —— 本脚本会钉住"它不许回来"。
 *
 * 检查项：
 *   A. `AppSettingsFile`：标记探测出项目根；落点优先级 = 覆盖目录 > 项目根 > exe 目录；
 *      `%APPDATA%` 彻底退出；候选目录里落点排第一；种子查找会跳过落点
 *   B. `AppSettingsStore`：可写路径恒为 LiveFilePath；迁移只做一次且不覆盖；读树前先迁移；
 *      落盘用不转义非 ASCII 的编码（否则中文说明键会退化成 \uXXXX）
 *   C. 启动早期就完成迁移（必须早于任何"读配置"：数据库连接串 / AI 密钥 / 启动主题都读它）
 *   D. 任何**写入**路径都不得指向 `AppContext.BaseDirectory`
 *   E. 桥接「打开配置文件」在文件缺失时先落盘再 reveal
 *   F. 设置页不得有第二个存储（折叠状态已并入 `App:SettingsCollapsed`）
 *   G. 端到端（可选，需宿主带 `--webview2-debug-port`）：
 *      `GetAppSettings.data.path` 落在**项目根**（既不是 %APPDATA%、也不是 bin/）；
 *      `SaveAppSettings` 写下的键**真的出现在那个文件里**（用 Node 直接读盘核对，
 *      不信桥接的自我汇报）
 *
 * 退出码：有失败项 → 1。
 */

import { readFileSync, existsSync } from 'node:fs'
import { homedir } from 'node:os'
import { dirname, join, normalize } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const root = dirname(here)

/** 可写落点所在目录（开发态）= 项目根。 */
const projectDir = join(root, 'Yuandl.DevTools')

let passed = 0
const failures = []

function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected)
  if (ok) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/** 截一个 C# 方法/属性体：从签名起到下一个成员文档注释止。 */
function bodyOf(source, signature, stopPattern = '\n    /// <summary>') {
  const start = source.indexOf(signature)
  if (start < 0) return ''
  const rest = source.slice(start + signature.length)
  const cut = rest.indexOf(stopPattern)
  return cut < 0 ? rest : rest.slice(0, cut)
}

/**
 * 去掉注释后的源码。
 *
 * 🔴 断言"某段代码必须已经删掉"时必须先剥注释 —— 否则注释里那句
 * "掩码机制（sensitive / Mask）已整段删除"会把断言绊红（真踩过）。
 */
function stripComments(source) {
  return source
    .replace(/\/\/\/.*$/gm, '')
    .replace(/\/\/.*$/gm, '')
    .replace(/\/\*[\s\S]*?\*\//g, '')
}

const csFile = readFileSync(join(root, 'Yuandl.DevTools/Services/Config/AppSettingsFile.cs'), 'utf8')
const csStore = readFileSync(join(root, 'Yuandl.DevTools/Services/Config/AppSettingsStore.cs'), 'utf8')
const csApp = readFileSync(join(root, 'Yuandl.DevTools/App.xaml.cs'), 'utf8')
const csBridge = readFileSync(join(root, 'Yuandl.DevTools/Bridge/NativeBridge.Settings.cs'), 'utf8')

/* ======================================================================
 * A. AppSettingsFile —— 落点 = 项目根，且 %APPDATA% 不许回来
 * ==================================================================== */

check(
  '项目根靠标记文件认（不写死绝对路径）',
  /private const string ProjectMarker = "Yuandl\.DevTools\.csproj"/.test(csFile),
  true,
)

const projectBody = bodyOf(csFile, 'private static string? ResolveProjectDirectory()')
check('项目根探测从 exe 目录起步', /new DirectoryInfo\(AppContext\.BaseDirectory\)/.test(projectBody), true)
check('项目根探测是"向上逐层找标记"', /dir = dir\.Parent/.test(projectBody), true)
check('向上查找命中标记即返回该层', /File\.Exists\(Path\.Combine\(dir\.FullName, ProjectMarker\)\)/.test(projectBody), true)
check('向上查找有层数上限（防失控）', /level < MaxUpLevels/.test(projectBody), true)
check('指定了覆盖目录时不做项目根探测', /OverrideDirectory is not null[\s\S]{0,40}return null;/.test(projectBody), true)
check(
  '🔴 已发布态（找不到标记）返回 null，而不是瞎猜一个目录',
  /return null;/.test(projectBody),
  true,
)

check('隔离覆盖目录 = 环境变量 YUANDL_CONFIG_DIR', /YUANDL_CONFIG_DIR/.test(csFile), true)

const liveBody = bodyOf(csFile, 'private static string ResolveLiveDirectory()')
check('🔴 落点优先取覆盖目录（e2e 绝不写真实配置）', /if \(OverrideDirectory is not null\)/.test(liveBody), true)
check(
  '🔴 落点 = 项目根，取不到才退 exe 目录',
  /ProjectDirectory \?\? AppContext\.BaseDirectory/.test(liveBody),
  true,
)
check('落点优先级里覆盖目录排在项目根之前', liveBody.indexOf('OverrideDirectory is not null') < liveBody.indexOf('ProjectDirectory ??'), true)
check('可写文件路径 = 落点目录 + 文件名', /Path\.Combine\(LiveDirectory, FileName\)/.test(csFile), true)

check('🔴 %APPDATA% 已彻底退出配置链路（不许再出现 SpecialFolder.ApplicationData）', /SpecialFolder\.ApplicationData/.test(csFile), false)
check('🔴 旧成员 UserDirectory 已删除', /UserDirectory/.test(csFile), false)
check('🔴 旧成员 UserFilePath 已删除', /UserFilePath/.test(csFile), false)

const candidateBody = bodyOf(csFile, 'public static IEnumerable<string> CandidateDirectories()')
const idxLive = candidateBody.indexOf('yield return LiveDirectory')
const idxExe = candidateBody.indexOf('AppContext.BaseDirectory')
check('候选目录里有可写落点', idxLive >= 0, true)
check('候选目录里有 exe 目录（作种子）', idxExe >= 0, true)
check('🔴 可写落点**排在 exe 目录之前**（否则读了种子却写不回落点）', idxLive >= 0 && idxLive < idxExe, true)
check('候选目录去重（落点 == exe 目录时不会重复给）', /IsSameDirectory/.test(candidateBody), true)

const seedBody = bodyOf(csFile, 'public static string? FindSeedFile()')
check('种子查找会跳过可写落点（否则"种子"就是它自己）', /IsSameDirectory\(dir, LiveDirectory\)/.test(seedBody), true)

/* ======================================================================
 * B. AppSettingsStore —— 可写路径恒为落点；迁移一次性且不覆盖
 * ==================================================================== */

const writableBody = bodyOf(csStore, 'public static string ResolveWritableFilePath()')
check('可写路径指向 LiveFilePath', /AppSettingsFile\.LiveFilePath/.test(writableBody), true)
check(
  '🔴 可写路径不再"取第一个已存在的文件"（那正是被构建覆盖的那份）',
  /ResolveExistingFile/.test(writableBody),
  false,
)

const migrateBody = bodyOf(csStore, 'public static bool MigrateSeedIfNeeded()')
check('存在 MigrateSeedIfNeeded', migrateBody.length > 0, true)
check('迁移前先看落点配置是否已存在（已存在就返回 false）', /File\.Exists\(AppSettingsFile\.LiveFilePath\)/.test(migrateBody), true)
check('🔴 迁移用 overwrite: false（绝不覆盖用户数据）', /overwrite: false/.test(migrateBody), true)
check('迁移源是"种子文件"（跳过落点那份）', /AppSettingsFile\.FindSeedFile\(\)/.test(migrateBody), true)
check('迁移前建好落点目录（发布态/首次运行目录可能不存在）', /Directory\.CreateDirectory\(AppSettingsFile\.LiveDirectory\)/.test(migrateBody), true)

const readTreeBody = bodyOf(csStore, 'public static JsonObject ReadTree()')
const idxMigrate = readTreeBody.indexOf('MigrateSeedIfNeeded()')
const idxRead = readTreeBody.indexOf('ResolveExistingFile()')
check('ReadTree 里先迁移再读', idxMigrate >= 0 && idxRead >= 0, true)
check('🔴 迁移发生在读取之前（保证读到的就是后续要写的同一份）', idxMigrate < idxRead, true)

const mergeBody = bodyOf(csStore, 'public static IReadOnlyList<string> Merge(string patchJson)')
check('Merge 落盘用的是 ResolveWritableFilePath（= 落点）', /ResolveWritableFilePath\(\)/.test(mergeBody), true)
check('存在 EnsureFile（"打开配置文件"缺文件时先落盘）', /public static void EnsureFile\(\)/.test(csStore), true)
check('EnsureFile 落的是 LiveFilePath', /WriteAtomically\(AppSettingsFile\.LiveFilePath/.test(csStore), true)

// 🔴 落盘编码：默认编码器会把中文写成 \uXXXX，让配置文件的说明键退化成天书
check(
  '🔴 落盘不转义非 ASCII（否则中文说明键一存就变 \\uXXXX）',
  /UnsafeRelaxedJsonEscaping/.test(csStore),
  true,
)
check('落盘仍是缩进 JSON（给人看的）', /WriteIndented = true/.test(csStore), true)
check(
  '落盘编码选项真的用上了（不是定义了却没接线）',
  /root\.ToJsonString\(WriteOptions\)/.test(csStore),
  true,
)

/* ======================================================================
 * C. 启动早期完成迁移 —— 必须早于任何"读配置"
 * ==================================================================== */

const startupBody = csApp.slice(csApp.indexOf('protected override void OnStartup('))
const idxStartMigrate = startupBody.indexOf('MigrateSeedIfNeeded()')
const idxFirstRead = startupBody.indexOf('AppDatabase.Shared')
check('启动时调用 MigrateSeedIfNeeded', idxStartMigrate >= 0, true)
check('启动时会写一行"生效文件"诊断（排障时一眼看到用的是哪份）', /生效文件/.test(startupBody), true)
check('诊断里带上"项目根"（好判断是不是发布态）', /项目根/.test(startupBody), true)
check('🔴 迁移早于第一次读配置（AppDatabase.Shared）', idxStartMigrate >= 0 && idxFirstRead >= 0 && idxStartMigrate < idxFirstRead, true)

/* ======================================================================
 * D. 任何"写入"都不得指向构建输出目录
 * ==================================================================== */

check(
  '🔴 写入侧不再出现 AppContext.BaseDirectory（那是构建会重建的目录）',
  /WriteAtomically\([^)]*AppContext\.BaseDirectory/.test(csStore),
  false,
)
check(
  '落盘目标只有 AppSettingsFile 的落点一个来源',
  (csStore.match(/WriteAtomically\(/g) ?? []).length >= 2 &&
    !/WriteAtomically\(file \+|WriteAtomically\(Path\.Combine/.test(csStore),
  true,
)

/* ======================================================================
 * E. 桥接「打开配置文件」：缺文件先落盘
 * ==================================================================== */

const openBody = bodyOf(csBridge, 'public Task<string> OpenAppSettingsFile()', '\n    /// <summary>')
check('OpenAppSettingsFile 先确保文件存在', /AppSettingsStore\.EnsureFile\(\)/.test(openBody), true)
check(
  '🔴 不再用 Merge("{}") 假装"写"（空补丁会被白名单过滤掉，applied 为空直接 return）',
  /Merge\("\{\}"\)/.test(openBody),
  false,
)

/* ======================================================================
 * F. 设置页只有一个存储：appsettings.json
 * ----------------------------------------------------------------------
 * 背景（用户 2026-10-12）："设置页的所有配置都是在 appsettings.json 文件中，
 * 读取、修改也是操作 appsettings.json"。原先卡片折叠状态记 localStorage，
 * 是本页的**第二个存储** —— 现已并入 `App:SettingsCollapsed`。
 * ==================================================================== */

const tsSettingsView = readFileSync(join(root, 'Yuandl.Web/src/views/SettingsView.vue'), 'utf8')

check('🔴 设置页不再写 localStorage（配置只有一个落点）', /localStorage\.setItem/.test(tsSettingsView), false)
check(
  '设置页只剩一次 localStorage 读取（旧折叠状态的**一次性迁移**）',
  (tsSettingsView.match(/localStorage\.getItem/g) ?? []).length <= 1,
  true,
)
check(
  '折叠状态写的是 App:SettingsCollapsed（按键合并，不碰同段其它键）',
  /saveAppSettings\(\{ App: \{ SettingsCollapsed/.test(tsSettingsView),
  true,
)
check(
  '整页保存时也带上当前折叠状态（否则快照里的旧值会把刚折的卡弹回去）',
  /SettingsCollapsed: \{ \.\.\.collapsed\.value \}/.test(tsSettingsView),
  true,
)
check('App 段在可写白名单里（否则折叠状态保存被静默丢弃）', /"App",/.test(csStore), true)
check('GetAppSettings 会把 App 段整树给前端（否则读不到折叠状态）', csBridge.includes('"App"'), true)

/* ======================================================================
 * H. v3：设置页是 appsettings.json 的**唯一视图** —— 全量回读，含敏感段原值
 * ----------------------------------------------------------------------
 * 背景（用户 2026-10-12）："所有设置页面中的配置都需要从 appsettings.json 读取，
 * 包括数据库配置"。v2 让 Database / AiApiKeys"可写不可读原文"（只回掩码），
 * 结果是设置页成了**半盲表单**：连接串看不到、Key 只有掩码。
 * 下面的断言把新契约钉住，并阻止掩码机制以任何形式回来。
 * ==================================================================== */

const readableBody = bodyOf(csBridge, 'private static readonly string[] ReadableRoots')
check('🔴 可读段落成白名单（ReadableRoots）', readableBody.length > 0, true)
for (const name of ['"Database"', '"AiApiKeys"', '"Music"', '"Ffmpeg"', '"Adb"']) {
  check(`🔴 可读段含 ${name}（能写的就得能读，否则又是半盲表单）`, readableBody.includes(name), true)
}

const csBridgeCode = stripComments(csBridge)
check('🔴 桥接源码里不再有 sensitive 脱敏快照', /sensitive/i.test(csBridgeCode), false)
check('🔴 掩码机器已删除：BuildMaskedSnapshot', /BuildMaskedSnapshot/.test(csBridgeCode), false)
check('🔴 掩码机器已删除：Mask(', /static string Mask\(/.test(csBridgeCode), false)

// 能写 = 能读：可读段必须是可写段的子集（多出来的只能是"只读段"）
const writableRootsBlock = csStore.slice(
  csStore.indexOf('WritableRoots = new'),
  csStore.indexOf('};', csStore.indexOf('WritableRoots = new')),
)
for (const name of ['"Database"', '"AiApiKeys"']) {
  check(`🔴 ${name} 既在可写白名单也在可读白名单`, writableRootsBlock.includes(name) && readableBody.includes(name), true)
}

const tsHostTypes = readFileSync(join(root, 'Yuandl.Web/src/types/host.d.ts'), 'utf8')
check('🔴 前端类型里不再有 MaskedSettingSection（掩码视图已删）', /MaskedSettingSection/.test(tsHostTypes), false)
check('🔴 AppSettingsResult 里不再有 sensitive 字段', /sensitive\s*:/.test(tsHostTypes), false)

// 设置页必须**回显**(而不是只提交)：三条读点缺一，界面就会显示空值
check('🔴 设置页读 sections.Database 的连接串并回显', /sectionString\('Database',\s*'ConnectionString'\)/.test(tsSettingsView), true)
check('🔴 设置页读 sections.AiApiKeys 的 Key 并回显', /key: sectionString\('AiApiKeys'/.test(tsSettingsView), true)
check('🔴 设置页不再有掩码回显（maskedKeyOf）', /maskedKeyOf/.test(tsSettingsView), false)

/* ======================================================================
 * G. 端到端（可选）
 * ==================================================================== */

const port = process.argv[2] ?? '9222'

async function cdpAvailable(p) {
  try {
    const res = await fetch(`http://127.0.0.1:${p}/json/version`)
    return res.ok
  } catch {
    return false
  }
}

if (await cdpAvailable(port)) {
  const { connectCdp } = await import('./lib/cdp.mjs')
  const { callNative, close } = await connectCdp(port)

  try {
    const settings = await callNative('GetAppSettings')
    check('GetAppSettings ok', settings.ok, true)

    const reported = String(settings.data?.path ?? '')
    check('返回的配置路径非空', reported.length > 0, true)

    // 归一化后必须**恰好**落在项目根的 appsettings.json 上
    // （默认 = 仓库根/Yuandl.DevTools；e2e 可用 YUANDL_CONFIG_DIR 覆盖）
    const configDir = process.env.YUANDL_CONFIG_DIR ?? projectDir
    const expectedPath = normalize(join(configDir, 'appsettings.json')).replace(/\//g, '\\').toLowerCase()
    const normalized = normalize(reported).replace(/\//g, '\\').toLowerCase()

    check('🔴 配置路径 = 项目根下的 appsettings.json', normalized, expectedPath)
    check('配置文件名是 appsettings.json', /appsettings\.json$/.test(normalized), true)
    check('🔴 配置路径不在构建输出目录里（bin/ 是会被重建的）', /\\bin\\/.test(normalized), false)
    check(
      '🔴 配置路径不在 %APPDATA% 下（那条路已废弃）',
      normalized.startsWith(
        join(process.env.APPDATA ?? join(homedir(), 'AppData', 'Roaming'), 'Yuandl.DevTools')
          .replace(/\//g, '\\')
          .toLowerCase(),
      ),
      false,
    )

    // 落盘真检查：写一个哨兵键，然后**用 Node 直接读盘**核对（不信桥接的自我汇报）
    const sentinelKey = 'configPersistVerifySentinel'
    const sentinelValue = `verify-${Date.now()}`
    const save = await callNative(
      'SaveAppSettings',
      JSON.stringify({ App: { [sentinelKey]: sentinelValue } }),
    )
    check('SaveAppSettings ok', save.ok, true)
    check('applied 含 App 段', (save.data?.applied ?? []).includes('App'), true)

    const onDisk = existsSync(reported) ? readFileSync(reported, 'utf8') : ''
    check('🔴 保存的键真的写进了那个文件（Node 读盘核对）', onDisk.includes(sentinelKey), true)
    check('🔴 写进去的值就是提交的值', onDisk.includes(sentinelValue), true)
    check('文件里不含明文口令以外的意外内容（仍是可解析 JSON）', (() => {
      try {
        JSON.parse(onDisk)
        return true
      } catch {
        return false
      }
    })(), true)
    check(
      '🔴 落盘后中文说明键仍是中文（编码器没把它转成 \\uXXXX）',
      onDisk.includes('\\u5E94') === false && /[一-龥]/.test(onDisk),
      true,
    )

    // 清理哨兵键（值设 null = 删除该键，见 Merge 的合并语义）
    const cleanup = await callNative('SaveAppSettings', JSON.stringify({ App: { [sentinelKey]: null } }))
    check('清理哨兵键成功', cleanup.ok, true)
  } finally {
    await close?.()
  }
} else {
  console.log(`\n⚠️  端口 ${port} 上没有 CDP 端点 —— 跳过端到端（静态断言已全部跑过）。`)
}

/* ====================================================================== */

console.log(
  `\n✅ 通过 ${passed} 项` +
    (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`),
)
process.exit(failures.length === 0 ? 0 : 1)
