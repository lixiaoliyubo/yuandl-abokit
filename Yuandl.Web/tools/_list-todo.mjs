/**
 * 列出尚未迁移的页面（按中文块数从少到多），用于分批派工。
 */
import { readFileSync, readdirSync } from 'node:fs';
import { resolve } from 'node:path';

const viewsDir = resolve('src/views');
const files = readdirSync(viewsDir).filter((f) => f.endsWith('.vue'));

// 已登记的命名空间
const idx = readFileSync(resolve('src/locales/pages/index.ts'), 'utf8');
const done = new Set([...idx.matchAll(/^  ([A-Za-z0-9_]+),$/gm)].map((m) => m[1]));

function chunks(file) {
  const src = readFileSync(resolve(viewsDir, file), 'utf8');
  const tpl = src.match(/<template>[\s\S]*<\/template>/)?.[0] ?? '';
  return (tpl.match(/[一-鿿]{2,}/g) || []).length;
}

// 找出已迁移页面对应的 view 文件（按词条 key 前缀反查）
const srcAll = files.map((f) => ({ f, n: chunks(f) }));
const migrated = new Set();
for (const ns of done) {
  // 粗略：文件名包含 ns 的（不区分大小写、去掉 View 后缀）
  const base = ns.toLowerCase().replace(/view$/, '');
  for (const { f } of srcAll) {
    const fl = f.toLowerCase().replace(/\.vue$/, '').replace(/view$/, '');
    if (fl === base || fl.startsWith(base)) migrated.add(f);
  }
}

const rest = srcAll.filter((x) => !migrated.has(x.f)).sort((a, b) => a.n - b.n);
console.log(`总页面 ${files.length}，已迁移 ${migrated.size}，待迁移 ${rest.length}`);
console.log('');
const BATCH = 8;
for (let i = 0; i < rest.length; i += BATCH) {
  const batch = rest.slice(i, i + BATCH);
  console.log(`--- 批次 ${Math.floor(i / BATCH) + 1}（${batch.length} 页）---`);
  console.log(batch.map((x) => `${x.f}(${x.n})`).join(' '));
}
