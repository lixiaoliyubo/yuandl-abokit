<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { CodeLanguage } from '@/utils/codeLanguages'
import {
  DEFAULT_OPTIONS,
  DEMO_FLAGS,
  DEMO_PATTERN,
  FLAG_INFO,
  LANGUAGE_LABELS,
  generateAll,
  type CodegenLanguage,
  type CodegenOptions,
} from '@/utils/regexCodegen'
import { CopyDocument, Document } from '@element-plus/icons-vue'
defineOptions({ name: "string-regex-codegen" });

/**
 * 正则跨语言代码生成
 * ----------------------------------------------------------------------------
 * 与「正则表达式」页的分工：那个在浏览器里**测**正则，本页把它**搬到目标语言**里。
 *
 * 三处差异是本页存在的理由（都在 `utils/regexCodegen.ts` 里处理）：
 *   1. 反斜杠层级：`\d` 在 JS/C#/Java/Go/Rust/PHP 的普通字符串里要写 `\\d`；
 *      Python 用 `r""`、C# 用 `@""`、Go 用反引号则免转义 —— 生成时按各语言给的**最省心写法**；
 *   2. 命名分组：`(?<name>)` vs `(?P<name>)`（Python）vs 不支持（Go，降级为普通组并警告）；
 *   3. 选项传法：`RegexOptions` 位标志 / `re.IGNORECASE` / `Pattern.CASE_INSENSITIVE` /
 *      Go 的 `(?i)` 前缀 / PHP 的 `/x/gim` 修饰符。
 */

const { t } = useI18n()

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const pattern = ref(DEMO_PATTERN)
const flags = ref(DEMO_FLAGS)
const options = ref<CodegenOptions>({ ...DEFAULT_OPTIONS })

const activeLanguage = ref<CodegenLanguage>('csharp')

/**
 * 正则输入框的占位提示。
 *
 * 🔴 示例正则**不能进词条** —— vue-i18n 的消息编译器把 `<name>` 当成
 *    「链接消息」解析，`(?<user>...)` 会直接编译报错。
 *    所以示例留在代码里，只有引导词走词条。
 */
const patternPlaceholder = computed(
  () => `${t('pages.regexCodegen.patternPlaceholder')} (?<user>[\\w.+-]+)@(?<domain>[\\w-]+\\.[\\w.]+)`,
)

const results = computed(() => generateAll(pattern.value, flags.value, options.value))
const active = computed(() => results.value.find((item) => item.language === activeLanguage.value) ?? results.value[0])

/** 当前语言的编辑器语法高亮 */
const editorLanguage = computed<CodeLanguage | null>(() => {
  const map: Record<CodegenLanguage, CodeLanguage | null> = {
    javascript: 'javascript',
    typescript: 'typescript',
    csharp: 'csharp',
    python: null,
    java: 'java',
    go: 'go',
    php: 'php',
    rust: null,
  }
  return map[activeLanguage.value] ?? null
})

/** 验证当前正则在本页浏览器里是否合法，并统计匹配数（给用户一个可信度参照） */
const localCheck = computed(() => {
  if (!pattern.value) {
    return { ok: false, error: t('pages.regexCodegen.emptyPattern'), count: 0, matches: [] as string[] }
  }
  const sanitized = flags.value.replace(/[^gimsuy]/g, '')
  try {
    const regex = new RegExp(pattern.value, sanitized.includes('g') ? sanitized : `${sanitized}g`)
    const matches = [...(options.value.sampleText || '').matchAll(regex)].map((item) => item[0])
    return { ok: true, error: '', count: matches.length, matches }
  } catch (cause: unknown) {
    return { ok: false, error: formatHostError(cause), count: 0, matches: [] }
  }
})

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** `labelKey` 指向「复制的是什么」的词条（如「代码」/「全部语言代码」） */
async function copyText(text: string, labelKey = 'pages.regexCodegen.codeLabel'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.regexCodegen.copied', { label: t(labelKey) }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.regexCodegen.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 加载示例。 */
function loadDemo(): void {
  pattern.value = DEMO_PATTERN
  flags.value = DEMO_FLAGS
  options.value = { ...DEFAULT_OPTIONS }
  ElMessage.success(t('pages.regexCodegen.demoLoaded'))
}

/** 切换标记。 */
function toggleFlag(flag: string): void {
  if (flags.value.includes(flag)) {
    flags.value = flags.value.replace(flag, '')
  } else {
    flags.value += flag
  }
}

/** 全部语言代码一起复制（贴到笔记里做对照） */
function copyAll(): void {
  const text = results.value
    .map((item) => `/* ===== ${item.label} ===== */\n${item.code}`)
    .join('\n\n')
  void copyText(text, 'pages.regexCodegen.allLanguagesLabel')
}
</script>

<template>
  <div class="regex-codegen">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <span class="bar-label">{{ t('pages.regexCodegen.patternLabel') }}</span>
        <el-input v-model="pattern" class="flex-1" :placeholder="patternPlaceholder" />
        <span class="bar-label">flags</span>
        <el-input v-model="flags" class="w-100" placeholder="gi" />
      </div>

      <div class="bar-row">
        <span class="bar-label">{{ t('pages.regexCodegen.commonFlags') }}</span>
        <el-tag
          v-for="item in FLAG_INFO"
          :key="item.flag"
          size="small"
          :effect="flags.includes(item.flag) ? 'dark' : 'plain'"
          :type="flags.includes(item.flag) ? 'primary' : 'info'"
          class="flag-tag"
          @click="toggleFlag(item.flag)"
        >
          {{ t(item.labelKey) }}
        </el-tag>

        <div class="bar-actions">
          <el-button size="small" :icon="Document" @click="loadDemo">{{ t('pages.regexCodegen.demo') }}</el-button>
          <el-button size="small" :disabled="!pattern" :icon="CopyDocument" @click="copyAll">{{ t('pages.regexCodegen.copyAll') }}</el-button>
        </div>
      </div>

      <div class="bar-row">
        <span class="bar-label">{{ t('pages.regexCodegen.sampleTextLabel') }}</span>
        <el-input
          v-model="options.sampleText"
          class="flex-1"
          :placeholder="t('pages.regexCodegen.sampleTextPlaceholder')"
        />
        <el-checkbox v-model="options.allMatches" size="small">{{ t('pages.regexCodegen.allMatches') }}</el-checkbox>
        <el-checkbox v-model="options.patternOnly" size="small">{{ t('pages.regexCodegen.patternOnly') }}</el-checkbox>
        <el-checkbox v-model="options.convertNamedGroups" size="small">
          {{ t('pages.regexCodegen.convertNamedGroups') }}
        </el-checkbox>
      </div>

      <div class="hint">
        {{ t('pages.regexCodegen.hint') }}
      </div>
    </el-card>

    <el-alert
      v-if="!localCheck.ok"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.regexCodegen.compileFailed')"
      :description="localCheck.error || t('pages.regexCodegen.emptyPattern')"
    />
    <div v-else class="match-bar">
      <el-tag size="small" type="success" effect="plain">
        {{ t('pages.regexCodegen.localMatchCount', { count: localCheck.count }) }}
      </el-tag>
      <el-tag v-for="(item, index) in localCheck.matches.slice(0, 8)" :key="index" size="small" effect="plain">
        {{ item }}
      </el-tag>
      <el-tag v-if="localCheck.matches.length > 8" size="small" type="info" effect="plain">
        +{{ localCheck.matches.length - 8 }}
      </el-tag>
    </div>

    <div class="panes">
      <el-card shadow="never" class="pane lang-pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.regexCodegen.languagePane') }}</span>
          </div>
        </template>
        <div class="lang-list">
          <div
            v-for="item in results"
            :key="item.language"
            class="lang-item"
            :class="{ 'is-active': item.language === activeLanguage, 'has-warning': item.warnings.length > 0 }"
            @click="activeLanguage = item.language"
          >
            <span class="lang-name">{{ LANGUAGE_LABELS[item.language] }}</span>
            <el-badge v-if="item.warnings.length" :value="item.warnings.length" type="warning" class="lang-badge" />
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ active?.label }}</span>
            <span class="pane-actions">
              <el-button size="small" text :disabled="!active?.code" :icon="CopyDocument" @click="copyText(active?.code ?? '')">
                {{ t('pages.regexCodegen.copy') }}
              </el-button>
            </span>
          </div>
        </template>
        <el-alert
          v-for="(warn, index) in active?.warnings ?? []"
          :key="index"
          :title="t(warn.messageKey, warn.params ?? {})"
          type="warning"
          :closable="false"
          show-icon
          class="warn-alert"
        />
        <CodeEditor
          :model-value="active?.code ?? ''"
          class="editor"
          :language="editorLanguage"
          :placeholder="t('pages.regexCodegen.codePlaceholder')"
          readonly
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.regex-codegen {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.bar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.bar-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.bar-label {
  flex-shrink: 0;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.bar-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.flex-1 {
  flex: 1;
  min-width: 200px;
}

.w-100 {
  width: 100px;
}

.flag-tag {
  cursor: pointer;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

.match-bar {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.panes {
  display: grid;
  grid-template-columns: 200px minmax(0, 1fr);
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    flex: 1;
    min-height: 0;
    padding: 10px 12px;
  }
}

.lang-pane {
  :deep(.el-card__body) {
    padding: 8px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-actions {
  display: flex;
  gap: 4px;
}

.lang-list {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.lang-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  padding: 7px 10px;
  font-size: var(--yd-font-xs);
  cursor: pointer;
  border-radius: 5px;

  &:hover {
    background: var(--el-fill-color-light);
  }

  &.is-active {
    color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
    font-weight: 600;
  }

  &.has-warning .lang-name::after {
    content: '';
    display: inline-block;
    width: 5px;
    height: 5px;
    margin-left: 6px;
    vertical-align: middle;
    background: var(--el-color-warning);
    border-radius: 50%;
  }
}

.lang-badge {
  :deep(.el-badge__content) {
    position: static;
    transform: none;
  }
}

.editor {
  flex: 1;
  min-height: 0;
}

.warn-alert {
  flex-shrink: 0;
  padding: 4px 10px;

  :deep(.el-alert__title) {
    font-size: var(--yd-font-xs);
    line-height: 1.5;
  }
}
</style>
