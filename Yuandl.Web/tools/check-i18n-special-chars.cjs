/**
 * 词条值里的 vue-i18n 特殊字符检查（可复跑）
 * ---------------------------------------------------------------------------
 * vue-i18n 的 message 编译器有两个**会静默吃掉内容**的语法：
 *
 *   1. **竖线 `|` 是复数分隔符** —— 词条值里出现未转义的 `|`，
 *      编译器会把它当复数语法，后半段直接丢失。
 *      实测：`Images (*.png)|*.png|All files (*.*)|*.*` → 渲染成 `*.png`
 *      （文件对话框的过滤器被截断 → 用户选不到正确文件类型，**功能损坏**）。
 *   2. **花括号 `{` `}` 是占位符语法** —— 未转义会被当占位符解析。
 *
 * 这两个都不会报错 —— 页面照常渲染，只是内容被悄悄改掉。
 * 所以必须在**提交前**静态扫出来。
 *
 * ✅ 正确写法：竖线写成 `\\|`（**源码里两个反斜杠**）。
 *
 * 🔴 为什么是**两个**反斜杠 —— 这里有**两层解析**：
 *   1. TS/JS 字符串字面量解析：源码 `\\|` → 运行时值 `\|`；
 *   2. vue-i18n 的 message 编译器：运行时值 `\|` → 输出 `|`。
 *   只写一个反斜杠的话，第 1 层就把它吃掉了，第 2 层看到的是裸竖线
 *   → 当成复数分隔符 → 内容被截断。
 *   实测：源码写 `"A (*.png)\|*.png"` → 渲染成 `*.png`（后半段全丢）。
 *
 * 花括号同理：源码写 `\\{` `\\}`。
 *
 * 用法：node tools/check-i18n-special-chars.cjs
 */
const fs = require('node:fs');
const path = require('node:path');

const LOCALES_DIR = path.resolve('src/locales');

/** 收集所有词条文件（pages/ 子目录 + 根目录的共享词条） */
function collectFiles(dir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, entry.name);
    if (entry.isDirectory()) collectFiles(p, out);
    else if (entry.name.endsWith('.ts') && !entry.name.endsWith('.d.ts')) out.push(p);
  }
  return out;
}

const problems = [];

/**
 * 🔴 取值方式：扫**整个文件**的 `key: "值"` / `key: '值'`（不按行）。
 *
 * 之前是逐行正则 `:\s*(["'])...\1\s*,?\s*$`，只能匹配**值在同一行**的情况。
 * 但 prettier 会把长文案折行：
 *
 *     orderByRequired:
 *       '目标方言的 OFFSET/FETCH 要求先有 ORDER BY —— ...',
 *
 * 这种多行格式的词条**整条被跳过** → 检查器漏报。
 * 实际踩过的坑：`sqlDialect.notes.sqlServerConcat` 里的裸 `||`，
 * 正是多行格式，检查器放过了它，浏览器实测才报 `SyntaxError: 2`。
 */
function scanValues(src, rel) {
  // 注释块整体跳过（词条文件头部的说明文字里有大量示例）
  const body = src.replace(/\/\*[\s\S]*?\*\//g, (m) => m.replace(/[^\n]/g, ' '));
  // `key: "值"` / `key: '值'`（值可跨行；用非贪婪匹配到配对的引号）
  const re = /:\s*(["'])((?:\\.|(?!\1)[^\\])*)\1/g;
  let m;
  while ((m = re.exec(body))) {
    const raw = m[2];
    const line = body.slice(0, m.index).split('\n').length;

    // 🔴 判定分两层解析来算：
    //    ① TS/JS 字符串字面量：n 个反斜杠 + 竖线 → 运行时剩 floor(n/2) 个反斜杠
    //       （`\|` 里的反斜杠被 JS 当转义符吃掉，竖线留下）
    //    ② vue-i18n message 编译器：运行时竖线前有**奇数个**反斜杠 → 输出裸竖线 ✅
    //       偶数个（含 0）→ 当复数分隔符 → 后半段丢失 ❌
    //
    //    所以源码里竖线前需要 **2 个**反斜杠（`\\|`）：
    //       n=0 → 运行时 0 个 ❌   n=1 → 运行时 0 个 ❌
    //       n=2 → 运行时 1 个 ✅   n=3 → 运行时 1 个 ✅
    //       n=4 → 运行时 2 个 ❌（`\\` 被当转义反斜杠，竖线又变裸的）
    const barePipe = hasBarePipe(raw);
    // 花括号同理：`{` `}` 是占位符语法。
    //    `{domain}` `{msg}` 这类**具名占位符**是故意的，不能误报。
    //    其余花括号（如 CSS 的 `body { }`、JSON 的 `{`）需要转义成 `\\{`。
    const rest = raw.replace(/\{[A-Za-z][A-Za-z0-9_]*\}/g, '');
    const bareBrace = hasBareBrace(rest);
    // 🔴 `@` 是 vue-i18n 的 **linked message** 起始符（`@:some.key`）。
    //    裸 @ 会让整条词条**编译抛错**（Invalid linked format），
    //    页面整块渲染失败（App.vue 显示「页面渲染失败」，控制台 SyntaxError）。
    //    与竖线/花括号同理，源码需写 2 个反斜杠 `\\@`。
    const bareAt = hasBareAt(raw);
    if (barePipe || bareBrace || bareAt) {
      problems.push({
        file: rel,
        line,
        issues: [
          barePipe ? '竖线转义层数不对（源码需写 \\\\| ，运行时才是 \\|）' : null,
          bareBrace ? '花括号转义层数不对（源码需写 \\\\{ ）' : null,
          bareAt ? '@ 未转义（源码需写 \\\\@ ，否则 linked message 语法直接编译失败）' : null,
        ].filter(Boolean),
        value: raw.slice(0, 100),
      });
    }
  }
}

for (const file of collectFiles(LOCALES_DIR)) {
  const rel = path.relative(process.cwd(), file);
  // 跳过非词条文件（实例、类型基建）
  if (rel.includes('index.ts') || rel.includes('catalog-types')) continue;

  scanValues(fs.readFileSync(file, 'utf8'), rel);
}

/**
 * 源码字面量里是否存在「运行时会成为裸竖线」的竖线。
 * 判定：竖线前连续反斜杠数 n → 运行时剩 floor(n/2) 个 → 偶数即裸竖线。
 */
function hasBarePipe(raw) {
  const re = /(\\*)\|/g;
  let m;
  while ((m = re.exec(raw))) {
    if (Math.floor(m[1].length / 2) % 2 === 0) return true;
  }
  return false;
}

/** 花括号同理：源码里 n 个反斜杠 → 运行时 floor(n/2) 个 → 偶数即裸花括号 */
function hasBareBrace(raw) {
  const re = /(\\*)([{}])/g;
  let m;
  while ((m = re.exec(raw))) {
    if (Math.floor(m[1].length / 2) % 2 === 0) return true;
  }
  return false;
}

/**
 * `@` 同理：vue-i18n 把 `@` 当 linked message 起始符（`@:some.key`）。
 * 裸 @ → 编译直接抛 "Invalid linked format" → 页面整块渲染失败。
 * 源码里 n 个反斜杠 → 运行时 floor(n/2) 个 → **奇数**才当成已转义。
 */
function hasBareAt(raw) {
  const re = /(\*)@/g;
  let m;
  while ((m = re.exec(raw))) {
    if (Math.floor(m[1].length / 2) % 2 === 0) return true;
  }
  return false;
}

if (!problems.length) {
  console.log('✅ 所有词条值均无未转义的竖线 / 花括号 / @');
  process.exit(0);
}

console.log(`⚠️ 发现 ${problems.length} 处未转义的特殊字符：`);
for (const p of problems) {
  console.log(`  ${p.file}:${p.line}  ${p.issues.join('；')}`);
  console.log(`      ${p.value}`);
}
console.log('');
console.log('修复方式：源码里竖线写成 \\\\| （两个反斜杠），花括号写成 \\\\{ \\\\}');
console.log('  —— 单个反斜杠会被 TS 字符串解析层吃掉，运行时仍是裸字符');
console.log('  自动修复：node tools/fix-catalog-at.mjs');
process.exit(1);
