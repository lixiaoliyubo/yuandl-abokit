/**
 * 检测词条里的**中英标点混用**。
 *
 * 🔴 典型症状：中文词条用全角括号「（）」，英文词条用半角「()」，
 *    但模板把**右括号硬编码**在词条外面 → 拼出 "Download one (一寸 295×413）"
 *    这种半角开 + 全角闭的畸形标点。
 *
 * 做法：把 zh / en 的同名 key 配对，检查同一个 key 的两侧标点风格是否一致。
 */
const fs = require('node:fs');
const path = require('node:path');

const DIR = path.resolve('src/locales/pages');

/** 全角 → 半角 的映射（只查会「混用」的常见标点） */
const PAIRS = [
  ['（', '('],
  ['）', ')'],
  ['，', ','],
  ['：', ':'],
  ['；', ';'],
  ['！', '!'],
  ['？', '?'],
  ['【', '['],
  ['】', ']'],
  ['《', '<'],
  ['》', '>'],
  ['“', '"'],
  ['”', '"'],
  ['‘', "'"],
  ['’', "'"],
];

/** 取词条文件里的一段（zh / en）的顶层 key → value */
function parseBlock(src, startMarker) {
  const start = src.indexOf(startMarker);
  if (start < 0) return null;
  // 到下一个 `const ` 声明为止
  const rest = src.slice(start);
  const next = rest.slice(1).search(/\nconst\s/);
  const block = next > 0 ? rest.slice(0, next + 1) : rest;

  const out = new Map();
  const re = /([A-Za-z_$][\w$]*)\s*:\s*'((?:[^'\\]|\\.)*)'/g;
  let m;
  while ((m = re.exec(block))) {
    out.set(m[1], m[2]);
  }
  return out;
}

const problems = [];
const files = fs.readdirSync(DIR).filter((f) => f.endsWith('.ts'));

for (const f of files) {
  const src = fs.readFileSync(path.join(DIR, f), 'utf8');
  const zh = parseBlock(src, 'const zh');
  const en = parseBlock(src, 'const en');
  if (!zh || !en) continue;

  for (const [key, zhVal] of zh) {
    const enVal = en.get(key);
    if (enVal === undefined) continue;

    for (const [full, half] of PAIRS) {
      const zhHasFull = zhVal.includes(full);
      const zhHasHalf = zhVal.includes(half);
      const enHasFull = enVal.includes(full);
      const enHasHalf = enVal.includes(half);

      // zh 用全角 + en 用半角 → 一致（正常）
      // zh 用全角 + en 也用全角 → 不一致（英文里出现全角标点）
      // zh 用半角 + en 用全角 → 不一致
      if (zhHasFull && enHasFull) {
        problems.push({ file: f, key, kind: 'en 用了全角标点', ch: full, en: enVal });
      }
      if (zhHasHalf && !zhHasFull && enHasFull && !enHasHalf) {
        problems.push({ file: f, key, kind: 'zh 半角 / en 全角', ch: full, en: enVal });
      }
    }
  }
}

if (!problems.length) {
  console.log('✅ 未发现中英标点混用');
  process.exit(0);
}

console.log(`⚠️ 发现 ${problems.length} 处中英标点风格不一致：\n`);
for (const p of problems) {
  console.log(`  ${p.file}  ${p.key}  [${p.kind}] 「${p.ch}」`);
  console.log(`      en: ${p.en.slice(0, 90)}`);
}
process.exit(1);
