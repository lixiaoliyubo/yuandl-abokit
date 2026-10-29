/**
 * openApiClient 页的词条（中文 / English 成对）。
 * `PageMessages<typeof zh>` 在编译期保证 en 与 zh 同构。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: 'OpenAPI 转 TS 客户端',
  subtitle: '粘 spec 直接出 types.ts 与 client.ts：路径参数是位置参数，其余全进 options',
  demo: '示例',
  generate: '生成',
  specTitle: 'OpenAPI / Swagger',
  placeholder: '粘贴 OpenAPI 3.x（JSON / YAML）或 Swagger 2.0 内容',
  placeholderOutput: '在左侧粘贴 spec 后点「生成」',
  noOperations: '这份 spec 里没有解析到任何接口',
  optClient: '客户端',
  optBaseUrl: '基础地址',
  baseUrlPlaceholder: '留空则用 spec 里的 servers[0]',
  optPrefix: '类型前缀',
  prefixPlaceholder: '如 I（可留空）',
  optPayloads: '请求 / 响应体生成命名类型',
  optGroup: '按 tag 分组',
  optDeprecated: '包含废弃接口',
  statLine: '{operations} 个函数 · {interfaces} 个类型 · 跳过 {skipped}',
  copy: '复制',
  copied: '已复制',
  save: '保存',
  saveTitle: '保存生成结果',
  filterTs: 'TypeScript (*.ts)\\|*.ts\\|所有文件 (*.*)\\|*.*',
  saved: '已保存到 {path}',
  hostUnavailable: '宿主不可用，无法保存文件',
  notesTitle: '生成提示：',
}

const en: PageMessages<typeof zh> = {
  title: 'OpenAPI to TS Client',
  subtitle: 'Paste a spec, get types.ts and client.ts: path params are positional, everything else goes in options',
  demo: 'Sample',
  generate: 'Generate',
  specTitle: 'OpenAPI / Swagger',
  placeholder: 'Paste an OpenAPI 3.x (JSON / YAML) or Swagger 2.0 document',
  placeholderOutput: 'Paste a spec on the left, then click Generate',
  noOperations: 'No operations were parsed from this spec',
  optClient: 'Client',
  optBaseUrl: 'Base URL',
  baseUrlPlaceholder: 'Empty = servers[0] from the spec',
  optPrefix: 'Type prefix',
  prefixPlaceholder: 'e.g. I (optional)',
  optPayloads: 'Name request / response payload types',
  optGroup: 'Group by tag',
  optDeprecated: 'Include deprecated',
  statLine: '{operations} functions · {interfaces} types · {skipped} skipped',
  copy: 'Copy',
  copied: 'Copied',
  save: 'Save',
  saveTitle: 'Save generated code',
  filterTs: 'TypeScript (*.ts)\\|*.ts\\|All files (*.*)\\|*.*',
  saved: 'Saved to {path}',
  hostUnavailable: 'Host unavailable, cannot save files',
  notesTitle: 'Notes:',
}

export default { zh, en }
