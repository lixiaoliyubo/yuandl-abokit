/**
 * 输入格式错配提示的公共文案（`pages.inputKind.*`）。
 *
 * 触发场景：在 JS 格式化里粘 HTML、在 JSON 工具里粘 SQL 之类。
 * 只提示、不阻断 —— 识别是启发式的，误判时不应影响正常使用。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  warn: '内容看起来是「{detected}」，与当前工具的「{expected}」格式不一致，请确认是否输入或粘贴到了错误的工具',
  kindJson: 'JSON',
  kindJavascript: 'JavaScript',
  kindHtml: 'HTML',
  kindXml: 'XML',
  kindCss: 'CSS',
  kindSql: 'SQL',
  kindYaml: 'YAML',
  kindToml: 'TOML / INI',
  kindMarkdown: 'Markdown',
  kindGraphql: 'GraphQL',
  kindPlain: '纯文本',
}

const en: PageMessages<typeof zh> = {
  warn: 'The content looks like {detected}, which does not match the {expected} format of this tool. Please check whether it was pasted into the wrong tool',
  kindJson: 'JSON',
  kindJavascript: 'JavaScript',
  kindHtml: 'HTML',
  kindXml: 'XML',
  kindCss: 'CSS',
  kindSql: 'SQL',
  kindYaml: 'YAML',
  kindToml: 'TOML / INI',
  kindMarkdown: 'Markdown',
  kindGraphql: 'GraphQL',
  kindPlain: 'plain text',
}

export default { zh, en }
