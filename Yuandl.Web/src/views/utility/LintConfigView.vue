<script setup lang="ts">
/**
 * Prettier / ESLint 配置生成器 —— 纯前端：按技术栈与代码风格勾选，
 * 直接产出 `.prettierrc`、`.prettierignore`、`eslint.config.js`（flat config）
 * 与安装命令，复制即可落到项目里。
 *
 * 🔴 flat config 的插件列表随技术栈变化：Vue 需要 vue-eslint-parser 接在
 *    parserOptions.parser 上，React 需要 hooks / refresh 两个插件 —— 这是
 *    官方文档里的标准写法，不能靠一条通用模板糊过去。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument } from '@element-plus/icons-vue'

defineOptions({ name: 'utility-lint-config' })

const { t } = useI18n()

/** 技术栈 */
type Stack = 'vue' | 'react' | 'node' | 'ts'

/** 缩进方式（tab 在 Prettier 里用 useTabs 表达） */
type Indent = '2' | '4' | 'tab'
/** 尾随逗号策略 */
type TrailingComma = 'all' | 'es5' | 'none'
/** 行尾符 */
type EndOfLine = 'lf' | 'crlf'
/** 箭头函数单参数是否带括号 */
type ArrowParens = 'always' | 'avoid'

const stack = ref<Stack>('vue')
const semi = ref(false)
const singleQuote = ref(true)
const indent = ref<Indent>('2')
const printWidth = ref(100)
const trailingComma = ref<TrailingComma>('all')
const endOfLine = ref<EndOfLine>('lf')
const arrowParens = ref<ArrowParens>('always')
/** 是否同时生成「保存时自动格式化」的 VS Code 设置 */
const withVscode = ref(true)

/* -------------------------------------------------------------------------- */
/* .prettierrc                                                                 */
/* -------------------------------------------------------------------------- */

/** Prettier 配置对象（Vue 项目额外带 vueIndentScriptAndStyle） */
const prettierObject = computed<Record<string, unknown>>(() => {
  const config: Record<string, unknown> = {
    semi: semi.value,
    singleQuote: singleQuote.value,
    useTabs: indent.value === 'tab',
    tabWidth: indent.value === 'tab' ? 2 : Number(indent.value),
    printWidth: printWidth.value,
    trailingComma: trailingComma.value,
    endOfLine: endOfLine.value,
    arrowParens: arrowParens.value,
  }
  if (stack.value === 'vue') {
    config.vueIndentScriptAndStyle = false
  }
  return config
})

/** .prettierrc 文本 */
const prettierCode = computed(() => `${JSON.stringify(prettierObject.value, null, 2)}\n`)

/** .prettierignore 文本：构建产物与锁文件不参与格式化（注释也要跟着切语言） */
const ignoreCode = computed(() =>
  [
    t('pages.lintConfig.ignoreDeps'),
    'node_modules',
    'dist',
    'coverage',
    'public',
    '',
    t('pages.lintConfig.ignoreLock'),
    'package-lock.json',
    'pnpm-lock.yaml',
    'yarn.lock',
    '',
    t('pages.lintConfig.ignoreMin'),
    '*.min.js',
    '*.min.css',
    '',
    t('pages.lintConfig.ignoreDocs'),
    'docs',
    '',
  ].join('\n'),
)

/* -------------------------------------------------------------------------- */
/* eslint.config.js（flat config）                                              */
/* -------------------------------------------------------------------------- */

/** 当前技术栈需要的开发依赖 */
const devDeps = computed(() => {
  const base = ['prettier', 'eslint', '@eslint/js', 'typescript-eslint', 'eslint-config-prettier']
  if (stack.value === 'vue') {
    return [...base, 'eslint-plugin-vue', 'vue-eslint-parser']
  }
  if (stack.value === 'react') {
    return [...base, 'eslint-plugin-react-hooks', 'eslint-plugin-react-refresh']
  }
  return base
})

/** 安装命令（一条 npm i -D，避免用户漏装） */
const installCode = computed(() => `npm i -D ${devDeps.value.join(' ')}\n`)

/** 被忽略的目录：Node 项目不需要 dist */
const ignoreList = computed(() => ['node_modules', 'dist', 'coverage'])

/** flat config 文本 */
const eslintCode = computed(() => {
  const lines: string[] = []
  lines.push("import js from '@eslint/js'")
  lines.push("import tseslint from 'typescript-eslint'")
  lines.push("import prettier from 'eslint-config-prettier'")
  if (stack.value === 'vue') {
    lines.push("import pluginVue from 'eslint-plugin-vue'")
  }
  if (stack.value === 'react') {
    lines.push("import reactHooks from 'eslint-plugin-react-hooks'")
    lines.push("import reactRefresh from 'eslint-plugin-react-refresh'")
  }
  lines.push('')
  lines.push('export default tseslint.config(')
  lines.push(`  { ignores: ${JSON.stringify(ignoreList.value)} },`)
  lines.push('  js.configs.recommended,')
  lines.push('  ...tseslint.configs.recommended,')

  if (stack.value === 'vue') {
    lines.push("  ...pluginVue.configs['flat/recommended'],")
    lines.push('  {')
    lines.push("    files: ['**/*.vue'],")
    lines.push('    languageOptions: {')
    lines.push('      parserOptions: {')
    lines.push('        parser: tseslint.parser,')
    lines.push("        extraFileExtensions: ['.vue'],")
    lines.push("        sourceType: 'module',")
    lines.push('      },')
    lines.push('    },')
    lines.push('  },')
  }

  if (stack.value === 'react') {
    lines.push('  {')
    lines.push('    plugins: {')
    lines.push("      'react-hooks': reactHooks,")
    lines.push("      'react-refresh': reactRefresh,")
    lines.push('    },')
    lines.push('    rules: {')
    lines.push('      ...reactHooks.configs.recommended.rules,')
    lines.push("      'react-refresh/only-export-components': ['warn', { allowConstantExport: true }],")
    lines.push('    },')
    lines.push('  },')
  }

  // 规则段：不同栈关注的规则不同，但都收敛到少数几条实际会踩的
  lines.push('  {')
  lines.push('    rules: {')
  if (stack.value === 'node') {
    lines.push("      'no-console': 'off',")
    lines.push("      '@typescript-eslint/no-explicit-any': 'warn',")
  } else if (stack.value === 'ts') {
    lines.push("      'no-console': 'warn',")
    lines.push("      '@typescript-eslint/no-explicit-any': 'warn',")
    lines.push("      '@typescript-eslint/consistent-type-imports': 'warn',")
  } else {
    lines.push("      'no-console': 'warn',")
    lines.push("      '@typescript-eslint/no-explicit-any': 'warn',")
    lines.push("      '@typescript-eslint/no-unused-vars': ['warn', { argsIgnorePattern: '^_' }],")
    if (stack.value === 'vue') {
      lines.push("      'vue/multi-word-component-names': 'off',")
    }
  }
  lines.push('    },')
  lines.push('  },')
  // prettier 必须放最后：它会关掉所有与格式冲突的 ESLint 规则
  lines.push('  prettier,')
  lines.push(')')
  lines.push('')
  return lines.join('\n')
})

/* -------------------------------------------------------------------------- */
/* .vscode/settings.json                                                       */
/* -------------------------------------------------------------------------- */

/** VS Code 工作区设置：保存时先 ESLint 修，再由 Prettier 统一格式 */
const vscodeCode = computed(() => {
  const settings: Record<string, unknown> = {
    'editor.defaultFormatter': 'esbenp.prettier-vscode',
    'editor.formatOnSave': true,
    'editor.codeActionsOnSave': {
      'source.fixAll.eslint': 'explicit',
    },
    '[vue]': {
      'editor.defaultFormatter': 'esbenp.prettier-vscode',
    },
  }
  return `${JSON.stringify(settings, null, 2)}\n`
})

/* -------------------------------------------------------------------------- */
/* 输出面板                                                                    */
/* -------------------------------------------------------------------------- */

/** 输出块定义 */
interface OutputBlock {
  key: string
  /** 文件名（不翻译） */
  file: string
  /** 说明词条 */
  noteKey: string
  code: string
}

/** 全部输出块（VS Code 段按开关追加） */
const blocks = computed<OutputBlock[]>(() => {
  const list: OutputBlock[] = [
    {
      key: 'prettier',
      file: '.prettierrc',
      noteKey: 'pages.lintConfig.notePrettier',
      code: prettierCode.value,
    },
    {
      key: 'ignore',
      file: '.prettierignore',
      noteKey: 'pages.lintConfig.noteIgnore',
      code: ignoreCode.value,
    },
    {
      key: 'eslint',
      file: 'eslint.config.js',
      noteKey: 'pages.lintConfig.noteEslint',
      code: eslintCode.value,
    },
    {
      key: 'install',
      file: 'terminal',
      noteKey: 'pages.lintConfig.noteInstall',
      code: installCode.value,
    },
  ]
  if (withVscode.value) {
    list.push({
      key: 'vscode',
      file: '.vscode/settings.json',
      noteKey: 'pages.lintConfig.noteVscode',
      code: vscodeCode.value,
    })
  }
  return list
})

const activeTab = ref('prettier')

/** 复制指定文本 */
async function copy(code: string): Promise<void> {
  await navigator.clipboard.writeText(code)
  ElMessage.success(t('pages.lintConfig.copied'))
}
</script>

<template>
  <div class="lint-page">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <span class="lb">{{ t('pages.lintConfig.stack') }}</span>
        <el-radio-group v-model="stack" size="small">
          <el-radio-button value="vue">Vue 3 + TS</el-radio-button>
          <el-radio-button value="react">React + TS</el-radio-button>
          <el-radio-button value="node">Node + TS</el-radio-button>
          <el-radio-button value="ts">TS Library</el-radio-button>
        </el-radio-group>
      </div>

      <div class="bar-row">
        <span class="lb">{{ t('pages.lintConfig.quote') }}</span>
        <el-radio-group v-model="singleQuote" size="small">
          <el-radio-button :value="true">{{ t('pages.lintConfig.single') }}</el-radio-button>
          <el-radio-button :value="false">{{ t('pages.lintConfig.double') }}</el-radio-button>
        </el-radio-group>

        <span class="lb">{{ t('pages.lintConfig.semicolon') }}</span>
        <el-radio-group v-model="semi" size="small">
          <el-radio-button :value="false">{{ t('pages.lintConfig.semiOff') }}</el-radio-button>
          <el-radio-button :value="true">{{ t('pages.lintConfig.semiOn') }}</el-radio-button>
        </el-radio-group>

        <span class="lb">{{ t('pages.lintConfig.arrowParens') }}</span>
        <el-radio-group v-model="arrowParens" size="small">
          <el-radio-button value="always">always</el-radio-button>
          <el-radio-button value="avoid">avoid</el-radio-button>
        </el-radio-group>
      </div>

      <div class="bar-row">
        <span class="lb">{{ t('pages.lintConfig.indent') }}</span>
        <el-radio-group v-model="indent" size="small">
          <el-radio-button value="2">2</el-radio-button>
          <el-radio-button value="4">4</el-radio-button>
          <el-radio-button value="tab">tab</el-radio-button>
        </el-radio-group>

        <span class="lb">{{ t('pages.lintConfig.printWidth') }}</span>
        <el-input-number
          v-model="printWidth"
          size="small"
          :min="60"
          :max="160"
          :step="10"
          controls-position="right"
          class="num"
        />

        <span class="lb">{{ t('pages.lintConfig.trailingComma') }}</span>
        <el-select v-model="trailingComma" size="small" class="sel">
          <el-option label="all" value="all" />
          <el-option label="es5" value="es5" />
          <el-option label="none" value="none" />
        </el-select>

        <span class="lb">{{ t('pages.lintConfig.endOfLine') }}</span>
        <el-select v-model="endOfLine" size="small" class="sel">
          <el-option label="lf" value="lf" />
          <el-option label="crlf" value="crlf" />
        </el-select>

        <el-checkbox v-model="withVscode" size="small">{{ t('pages.lintConfig.withVscode') }}</el-checkbox>
      </div>
    </el-card>

    <el-card shadow="never" class="out-card">
      <el-tabs v-model="activeTab" class="out-tabs">
        <el-tab-pane v-for="block in blocks" :key="block.key" :name="block.key">
          <template #label>
            <span class="tab-label">{{ block.file }}</span>
          </template>

          <div class="code-block">
            <div class="code-head">
              <span class="note">{{ t(block.noteKey) }}</span>
              <el-button :icon="CopyDocument" link type="primary" size="small" @click="copy(block.code)">
                {{ t('pages.lintConfig.copy') }}
              </el-button>
            </div>
            <pre class="selectable">{{ block.code }}</pre>
          </div>
        </el-tab-pane>
      </el-tabs>

      <div class="tip">{{ t('pages.lintConfig.tip') }}</div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.lint-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.bar {
  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
}

.bar-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 12px;

  .num {
    width: 96px;
  }

  .sel {
    width: 84px;
  }
}

.lb {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.out-card {
  min-height: 0;

  :deep(.el-card__body) {
    padding-top: 0;
  }
}

.tab-label {
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}

.code-block {
  .code-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    margin-bottom: 4px;
  }

  .note {
    font-size: var(--yd-font-xs);
    line-height: 1.6;
    color: var(--el-text-color-secondary);
  }

  pre {
    margin: 0;
    padding: 12px 14px;
    border-radius: 8px;
    border: 1px solid var(--el-border-color-lighter);
    background: var(--el-fill-color-lighter);
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.7;
    color: var(--el-text-color-primary);
    white-space: pre;
    overflow: auto;
    max-height: calc(100vh - 400px);
  }
}

.tip {
  margin-top: 12px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
