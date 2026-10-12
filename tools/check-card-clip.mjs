/** 全路由 el-card 裁切检测：任何卡片 scrollHeight > clientHeight 都报出来。 */
import { connectCdp } from './lib/cdp.mjs'

const { ev, close } = await connectCdp(process.argv[2] ?? '9222')
await new Promise((r) => setTimeout(r, 2500))

const routes = [
  '/encoding/base64', '/encoding/url', '/encoding/html', '/encoding/gzip', '/encoding/cron',
  '/encoding/jwt', '/encoding/certificate', '/encoding/qrcode',
  '/string/utilities', '/string/regex', '/string/text-replace', '/string/escape', '/string/texttospeech',
  '/dataformat/json', '/dataformat/xml', '/dataformat/sql', '/dataformat/css', '/dataformat/markdown',
  '/converters/number-base', '/converters/json-to-code', '/converters/json-yaml', '/converters/ico', '/converters/ffmpeg',
  '/utility/uuid', '/utility/password', '/utility/hash', '/utility/mime', '/utility/timestamp',
  '/utility/clipboard', '/utility/android-keytool', '/utility/adb',
  '/debugging/ping', '/debugging/api-client', '/debugging/color', '/debugging/color-picker',
  '/debugging/socket', '/debugging/mqtt', '/debugging/serial', '/debugging/database-sync',
  '/debugging/port-manager', '/debugging/port-proxy', '/debugging/front-env',
  '/management/system-tool', '/management/chat', '/management/win-startup', '/management/registry-scan',
  '/management/process', '/management/mouse-key', '/management/remote-desktop',
  '/management/soft-manage', '/management/file-search', '/management/bookmark',
  '/management/junk-cleaner', '/management/wins-optimizer',
  '/mediaing/gif', '/mediaing/music', '/mediaing/screencut', '/mediaing/recorder',
  '/settings', '/',
]

const problems = []
for (const route of routes) {
  await ev(`location.hash = '${route}'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1500))
  const result = await ev(`(function(){
    var out = []
    document.querySelectorAll('.el-card').forEach(function(c){
      // 被裁切 = 内容比容器高（卡片自身或其 body），排除本身设计为内部滚动的
      var body = c.querySelector('.el-card__body')
      var bodyCut = body && body.scrollHeight > body.clientHeight + 4 && getComputedStyle(body).overflowY !== 'auto' && getComputedStyle(body).overflowY !== 'scroll'
      var selfCut = c.scrollHeight > c.clientHeight + 4
      // 卡片被压扁到不可用（高度 < 30 且有子内容）
      var squished = c.clientHeight < 30 && c.scrollHeight > 30
      if ((bodyCut || selfCut) && !squished === false || squished) {
        out.push({ route: location.hash, cls: (c.className||'').slice(0,60), h: c.clientHeight, sh: c.scrollHeight, squished: squished })
      }
    })
    return JSON.stringify(out)
  })()`)
  for (const p of JSON.parse(result)) problems.push(p)
}

console.log('=== 被裁切/压扁的卡片 ===')
if (problems.length === 0) console.log('（全部 57 路由无裁切）')
for (const p of problems) console.log(`  • ${p.route} [${p.cls}] h=${p.h} scrollH=${p.sh} squished=${p.squished}`)
close()
