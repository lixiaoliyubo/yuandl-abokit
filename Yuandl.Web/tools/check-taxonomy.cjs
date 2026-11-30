// tools/check-taxonomy.cjs
// ---------------------------------------------------------------------------
// 分类目录闸门（方案第 18 条）：页面与词条必须按 A-I 九类存放。
//
// 用法：node tools/check-taxonomy.cjs    （退出码非 0 表示有违规）
//
// 判据：
//   ① views/ 下只允许 9 个分类子目录，不允许把 .vue 直接放在 views 根；
//   ② locales/pages/ 下只允许根目录（公共词条）与 9 个分类子目录；
//   ③ router/index.ts 引用的每个 `@/views/<分类>/<页面>.vue` 必须真实存在；
//   ④ 分类目录名必须在白名单内（拼错目录名会让页面"消失"）。
// ---------------------------------------------------------------------------
const fs = require("node:fs");
const path = require("node:path");

const SRC = path.resolve(__dirname, "../src");
const VIEWS = path.join(SRC, "views");
const PAGES = path.join(SRC, "locales", "pages");
const ROUTER = path.join(SRC, "router", "index.ts");

/** A-I 九类（与 navigation/menu.ts 的 groupKey 一一对应；`ai` 为方案 §5 新增）。 */
const CATEGORIES = ["common","ai","encoding","string","dataformat","converters","time","files","network","database","media","system","utility"];

const errors = [];

/**
 * 列出目录下的子目录名。
 * @param {string} dir 目录
 * @returns {string[]} 子目录名
 */
function listDirs(dir) {
  return fs
    .readdirSync(dir, { withFileTypes: true })
    .filter((entry) => entry.isDirectory())
    .map((entry) => entry.name);
}

// ① views 目录结构
for (const name of listDirs(VIEWS)) {
  if (!CATEGORIES.includes(name)) {
    errors.push(`views/ 下出现未知分类目录：${name}（只允许 ${CATEGORIES.join(" / ")}）`);
  }
}
for (const name of fs.readdirSync(VIEWS)) {
  if (name.endsWith(".vue")) {
    errors.push(`views/${name} 直接放在根目录，应移入对应分类子目录`);
  }
}

// ② locales/pages 目录结构
for (const name of listDirs(PAGES)) {
  if (!CATEGORIES.includes(name)) {
    errors.push(`locales/pages/ 下出现未知分类目录：${name}`);
  }
}

// ③ router 引用的页面文件必须存在
const routerText = fs.readFileSync(ROUTER, "utf8");
for (const match of routerText.matchAll(/@\/views\/([A-Za-z0-9_-]+)\/([A-Za-z0-9_]+)\.vue/g)) {
  const relativePath = path.join("views", match[1], `${match[2]}.vue`);
  if (!fs.existsSync(path.join(SRC, relativePath))) {
    errors.push(`router 引用的页面不存在：${relativePath}`);
  }
}

// ④ 宿主 Bridge partial 也按同一套分类存放（namespace 不变，仅目录归类）
const BRIDGE = path.resolve(__dirname, "../../src/Yuandl.DevTools/Bridge");
if (fs.existsSync(BRIDGE)) {
  for (const name of listDirs(BRIDGE)) {
    if (!CATEGORIES.includes(name)) {
      errors.push(`DevTools/Bridge 下出现未知分类目录：${name}`);
    }
  }
  for (const name of fs.readdirSync(BRIDGE)) {
    if (name.endsWith(".cs")) {
      errors.push(`DevTools/Bridge/${name} 直接放在根目录，应移入对应分类子目录`);
    }
  }
}

if (errors.length === 0) {
  console.log("[check-taxonomy] OK：views / locales 分类目录与 router 引用一致");
} else {
  console.error("[check-taxonomy] 分类目录校验失败：");
  for (const message of errors) {
    console.error(`  - ${message}`);
  }
  process.exitCode = 1;
}
