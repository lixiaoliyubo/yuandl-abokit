/**
 * schemaForm 页的词条（中文 / English 成对）。
 * `PageMessages<typeof zh>` 在编译期保证 en 与 zh 同构。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: 'Schema 转表单',
  subtitle: 'JSON Schema 一键生成 Element Plus 字段配置：点路径、控件选型、校验规则都算好',
  schemaTitle: 'JSON Schema',
  placeholder: '粘贴 JSON Schema（根节点需为带 properties 的 object）',
  placeholderOutput: '粘一份 schema 后点「生成」，右侧就能看到表单',
  demo: '示例',
  generate: '生成',
  col1: '1 列',
  col2: '2 列',
  col3: '3 列',
  tabPreview: '预览',
  tabConfig: '配置 JSON',
  statLine: '{fields} 个字段',
  reset: '重置',
  validate: '校验',
  copy: '复制配置',
  copied: '配置已复制',
  validateOk: '校验通过',
  validateFail: '有字段未通过校验',
  notesTitle: '生成提示：',
  rule: {
    required: '{label} 不能为空',
    minLength: '{label} 至少 {count} 个字符',
    maxLength: '{label} 最多 {count} 个字符',
    email: '{label} 不是合法邮箱',
    url: '{label} 不是合法 URL',
    pattern: '{label} 格式不符合要求',
    minItems: '{label} 至少选 {count} 项',
    minimum: '{label} 不能小于 {value}',
    maximum: '{label} 不能大于 {value}',
  },
}

const en: PageMessages<typeof zh> = {
  title: 'Schema to Form',
  subtitle: 'Turn a JSON Schema into Element Plus field config: dotted paths, widget choice and rules included',
  schemaTitle: 'JSON Schema',
  placeholder: 'Paste a JSON Schema (root must be an object with properties)',
  placeholderOutput: 'Paste a schema and click Generate to see the form on the right',
  demo: 'Sample',
  generate: 'Generate',
  col1: '1 column',
  col2: '2 columns',
  col3: '3 columns',
  tabPreview: 'Preview',
  tabConfig: 'Config JSON',
  statLine: '{fields} fields',
  reset: 'Reset',
  validate: 'Validate',
  copy: 'Copy config',
  copied: 'Config copied',
  validateOk: 'Validation passed',
  validateFail: 'Some fields failed validation',
  notesTitle: 'Notes:',
  rule: {
    required: '{label} is required',
    minLength: '{label} needs at least {count} characters',
    maxLength: '{label} allows at most {count} characters',
    email: '{label} is not a valid email',
    url: '{label} is not a valid URL',
    pattern: '{label} does not match the required format',
    minItems: '{label} needs at least {count} items',
    minimum: '{label} must be at least {value}',
    maximum: '{label} must be at most {value}',
  },
}

export default { zh, en }
