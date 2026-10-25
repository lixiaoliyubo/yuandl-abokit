/**
 * 迁移规划辅助：统计各页面的中文文案量（一次性工具，用完即删）
 */
import { readFileSync, readdirSync } from 'node:fs';
import { resolve } from 'node:path';

const viewsDir = resolve('src/views');
const files = readdirSync(viewsDir).filter((f) => f.endsWith('.vue'));

/** 提取模板里的静态中文文本（粗略：模板段 + script 段里的中文串） */
function countCjk(file) {
  const src = readFileSync(resolve(viewsDir, file), 'utf8');
  // 模板段
  const tpl = src.match(/<template>[\s\S]*<\/template>/)?.[0] ?? '';
  // script 段（排除注释）
  const script = (src.match(/<script[^>]*>([\s\S]*?)<\/script>/)?.[1] ?? '')
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/\/\/.*$/gm, '');
  const cjk = /[一-鿿]/;
  const count = (text) => (text.match(cjk) ? (text.match(new RegExp(cjk.source, 'g')) || []).length : 0);
  return {
    tpl: count(tpl),
    script: count(script),
    // 模板里"看起来是文案"的中文片段数（引号/文本节点里成串出现）
    chunks: (tpl.match(/[一-鿿]{2,}/g) || []).length,
  };
}

const rows = files.map((f) => ({ f, ...countCjk(f) }));
rows.sort((a, b) => b.chunks - a.chunks);

console.log('页面总数:', rows.length);
console.log('总中文块数:', rows.reduce((s, r) => s + r.chunks, 0));
console.log('\n--- 文案量最大的 25 个页面 ---');
for (const r of rows.slice(0, 25)) {
  console.log(String(r.chunks).padStart(4), r.f);
}
console.log('\n--- 文案量最小的 15 个（先迁这些，快速建立正反馈）---');
for (const r of rows.filter((x) => x.chunks > 0).slice(-15)) {
  console.log(String(r.chunks).padStart(4), r.f);
}
console.log('\n零中文页面:', rows.filter((r) => r.chunks === 0).length, '个');
