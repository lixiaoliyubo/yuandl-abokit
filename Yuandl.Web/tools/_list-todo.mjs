/**
 * 列出尚未迁移的页面（按中文块数从少到多），用于分批派工。
 *
 * 🔴 「已迁移」的判定：**存在对应的词条文件**（`src/locales/pages/<ns>.ts`），
 *    而不是解析 `index.ts` 里的登记行 —— 词条已改成 `import.meta.glob`
 *    自动发现，源码里不再有登记行，按旧办法判定会全部误判为「未迁移」。
 *
 * 视图 ↔ 词条的对应：视图文件名去掉 `View` 后缀、转为小驼峰，
 * 即为词条文件���（如 `Base64ImageView.vue` → `base64Image.ts`）。
 */
import { readFileSync, readdirSync, existsSync } from 'node:fs';
import { resolve } from 'node:path';

const viewsDir = resolve('src/views');
const catalogDir = resolve('src/locales/pages');
const files = readdirSync(viewsDir).filter((f) => f.endsWith('.vue'));

/** 已登记的词条命名空间 = 词条目录下的 .ts 文件名（去掉 index） */
const done = new Set(
  readdirSync(catalogDir)
    .filter((f) => f.endsWith('.ts') && f !== 'index.ts')
    .map((f) => f.replace(/\.ts$/, '')),
);

/** 视图文件名 → 词条命名空间：`Base64ImageView.vue` → `base64Image` */
function nsOf(file) {
  return file
    .replace(/\.vue$/, '')
    .replace(/View$/, '')
    .replace(/^./, (c) => c.toLowerCase());
}

/** 模板里的中文块数（粗略工作量指标） */
function chunks(file) {
  const src = readFileSync(resolve(viewsDir, file), 'utf8');
  const tpl = src.match(/<template>[\s\S]*<\/template>/)?.[0] ?? '';
  return (tpl.match(/[一-鿿]{2,}/g) || []).length;
}

const srcAll = files.map((f) => ({ f, n: chunks(f), ns: nsOf(f) }));

/** 已迁移：词条文件存在，且视图里确实引用了该命名空间 */
const migrated = srcAll.filter((x) => {
  if (!done.has(x.ns)) return false;
  const src = readFileSync(resolve(viewsDir, x.f), 'utf8');
  return src.includes(`pages.${x.ns}.`);
});

const migratedSet = new Set(migrated.map((x) => x.f));
const rest = srcAll.filter((x) => !migratedSet.has(x.f)).sort((a, b) => a.n - b.n);

console.log(`总页面 ${files.length}，已迁移 ${migratedSet.size}，待迁移 ${rest.length}`);
console.log('');
const BATCH = 8;
for (let i = 0; i < rest.length; i += BATCH) {
  const batch = rest.slice(i, i + BATCH);
  console.log(`--- 批次 ${Math.floor(i / BATCH) + 1}（${batch.length} 页）---`);
  console.log(batch.map((x) => `${x.f}(${x.n})`).join(' '));
}
