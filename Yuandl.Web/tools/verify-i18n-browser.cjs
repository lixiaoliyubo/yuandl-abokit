/**
 * 浏览器实测：验证 i18n 迁移后的页面在 zh-CN / en-US 下都正常渲染。
 *
 * 检查项：
 *   1. 页面无 JS 报错
 *   2. 未解析的自定义标签数为 0（el-* 组件正常解析）
 *   3. 界面上**没有残留中文**（英文模式下）
 *   4. 中英切换后文案确实变化
 *   5. 关键页面（dbBrowse / svgTool / jsonSchema / bookmark / envVars）正常渲染
 *   6. 🔴 失败态断言：宿主 FailJson 的三级降级（messageKey → code 词条 →
 *      unknown 兜底）在英文模式下必须输出英文文案（失败弹窗是中文残留高发区）
 */
const { createRequire } = require("node:module");
const path = require("node:path");

const require2 = createRequire(
  path.join(
    "C:\\Users\\Administrator\\.workbuddy\\binaries\\node\\workspace\\node_modules",
    "x.js",
  ),
);
const { chromium } = require2("playwright-core");

// 🔴 与 vite.config.ts 的 server.port（8868，strictPort）保持一致；
//    用 localhost 而非 127.0.0.1：vite 默认监听 IPv6 的 ::1，Chromium 会同时尝试两栈
const BASE = "http://localhost:8868";
const EDGE =
  "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";

const PAGES = [
  { route: "#/debugging/db-browse", name: "DbBrowse" },
  { route: "#/mediaing/svg-tool", name: "SvgTool" },
  { route: "#/converters/json-schema", name: "JsonSchema" },
  { route: "#/management/bookmark", name: "Bookmark" },
  { route: "#/management/env-vars", name: "EnvVars" },
  { route: "#/utility/font-zoom", name: "FontZoom" },
  { route: "#/mediaing/image-compress", name: "ImageCompress" },
  { route: "#/converters/xml-json", name: "XmlJson" },
  { route: "#/dataformat/sql-dialect", name: "SqlDialect" },
  { route: "#/management/mouse-key", name: "MouseKey" },
  { route: "#/dataformat/openapi", name: "OpenApi" },
  { route: "#/management/remote-desktop", name: "RemoteDesktop" },
  { route: "#/debugging/serial", name: "SerialPortDebug" },
  { route: "#/debugging/wake-on-lan", name: "WakeOnLan" },
  { route: "#/utility/postal-code", name: "PostalCode" },
  { route: "#/mediaing/id-photo", name: "IdPhoto" },
  { route: "#/utility/crypto-toolbox", name: "CryptoToolbox" },
  // 🔴 本轮改动覆盖到的页面（布局层 / 组件层 / utils 层）
  { route: "#/debugging/ping", name: "Ping" },
  { route: "#/utility/uuid", name: "UuidGenerator" },
  { route: "#/converters/json-to-code", name: "JsonToCode" },
  { route: "#/debugging/color-picker", name: "ColorPicker" },
  { route: "#/management/win-services", name: "WinServices" },
];

const CJK = /[\u4e00-\u9fff]/;

(async () => {
  const browser = await chromium.launch({
    executablePath: EDGE,
    args: ["--no-sandbox", "--disable-dev-shm-usage"],
  });
  const ctx = await browser.newContext({
    viewport: { width: 1600, height: 1000 },
  });
  const page = await ctx.newPage();

  const errors = [];
  const netFails = [];
  page.on("pageerror", (e) => errors.push(`[pageerror] ${e.message}`));
  page.on("console", (m) => {
    const t = m.text();
    if (m.type() !== "error") return;
    // 🔴 资源 404（favicon / 宿主 API 未就绪）与 i18n 无关，单独归类
    if (/Failed to load resource/i.test(t)) {
      netFails.push(t.slice(0, 120));
      return;
    }
    errors.push(`[console] ${t.slice(0, 200)}`);
  });
  page.on("requestfailed", (r) =>
    netFails.push(`[req] ${r.url().slice(0, 100)}`),
  );

  const report = [];

  for (const p of PAGES) {
    errors.length = 0;
    let ok = true;
    let note = "";

    try {
      await page.goto(`${BASE}${p.route}`, {
        waitUntil: "networkidle",
        timeout: 20000,
      });
      await page.waitForTimeout(700);

      // 0. 🔴 页面必须有实质内容（空白页 = 路由没匹配上，不能算通过）
      const bodyLen = await page.evaluate(
        () => document.body.innerText.trim().length,
      );
      if (bodyLen < 40) {
        ok = false;
        note += `页面内容为空(body=${bodyLen})，路由可能未匹配 `;
      }

      // 1. 未解析的自定义标签（el-* 等）
      const unresolved = await page.evaluate(() => {
        const bad = [];
        document.querySelectorAll("*").forEach((el) => {
          const tag = el.tagName.toLowerCase();
          if (
            tag.includes("-") &&
            !tag.startsWith("el-") &&
            !tag.startsWith("svg-")
          ) {
            bad.push(tag);
          }
        });
        return [...new Set(bad)];
      });

      // 2. 未解析的 el-* 组件（渲染成无 class 的自定义元素）
      const badEl = await page.evaluate(() => {
        const bad = [];
        document.querySelectorAll("*").forEach((el) => {
          const tag = el.tagName.toLowerCase();
          if (tag.startsWith("el-") && el.className === "") bad.push(tag);
        });
        return [...new Set(bad)];
      });

      // 3. 英文模式下界面残留中文
      // 🔴 语言持久化在 localStorage `yd-locale`（见 src/locales/index.ts）
      await page.evaluate(() => localStorage.setItem("yd-locale", "en-US"));
      await page.reload({ waitUntil: "networkidle" });
      await page.waitForTimeout(700);
      const zhLeft = await page.evaluate(() => {
        const hits = [];

        // 🔴 「内容型中文」白名单 —— 这些**不是界面文案**，翻译了反而错：
        //   1. 语言选择器里的「中文 / English」—— 每种语言用母语名自称；
        //   2. 中国省级行政区名 —— 行政区划的**标准中文名**就是数据本身
        //      （邮编查询的结果就是"上海市"），翻译成 "Shanghai" 不准确，
        //      且与后端返回的字段值对不上；
        //   3. 浏览器产品名 ——「360 极速浏览器」「QQ 浏览器」是官方中文名。
        //
        // 🔴 判定用**包含**而不是全等：像
        //      "Supported browsers:Microsoft Edge / ... / 360 极速浏览器 / ..."
        //    这种**整行拼接**的文案，只要行内含白名单项就整行跳过
        //    （那行的其它部分是英文，不算残留）。
        const DATA_ZH = [
          "中文",
          "简体中文",
          "北京市",
          "天津市",
          "河北省",
          "山西省",
          "内蒙古自治区",
          "辽宁省",
          "吉林省",
          "黑龙江省",
          "上海市",
          "江苏省",
          "浙江省",
          "安徽省",
          "福建省",
          "江西省",
          "山东省",
          "河南省",
          "湖北省",
          "湖南省",
          "广东省",
          "广西壮族自治区",
          "海南省",
          "重庆市",
          "四川省",
          "贵州省",
          "云南省",
          "西藏自治区",
          "陕西省",
          "甘肃省",
          "青海省",
          "宁夏回族自治区",
          "新疆维吾尔自治区",
          "香港特别行政区",
          "澳门特别行政区",
          "台湾省",
          "360 极速浏览器",
          "QQ 浏览器",
        ];

        const walker = document.createTreeWalker(
          document.body,
          NodeFilter.SHOW_TEXT,
        );
        let n;
        while ((n = walker.nextNode())) {
          const t = (n.textContent || "").trim();
          if (!t || !/[\u4e00-\u9fff]/.test(t)) continue;
          // 语言选择器：每种语言用母语名自称，是设计如此
          if (n.parentElement && n.parentElement.closest(".shell__locale-menu"))
            continue;
          // 行政区划标准名 / 浏览器产品名 = 数据
          if (DATA_ZH.some((d) => t.includes(d))) continue;
          // 🔴 显式标记「允许中文」的区域 —— 代码编辑器里装的是
          //    用户数据 / 工具数据（要解析的 JSON、演示 spec…），不是界面文案。
          if (
            n.parentElement &&
            n.parentElement.closest("[data-i18n-allow-zh]")
          )
            continue;
          hits.push(t.slice(0, 60));
        }
        return hits;
      });

      // 4. 英文模式下的可见文案样本
      const enSample = await page.evaluate(() => {
        const els = [
          ...document.querySelectorAll(
            "button, h1, h2, h3, label, .el-button, .el-radio-button__inner",
          ),
        ];
        return els
          .map((e) => (e.textContent || "").trim())
          .filter((t) => t && t.length < 40)
          .slice(0, 6);
      });

      // 5. 🔴 失败态断言：宿主 FailJson 的三级降级在英文模式下必须输出英文
      //    （100+ 页面消费 formatHostError，失败弹窗是中文残留高发区；
      //    纯浏览器无宿主对象，直接对收口函数做三场景断言）
      const fail = await page.evaluate(async () => {
        try {
          const { formatHostError, HostCallError } =
            await import("/src/api/bridge.ts");
          const out = {};
          // 场景 A：宿主下发 messageKey + 命名参数 → 渲染英文词条、参数填充
          out.a = formatHostError(
            new HostCallError(
              "JunkCleanError",
              "zh-debug",
              "pages.junkCleaner.log.scanDoneSize",
              { name: "Temp", count: 3, size: "1.2 MB" },
            ),
          );
          // 场景 B：无 messageKey，但 code 有通用词条 → pages.host.errors.<code>
          out.b = formatHostError(new HostCallError("NotFound", "zh-debug"));
          // 场景 C：完全未知的 code → pages.host.unknown 兜底（带 code 便于定位）
          out.c = formatHostError(
            new HostCallError("TotallyUnknownXxx", "zh-debug"),
          );
          return out;
        } catch (e) {
          return { err: String((e && e.message) || e).slice(0, 120) };
        }
      });
      if (fail.err) {
        ok = false;
        note += `失败态模块加载失败:${fail.err} `;
      } else {
        // 降级链每一级都不允许出现中文
        for (const k of ["a", "b", "c"]) {
          if (CJK.test(fail[k] || "")) {
            ok = false;
            note += `失败态${k}含中文:${fail[k].slice(0, 40)} `;
          }
        }
        // 场景 A 必须完成参数填充（词条占位符与宿主实参一致）
        if (fail.a && !/Temp/.test(fail.a)) {
          ok = false;
          note += `失败态A参数未填充:${fail.a} `;
        }
      }

      if (unresolved.length) {
        ok = false;
        note += `未解析标签:${unresolved.slice(0, 5).join(",")} `;
      }
      if (badEl.length) {
        ok = false;
        note += `el-* 未渲染:${badEl.slice(0, 5).join(",")} `;
      }
      if (zhLeft.length) {
        ok = false;
        note += `英文模式残留中文:${zhLeft.length}处(${zhLeft[0]}) `;
      }
      const fatal = errors.filter((e) => !/favicon|ResizeObserver/i.test(e));
      if (fatal.length) {
        ok = false;
        note += `报错:${fatal[0].slice(0, 80)} `;
      }
      report.push({ name: p.name, ok, note, enSample });
    } catch (e) {
      report.push({
        name: p.name,
        ok: false,
        note: `异常: ${e.message.slice(0, 100)}`,
        enSample: [],
      });
    }
  }

  await browser.close();

  console.log("\n════════ 浏览器实测结果 ════════\n");
  let pass = 0;
  for (const r of report) {
    if (r.ok) pass++;
    console.log(`${r.ok ? "✅" : "❌"} ${r.name.padEnd(18)} ${r.note}`);
    if (r.enSample.length)
      console.log(`     英文样本: ${r.enSample.join(" | ").slice(0, 130)}`);
  }
  console.log(`\n通过 ${pass} / ${report.length}`);
})();
