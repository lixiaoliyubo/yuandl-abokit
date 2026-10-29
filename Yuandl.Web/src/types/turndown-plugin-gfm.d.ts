/**
 * turndown-plugin-gfm 类型声明（社区包无自带类型）。
 * 只声明本项目用到的 `gfm` 聚合插件与三个子插件。
 */

declare module 'turndown-plugin-gfm' {
  import type TurndownService from 'turndown'

  /** 聚合插件：highlightedCodeBlock + strikethrough + tables + taskListItems */
  export function gfm(service: TurndownService): void
  /** 高亮代码块（`<code class="language-*">` → 围栏代码块带语言标注） */
  export function highlightedCodeBlock(service: TurndownService): void
  /** `<del>`/`<s>`/`<strike>` → `~~文本~~` */
  export function strikethrough(service: TurndownService): void
  /** `<table>` → GFM 管道表格 */
  export function tables(service: TurndownService): void
  /** `<input type="checkbox">` → `[ ]` / `[x]` */
  export function taskListItems(service: TurndownService): void
}
