<!--
  工具：TOML / INI 互转（菜单：数据格式）
  路由：/dataformat/toml
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * TOML / INI 格式化与互转 —— 纯前端：smol-toml + ini（按需动态 import，不进首屏 chunk）。
 *
 * 🔴 转换走「统一中间对象」：源格式 parse → object → 两种目标格式 stringify，
 *    注释在三步中都会被丢弃 —— 这是解析器的行为，界面明示为注释保留策略。
 * 🔴 INI 无类型系统：值一律按字符串处理（本版本解析器对 true/false 有字面量透传），
 *    转 TOML/JSON 时不会凭空猜类型。
 * 🔴 TOML 顶层不支持裸数组、数组元素类型必须一致（规范限制），stringify 抛错原样展示。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { useKindGuard } from '@/composables/useKindGuard'
import { CopyDocument, Switch } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-toml' })

const { t } = useI18n()

/** 输入格式错配提示（TOML/INI 的编辑区不挂语法高亮，单独走守卫） */
const { guard: guardKind, reset: resetKindGuard } = useKindGuard()

/** 源格式 */
type SourceFormat = 'toml' | 'json' | 'ini'
const FORMATS: SourceFormat[] = ['toml', 'json', 'ini']

const sourceFormat = ref<SourceFormat>('toml')
const source = ref('')
const converting = ref(false)

// 切换源格式后重新允许提示（同一段内容在新格式下仍可能不匹配）
watch(sourceFormat, () => resetKindGuard())

/** 两种目标格式的输出（key 与 SourceFormat 同名，转换时排除源格式自身） */
const outputs = ref<Partial<Record<SourceFormat, string>>>({})

const hasResult = ref(false)

/** 词条里的格式名键 */
function fmtName(format: SourceFormat): string {
  return format === 'toml' ? t('pages.toml.tomlName') : format === 'json' ? t('pages.toml.jsonName') : t('pages.toml.iniName')
}

/** 源文本 → 统一对象 */
async function parseSource(text: string): Promise<Record<string, unknown>> {
  if (sourceFormat.value === 'json') {
    const value = JSON.parse(text)
    if (value === null || typeof value !== 'object' || Array.isArray(value)) {
      throw new Error(t('pages.toml.parseError', { fmt: fmtName('json'), msg: 'root must be an object' }))
    }
    return value as Record<string, unknown>
  }
  if (sourceFormat.value === 'toml') {
    const { parse } = await import('smol-toml')
    return parse(text) as Record<string, unknown>
  }
  const { default: ini } = await import('ini')
  return ini.parse(text) as Record<string, unknown>
}

/** 统一对象 → 目标格式文本 */
async function stringifyTo(object: Record<string, unknown>, target: SourceFormat): Promise<string> {
  if (target === 'json') return JSON.stringify(object, null, 2)
  if (target === 'toml') {
    const { stringify } = await import('smol-toml')
    return stringify(object)
  }
  const { default: ini } = await import('ini')
  return ini.encode(object).replace(/\r\n/g, '\n')
}

/** 执行转换：源格式 → 另外两种格式 */
async function convert(): Promise<void> {
  if (!source.value.trim()) {
    ElMessage.warning(t('pages.toml.emptyInput'))
    return
  }
  // 基础格式校验：例如选了 TOML 却粘了一段 HTML，先提示再继续（不阻断）
  guardKind(source.value, sourceFormat.value)
  converting.value = true
  try {
    const object = await parseSource(source.value)
    const targets = FORMATS.filter((format) => format !== sourceFormat.value)
    const next: Partial<Record<SourceFormat, string>> = {}
    for (const target of targets) {
      next[target] = await stringifyTo(object, target)
    }
    outputs.value = next
    hasResult.value = true
  } catch (error) {
    ElMessage.error(t('pages.toml.convertFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    converting.value = false
  }
}

/** 源格式是 TOML / INI 时可一键格式化（parse → stringify 回源） */
async function formatSource(): Promise<void> {
  if (sourceFormat.value === 'json') return
  if (!source.value.trim()) {
    ElMessage.warning(t('pages.toml.emptyInput'))
    return
  }
  converting.value = true
  try {
    const object = await parseSource(source.value)
    source.value = await stringifyTo(object, sourceFormat.value)
  } catch (error) {
    ElMessage.error(t('pages.toml.convertFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    converting.value = false
  }
}

/** 复制某个输出 */
async function copyOutput(format: SourceFormat): Promise<void> {
  const text = outputs.value[format] ?? ''
  try {
    await navigator.clipboard.writeText(text)
    ElMessage.success(t('pages.toml.copied'))
  } catch (error) {
    ElMessage.error(t('pages.toml.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 输出面板的语言高亮 */
function langOf(format: SourceFormat): 'json' | null {
  return format === 'json' ? 'json' : null
}

/** 面板标题词条键 */
function outputTitle(format: SourceFormat): string {
  return format === 'toml' ? t('pages.toml.tomlOutput') : format === 'json' ? t('pages.toml.jsonOutput') : t('pages.toml.iniOutput')
}
</script>

<template>
  <div class="toml-page">
    <div class="columns-wrap">
      <!-- 左：源 -->
      <div class="col">
        <el-card shadow="never" class="panel source-panel">
          <template #header>
            <div class="panel-header">
              <span class="panel-title">{{ t('pages.toml.source') }}</span>
              <span class="panel-actions">
                <el-button
                  v-if="sourceFormat !== 'json'"
                  size="small"
                  text
                  :icon="Switch"
                  @click="formatSource"
                >
                  {{ sourceFormat === 'toml' ? t('pages.toml.formatToml') : t('pages.toml.formatIni') }}
                </el-button>
              </span>
            </div>
          </template>
          <div class="fmt-row">
            <span class="lb">{{ t('pages.toml.sourceFormat') }}</span>
            <el-radio-group v-model="sourceFormat">
              <el-radio-button v-for="format in FORMATS" :key="format" :value="format">{{ fmtName(format) }}</el-radio-button>
            </el-radio-group>
          </div>
          <div class="code-wrap">
            <CodeEditor
              v-model="source"
              :language="sourceFormat === 'json' ? 'json' : null"
              :placeholder="t('pages.toml.sourcePlaceholder')"
            />
          </div>
          <div class="convert-bar">
            <el-button type="primary" size="small" :loading="converting" :icon="Switch" @click="convert">
              {{ converting ? t('pages.toml.converting') : t('pages.toml.convert') }}
            </el-button>
          </div>
        </el-card>
      </div>

      <!-- 右：两种目标输出 -->
      <div class="col">
        <el-card v-for="format in FORMATS" v-show="hasResult && format !== sourceFormat" :key="format" shadow="never" class="panel">
          <template #header>
            <div class="panel-header">
              <span class="panel-title">{{ outputTitle(format) }}</span>
              <span class="panel-actions">
                <el-button size="small" text :icon="CopyDocument" @click="copyOutput(format)">{{ t('pages.toml.copy') }}</el-button>
              </span>
            </div>
          </template>
          <div class="code-wrap code-wrap-sm">
            <CodeEditor :model-value="outputs[format] ?? ''" :language="langOf(format)" readonly />
          </div>
        </el-card>
        <el-card v-if="!hasResult" shadow="never" class="panel">
          <div class="empty">{{ t('pages.toml.noResult') }}</div>
        </el-card>
      </div>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.toml.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.toml.noteComments') }}</li>
        <li>{{ t('pages.toml.noteIniTypes') }}</li>
        <li>{{ t('pages.toml.noteTomlLimits') }}</li>
        <li>{{ t('pages.toml.noteNoUpload') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
// 页面本身不滚动：滚动交给 CodeEditor（格式行、按钮行始终可见）
.toml-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.columns-wrap {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 12px;
  align-items: stretch;
  flex: 1;
  min-height: 0;
}

.col {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
  min-height: 0;
}

.panel {
  min-width: 0;
  min-height: 0;
  flex: 1;
  display: flex;
  flex-direction: column;

  :deep(.el-card__header) {
    flex-shrink: 0;
  }

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-actions {
  display: flex;
  gap: 4px;
}

.panel-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.fmt-row {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 10px;
  flex-shrink: 0;
}

.lb {
  flex: 0 0 88px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

// 编辑区撑满剩余高度，内部滚动（不再用固定 380 / 240px 撑高整页）
.code-wrap {
  flex: 1;
  min-height: 120px;
  min-width: 0;
  display: flex;
}

.code-wrap-sm {
  flex: 1;
  min-height: 100px;
  min-width: 0;
  display: flex;
}

.convert-bar {
  flex-shrink: 0;
  display: flex;
  justify-content: flex-end;
}

.empty {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 160px;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
