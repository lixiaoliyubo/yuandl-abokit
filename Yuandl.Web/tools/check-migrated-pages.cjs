/**
 * 页面迁移状态核查（可复跑）
 * ---------------------------------------------------------------------------
 * 用法：node tools/check-migrated-pages.cjs [页面名...]
 *
 * 🔴 **为什么要独立于验证器**：
 *    子代理的「完成报告」可能与实际不符 —— 声称迁了却没建词条文件、
 *    视图里没引 `useI18n`。光看验证器的「残留清单」不够直观，
 *    这里直接从**文件事实**判定每页是否真的迁完。
 *
 * 判定标准（三个都要满足才算迁完）：
 *   1. 视图里 `useI18n` 出现 ≥ 1 次（说明接了 i18n）
 *   2. `src/locales/pages/<ns>.ts` 存在（建了词条）
 *   3. 词条文件里 `en` 段有非空值（真的翻了，不是空壳）
 *
 * 退出码：有页面未迁完 → 1；全迁完 → 0
 */
const fs = require('node:fs');
const path = require('node:path');

const VIEWS = path.resolve('src/views');
const CATALOGS = path.resolve('src/locales/pages');

/** 视图文件名 → 命名空间 */
const nsOf = (f) => f.replace(/View\.vue$/, '').replace(/^./, (c) => c.toLowerCase());

/** 词条文件的 en 段是否有非空值 */
function hasEnglish(file) {
  const src = fs.readFileSync(file, 'utf8');
  // 找 `const en` 段，检查有没有非空字符串（双引号或单引号都认）
  const enStart = src.indexOf('const en');
  if (enStart < 0) return false;
  const enBody = src.slice(enStart);
  const values = [...enBody.matchAll(/:\s*(["'])(.*?)\1/g)].map((m) => m[2]);
  return values.some((v) => v.trim().length > 0);
}

/**
 * 递归收集页面组件（分类子目录只改文件位置）。
 * @param {string} dir 目录
 * @param {string[]} out 结果
 * @returns {string[]} 文件绝对路径
 */
function collectViews(dir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) collectViews(full, out);
    else if (entry.name.endsWith('View.vue')) out.push(full);
  }
  return out;
}

/**
 * 按命名空间查找词条文件（支持分类子目录）。
 * @param {string} ns 命名空间（词条文件名去扩展名）
 * @returns {string|null} 绝对路径
 */
function findCatalog(ns) {
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        const hit = walk(full);
        if (hit) return hit;
      } else if (entry.name.toLowerCase() === `${ns}.ts`.toLowerCase()) {
        return full;
      }
    }
    return null;
  };
  return walk(CATALOGS);
}

const all = collectViews(VIEWS).map((viewFile) => {
    const f = path.basename(viewFile);
    const view = f;
    const ns = nsOf(f);
    const catFile = findCatalog(ns);
    const usesI18n = /useI18n/.test(fs.readFileSync(viewFile, 'utf8'));
    const hasCatalog = catFile !== null;
    const hasEn = hasCatalog ? hasEnglish(catFile) : false;
    return { view, ns, usesI18n, hasCatalog, hasEn, done: usesI18n && hasCatalog && hasEn };
  });

/** 命令行指定的页面（不指定则全部） */
const only = process.argv.slice(2).filter((a) => !a.startsWith('-'));
const targets = only.length
  ? all.filter((a) => only.some((o) => a.view.toLowerCase().includes(o.toLowerCase())))
  : all;

const bad = targets.filter((t) => !t.done);
const good = targets.filter((t) => t.done);

console.log(`核查 ${targets.length} 个页面：已迁 ${good.length} / 未迁 ${bad.length}`);
if (bad.length) {
  console.log('');
  for (const t of bad) {
    const why = [];
    if (!t.usesI18n) why.push('视图未 useI18n');
    if (!t.hasCatalog) why.push('无词条文件');
    else if (!t.hasEn) why.push('en 段全空');
    console.log(`  ❌ ${t.view.padEnd(26)} ${why.join(' / ')}`);
  }
}
process.exit(bad.length ? 1 : 0);
