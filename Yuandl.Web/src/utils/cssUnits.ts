/**
 * CSS 单位换算（#57）—— 纯函数，页面只负责收集参数与展示。
 *
 * 换算一律先归一到 **CSS 像素（px）** 再分发到目标单位：
 * 单点归一的好处是「任意单位 → 任意单位」只需两条公式，
 * 不必维护 7×7 的转换矩阵，也不会出现往返不一致。
 *
 * 约定与取舍：
 * - `pt` 按 CSS 定义 `1in = 96px = 72pt`，与打印 DPI 无关；
 * - `vw` / `vh` 取**布局视口**宽高（不含滚动条），与浏览器 `vw` 语义一致；
 * - `%` 没有绝对基准，这里统一按「参考宽度」折算，并在界面上写明
 *   —— 百分比在真实布局里取决于父容器，工具只能给一个可对照的近似值；
 * - `em` 按「父级字号」折算：`em` 在宽度/间距上继承父级字号，
 *   与元素自身 `font-size` 无关，所以单独给一项而不是复用根字号；
 * - 设计稿缩放**只在 px 作为输入单位时生效**：它表达的是「设计稿上的 px ÷ 倍数 = CSS px」。
 *   若把倍数也套到 rem / vw 这类已经按 CSS 定义好的单位上，乘进去再乘出来会互相抵消，
 *   换算表就永远等于输入值 —— 那等于没做换算。
 */

/** 支持换算的单位标识 */
export type CssUnit = "px" | "rem" | "em" | "vw" | "vh" | "percent" | "pt";

/** 换算表里各行的展示顺序（由大到小：绝对 → 相对） */
export const CSS_UNITS: readonly CssUnit[] = [
  "px",
  "rem",
  "em",
  "vw",
  "vh",
  "percent",
  "pt",
];

/** 一次换算需要的全部基准值 */
export interface CssUnitContext {
  /** 根字号（`html { font-size }`），决定 `rem` */
  rootFontSize: number;
  /** 父级字号，决定 `em` */
  parentFontSize: number;
  /** 布局视口宽度，决定 `vw` */
  viewportWidth: number;
  /** 布局视口高度，决定 `vh` */
  viewportHeight: number;
  /** 百分比参考宽度（父容器宽度），决定 `%` */
  referenceWidth: number;
  /** 设计稿缩放倍数：2 表示 2 倍图，折算时除以 2 */
  designScale: number;
}

/** 默认基准：16px 根字号、1920×1080 视口、1 倍图 */
export const DEFAULT_CSS_UNIT_CONTEXT: CssUnitContext = {
  rootFontSize: 16,
  parentFontSize: 16,
  viewportWidth: 1920,
  viewportHeight: 1080,
  referenceWidth: 1920,
  designScale: 1,
};

/** 单行换算结果 */
export interface CssUnitRow {
  /** 目标单位 */
  unit: CssUnit;
  /** 换算值（已按缩放折算） */
  value: number;
  /** 该单位下的展示串（带单位后缀，`%` 用 `percent` 的符号） */
  text: string;
}

/** 数值是否可用（排除 0 基准造成的除零与 NaN） */
function usable(value: number): boolean {
  return Number.isFinite(value) && value !== 0;
}

/** 把目标单位相对基准的「每单位多少 px」算出来；基准为 0 时返回 NaN */
function pxPerUnit(unit: CssUnit, context: CssUnitContext): number {
  switch (unit) {
    case "px":
      return 1;
    case "rem":
      return context.rootFontSize;
    case "em":
      return context.parentFontSize;
    case "vw":
      return context.viewportWidth / 100;
    case "vh":
      return context.viewportHeight / 100;
    case "percent":
      return context.referenceWidth / 100;
    case "pt":
      return 96 / 72;
    default:
      return Number.NaN;
  }
}

/**
 * 任意单位 → CSS 像素（px 输入按设计稿缩放折算，其余单位按定义换算）。
 * @param value 原始数值
 * @param unit 原始单位
 * @param context 基准参数
 * @returns CSS 像素；基准非法时返回 `NaN`
 */
export function toCssPixel(
  value: number,
  unit: CssUnit,
  context: CssUnitContext,
): number {
  if (!Number.isFinite(value)) {
    return Number.NaN;
  }

  // 设计稿倍数只作用于「设计稿像素」：其余单位本身就是 CSS 语义，不该被缩放
  if (unit === "px") {
    const scale = usable(context.designScale) ? context.designScale : 1;
    return value / scale;
  }

  const factor = pxPerUnit(unit, context);
  if (!Number.isFinite(factor) || !usable(factor)) {
    return Number.NaN;
  }

  return value * factor;
}

/**
 * CSS 像素 → 任意单位（不做设计稿反算）。
 * @param px CSS 像素
 * @param unit 目标单位
 * @param context 基准参数
 * @returns 目标单位的数值；基准非法时返回 `NaN`
 */
export function fromCssPixel(
  px: number,
  unit: CssUnit,
  context: CssUnitContext,
): number {
  if (!Number.isFinite(px)) {
    return Number.NaN;
  }

  const factor = pxPerUnit(unit, context);
  if (!Number.isFinite(factor) || !usable(factor)) {
    return Number.NaN;
  }

  // 输出侧不做缩放：整表展示的都是「CSS 像素对应的值」，用户拿到的就是能写进样式的数
  return px / factor;
}

/**
 * 数值格式化：保留最多 4 位小数，去掉多余的 0。
 * @param value 原始数值
 * @param digits 小数位上限
 * @returns 展示串；非有限数返回空串
 */
export function formatUnitValue(value: number, digits = 4): string {
  if (!Number.isFinite(value)) {
    return "";
  }

  const fixed = Number(value.toFixed(digits));
  // `-0` 会显示成 "-0"，统一成 "0"
  return Object.is(fixed, -0) ? "0" : String(fixed);
}

/**
 * 单位后缀（用于拼接展示串与复制内容）。
 * @param unit 单位标识
 * @returns CSS 后缀；百分比返回 `%`
 */
export function unitSuffix(unit: CssUnit): string {
  return unit === "percent" ? "%" : unit;
}

/**
 * 把一个输入值换算成整表。
 * @param value 原始数值
 * @param unit 原始单位
 * @param context 基准参数
 * @returns 按 {@link CSS_UNITS} 顺序排列的每一行
 */
export function convertAllUnits(
  value: number,
  unit: CssUnit,
  context: CssUnitContext,
): CssUnitRow[] {
  const px = toCssPixel(value, unit, context);
  return CSS_UNITS.map((target) => {
    const converted = fromCssPixel(px, target, context);
    const text =
      formatUnitValue(converted) === ""
        ? ""
        : `${formatUnitValue(converted)}${unitSuffix(target)}`;
    return { unit: target, value: converted, text };
  });
}

/**
 * 判断某个单位在当前基准下能否换算。
 * @param unit 单位标识
 * @param context 基准参数
 * @returns 基准有效时为 `true`
 */
export function isUnitAvailable(unit: CssUnit, context: CssUnitContext): boolean {
  return usable(pxPerUnit(unit, context));
}
