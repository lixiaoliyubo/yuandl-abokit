/**
 * vue-i18n 实例。
 *
 * 🔴 语言选择持久化在 localStorage `yd-locale`，默认 zh-CN；
 *    切换时即时生效（App.vue 页头语言按钮 / Settings 页可复用 setLocale）。
 * 🔴 fallback: zh-CN —— 词条缺键时回落中文，避免裸键名上屏。
 */
import { createI18n } from "vue-i18n";
import { watch } from "vue";
import zhCN from "./zh-CN";
import enUS from "./en-US";

export type LocaleName = "zh-CN" | "en-US";

const LOCALE_KEY = "yd-locale";

function initialLocale(): LocaleName {
  try {
    const saved = localStorage.getItem(LOCALE_KEY);
    if (saved === "zh-CN" || saved === "en-US") return saved;
  } catch {
    /* localStorage 不可用（隐私模式等）—— 走默认 */
  }
  return "zh-CN";
}

const i18n = createI18n({
  legacy: false,
  locale: initialLocale(),
  fallbackLocale: "zh-CN",
  messages: {
    "zh-CN": zhCN,
    "en-US": enUS,
  },
});

/**
 * 语言变更订阅表。
 *
 * 🔴 用途：**非组件**的代码（自定义指令、长驻 DOM 的浮层等）拿不到
 *    组件实例的响应式 locale，只能靠这个订阅把新语言推给它。
 *    组件里请直接用 `useI18n()` 的 `locale`（响应式，computed 会自动重算）。
 */
const localeListeners = new Set<(locale: LocaleName) => void>();

/** 订阅语言变更，返回取消订阅函数 */
export function onLocaleChange(fn: (locale: LocaleName) => void): () => void {
  localeListeners.add(fn);
  return () => {
    localeListeners.delete(fn);
  };
}

watch(
  () => i18n.global.locale.value,
  (loc) => {
    const locale = loc as LocaleName;
    for (const fn of localeListeners) {
      try {
        fn(locale);
      } catch (error: unknown) {
        console.error(`[Yuandl] 语言变更订阅者抛出异常：`, error);
      }
    }
  },
);

/** 切换语言并持久化 */
export function setLocale(locale: LocaleName): void {
  i18n.global.locale.value = locale;
  try {
    localStorage.setItem(LOCALE_KEY, locale);
  } catch {
    /* 持久化失败不阻断切换 */
  }
}

/** 读取当前语言 */
export function getLocale(): LocaleName {
  return i18n.global.locale.value as LocaleName;
}

export default i18n;
