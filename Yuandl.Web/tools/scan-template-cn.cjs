/**
 * 扫描**会上屏**的硬编码中文（模板层）。
 *
 * 🔴 与 `scan-hardcoded-cn-literals.cjs` 的区别
 *
 * 那个脚本扫全 `src/` 的字符串字面量 —— 噪音极大（控制台日志、右键菜单、
 * 演示数据、内部错误信息…… 2383 处），大部分并**不显示在界面上**。
 *
 * 本脚本只看 **Vue 模板**里的：
 *   · 文本节点（`>中文<`）
 *   · 属性值里的中文（`:label="中文"` / `placeholder="中文"`）
 *   · 组件 props 里的中文默认值（`?? '中文'`）
 *
 * 这些是**真的会渲染到屏幕上的**，必须走词条。
 */
const fs = require('node:fs');
const path = require('node:path');

const SRC = path.resolve('src');

/** 允许保留中文的场景（数据 / 演示内容 / 母语名） */
const ALLOW = [
  // 语言选择器：每种语言用母语名自称
  '中文',
  // 演示数据（工具要处理的内容本身）
  '标题', '坏链接', '正文', '正常链接',
  // 行政区划标准名 / 浏览器产品名 = 数据
  '北京市', '台湾省', '360 极速浏览器', 'QQ 浏览器',
];

/** 剥掉注释，保留换行（否则行号会错） */
function stripComments(src) {
  return src
    .replace(/\/\*[\s\S]*?\*\//g, (m) => m.replace(/[^\n]/g, ' '))
    .replace(/(^|[^:])\/\/[^\n]*/g, (m) => m[1] ?? ' ');
}

function collect(dir, out = []) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) collect(p, out);
    else if (e.name.endsWith('.vue')) out.push(p);
  }
  return out;
}

const problems = [];

for (const file of collect(SRC)) {
  const rel = path.relative(process.cwd(), file);
  const raw = fs.readFileSync(file, 'utf8');

  // 只取 <template> 段
  const tm = raw.match(/<template>([\s\S]*?)<\/template>/);
  if (!tm) continue;
  const tpl = stripComments(tm[1]);
  const tplBase = raw.slice(0, tm.index).split(/\r?\n/).length;

  // 1) 文本节点：>中文<
  const textRe = />([^<>{}]*[\u4e00-\u9fff][^<>{}]*)</g;
  let m;
  while ((m = textRe.exec(tpl))) {
    const text = m[1].trim();
    if (!text) continue;
    if (ALLOW.some((a) => text.includes(a))) continue;
    const line = tplBase + tpl.slice(0, m.index).split(/\r?\n/).length;
    problems.push({ file: rel, line, kind: '文本节点', text: text.slice(0, 70) });
  }

  // 2) 属性值里的中文：xxx="中文" 或 :xxx="中文"（字符串字面量）
  const attrRe = /(?:^|\s)([:\w-]+)\s*=\s*(['"])([^'"]*[\u4e00-\u9fff][^'"]*)\2/g;
  while ((m = attrRe.exec(tpl))) {
    const text = m[3].trim();
    if (!text) continue;
    if (ALLOW.some((a) => text.includes(a))) continue;
    // 排除动态绑定里的插值（`{{ }}` 已在词条里）
    if (text.includes('{{')) continue;
    const line = tplBase + tpl.slice(0, m.index).split(/\r?\n/).length;
    problems.push({ file: rel, line, kind: `属性 ${m[1]}`, text: text.slice(0, 70) });
  }

  // 3) 组件 props 的中文默认值：`?? '中文'` / `|| '中文'`
  const defRe = /(\?\?|\|\|)\s*(['"])([^'"]*[\u4e00-\u9fff][^'"]*)\2/g;
  while ((m = defRe.exec(tpl))) {
    const text = m[3].trim();
    if (!text) continue;
    if (ALLOW.some((a) => text.includes(a))) continue;
    const line = tplBase + tpl.slice(0, m.index).split(/\r?\n/).length;
    problems.push({ file: rel, line, kind: `默认值 ${m[1]}`, text: text.slice(0, 70) });
  }
}

if (!problems.length) {
  console.log('✅ 模板层未发现会上屏的硬编码中文');
  process.exit(0);
}

console.log(`⚠️ 模板层发现 ${problems.length} 处会上屏的硬编码中文：\n`);
for (const p of problems) {
  console.log(`  ${p.file}:${p.line}  [${p.kind}]  ${JSON.stringify(p.text)}`);
}
process.exit(1);
