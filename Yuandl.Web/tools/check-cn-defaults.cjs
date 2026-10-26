#!/usr/bin/env node
/**
 * 检测「组件里的硬编码中文默认值」。
 *
 * 用法：node tools/check-cn-defaults.cjs
 *
 * ---------------------------------------------------------------------------
 * 🔴 为什么需要这个脚本
 *
 * 典型形态：
 *
 *     <el-button>{{ props.label ?? '操作' }}</el-button>
 *
 * 早期版本把中文写死当默认值，靠「每个调用方都记得传 t(...)」来保证
 * 英文态不残留中文 —— 实测 **4 个页面漏传**，英文态留了一排中文按钮。
 *
 * 这类问题**静态的中文扫描查不出来**：
 *   · `scan-hardcoded-cn-all.mjs` 查的是「所有中文」→ 噪音太大（2383 处），
 *     真正的问题被淹没；
 *   · 运行时巡检查不到 → 组件默认值只在**没传 label 时**才生效，
 *     而调用方传了 label 的页面永远不会暴露问题。
 *
 * 本脚本精准锁定「`??` / `||` 后面的中文字面量」—— 那就是**兜底默认值**，
 * 一定是「作者忘了传 i18n」的痕迹。
 */
const fs = require('node:fs');
const path = require('node:path');

const SRC = path.resolve('src');

/** 允许保留中文的兜底（数据 / 演示内容 / 语言中立的领域表达） */
const ALLOW = [
  // 行政区划标准名 / 浏览器产品名 = 数据
  '北京市', '台湾省', '360 极速浏览器', 'QQ 浏览器',
  // 语言选择器：每种语言用母语名自称
  '中文',
  // 书签目录树的根节点名（数据）
  '(根)',
  // 人民币金额大写（中文特有表达，英文环境仍写「元」）
  '零',
  // 颜色名回退 —— 英文态走 `colorName`（英文分桶名），中文态走 `colorTitle`
  '未知颜色',
  // 解析/生成失败的消息 —— utils 是**一次性求值**的快照语义，
  //   抛出那一刻是什么语言就是什么语言（与「错误消息是快照」的约定一致）
  'XML 解析失败',
  '语法解析失败',
  '（未命名）',
  // 代码生成的示例文本（生成结果的一部分 = 数据）
  '示例文本 example@test.com 13800138000',
];

function collect(dir, out = []) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) {
      // 词条文件本身全是中文（那是词条源），跳过
      if (path.relative(SRC, p).replace(/\\/g, '/').startsWith('locales/')) continue;
      collect(p, out);
    } else if (/\.(vue|ts)$/.test(e.name) && !e.name.endsWith('.d.ts')) {
      out.push(p);
    }
  }
  return out;
}

/** 剥掉注释（保留换行，行号才不会错） */
function stripComments(src) {
  return src
    .replace(/\/\*[\s\S]*?\*\//g, (m) => m.replace(/[^\n]/g, ' '))
    .replace(/(^|[^:])\/\/[^\n]*/g, (m) => m[1] ?? ' ');
}

const problems = [];

for (const file of collect(SRC)) {
  const rel = path.relative(process.cwd(), file);
  const src = stripComments(fs.readFileSync(file, 'utf8'));

  // `?? '中文'` / `|| "中文"` / `?? \`中文\``
  const re = /(\?\?|\|\|)\s*(['"`])([^'"`\n]*[\u4e00-\u9fff][^'"`\n]*)\2/g;
  let m;
  while ((m = re.exec(src))) {
    const text = m[3].trim();
    if (!text) continue;
    if (ALLOW.some((a) => text.includes(a))) continue;
    const line = src.slice(0, m.index).split(/\r?\n/).length;
    problems.push({
      file: rel,
      line,
      kind: m[1],
      text: text.slice(0, 70),
      ctx: src.split(/\r?\n/)[line - 1].trim().slice(0, 100),
    });
  }
}

if (!problems.length) {
  console.log('✅ 未发现硬编码的中文兜底默认值');
  process.exit(0);
}

console.log(`⚠️ 发现 ${problems.length} 处硬编码中文兜底默认值：\n`);
for (const p of problems) {
  console.log(`  ${p.file}:${p.line}  [${p.kind}] ${JSON.stringify(p.text)}`);
  console.log(`      ${p.ctx}`);
}
console.log('\n修法：换成 i18n 词条（组件内用 t() 兜底，或调用方显式传值）。');
process.exit(1);
