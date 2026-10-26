#!/usr/bin/env node
/**
 * 检测「同一个词条 key 在同一处被连续渲染多次」。
 *
 * 用法：node tools/check-dup-render.cjs
 *
 * ---------------------------------------------------------------------------
 * 🔴 为什么需要这个脚本
 *
 * 脚本化批量迁移（`i18n-apply*.mjs`）把中文文案替换成 `t('pages.x.y')` 时，
 * 偶尔会在**同一处**把同一个词条输出多次 —— 比如原文是
 * "属性会变成 属性会变成 @属性名"，替换后变成
 * `{{ t('a') }}{{ t('a') }} {{ t('a') }}`。
 *
 * 这种重复**不会报错**，也不会被「残留中文」扫描发现（全是英文），
 * 但页面上会真的显示三遍 —— 用户一眼就看出来是坏的。
 *
 * ---------------------------------------------------------------------------
 * 🔴 扫描必须覆盖**跨行**（本脚本第一版的教训）
 *
 * 第一版按行切分再逐行找相邻插值，只能发现**同一行内**的重复。
 * 但 prettier 会把长模板折行：
 *
 *     >{{ t("pages.serialPortDebug.showRxTime") }}
 *       {{ t("pages.serialPortDebug.showRxTime") }}
 *
 * 这两段在同一行内是**查不到**的（第一版漏报 8 处，实测踩坑）。
 * 现在改为**扫全文**按字符偏移找插值，再比较「两个插值之间是否只有空白」——
 * 空白可以跨行，判定才准确。
 */
const fs = require('node:fs');
const path = require('node:path');

const SRC = path.resolve('src');

/** 模板插值 `{{ ... }}`（允许跨行，因为 `[\s\S]`） */
const INTERP_RE = /\{\{([\s\S]*?)\}\}/g;
/** 从插值内容里抽词条 key */
const KEY_RE = /t\(\s*['"]([^'"]+)['"]/;

function collect(dir, out = []) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) collect(p, out);
    else if (/\.(vue|ts)$/.test(e.name) && !e.name.endsWith('.d.ts')) out.push(p);
  }
  return out;
}

const problems = [];

for (const file of collect(SRC)) {
  const rel = path.relative(process.cwd(), file);
  const src = fs.readFileSync(file, 'utf8');

  // 扫全文找所有插值（记录字符偏移）
  const interps = [];
  let m;
  INTERP_RE.lastIndex = 0;
  while ((m = INTERP_RE.exec(src))) {
    const km = m[1].match(KEY_RE);
    interps.push({
      key: km ? km[1] : null,
      start: m.index,
      end: m.index + m[0].length,
      text: m[0].replace(/\s+/g, ' ').trim(),
    });
  }

  // 找**相邻**的重复（两个插值之间只有空白，空白可跨行）
  for (let i = 1; i < interps.length; i++) {
    const a = interps[i - 1];
    const b = interps[i];
    if (!a.key || !b.key || a.key !== b.key) continue;
    const between = src.slice(a.end, b.start);
    if (!/^\s*$/.test(between)) continue;

    const line = src.slice(0, a.start).split(/\r?\n/).length;
    problems.push({ file: rel, line, key: b.key, text: b.text.slice(0, 100) });
  }
}

if (!problems.length) {
  console.log('✅ 未发现相邻重复渲染的词条');
  process.exit(0);
}

console.log(`⚠️ 发现 ${problems.length} 处相邻重复渲染：\n`);
for (const p of problems) {
  console.log(`  ${p.file}:${p.line}  ${p.key}`);
  console.log(`      ${p.text}`);
}
console.log('\n修复：删掉多余的插值（同一个 key 连续出现多次 = 迁移脚本重复替换）');
process.exit(1);
