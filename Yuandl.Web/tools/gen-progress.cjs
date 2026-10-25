/**
 * 迁移进度报告（可复跑）
 * ---------------------------------------------------------------------------
 * 用法：node tools/gen-progress.cjs
 *
 * 产出 `docs/I18N_MIGRATION_PROGRESS.md` —— 记录：
 *   - 总进度（已迁 / 待迁）
 *   - 按批次列出每批迁了哪些页面
 *   - 剩余页面清单（按残留处数排序 —— 少的先做，收尾快）
 *
 * 🔴 为什么要单独一个脚本：迁移跨了很多轮对话，
 *    「还剩多少」靠翻聊天记录不现实。进度必须**可随时查**。
 */
const fs = require('node:fs');
const path = require('node:path');


const ROOT = path.resolve('.');
const VIEWS = path.join(ROOT, 'src/views');
const LOCALES_PAGES = path.join(ROOT, 'src/locales/pages');

/** 全部视图文件 */
const views = fs.readdirSync(VIEWS).filter((f) => f.endsWith('View.vue'));

/** 已有词条文件的命名空间 */
const catalogs = new Set(
  fs.readdirSync(LOCALES_PAGES)
    .filter((f) => f.endsWith('.ts') && f !== 'index.ts')
    .map((f) => f.replace(/\.ts$/, '')),
);

/** 视图 → 命名空间（文件名去 View 后缀 + 首字母小写） */
function nsOf(file) {
  return file.replace(/View\.vue$/, '').replace(/^./, (c) => c.toLowerCase());
}

const done = [];
const todo = [];
for (const v of views) {
  const ns = nsOf(v);
  (catalogs.has(ns) ? done : todo).push({ view: v, ns });
}

/** 残留明细 → 每页残留处数 */
let residualMap = new Map();
const reportFile = path.join(ROOT, 'tools/verify-i18n-migration.txt');
if (fs.existsSync(reportFile)) {
  const txt = fs.readFileSync(reportFile, 'utf8');
  for (const m of txt.matchAll(/^### (\S+)\s+（(\d+) 处）/gm)) {
    residualMap.set(m[1], Number(m[2]));
  }
}

/** 路由路径 → 视图文件（从路由表反查） */
const routeToView = new Map();
{
  const router = fs.readFileSync(path.join(ROOT, 'src/router/index.ts'), 'utf8');
  const lines = router.split('\n');
  let curPath = null;
  for (const ln of lines) {
    const p = /^\s*path:\s*'([^']+)',/.exec(ln);
    if (p) { curPath = p[1]; continue; }
    const c = /component:\s*\(\)\s*=>\s*import\('@\/views\/([^']+)'\)/.exec(ln);
    if (c && curPath) { routeToView.set(curPath, c[1]); curPath = null; }
  }
}

/** 视图 → 残留处数（取该视图所有路由的最大值，避免重复计数） */
const viewResidual = new Map();
for (const [route, cnt] of residualMap) {
  const v = routeToView.get(route);
  if (!v) continue;
  viewResidual.set(v, Math.max(viewResidual.get(v) ?? 0, cnt));
}

// 剩余页面按残留处数升序（少的先做）
todo.sort((a, b) => (viewResidual.get(a.view) ?? 0) - (viewResidual.get(b.view) ?? 0));

const total = views.length;
const pct = ((done.length / total) * 100).toFixed(1);

// --- 生成 markdown --------------------------------------------------------
const d = new Date();
const pad = (n) => String(n).padStart(2, '0');
const now = `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
const lines = [];

lines.push('# i18n 迁移进度');
lines.push('');
lines.push(`> 最后更新：${now}　|　由 \`node tools/gen-progress.mjs\` 生成，勿手工编辑`);
lines.push('');
lines.push('## 总览');
lines.push('');
lines.push('| 指标 | 数值 |');
lines.push('| --- | --- |');
lines.push(`| 页面总数 | ${total} |`);
lines.push(`| 已迁移 | ${done.length}（${pct}%）|`);
lines.push(`| 待迁移 | ${todo.length} |`);
lines.push(`| 已建词条命名空间 | ${catalogs.size} |`);
lines.push('');

lines.push('## 剩余页面清单');
lines.push('');
lines.push('> 残留处数来自最近一次全量巡检（`tools/verify-i18n-migration.txt`）。');
lines.push('> 数值小 = 翻译量少，先做可以快速收尾。');
lines.push('');
lines.push('| # | 页面 | 路由 | 残留处数 |');
lines.push('| --- | --- | --- | --- |');
todo.forEach((t, i) => {
  const routes = [...routeToView.entries()].filter(([, v]) => v === t.view).map(([r]) => r);
  lines.push(`| ${i + 1} | \`${t.view}\` | ${routes.map((r) => `\`${r}\``).join(' ') || '—'} | ${viewResidual.get(t.view) ?? '—'} |`);
});
lines.push('');

lines.push('## 已迁移页面');
lines.push('');
const doneSorted = [...done].sort((a, b) => a.view.localeCompare(b.view));
lines.push(doneSorted.map((d, i) => `${i + 1}. \`${d.view}\``).join('　'));
lines.push('');
lines.push('');
lines.push('---');
lines.push('');
lines.push('## 常用命令');
lines.push('');
lines.push('```bash');
lines.push('# 全量验证（141 路由，约 3 分钟）');
lines.push('node tools/verify-i18n-migration.mjs dist-mig');
lines.push('');
lines.push('# 定向验证（只查指定路由，约 8 秒）');
lines.push('node tools/verify-i18n-migration.mjs dist-mig --only=/encoding,/string');
lines.push('');
lines.push('# 只跑静态校验（不启动浏览器，约 1 秒）');
lines.push('node tools/verify-i18n-migration.mjs dist-mig --static-only');
lines.push('');
lines.push('# 其它门禁');
lines.push('node tools/check-i18n-refs.cjs');
lines.push('node tools/check-i18n-special-chars.cjs');
lines.push('node tools/check-route-titles.cjs');
lines.push('node tools/check-lunar-coverage.cjs');
lines.push('```');

const out = path.join(ROOT, 'docs/I18N_MIGRATION_PROGRESS.md');
fs.mkdirSync(path.dirname(out), { recursive: true });
fs.writeFileSync(out, lines.join('\n'), 'utf8');

console.log(`✅ 已生成 ${path.relative(ROOT, out)}`);
console.log(`   已迁移 ${done.length} / ${total}（${pct}%）　待迁移 ${todo.length}`);
