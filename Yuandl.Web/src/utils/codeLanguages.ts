import type { Extension } from '@codemirror/state'

/**
 * 代码编辑器语言 → CodeMirror 语言包（动态加载）
 * ----------------------------------------------------------------------------
 * 每个语言包单独成 chunk：只打开某一页时仅加载该语言，不会把 5 套语法一起拉进首屏。
 * JS 与 TS 共用 `@codemirror/lang-javascript`（Vite 会去重成同一个 chunk）。
 */
export type CodeLanguage = 'javascript' | 'typescript' | 'css' | 'xml' | 'sql' | 'json'

/** 按语言加载对应的语法高亮扩展。 */
export async function loadLanguage(language: CodeLanguage): Promise<Extension> {
  switch (language) {
    case 'javascript': {
      const { javascript } = await import('@codemirror/lang-javascript')
      return javascript({ jsx: true })
    }
    case 'typescript': {
      const { javascript } = await import('@codemirror/lang-javascript')
      return javascript({ jsx: true, typescript: true })
    }
    case 'css': {
      const { css } = await import('@codemirror/lang-css')
      return css()
    }
    case 'xml': {
      const { xml } = await import('@codemirror/lang-xml')
      return xml()
    }
    case 'sql': {
      const { sql } = await import('@codemirror/lang-sql')
      return sql()
    }
    case 'json': {
      const { json } = await import('@codemirror/lang-json')
      return json()
    }
  }
}
