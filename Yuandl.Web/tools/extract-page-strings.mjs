/**
 * 迁移辅助：从页面 .vue 里抽取**面向用户的文案**，生成词条骨架。
 *
 * 用法：node tools/extract-page-strings.mjs <ViewName> [更多名字...]
 * 输出：可直接粘进 `src/locales/pages/index.ts` 的 { zh, en } 骨架（en 留空待填）
 *
 * 🔴 抽取范围（**只取面向用户的文案**，不取代码注释）：
 *   · 模板里的文本节点
 *   · 模板里的静态属性值（label / placeholder / title / description / alt）
 *   · script 里的字符串字面量（ElMessage 的消息、报错文案等）
 *
 * 🔴 排除：
 *   · 注释（块注释 / 行注释）
 *   · 纯代码字符串（import 路径、CSS 类名、URL、正则、格式化串）
 */
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

const CJK = /[一-鿿]/;

const views = process.argv.slice(2);
if (views.length === 0) {
  console.error('用法：node tools/extract-page-strings.mjs <ViewName> [...]');
  process.exit(1);
}

/** 去掉注释，保留字符串字面量里的内容 */
function stripComments(src) {
  return src
    .replace(/\/\*[\s\S]*?\*\//g, (m) => m.replace(/[^\n]/g, ' '))
    .replace(/(^|[^:])\/\/[^\n]*/g, (m, p1) => p1);
}

function extract(file) {
  const src = readFileSync(resolve('src/views', file), 'utf8');
  const tplMatch = src.match(/<template>([\s\S]*?)<\/template>/);
  const scriptMatch = src.match(/<script[^>]*>([\s\S]*?)<\/script>/);
  const tpl = tplMatch ? tplMatch[1] : '';
  const script = scriptMatch ? stripComments(scriptMatch[1]) : '';

  const found = new Map(); // 文案 → 出现位置

  const add = (text, where) => {
    const t = text.trim();
    if (!t || !CJK.test(t)) return;
    if (found.has(t)) {
      found.get(t).push(where);
    } else {
      found.set(t, [where]);
    }
  };

  // ---- 模板文本节点：>文字< ----
  const textNodeRe = />([^<>{}]*[\u4e00-\u9fff][^<>{}]*)</g;
  let m;
  while ((m = textNodeRe.exec(tpl))) {
    // 去掉插值外的空白
    add(m[1].replace(/\s+/g, ' '), '模板文本');
  }

  // ---- 模板静态属性 ----
  const attrRe = /\b(label|placeholder|title|description|alt|empty-text|content|header|confirm-button-text|cancel-button-text)\s*=\s*"([^"]*)"/g;
  while ((m = attrRe.exec(tpl))) {
    add(m[2], `属性 ${m[1]}`);
  }

  // ---- script 字符串字面量 ----
  const strRe = /(['"`])([^'"`\n]*[\u4e00-\u9fff][^'"`\n]*)\1/g;
  while ((m = strRe.exec(script))) {
    const raw = m[2];
    // 排除 import 路径 / css 类名 / 带变量的模板串（模板串单独处理）
    if (/^[\w@./-]+\.(vue|ts|css|scss|json)$/.test(raw)) continue;
    if (/^[a-z-]+(\s+[a-z-]+)*$/.test(raw)) continue; // 纯英文
    if (raw.includes('${')) continue; // 模板串另行处理
    add(raw, '脚本字符串');
  }

  // ---- script 模板串（含 ${}）----
  const tplStrRe = /`([^`\n]*[\u4e00-\u9fff][^`\n]*)`/g;
  while ((m = tplStrRe.exec(script))) {
    add(m[1], '脚本模板串');
  }

  return found;
}

for (const v of views) {
  const file = v.endsWith('.vue') ? v : `${v}.vue`;
  const found = extract(file);
  console.log(`\n// ===== ${file} （${found.size} 条）=====`);
  for (const [text, wheres] of found) {
    const uniq = [...new Set(wheres)];
    console.log(`  ${JSON.stringify(text)}   // ${uniq.join(' / ')}`);
  }
}
