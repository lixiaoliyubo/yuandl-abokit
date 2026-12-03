// scripts/check-editor-height.cjs
// ---------------------------------------------------------------------------
// 编辑器高度闸门：含 `CodeEditor` 的页面必须自带高度链的「断点」。
//
// 用法：node scripts/check-editor-height.cjs    （退出码非 0 表示有违规）
//
// 为什么需要这条闸门：
//   `CodeEditor` 内部是 `.code-editor { flex: 1; min-height: 0 }` + `.cm-scroller { overflow: auto }`，
//   它的高度完全取决于父级。flex 子项默认 `min-height: auto`，只要页面里有一层
//   flex 容器没写 `min-height: 0`，编辑器就会按「内容高度」撑开，
//   结果外层页面出现整页滚动条（而不是编辑器内部滚动）—— 表现就是
//   「代码越长，整页越低，工具栏被顶出视口」。
//
// 判据：文件内出现 `min-height: 0` 即视为已处理；
//       确实不需要铺满（编辑器放在固定高度的卡片里，由卡片自身限高）的页面，
//       登记到 ALLOW 并写明理由。
// ---------------------------------------------------------------------------
const { readdirSync, readFileSync, statSync } = require("node:fs");
const { join, relative, sep } = require("node:path");

const ROOT = join(__dirname, "..");
const SRC = join(ROOT, "src");

/** 豁免清单（相对 src 的 posix 路径）：编辑器位于固定高度容器内，页面级不需要 height 链。 */
const ALLOW = new Map([]);

/** 递归收集 .vue 文件路径。 */
function collectVueFiles(dir) {
  const result = [];
  for (const name of readdirSync(dir)) {
    const full = join(dir, name);
    if (statSync(full).isDirectory()) {
      result.push(...collectVueFiles(full));
    } else if (name.endsWith(".vue")) {
      result.push(full);
    }
  }
  return result;
}

/** 判断文件是否使用 CodeEditor 组件。 */
function usesCodeEditor(content) {
  return /components\/CodeEditor\.vue/.test(content);
}

/** 主流程：扫描并输出违规项。 */
function main() {
  const violations = [];
  for (const file of collectVueFiles(SRC)) {
    const content = readFileSync(file, "utf8");
    if (!usesCodeEditor(content)) continue;

    const relativePath = relative(SRC, file).split(sep).join("/");
    if (ALLOW.has(relativePath)) continue;

    // 只要出现 min-height: 0（或 min-height:0）即视为已建立高度断点
    if (/min-height\s*:\s*0/.test(content)) continue;

    violations.push(relativePath);
  }

  if (violations.length === 0) {
    console.log("[check-editor-height] OK：所有 CodeEditor 页面都有高度链断点");
    return;
  }

  console.error("[check-editor-height] 以下页面缺少 `min-height: 0`，编辑器会撑出页面级滚动：");
  for (const item of violations) {
    console.error(`  - src/${item}`);
  }
  console.error("修复：给 flex 容器补 `min-height: 0`，或登记到 ALLOW 并写明理由。");
  process.exitCode = 1;
}

try {
  main();
} catch (error) {
  console.error("[check-editor-height] 执行失败：", error);
  process.exitCode = 2;
}
