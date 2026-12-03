/**
 * 宿主消息 i18n 门禁（四校验）。
 *
 * 目标：**防止回潮** —— 宿主 C# 里再出现硬编码中文 / 拼错 messageKey /
 * 参数名失控 / 占位符不匹配，在 `npm run build` 前置阶段直接拦下。
 *
 * 校验项：
 *   1. `FailJson("Code", "含中文")` —— 新增的硬编码中文（存量债务走基线白名单）
 *   2. `messageKey = "..."` / `MessageKey = "..."` —— 值必须能解析到词条键
 *   3. 三参 `FailJson(code, key, new { field = "host" })` —— 参数名必须 ⊆ 受控词表
 *   4. 词条占位符 == C# 实传参数名（防 `{p}` vs `{path}` 不匹配）
 *   5. 「宿主稳定标识 + 词条前缀」拼接必须命中前端词条（如 AdbWarnings）
 *   6. WinsOptimizer 设置项 tag 必须有对应前端词条（动态拼接，静态查不到）
 *
 * 存量债务处理：
 *   - 基线文件 `scripts/host-cjk-baseline.json` 记录当前已有的硬编码中文字面量；
 *   - 不在基线里的新中文 → **报错**；在基线里的 → 提示（债务，逐步清零）。
 *   - 迁移完成一批后，跑 `npm run gate:host-i18n:baseline` 重新生成基线。
 *
 * 用法：
 *   node scripts/check-host-message-keys.cjs              # 常规检查（CI / build 前置）
 *   node scripts/check-host-message-keys.cjs --update-baseline   # 重新生成基线
 */
const fs = require("node:fs");
const path = require("node:path");

const ROOT = path.resolve(__dirname, "..");
const CS_DIR = path.join(ROOT, "..", "src", "Yuandl.AboKit");
// 服务层拆成三个工程，登记项需能在各自工程里查找
const SPLIT_DIRS = [
  path.join(ROOT, "..", "src", "Yuandl.Platform"),
  path.join(ROOT, "..", "src", "Yuandl.Services"),
  path.join(ROOT, "..", "src", "Yuandl.Services.Desktop"),
];
const LOCALES_DIR = path.join(ROOT, "src", "locales");
const BASELINE_FILE = path.join(__dirname, "host-cjk-baseline.json");
const UPDATE_BASELINE = process.argv.includes("--update-baseline");

const CJK = /[\u4e00-\u9fff]/;

/**
 * 把 "..." / '...' / `...` 字符串内容替换为同长度 x（保留引号、索引不变）。
 * 目的：避免模板文本里的 `key:` 字样被误判为对象属性。
 */
function maskStrings(src) {
  return src.replace(
    /"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`/g,
    (m) => `${m[0]}${"x".repeat(Math.max(0, m.length - 2))}${m[m.length - 1]}`,
  );
}

/** 从 openIdx 找配对的右括号索引（前提：字符串已掩码，括号无干扰）。 */
function findMatchingBrace(text, openIdx) {
  let depth = 0;
  for (let i = openIdx; i < text.length; i++) {
    if (text[i] === "{") depth++;
    else if (text[i] === "}") {
      depth--;
      if (depth === 0) return i;
    }
  }
  return -1;
}

/**
 * 递归收集 zh 对象的词条完整路径（如 pages.junkCleaner.log.scanStart）。
 *
 * 实现要点：
 *  - 字符串字面量先掩码，防止模板内容里的 `key:` 被误判为属性；
 *  - 每层只认当前层属性，嵌套对象的内部交给子栈，当前层直接跳过其整个
 *    括号体 —— 否则嵌套子 key 会被错误记录到所有祖先层级（幽灵路径）。
 */
function collectKeyPaths(blockText, basePrefix) {
  const paths = new Set();
  const stack = [{ text: maskStrings(blockText), prefix: basePrefix }];
  while (stack.length) {
    const { text, prefix } = stack.pop();
    let idx = 0;
    while (idx < text.length) {
      // 从剩余文本找下一个属性起点：`key:`
      const sub = text.slice(idx);
      const m = sub.match(/(^|[\s,{;])([A-Za-z_$][\w$]*)\s*:/);
      if (!m) break;
      const key = m[2];
      const afterIdx = idx + m.index + m[0].length;
      const after = text.slice(afterIdx);
      const fullPath = prefix ? `${prefix}.${key}` : key;
      // 嵌套对象 → 压栈子块，并在当前层跳过整个括号体
      if (/^\s*\{/.test(after)) {
        const end = findMatchingBrace(after, after.indexOf("{"));
        if (end > 0) {
          stack.push({
            text: after.slice(after.indexOf("{") + 1, end),
            prefix: fullPath,
          });
          idx = afterIdx + end + 1;
        } else {
          idx = afterIdx + 1; // 括号不完整，退避继续
        }
      } else {
        paths.add(fullPath);
        idx = afterIdx;
      }
    }
  }
  return paths;
}

/** 读所有词条文件，构建「完整路径」集合 */
/**
 * 递归列出词条文件（分类子目录只改位置，命名空间仍是文件名）。
 * @param {string} dir 目录
 * @param {string[]} out 结果
 * @returns {string[]} 文件绝对路径
 */
function listLocaleFiles(dir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      listLocaleFiles(full, out);
    } else if (
      entry.name.endsWith(".ts") &&
      entry.name !== "index.ts" &&
      entry.name !== "routeTitles.ts"
    ) {
      out.push(full);
    }
  }
  return out;
}

function loadLocaleKeys() {
  const keys = new Set();
  const pagesDir = path.join(LOCALES_DIR, "pages");
  const files = listLocaleFiles(pagesDir);
  for (const f of ["common.ts"]) files.push(path.join(LOCALES_DIR, f));

  for (const f of files) {
    const src = fs.readFileSync(f, "utf8");
    // 取 `const zh = {` 的括号体
    const zhMatch = src.match(/const\s+zh\s*=\s*\{/);
    if (!zhMatch) continue;
    const open = src.indexOf("{", zhMatch.index);
    let depth = 0,
      end = -1;
    for (let i = open; i < src.length; i++) {
      if (src[i] === "{") depth++;
      else if (src[i] === "}") {
        depth--;
        if (depth === 0) {
          end = i;
          break;
        }
      }
    }
    if (end < 0) continue;
    const baseName = path.basename(f, ".ts");
    const prefix = baseName === "common" ? "pages.common" : `pages.${baseName}`;
    for (const p of collectKeyPaths(src.slice(open + 1, end), prefix))
      keys.add(p);
  }
  return keys;
}

/**
 * 解析 messageKey：完整路径直接命中；裸 key 按「后缀段」收集所有命中。
 * 返回命中的完整路径数组（可能为空 / 多个）。
 */
function resolveKeyHits(value, allKeys) {
  if (allKeys.has(value)) return [value];
  const suffix = `.${value}`;
  return [...allKeys].filter((k) => k.endsWith(suffix));
}

/** 提取 C# 文件里所有「三参 FailJson」调用 */
function findFailJson3(csText, file) {
  const out = [];
  const re =
    /FailJson\(\s*"([^"]+)"\s*,\s*"([^"]+)"\s*,\s*new\s*\{([\s\S]*?)\}\s*\)/g;
  let m;
  while ((m = re.exec(csText)) !== null) {
    const params = {};
    const propRe = /([A-Za-z_$][\w$]*)\s*=/g;
    let pm;
    while ((pm = propRe.exec(m[3])) !== null) params[pm[1]] = true;
    out.push({ file, code: m[1], key: m[2], params: Object.keys(params) });
  }
  return out;
}

/** 提取所有 messageKey / MessageKey 赋值 */
function findMessageKeys(csText, file) {
  const out = [];
  const re = /\b(?:messageKey|MessageKey)\s*=\s*"([^"]+)"/g;
  let m;
  while ((m = re.exec(csText)) !== null) out.push({ file, key: m[1] });
  return out;
}

/**
 * 提取 FailJson 第二参数的硬编码中文字面量。
 * 🔴 必须覆盖两种形态：`"..."` 纯字面量 与 `$"..."` 插值字面量
 *   （插值里允许 `{param}` / `{obj.Prop}`，所以字符类放宽为
 *    `[^"\\]` + 转义 `\\.` + 插值 `\{[^}]*\}`）。
 */
function findCjkMessages(csText, file) {
  const out = [];
  const re =
    /FailJson\(\s*"([^"]+)"\s*,\s*\$?"((?:[^"\\]|\\.|\{[^}]*\})*[\u4e00-\u9fff](?:[^"\\]|\\.|\{[^}]*\})*)"\s*\)/g;
  let m;
  while ((m = re.exec(csText)) !== null)
    out.push({ file, code: m[1], literal: m[2] });
  return out;
}

// ---------------------------------------------------------------------------
// 主流程
// ---------------------------------------------------------------------------
const errors = [];
const warnings = [];

// 0) 收集 C# 源码
if (!fs.existsSync(CS_DIR)) {
  console.error(`[gate] 未找到宿主目录：${CS_DIR}`);
  process.exit(1);
}
const csFiles = [];
/**
 * 递归收集 .cs 源码（跳过编译产物目录）。
 * @param {string} dir 起始目录
 */
function collectCs(dir) {
  if (!fs.existsSync(dir)) return;
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (e.name === "obj" || e.name === "bin" || e.name === ".vs") continue;
    const full = path.join(dir, e.name);
    if (e.isDirectory()) collectCs(full);
    else if (e.name.endsWith(".cs")) csFiles.push(full);
  }
}
// 服务层已分层（方案 19.12）：四个工程都要扫，
// 否则「服务迁到另一层」这一步就能把它的文案硬编码悄悄移出校验范围。
collectCs(CS_DIR);
for (const dir of SPLIT_DIRS) collectCs(dir);

const allKeys = loadLocaleKeys();

// 校验 1：C# 新增硬编码中文（基线比对）
const cjkFound = [];
for (const f of csFiles)
  cjkFound.push(...findCjkMessages(fs.readFileSync(f, "utf8"), f));

let baseline = new Set();
let baselineWasMissing = false;
if (fs.existsSync(BASELINE_FILE)) {
  try {
    baseline = new Set(JSON.parse(fs.readFileSync(BASELINE_FILE, "utf8")));
  } catch {
    baseline = new Set();
  }
} else {
  // 首次运行：自动把当前存量写成基线（债务），之后新增中文才会报错
  baselineWasMissing = true;
  baseline = new Set(cjkFound.map((c) => c.literal));
}

if (UPDATE_BASELINE) {
  const next = [...new Set(cjkFound.map((c) => c.literal))].sort();
  fs.writeFileSync(BASELINE_FILE, JSON.stringify(next, null, 2) + "\n");
  console.log(
    `[gate] 已更新基线：${next.length} 条硬编码中文字面量写入 ${path.basename(BASELINE_FILE)}`,
  );
  process.exit(0);
}

if (baselineWasMissing) {
  fs.writeFileSync(
    BASELINE_FILE,
    JSON.stringify([...baseline].sort(), null, 2) + "\n",
  );
  warnings.push(
    `校验1｜首次运行已生成基线 ${baseline.size} 条（记录存量中文债务；此后新增中文将报错）`,
  );
}

const baselineDebt = new Set();
for (const c of cjkFound) {
  if (baseline.has(c.literal)) baselineDebt.add(c.literal);
  else
    errors.push(
      `校验1｜新增硬编码中文：${path.basename(c.file)} FailJson("${c.code}", "${c.literal}")`,
    );
}
if (baselineDebt.size) {
  warnings.push(
    `校验1｜存量硬编码中文债务 ${baselineDebt.size} 条（在基线内，逐步清零后跑 --update-baseline）`,
  );
}

// 校验 2：messageKey / MessageKey 必须可解析到词条
const keyUses = [];
for (const f of csFiles)
  keyUses.push(...findMessageKeys(fs.readFileSync(f, "utf8"), f));
for (const u of keyUses) {
  const hits = resolveKeyHits(u.key, allKeys);
  if (hits.length === 0) {
    errors.push(
      `校验2｜词条缺失：${path.basename(u.file)} 引用了 "${u.key}"，词条库里找不到`,
    );
  } else if (hits.length > 1) {
    // 单命中 / 同模块多命中均可解析（前端按模块前缀拼完整路径）；跨模块才告警
    const files = new Set(hits.map((h) => h.split(".")[1]));
    if (files.size > 1) {
      warnings.push(
        `校验2｜跨模块歧义：${path.basename(u.file)} 的 "${u.key}" 命中多个模块词条：${hits.join(", ")}（建议改用完整路径）`,
      );
    }
  }
}

/** 从词条库取某完整路径的 zh 模板文本（`pages.<file>.<...>`） */
function getTemplateText(keyPath) {
  const seg = keyPath.split(".");
  if (seg[0] !== "pages" || seg.length < 3) return "";
  const file =
    seg[1] === "common"
      ? path.join(LOCALES_DIR, "common.ts")
      : path.join(LOCALES_DIR, "pages", `${seg[1]}.ts`);
  if (!fs.existsSync(file)) return "";
  const src = fs.readFileSync(file, "utf8");
  const zhMatch = src.match(/const\s+zh\s*=\s*\{/);
  if (!zhMatch) return "";
  const open = src.indexOf("{", zhMatch.index);
  let depth = 0,
    end = -1;
  for (let i = open; i < src.length; i++) {
    if (src[i] === "{") depth++;
    else if (src[i] === "}") {
      depth--;
      if (depth === 0) {
        end = i;
        break;
      }
    }
  }
  const zhBlock = src.slice(open + 1, end);
  const leaf = seg[seg.length - 1];
  // 找叶子 key 的模板：行首或逗号后紧跟 `leaf:`
  const lineRe = new RegExp(`(^|[,\\s{])\\b${leaf}\\s*:\\s*"([^"]*)"`, "m");
  const m = zhBlock.match(lineRe);
  return m ? m[2] : "";
}

/**
 * 收集全库词条模板中已使用的占位符名（zh + en），作为参数名受控词表。
 * 参数名受控的意义：C# 若传了全库从未出现过的占位符名，几乎必然是拼写失控。
 * 具体的「词条占位符 == C# 实参」精确一致性由校验 4 的逐词条比对负责。
 */
function collectPlaceholders() {
  const set = new Set();
  const pagesDir = path.join(LOCALES_DIR, "pages");
  const files = [
    ...listLocaleFiles(pagesDir),
    path.join(LOCALES_DIR, "common.ts"),
  ];
  for (const f of files) {
    const src = fs.readFileSync(f, "utf8");
    for (const name of ["zh", "en"]) {
      const match = src.match(new RegExp(`const\\s+${name}\\s*=\\s*\\{`));
      if (!match) continue;
      const open = src.indexOf("{", match.index);
      let depth = 0,
        end = -1;
      for (let i = open; i < src.length; i++) {
        if (src[i] === "{") depth++;
        else if (src[i] === "}") {
          depth--;
          if (depth === 0) {
            end = i;
            break;
          }
        }
      }
      if (end < 0) continue;
      const block = src.slice(open + 1, end);
      for (const ph of block.matchAll(/\{([A-Za-z_$][\w$]*)\}/g))
        set.add(ph[1]);
    }
  }
  return set;
}

// 校验 3 + 4：三参 FailJson 的参数受控 + 占位符一致
const allPlaceholders = collectPlaceholders();
const f3 = [];
for (const f of csFiles)
  f3.push(...findFailJson3(fs.readFileSync(f, "utf8"), f));
for (const c of f3) {
  const hits = resolveKeyHits(c.key, allKeys);
  if (hits.length === 0) {
    errors.push(
      `校验3/4｜词条缺失：${path.basename(c.file)} FailJson 引用 "${c.key}" 找不到`,
    );
    continue;
  }
  // 校验 3：参数名必须已存在于全库占位符集合（拼写失控兜底）
  const bad = c.params.filter((p) => !allPlaceholders.has(p));
  if (bad.length) {
    errors.push(
      `校验3｜参数名失控：${path.basename(c.file)} "${c.key}" 传了 ${bad.join(", ")}（全库词条中从未出现该占位符名）`,
    );
  }
  // 校验 4：C# 实传参数名与词条模板占位符必须完全一致
  const keyPath = hits[0];
  const tmpl = getTemplateText(keyPath);
  const tmplPh = [...tmpl.matchAll(/\{([A-Za-z_$][\w$]*)\}/g)]
    .map((x) => x[1])
    .sort();
  const csPh = [...c.params].sort();
  if (tmpl && JSON.stringify(tmplPh) !== JSON.stringify(csPh)) {
    errors.push(
      `校验4｜占位符不匹配：${path.basename(c.file)} "${c.key}" 词条占位符 [${tmplPh.join(", ")}] != C# 实参 [${csPh.join(", ")}]`,
    );
  }
}

// 校验 5：宿主「稳定标识常量 + 词条前缀」的拼接必须命中前端词条
//
// 有些模块不再回文案，而是回 `pages.<domain>.<section>.<id>`，id 来自 C# 常量类
// （如 `AdbWarnings.DeviceRequired`）。这类拼接无法靠正则静态求值，
/**
 * 按文件名查找词条文件（支持分类子目录）。
 * @param {string} fileName 词条文件名（含 .ts）
 * @returns {string} 绝对路径；找不到时返回 pages 根目录下的默认路径
 */
function resolveLocaleFile(fileName) {
  const root = path.join(ROOT, "src", "locales", "pages");
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        const hit = walk(full);
        if (hit) return hit;
      } else if (entry.name === fileName) {
        return full;
      }
    }
    return null;
  };
  return walk(root) ?? path.join(root, fileName);
}

// 故按「常量类 ↔ 词条文件 + 段名」显式登记 —— 新增模块只需加一行。
const KEYED_WARNING_SOURCES = [
  {
    // 该常量类已随 ADB 服务迁到 Yuandl.Extensions（第 19 条批 3），路径随工程调整
    cs: path.join(SPLIT_DIRS[1], "Adb", "AdbWarnings.cs"),
    locale: resolveLocaleFile("adb.ts"),
    section: "warn",
  },
];

/** 累计校验的「宿主稳定标识」个数（仅用于日志） */
let keyedWarningTotal = 0;

/** 取词条文件某个 `const zh/en` 段里、指定子对象的键名集合 */
function sectionKeys(src, segment, section) {
  const segMatch = new RegExp(`const\\s+${segment}\\s*[:=]`).exec(src);
  if (!segMatch) return [];
  const secMatch = new RegExp(`\\b${section}\\s*:\\s*\\{`).exec(
    src.slice(segMatch.index),
  );
  if (!secMatch) return [];
  const open = src.indexOf("{", segMatch.index + secMatch.index);
  let depth = 0;
  let end = -1;
  for (let i = open; i < src.length; i++) {
    if (src[i] === "{") depth++;
    else if (src[i] === "}") {
      depth--;
      if (depth === 0) {
        end = i;
        break;
      }
    }
  }
  if (end < 0) return [];
  const block = maskStrings(src.slice(open + 1, end));
  return [...block.matchAll(/(^|[\s,{])([A-Za-z_$][\w$]*)\s*:/g)].map(
    (m) => m[2],
  );
}

for (const src of KEYED_WARNING_SOURCES) {
  if (!fs.existsSync(src.cs) || !fs.existsSync(src.locale)) {
    errors.push(`校验5｜登记的文件不存在：${src.cs} 或 ${src.locale}`);
    continue;
  }

  const csText = fs.readFileSync(src.cs, "utf8");
  const ids = [
    ...csText.matchAll(/public\s+const\s+string\s+\w+\s*=\s*"([^"]+)"/g),
  ].map((m) => m[1]);
  if (!ids.length) {
    errors.push(
      `校验5｜${path.basename(src.cs)} 里没解析出常量 —— 结构变了，脚本需更新`,
    );
    continue;
  }

  const localeText = fs.readFileSync(src.locale, "utf8");
  const zhKeys = new Set(sectionKeys(localeText, "zh", src.section));
  const enKeys = new Set(sectionKeys(localeText, "en", src.section));

  for (const id of ids) {
    if (!zhKeys.has(id)) {
      errors.push(
        `校验5｜词条缺失：${path.basename(src.locale)} 的 ${src.section}.${id}（宿主标识）缺中文文案`,
      );
    }
    if (!enKeys.has(id)) {
      errors.push(
        `校验5｜词条缺失：${path.basename(src.locale)} 的 ${src.section}.${id}（宿主标识）缺英文文案`,
      );
    }
  }

  keyedWarningTotal += ids.length;
}

// 校验 6：WinsOptimizer 设置项 tag ↔ 前端词条
//
// 设置项名称/说明由前端按 `pages.winsOptimizer.setting.<tag>.content|tooltip` 动态取词，
// 静态正则查不到这类拼接，故按「C# tag ↔ 词条文件 + 段名」显式登记 ——
// 新增设置项只加 Toggle/Define 调用即可，漏配词条会被这里拦下。
const OPTIMIZE_SETTING_SOURCES = [
  {
    // 该服务已迁到 Yuandl.Extensions（第 19 条批 1），路径随工程调整
    cs: path.join(SPLIT_DIRS[1], "Optimize", "WinsOptimizerService.cs"),
    locale: resolveLocaleFile("winsOptimizer.ts"),
    page: "winsOptimizer",
    section: "setting",
  },
];

/** 取词条文件某个语言块的完整 key 路径集合（前缀 pages.<page>） */
function localeKeyPaths(file, lang, page) {
  const src = fs.readFileSync(file, "utf8");
  // 允许类型标注：`const en: PageMessages<typeof zh> = {`
  const match = new RegExp(`const\\s+${lang}\\s*[:=]`).exec(src);
  if (!match) return new Set();
  const open = src.indexOf("{", match.index);
  if (open < 0) return new Set();
  let depth = 0;
  let end = -1;
  for (let i = open; i < src.length; i++) {
    if (src[i] === "{") depth++;
    else if (src[i] === "}") {
      depth--;
      if (depth === 0) {
        end = i;
        break;
      }
    }
  }
  if (end < 0) return new Set();
  return collectKeyPaths(src.slice(open + 1, end), `pages.${page}`);
}

/** 累计校验的设置项个数（仅用于日志） */
let optimizeSettingTotal = 0;

for (const src of OPTIMIZE_SETTING_SOURCES) {
  if (!fs.existsSync(src.cs) || !fs.existsSync(src.locale)) {
    errors.push(`校验6｜登记的文件不存在：${src.cs} 或 ${src.locale}`);
    continue;
  }

  const csText = fs.readFileSync(src.cs, "utf8");
  // tag 可能写成字面量或常量（如 ShellIconsTag），常量先在文件里解析出来
  const constants = new Map(
    [
      ...csText.matchAll(
        /(?:private|public|internal)\s+const\s+string\s+(\w+)\s*=\s*"([^"]+)"/g,
      ),
    ].map((m) => [m[1], m[2]]),
  );

  const tags = [];
  for (const m of csText.matchAll(
    /\b(?:Toggle|Define)\(\s*("(?:[^"\\]|\\.)*"|\w+)\s*,/g,
  )) {
    const raw = m[1];
    const tag = raw.startsWith('"') ? raw.slice(1, -1) : constants.get(raw);
    if (tag) tags.push(tag);
  }

  if (!tags.length) {
    errors.push(
      `校验6｜${path.basename(src.cs)} 里没解析出设置项 tag —— 结构变了，脚本需更新`,
    );
    continue;
  }

  const zhPaths = localeKeyPaths(src.locale, "zh", src.page);
  const enPaths = localeKeyPaths(src.locale, "en", src.page);
  for (const tag of tags) {
    const contentKey = `pages.${src.page}.${src.section}.${tag}.content`;
    if (!zhPaths.has(contentKey)) {
      errors.push(`校验6｜词条缺失：${contentKey}（中文）`);
    }
    if (!enPaths.has(contentKey)) {
      errors.push(`校验6｜词条缺失：${contentKey}（英文）`);
    }
  }

  optimizeSettingTotal += tags.length;
}

// ---------------------------------------------------------------------------
// 汇总输出
// ---------------------------------------------------------------------------
console.log("[gate] 宿主消息 i18n 门禁");
console.log(`  - 扫描 C# 文件：${csFiles.length}`);
console.log(`  - 词条路径：${allKeys.size}`);
console.log(`  - messageKey 引用：${keyUses.length}`);
console.log(`  - 三参 FailJson：${f3.length}`);
console.log(`  - 宿主稳定标识（校验5）：${keyedWarningTotal}`);
console.log(`  - 优化设置项（校验6）：${optimizeSettingTotal}`);
console.log(
  `  - 硬编码中文：${cjkFound.length} 处（基线内 ${baselineDebt.size}）`,
);
if (warnings.length) {
  console.log("\n警告（不阻断）：");
  for (const w of warnings) console.log(`  ⚠️ ${w}`);
}
if (errors.length) {
  console.log("\n错误（需修复）：");
  for (const e of errors) console.log(`  ❌ ${e}`);
  console.log("\n[gate] ❌ 未通过");
  process.exit(1);
}
console.log("\n[gate] ✅ 通过");

