/// <reference types="vite/client" />

declare module '*.vue' {
  import type { DefineComponent } from 'vue'
  const component: DefineComponent<Record<string, unknown>, Record<string, unknown>, unknown>
  export default component
}

// cronstrue 的语言包是 UMD 副作用模块（`cronstrue/locales/zh_CN.js`），自带声明缺失
declare module 'cronstrue/locales/*' {
  const locale: unknown
  export default locale
}
