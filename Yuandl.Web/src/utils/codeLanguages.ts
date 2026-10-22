import type { Extension } from '@codemirror/state'

/**
 * 代码编辑器语言 → CodeMirror 语言包（动态加载）
 * ----------------------------------------------------------------------------
 * 每个语言包单独成 chunk：只打开某一页时仅加载该语言，不会把十来套语法一起拉进首屏。
 * JS 与 TS 共用 `@codemirror/lang-javascript`（Vite 会去重成同一个 chunk）。
 *
 * 语言补充规则：只加 "这一页真的会显示它" 的语言，别为了凑数把整张清单铺满 ——
 * 每多一个语言就多一个懒加载 chunk，构建体积和首屏无关但包体是实打实变大的。
 */
export type CodeLanguage =
  | 'javascript'
  | 'typescript'
  | 'css'
  | 'xml'
  | 'sql'
  | 'json'
  | 'yaml'
  | 'csharp'
  | 'java'
  | 'cpp'
  | 'go'
  | 'php'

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
    case 'yaml': {
      const { yaml } = await import('@codemirror/lang-yaml')
      return yaml()
    }
    case 'csharp': {
      // 没有 lang-csharp：C# 与 Java 语法骨架高度一致，用 Java 语法做高亮，
      // 差别只在少量关键字（namespace / var / 属性访问器），对「读起来有色」这个目标足够。
      const { java } = await import('@codemirror/lang-java')
      return java()
    }
    case 'java': {
      const { java } = await import('@codemirror/lang-java')
      return java()
    }
    case 'cpp': {
      const { cpp } = await import('@codemirror/lang-cpp')
      return cpp()
    }
    case 'go': {
      const { go } = await import('@codemirror/lang-go')
      return go()
    }
    case 'php': {
      const { php } = await import('@codemirror/lang-php')
      // `plain: true`：不要等 `<?` 标记，从文档第一个字符就按 PHP 解析。
      // 本项目的 PHP 结果只输出「类定义片段」（不含 `<?php` 开头），默认模式会把整段
      // 当成 HTML 文本而完全不着色 —— 实测 tokens=0。
      return php({ plain: true })
    }
  }
}
