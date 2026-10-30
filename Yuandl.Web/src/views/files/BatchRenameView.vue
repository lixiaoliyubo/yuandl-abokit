<script setup lang="ts">
/**
 * 文件批量重命名 —— 规则链 → 干跑预览 → 两阶段执行 → 撤销上一次（§2.1）。
 *
 * 🔴 宿主错误码 → 文案在本页映射（invalidChars / reservedName / pathTooLong /
 *    duplicateTarget / targetExists / regex），宿主只回稳定标识。
 * 🔴 存在 error 条目时执行按钮禁用 —— 冲突检测在预览与执行两侧都有，
 *    但 UI 侧先拦住比让宿主抛错体验好。
 * 🔴 撤销走「最近一次执行」返回的 undoFile；页面不记忆历史清单，
 *    历史清单文件在 %LOCALAPPDATA%\Yuandl\rename-undo 可人工处理。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { BatchRenameEntry, BatchRenameOptions } from '@/types/host'
import { FolderOpened, View } from '@element-plus/icons-vue'

defineOptions({ name: 'management-batch-rename' })

const { t } = useI18n()

const nativeAvailable = isDomainAvailable('native')

/* ---- 目标 ---- */
const folder = ref('')
const includeSubfolders = ref(false)
const searchPattern = ref('')

/* ---- 规则链 ---- */
const find = ref('')
const useRegex = ref(false)
const replace = ref('')
const numberEnable = ref(false)
const numberStart = ref(1)
const numberStep = ref(1)
const numberDigits = ref(3)
const dateEnable = ref(false)
const datePattern = ref('yyyyMMdd')
const exifEnable = ref(false)
const caseMode = ref<'none' | 'upper' | 'lower'>('none')
const sanitizeIllegal = ref(true)

/* ---- 结果 ---- */
const busy = ref(false)
const entries = ref<BatchRenameEntry[]>([])
const hasResult = ref(false)
const changed = ref(0)
const total = ref(0)
const undoFile = ref('')

/** 是否存在错误条目（存在则禁用执行） */
const hasErrors = computed(() => entries.value.some((entry) => entry.status === 'error'))

/** 错误码 → 文案 */
function errorText(code: string): string {
  const map: Record<string, string> = {
    invalidChars: 'errInvalidChars',
    reservedName: 'errReservedName',
    pathTooLong: 'errPathTooLong',
    duplicateTarget: 'errDuplicateTarget',
    targetExists: 'errTargetExists',
    regex: 'errRegex',
  }
  const key = map[code]
  return key ? t(`pages.batchRename.${key}`) : code
}

/** 组装选项（两次调用保证预览/执行一致） */
function buildOptions(): BatchRenameOptions {
  return {
    folder: folder.value,
    includeSubfolders: includeSubfolders.value,
    searchPattern: searchPattern.value.trim(),
    find: find.value,
    useRegex: useRegex.value,
    replace: replace.value,
    numberEnable: numberEnable.value,
    numberStart: numberStart.value,
    numberStep: numberStep.value,
    numberDigits: numberDigits.value,
    dateEnable: dateEnable.value,
    datePattern: datePattern.value,
    exifEnable: exifEnable.value,
    caseMode: caseMode.value,
    sanitizeIllegal: sanitizeIllegal.value,
  }
}

/** 选择目标文件夹 */
async function pickFolder(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.batchRename.pickFolder') })
    if (picked.canceled || !picked.path) return
    folder.value = picked.path
  } catch (error) {
    ElMessage.error(t('pages.batchRename.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 干跑预览 */
async function runPreview(): Promise<void> {
  if (!folder.value) {
    ElMessage.warning(t('pages.batchRename.pickFolder'))
    return
  }
  busy.value = true
  try {
    const outcome = await hostApi.native.batchRenamePreview(buildOptions())
    entries.value = outcome.entries
    changed.value = outcome.changed
    total.value = outcome.total
    hasResult.value = true
    undoFile.value = ''
  } catch (error) {
    ElMessage.error(t('pages.batchRename.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    busy.value = false
  }
}

/** 执行改名 */
async function runExecute(): Promise<void> {
  if (hasErrors.value) return
  busy.value = true
  try {
    const outcome = await hostApi.native.batchRenameExecute(buildOptions())
    entries.value = outcome.entries
    changed.value = outcome.changed
    total.value = outcome.total
    undoFile.value = outcome.undoFile
    ElMessage.success(t('pages.batchRename.executed', { changed: outcome.changed }))
  } catch (error) {
    ElMessage.error(t('pages.batchRename.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    busy.value = false
  }
}

/** 撤销上一次执行 */
async function runUndo(): Promise<void> {
  if (!undoFile.value) return
  busy.value = true
  try {
    const result = await hostApi.native.batchRenameUndo(undoFile.value)
    ElMessage.success(t('pages.batchRename.undoDone', { restored: result.restored }))
    if (result.errors.length > 0) {
      ElMessage.warning(t('pages.batchRename.undoFailed', { errors: result.errors.join('; ') }))
    }
    undoFile.value = ''
    await runPreview()
  } catch (error) {
    ElMessage.error(t('pages.batchRename.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="rename-page">
    <div class="columns-wrap">
      <!-- 左：目标 + 规则链 -->
      <div class="col">
        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.batchRename.folder') }}</span>
          </template>
          <div class="rows">
            <div class="row">
              <span class="lb">{{ t('pages.batchRename.folder') }}</span>
              <el-input v-model="folder" size="small" readonly :placeholder="t('pages.batchRename.pickFolder')" class="grow" />
              <el-button size="small" :icon="FolderOpened" @click="pickFolder">{{ t('pages.batchRename.pickFolder') }}</el-button>
            </div>
            <div class="row">
              <el-checkbox v-model="includeSubfolders" size="small">{{ t('pages.batchRename.includeSubfolders') }}</el-checkbox>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.batchRename.searchPattern') }}</span>
              <el-input v-model="searchPattern" size="small" :placeholder="t('pages.batchRename.searchPatternHint')" class="grow" />
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.batchRename.rules') }}</span>
          </template>
          <div class="rows">
            <div class="row row-top">
              <span class="lb">{{ t('pages.batchRename.ruleFind') }}</span>
              <div class="grow grid2">
                <el-input v-model="find" size="small" :placeholder="t('pages.batchRename.find')" />
                <el-input v-model="replace" size="small" :placeholder="t('pages.batchRename.replace')" />
              </div>
            </div>
            <div class="row">
              <el-checkbox v-model="useRegex" size="small">{{ t('pages.batchRename.useRegex') }}</el-checkbox>
            </div>

            <el-divider class="divider" />

            <div class="row">
              <span class="lb">{{ t('pages.batchRename.ruleNumber') }}</span>
              <el-checkbox v-model="numberEnable" size="small">{{ t('pages.batchRename.numberEnable') }}</el-checkbox>
            </div>
            <template v-if="numberEnable">
              <div class="row row-indent">
                <span class="lb lb-sm">{{ t('pages.batchRename.numberStart') }}</span>
                <el-input-number v-model="numberStart" :min="0" size="small" controls-position="right" class="num" />
                <span class="lb lb-sm">{{ t('pages.batchRename.numberStep') }}</span>
                <el-input-number v-model="numberStep" :min="1" size="small" controls-position="right" class="num" />
                <span class="lb lb-sm">{{ t('pages.batchRename.numberDigits') }}</span>
                <el-input-number v-model="numberDigits" :min="3" :max="8" size="small" controls-position="right" class="num" />
              </div>
              <div class="row row-indent">
                <span class="hint">{{ t('pages.batchRename.numberHint') }}</span>
              </div>
            </template>

            <el-divider class="divider" />

            <div class="row">
              <span class="lb">{{ t('pages.batchRename.ruleDate') }}</span>
              <el-checkbox v-model="dateEnable" size="small">{{ t('pages.batchRename.dateEnable') }}</el-checkbox>
            </div>
            <template v-if="dateEnable">
              <div class="row row-indent">
                <el-input v-model="datePattern" size="small" class="grow" />
              </div>
              <div class="row row-indent">
                <span class="hint">{{ t('pages.batchRename.dateHint') }}</span>
              </div>
              <div class="row row-indent">
                <el-checkbox v-model="exifEnable" size="small">{{ t('pages.batchRename.exifEnable') }}</el-checkbox>
              </div>
            </template>

            <el-divider class="divider" />

            <div class="row">
              <span class="lb">{{ t('pages.batchRename.ruleCase') }}</span>
              <el-radio-group v-model="caseMode" size="small">
                <el-radio-button value="none">{{ t('pages.batchRename.caseNone') }}</el-radio-button>
                <el-radio-button value="upper">{{ t('pages.batchRename.caseUpper') }}</el-radio-button>
                <el-radio-button value="lower">{{ t('pages.batchRename.caseLower') }}</el-radio-button>
              </el-radio-group>
            </div>
            <div class="row">
              <el-checkbox v-model="sanitizeIllegal" size="small">{{ t('pages.batchRename.sanitizeIllegal') }}</el-checkbox>
            </div>
          </div>

          <div class="action-bar">
            <el-button size="small" :loading="busy" :disabled="!nativeAvailable" :icon="View" @click="runPreview">
              {{ busy ? t('pages.batchRename.previewing') : t('pages.batchRename.preview') }}
            </el-button>
            <el-button size="small" :loading="busy" :disabled="!hasResult || hasErrors" @click="runExecute">
              {{ busy ? t('pages.batchRename.executing') : t('pages.batchRename.execute') }}
            </el-button>
            <el-button size="small" :loading="busy" :disabled="!undoFile" @click="runUndo">
              {{ busy ? t('pages.batchRename.undoing') : t('pages.batchRename.undo') }}
            </el-button>
          </div>
        </el-card>
      </div>

      <!-- 右：预览结果 -->
      <div class="col">
        <el-card shadow="never" class="panel result-panel">
          <template #header>
            <div class="panel-header">
              <span class="panel-title">{{ t('pages.batchRename.resultTitle') }}</span>
              <span v-if="hasResult" class="summary">
                {{ t('pages.batchRename.summary', { total, changed }) }}
              </span>
            </div>
          </template>
          <el-alert v-if="hasResult && hasErrors" type="warning" :closable="false" show-icon :title="t('pages.batchRename.blocked')" class="block-alert" />
          <el-table
            v-if="hasResult"
            :data="entries"
            size="small"
            height="100%"
            class="entry-table"
          >
            <el-table-column prop="original" :label="t('pages.batchRename.colOriginal')" min-width="200" show-overflow-tooltip />
            <el-table-column prop="newName" :label="t('pages.batchRename.colNewName')" min-width="200" show-overflow-tooltip />
            <el-table-column :label="t('pages.batchRename.colStatus')" width="200">
              <template #default="{ row }">
                <el-tag v-if="row.status === 'ok'" type="success" size="small">{{ t('pages.batchRename.statusOk') }}</el-tag>
                <el-tag v-else-if="row.status === 'unchanged'" type="info" size="small">{{ t('pages.batchRename.statusUnchanged') }}</el-tag>
                <el-tooltip v-else :content="errorText(row.error)" placement="top">
                  <el-tag type="danger" size="small">{{ t('pages.batchRename.statusError') }}</el-tag>
                </el-tooltip>
              </template>
            </el-table-column>
            <template #empty>
              <div class="empty">{{ t('pages.batchRename.noFiles') }}</div>
            </template>
          </el-table>
          <div v-else class="empty empty-page">{{ t('pages.batchRename.noFiles') }}</div>
        </el-card>
      </div>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.batchRename.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.batchRename.noteTwoPhase') }}</li>
        <li>{{ t('pages.batchRename.noteUndo') }}</li>
        <li>{{ t('pages.batchRename.noteDryRun') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.rename-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.columns-wrap {
  display: grid;
  grid-template-columns: minmax(380px, 480px) minmax(0, 1fr);
  gap: 12px;
  align-items: start;
}

.col {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}

.panel {
  min-width: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.summary {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  font-variant-numeric: tabular-nums;
}

.rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  min-height: 30px;
}

.row-top {
  align-items: flex-start;
}

.row-indent {
  padding-left: 100px;
}

.lb {
  flex: 0 0 88px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.lb-sm {
  flex: 0 0 auto;
}

.grow {
  flex: 1;
  min-width: 0;
}

.grid2 {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.num {
  width: 100px;
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.divider {
  margin: 4px 0;
}

.action-bar {
  margin-top: 12px;
  display: flex;
  justify-content: flex-end;
  gap: 4px;
}

.result-panel {
  display: flex;
  flex-direction: column;
  min-height: 420px;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding-top: 0;
  }
}

.block-alert {
  flex-shrink: 0;
}

.entry-table {
  flex: 1;
  min-height: 0;
}

.empty {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 200px;
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

.empty-page {
  min-height: 380px;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
