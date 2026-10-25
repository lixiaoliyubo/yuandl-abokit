/**
 * 农历术语覆盖度检查（可复跑）
 * ---------------------------------------------------------------------------
 * `lunar-typescript` 只输出中文、没有英文 API，所以日历页把库返回的中文术语
 * 直接当词条 key 用（`pages.calendarLunar.*`）。
 *
 * 🔴 词条表若漏一个术语，`t()` 会**静默回落成中文**（不报错、不告警）——
 *    所以必须穷举验证：扫 2024–2031 每一天的库输出，
 *    去重得到完整术语集，与词条表的 en 段逐一比对。
 *
 * 🔴 校验口径 = **日历页实际调用的库方法**（`USED_METHODS`），
 *    而不是库的全部 API —— 库有些输出（如彭祖百诗）页面根本不显示，
 *    给它们建词条是无用功。改了页面的库调用后要同步维护这个清单。
 *
 * 用法：node tools/check-lunar-coverage.cjs
 */
const fs = require('node:fs');
const path = require('node:path');
const { Lunar } = require('lunar-typescript');

/**
 * 日历页实际调用**且真的会渲染出来**的库方法 → 词条表的类别名。
 *
 * 🔴 口径很重要：有些方法虽然被调用，但输出**不经过翻译**：
 *    · `getYearInChinese()` —— 英文态直接用 `String(lunar.getYear())` 阿拉伯数字，
 *      中文态用汉字年号，**不需要词条**；
 *    · `getDayNaYin()` —— 视图根本没渲染纳音。
 *    把它们算进来会误报「缺失」。
 */
const USED_METHODS = {
  getDayYi: 'yi',
  getDayJi: 'ji',
  getYearInGanZhi: 'ganZhi',
  getMonthInGanZhiExact: 'ganZhi',
  getDayInGanZhi: 'ganZhi',
  getPengZuGan: 'pengZu',
  getPengZuZhi: 'pengZu',
  getJieQi: 'jieQi',
  getMonthInChinese: 'lunarMonth',
  getDayInChinese: 'lunarDay',
  getYearShengXiao: 'shengXiao',
  getFestivals: 'festival',
};

/** 页面里另外直接用的（非 Lunar 实例或 solar 上的） */
const OTHER_METHODS = {
  getXingZuo: 'xingZuo',
  getWeekInChinese: 'weekday',
};

function toArray(v) {
  if (v === null || v === undefined || v === '') return [];
  return Array.isArray(v) ? v : [v];
}

function collect() {
  const out = {};
  for (const k of Object.values(USED_METHODS)) out[k] = out[k] ?? new Set();
  for (const k of Object.values(OTHER_METHODS)) out[k] = out[k] ?? new Set();

  const start = new Date(2024, 0, 1);
  const end = new Date(2031, 11, 31);
  for (let d = new Date(start); d <= end; d.setDate(d.getDate() + 1)) {
    const l = Lunar.fromDate(new Date(d));
    for (const [method, cat] of Object.entries(USED_METHODS)) {
      let v;
      try { v = l[method](); } catch { v = null; }
      for (const x of toArray(v)) out[cat].add(String(x));
    }
    // xingZuo / weekday 来自 Solar
    const s = l.getSolar();
    for (const [method, cat] of Object.entries(OTHER_METHODS)) {
      let v;
      try { v = s[method](); } catch { v = null; }
      for (const x of toArray(v)) out[cat].add(String(x));
    }
  }
  return out;
}

/** 解析词条文件的 en 段，取出每个类别的键集合 */
function parseCatalog(file) {
  const src = fs.readFileSync(file, 'utf8');
  const enStart = src.indexOf('const en:');
  const enBlock = src.slice(enStart);
  const cats = {};
  const catRe = /\n  ([A-Za-z][A-Za-z0-9]*): \{/g;
  let m;
  const marks = [];
  while ((m = catRe.exec(enBlock))) marks.push({ name: m[1], bodyStart: catRe.lastIndex });
  for (let i = 0; i < marks.length; i++) {
    const end = i + 1 < marks.length ? marks[i + 1].bodyStart : enBlock.length;
    const body = enBlock.slice(marks[i].bodyStart, end);
    const keys = new Set();
    const re = /^\s*"?([^":\n]+)"?:\s*"[^"]*",/gm;
    let km;
    while ((km = re.exec(body))) keys.add(km[1].trim());
    cats[marks[i].name] = keys;
  }
  return cats;
}

const terms = collect();
const catalogFile = path.resolve('src/locales/pages/calendarLunar.ts');
const catalog = parseCatalog(catalogFile);

let totalTerms = 0;
const missing = {};
for (const [cat, set] of Object.entries(terms)) {
  totalTerms += set.size;
  const keys = catalog[cat];
  if (!keys) { missing[cat] = [...set]; continue; }
  const miss = [...set].filter((x) => !keys.has(x));
  if (miss.length) missing[cat] = miss;
}

const totalKeys = Object.values(catalog).reduce((n, s) => n + s.size, 0);
console.log('穷举区间 2024-01-01 ~ 2031-12-31');
console.log(`页面实际用到的术语（去重后）：${totalTerms} 个 / ${Object.keys(terms).length} 个类别`);
console.log(`词条表 en 键：${totalKeys} 个 / ${Object.keys(catalog).length} 个类别`);
console.log('');
if (!Object.keys(missing).length) {
  console.log('✅ 全部术语均已覆盖，无遗漏');
  process.exit(0);
} else {
  console.log(`⚠️ ${Object.keys(missing).length} 个类别有遗漏：`);
  for (const [cat, miss] of Object.entries(missing)) {
    console.log(`  ${cat}: 缺 ${miss.length} 个 → ${miss.slice(0, 40).join(' ')}`);
  }
  process.exit(1);
}
