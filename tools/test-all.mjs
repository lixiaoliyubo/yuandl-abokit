/**
 * 一键跑全部验证
 * ----------------------------------------------------------------------------
 *   node tools/test-all.mjs [CDP端口]
 *
 * 分两类：
 *   · **单测**（14 个）—— 直接加载 `.ts`，不需要宿主，永远跑；
 *   · **端到端**（39 个）—— 需要宿主带 `--webview2-debug-port` 启动。
 *     探测不到调试端口时**跳过并明确提示**，而不是报失败（本地没开宿主不等于代码坏了）。
 *
 * ⚠️ `verify-port.mjs` 会往规则库写几条规则做真跑，跑完会自行删除。默认库已按 D2 决策
 *    改为**远程 TiDB**（§6.47）—— 想完全隔离请用 `YUANDL_PORTPROXY_DB` / `YUANDL_DBSYNC_DB`
 *    指一个临时 SQLite 文件再启动宿主（此时走"本地覆盖模式"，会自行建表）。
 *
 * ⚠️ `verify-apiclient.mjs` 会往 `RequestGroup_info` / `Request_info` 写一棵自己命名的
 *    子树（`__e2e_` 前缀）再删掉，但**仍建议用隔离库启动宿主**：它需要真发一次 HTTP
 *    请求（脚本自带一个本地 echo 服务），而"建了又删"若中途失败会留下残留行。
 *    隔离方式：`YUANDL_DB_CONNECTION` 指临时 SQLite + `YUANDL_DB_TYPE=Sqlite`。
 *
 * ⚠️ `verify-chat.mjs`（AI 助手）需要**本地 AI 桩**在跑，且宿主须指向它：
 *      `node tools/stub-ai-server.mjs 8765`
 *      `set YUANDL_AI_BASE_GITEEAI=http://127.0.0.1:8765/v1/` 后再启动宿主
 *    没配基地址时它会去打真的 GiteeAI —— 那会消耗配额，也断言不了"发出去的字节"。
 *    它同样往会话/消息表写自己的数据（跑完删掉），建议用隔离库。
 *
 * ⚠️ 本批次**不含** `verify-remote-db.mjs`：它验证的是「默认配置连远程库」这条路径，
 *    需要宿主**不带**上述覆盖变量启动，与批次的启动前提冲突，故单独手工跑。
 *
 * 「算法/格式」与「页面接线」是两类问题，前者不过后者没意义，
 * 因此单测失败会直接中止，不再跑端到端。
 */

import { spawnSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const port = process.argv[2] ?? '9222'

const UNIT_TESTS = [
  ['数字进制转换（算法）', 'test-number-base.mjs'],
  ['JSON 解析器', 'test-json-parser.mjs'],
  ['JSON → 实体类（对旧 C# 逐字节）', 'test-json-to-code.mjs'],
  ['JSON ↔ YAML（对旧 C# 语义比对）', 'test-json-yaml.mjs'],
  ['CSS 格式化 / 压缩（对旧 C# 逐字节）', 'test-css-format.mjs'],
  ['SQL 格式化（对旧 C# 结构等价）', 'test-sql-format.mjs'],
  ['GZip 编解码（与旧 C# 双向互操作）', 'test-gzip.mjs'],
  ['Cron 解析（对旧 C# 基准比对）', 'test-cron.mjs'],
  ['JWT 解析/验签/生成（对旧 C# 比对 + 与 .NET 互验）', 'test-jwt.mjs'],
  ['字符串工具（对旧 C# 逐字节）', 'test-string-utils.mjs'],
  ['正则匹配（语法树/代码生成 对旧 C# 逐字节）', 'test-regex-match.mjs'],
  ['颜色命名（对旧 C# 逐字节）', 'test-color.mjs'],
  ['数据库同步 AES（与旧 C# 双向互操作）', 'test-dbsync-aes.mjs'],
  ['ICO 容器构建（对旧 C# 逐字节）', 'test-ico.mjs'],
]

const E2E_TESTS = [
  ['桥接层 / 运行时', 'verify-runtime.mjs'],
  ['数字进制转换页面', 'verify-number-base.mjs'],
  ['JSON 格式化页面', 'verify-json-format.mjs'],
  ['JSON 转实体类页面', 'verify-json-to-code.mjs'],
  ['JSON / YAML 互转页面', 'verify-json-yaml.mjs'],
  ['CSS 格式化页面', 'verify-css-format.mjs'],
  ['SQL 格式化页面', 'verify-sql-format.mjs'],
  ['GZip 压缩/解压页面', 'verify-gzip.mjs'],
  ['Cron 表达式解析页面', 'verify-cron.mjs'],
  ['JWT 解密/加密页面', 'verify-jwt.mjs'],
  ['字符串工具页面', 'verify-string-utils.mjs'],
  ['正则表达式页面', 'verify-regex-match.mjs'],
  ['本文批量替换页面', 'verify-text-replace.mjs'],
  ['UUID / 密码生成器', 'verify-generators.mjs'],
  ['哈希生成器 / MIME 类型', 'verify-hash-mime.mjs'],
  ['证书解析', 'verify-certificate.mjs'],
  ['Ping 网络测试', 'verify-ping.mjs'],
  ['系统工具', 'verify-system-tool.mjs'],
  ['启动项管理', 'verify-win-startup.mjs'],
  ['注册表扫描', 'verify-registry-scan.mjs'],
  ['进程管理', 'verify-process.mjs'],
  ['远程桌面', 'verify-remote-desktop.mjs'],
  ['常用颜色', 'verify-color.mjs'],
  ['取色工具', 'verify-color-picker.mjs'],
  ['软件管理', 'verify-soft-manage.mjs'],
  ['时间戳工具', 'verify-timestamp.mjs'],
  ['文件搜索', 'verify-file-search.mjs'],
  ['书签管理', 'verify-bookmark.mjs'],
  ['剪贴板历史', 'verify-clipboard.mjs'],
  ['Android 证书生成', 'verify-android-keytool.mjs'],
  ['垃圾清理', 'verify-junk-cleaner.mjs'],
  ['系统优化', 'verify-wins-optimizer.mjs'],
  ['Socket 调试 / MQTT 测试', 'verify-socket-mqtt.mjs'],
  ['串口调试', 'verify-serial-port.mjs'],
  ['数据库同步', 'verify-dbsync.mjs'],
  ['端口管理 / 端口转发', 'verify-port.mjs'],
  ['API 客户端', 'verify-apiclient.mjs'],
  ['Ico 转换', 'verify-ico-converter.mjs'],
  // ⚠️ 会往远程库 `BarCode_Info` 写一行（内容带 `__e2e_qrcode__` 前缀）再按 id 删除；
  //    中途失败会在收尾段尽力清理。想完全隔离用 `YUANDL_DB_CONNECTION` 指临时 SQLite。
  ['二维码 / 条形码', 'verify-qrcode.mjs'],
  // ⚠️ 需要先起本地 AI 桩：`node tools/stub-ai-server.mjs 8765`，
  //    且宿主须以 `YUANDL_AI_BASE_GITEEAI=http://127.0.0.1:8765/v1/` 启动
  //    （否则会去打真的 GiteeAI）。脚本另接一个可选参数传桩端口，默认 8765。
  ['AI 助手', 'verify-chat.mjs'],
  // 不真的开录（选区要人手在覆盖层上拖）：只做静态成对检查 + 桥接状态/幂等探针。
  // 真实录制的验收清单见 README §6.55。
  ['GIF 录制', 'verify-gif-recorder.mjs'],
  // 只做静态成对检查 + 只读桥接探针（绝不切歌/调音量/开窗，避免污染用户会话）。
  // 声音/进度/小窗/歌词的物理行为验收清单见 README §6.56。
  ['音乐播放器', 'verify-music.mjs'],
  // 不真的开录（覆盖层会接管所有显示器 + 真实鼠标键盘，脚本无法可靠回收）：
  // 静态成对检查 + 只读探针 + **故意用非法参数**触发四个校验错误码（宿主在起会话前就拒绝）。
  // 真实录制的验收清单见 README §6.65。
  ['录屏', 'verify-recorder.mjs'],
  // ⚠️ 会往 `Mock_Acttion` 写几行（带前缀）再删除；收尾段尽力清理。隔离库见文件头。
  ['鼠标键盘录制', 'verify-mousekey.mjs'],
  // ⚠️ 会改写 appsettings.json 的 App/Features 段并在收尾还原；敏感段（Database/AiApiKeys）
  //    只做掩码只读 + 拒写断言，不落任何明文。
  ['设置', 'verify-settings.mjs'],
]

function run(script, extraArgs) {
  const result = spawnSync(
    process.execPath,
    ['--experimental-strip-types', join(here, script), ...extraArgs],
    { stdio: 'inherit' },
  )
  return result.status === 0
}

async function cdpReachable() {
  try {
    const response = await fetch(`http://127.0.0.1:${port}/json/version`, {
      signal: AbortSignal.timeout(1500),
    })
    return response.ok
  } catch {
    return false
  }
}

const started = Date.now()
const results = []

console.log('\n############ 单测 ############')
for (const [label, script] of UNIT_TESTS) {
  console.log(`\n--- ${label} ---`)
  const ok = run(script, [])
  results.push([label, ok])
  if (!ok) {
    console.log('\n⛔ 单测未通过，跳过端到端（页面接线对了也说明不了算法对）\n')
    process.exit(1)
  }
}

console.log('\n############ 端到端 ############')
if (await cdpReachable()) {
  for (const [label, script] of E2E_TESTS) {
    console.log(`\n--- ${label} ---`)
    const ok = run(script, [port])
    results.push([label, ok])
  }
} else {
  console.log(
    `\n⚠️  端口 ${port} 上没有 CDP 端点 —— 跳过端到端。\n` +
      `   如需运行，先启动：\n` +
      `     Yuandl.DevTools.exe --webview2-debug-port=${port}\n`,
  )
  for (const [label] of E2E_TESTS) {
    results.push([label, null])
  }
}

const seconds = ((Date.now() - started) / 1000).toFixed(1)
console.log('\n############ 汇总 ############\n')
for (const [label, ok] of results) {
  console.log(`  ${ok === null ? '⊘ 跳过' : ok ? '✓ 通过' : '✗ 失败'}  ${label}`)
}

const failed = results.filter(([, ok]) => ok === false)
console.log(
  failed.length === 0
    ? `\n✅ 全部通过（${seconds}s）\n`
    : `\n❌ ${failed.length} 项失败（${seconds}s）\n`,
)
process.exit(failed.length === 0 ? 0 : 1)
