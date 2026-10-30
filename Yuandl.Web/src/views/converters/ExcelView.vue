<script setup lang="ts">
/**
 * Excel ↔ JSON / CSV —— 纯前端：xlsx（SheetJS）按需动态 import，不进首屏 chunk。
 *
 * 🔴 二进制链路：pickOpen 拿路径 → readBase64 → Uint8Array → XLSX.read({type:'array'})；
 *    导出 xlsx 走 XLSX.write({type:'base64'}) → writeBase64，文本（JSON/CSV）走 writeText。
 * 🔴 表头行 / 类型推断只作用于 JSON 输出；CSV 用 sheet_to_csv 原样导出。
 * 🔴 模态文件对话框可能超过默认 10s 超时，pick 调用沿用其余页面的写法
 *    （超时由桥接层统一兜底），不在页面里重复造超时。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { pickOpen, pickSave, readBase64, supportsFileSystemAccess, writeBase64, writeText } from '@/api/web'
import type * as XlsxNamespace from 'xlsx'
import { CopyDocument, Download, FolderOpened } from '@element-plus/icons-vue'

defineOptions({ name: 'converters-excel' })

const { t } = useI18n()

/** 文件 IO 是否可用：宿主、File System Access（WebView2 / Chromium）任一即可 */
const fileBridgeAvailable = computed(() => supportsFileSystemAccess())

/* ---- 已加载的工作簿 ---- */
const fileName = ref('')
const workbook = ref<XlsxNamespace.WorkBook | null>(null)
const sheetNames = ref<string[]>([])
const activeSheet = ref('')
const loadedSheets = ref(0)

/* ---- 选项 ---- */
const headerRow = ref(1)
const typeInference = ref(true)
const outputFormat = ref<'json' | 'csv'>('json')

/* ---- 输出 ---- */
const converting = ref(false)
const output = ref('')
const hasResult = ref(false)
const emptySheet = ref(false)

/** 加载 xlsx 模块（首次打开文件时才拉 chunk） */
async function loadXlsx(): Promise<typeof XlsxNamespace> {
  return import('xlsx')
}

/** base64 → Uint8Array（不含 data: 前缀） */
function base64ToBytes(base64: string): Uint8Array {
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let index = 0; index < binary.length; index += 1) {
    bytes[index] = binary.charCodeAt(index)
  }
  return bytes
}

/** 打开 Excel / CSV 文件 */
async function openFile(): Promise<void> {
  try {
    const picked = await pickOpen({
      title: t('pages.excel.pickTitle'),
      filter: [
        t('pages.excel.filterExcelDesc'),
        t('pages.excel.filterExcelPattern'),
        t('pages.excel.filterAllDesc'),
        t('pages.excel.filterAllPattern'),
      ].join('|'),
    })
    if (picked.canceled || picked.items.length === 0) return
    const item = picked.items[0]!
    const content = await readBase64(item)

    const XLSX = await loadXlsx()
    const wb = XLSX.read(base64ToBytes(content.base64), { type: 'array' })
    if (wb.SheetNames.length === 0) {
      throw new Error(t('pages.excel.emptySheet'))
    }

    workbook.value = wb
    fileName.value = item.name
    sheetNames.value = [...wb.SheetNames]
    activeSheet.value = wb.SheetNames[0]!
    loadedSheets.value = wb.SheetNames.length
    ElMessage.success(t('pages.excel.fileLoaded', { name: fileName.value, sheets: loadedSheets.value }))
    await convert()
  } catch (error) {
    ElMessage.error(t('pages.excel.openFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 当前工作表 → 行数组（header:1；raw 按类型推断开关） */
function sheetRows(XLSX: typeof XlsxNamespace): unknown[][] {
  const sheet = workbook.value?.Sheets[activeSheet.value]
  if (!sheet) return []
  return XLSX.utils.sheet_to_json<unknown[]>(sheet, {
    header: 1,
    defval: '',
    raw: typeInference.value,
  })
}

/** 行数组 → 对象数组（表头行取第 headerRow 行；0 表示自动列名） */
function rowsToObjects(rows: unknown[][]): Array<Record<string, unknown>> {
  const width = rows.reduce((max, row) => Math.max(max, row.length), 0)
  if (width === 0) return []
  const headerIndex = Math.max(0, headerRow.value - 1)
  const names: string[] = []
  for (let column = 0; column < width; column += 1) {
    const fromSheet = headerRow.value > 0 ? rows[headerIndex]?.[column] : undefined
    const name = fromSheet === undefined || String(fromSheet).trim() === '' ? `col${column + 1}` : String(fromSheet)
    names.push(name)
  }
  const dataRows = rows.slice(headerRow.value > 0 ? headerRow.value + 1 : 0)
  return dataRows
    .filter((row) => row.some((cell) => cell !== '' && cell !== null && cell !== undefined))
    .map((row) => {
      const item: Record<string, unknown> = {}
      names.forEach((name, column) => {
        item[name] = row[column] ?? ''
      })
      return item
    })
}

/** 执行转换（当前工作表 → JSON 或 CSV 文本） */
async function convert(): Promise<void> {
  if (!workbook.value) return
  converting.value = true
  try {
    const XLSX = await loadXlsx()
    if (outputFormat.value === 'csv') {
      const sheet = workbook.value.Sheets[activeSheet.value]
      output.value = XLSX.utils.sheet_to_csv(sheet)
      emptySheet.value = output.value.trim() === ''
    } else {
      const rows = sheetRows(XLSX)
      const objects = rowsToObjects(rows)
      emptySheet.value = objects.length === 0
      output.value = emptySheet.value ? '' : JSON.stringify(objects, null, 2)
    }
    hasResult.value = true
  } catch (error) {
    ElMessage.error(t('pages.excel.convertFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    converting.value = false
  }
}

/** 复制结果 */
async function copyOutput(): Promise<void> {
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success(t('pages.excel.copied'))
  } catch (error) {
    ElMessage.error(t('pages.excel.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 导出当前转换结果为文本文件 */
async function exportText(kind: 'json' | 'csv'): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.excel.exportUnavailable'))
    return
  }
  try {
    const target = await pickSave({
      title: t('pages.excel.exportPickTitle', { fmt: kind.toUpperCase() }),
      filter: [`${kind.toUpperCase()}|*.${kind}`].join('|'),
      fileName: `${activeSheet.value || 'sheet'}.${kind}`,
    })
    if (target.canceled || !target.item) return
    const written = await writeText(target.item, output.value)
    ElMessage.success(t('pages.excel.exportSaved', { path: written.path }))
  } catch (error) {
    ElMessage.error(t('pages.excel.exportFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 另存当前工作表为 xlsx（按 base64 写二进制） */
async function exportXlsx(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.excel.exportUnavailable'))
    return
  }
  try {
    const XLSX = await loadXlsx()
    const sheet = workbook.value?.Sheets[activeSheet.value]
    if (!sheet) return
    const base64 = XLSX.write(workbook.value!, { bookType: 'xlsx', type: 'base64' })
    const target = await pickSave({
      title: t('pages.excel.exportPickTitle', { fmt: 'xlsx' }),
      filter: ['XLSX|*.xlsx'].join('|'),
      fileName: `${activeSheet.value || 'sheet'}.xlsx`,
    })
    if (target.canceled || !target.item) return
    const written = await writeBase64(target.item, base64)
    ElMessage.success(t('pages.excel.exportSaved', { path: written.path }))
  } catch (error) {
    ElMessage.error(t('pages.excel.exportFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 切工作表 / 改选项后自动重转 */
function onSheetChange(): void {
  if (workbook.value) {
    void convert()
  }
}
</script>

<template>
  <div class="excel-page">
    <div class="columns-wrap">
      <!-- 左：加载 + 选项 -->
      <div class="col">
        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.excel.open') }}</span>
          </template>
          <div class="open-bar">
            <el-button type="primary" size="small" :icon="FolderOpened" @click="openFile">{{ t('pages.excel.open') }}</el-button>
          </div>
          <div v-if="workbook" class="rows">
            <div class="row">
              <span class="lb">{{ t('pages.excel.sheet') }}</span>
              <el-select v-model="activeSheet" size="small" class="sel" @change="onSheetChange">
                <el-option v-for="name in sheetNames" :key="name" :label="name" :value="name" />
              </el-select>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.excel.options') }}</span>
          </template>
          <div class="rows">
            <div class="row">
              <span class="lb">{{ t('pages.excel.outputFormat') }}</span>
              <el-radio-group v-model="outputFormat" size="small" @change="onSheetChange">
                <el-radio-button value="json">JSON</el-radio-button>
                <el-radio-button value="csv">CSV</el-radio-button>
              </el-radio-group>
            </div>
            <template v-if="outputFormat === 'json'">
              <div class="row">
                <span class="lb">{{ t('pages.excel.headerRow') }}</span>
                <el-input-number
                  v-model="headerRow"
                  :min="0"
                  :max="20"
                  :step="1"
                  step-strictly
                  size="small"
                  controls-position="right"
                  class="num"
                  @change="onSheetChange"
                />
              </div>
              <div class="row row-top">
                <el-checkbox v-model="typeInference" size="small" @change="onSheetChange">
                  {{ t('pages.excel.typeInference') }}
                </el-checkbox>
              </div>
            </template>
          </div>
        </el-card>
      </div>

      <!-- 右：输出 -->
      <div class="col">
        <el-card shadow="never" class="panel output-panel">
          <template #header>
            <div class="panel-header">
              <span class="panel-title">{{ t('pages.excel.output') }}</span>
              <span v-if="hasResult" class="panel-actions">
                <el-button size="small" text :icon="CopyDocument" @click="copyOutput">{{ t('pages.excel.copy') }}</el-button>
                <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="Download" @click="exportText('json')">
                  {{ t('pages.excel.exportJson') }}
                </el-button>
                <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="Download" @click="exportText('csv')">
                  {{ t('pages.excel.exportCsv') }}
                </el-button>
                <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="Download" @click="exportXlsx">
                  {{ t('pages.excel.exportXlsx') }}
                </el-button>
              </span>
            </div>
          </template>
          <div v-if="hasResult && !emptySheet" class="code-wrap">
            <CodeEditor :model-value="output" :language="outputFormat === 'json' ? 'json' : null" readonly />
          </div>
          <div v-else-if="hasResult && emptySheet" class="empty">{{ t('pages.excel.emptySheet') }}</div>
          <div v-else class="empty">{{ t('pages.excel.noResult') }}</div>
        </el-card>
      </div>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.excel.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.excel.noteSheets') }}</li>
        <li>{{ t('pages.excel.noteHeader') }}</li>
        <li>{{ t('pages.excel.noteTypes') }}</li>
        <li>{{ t('pages.excel.noteDynamic') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.excel-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.columns-wrap {
  display: grid;
  grid-template-columns: minmax(320px, 400px) minmax(0, 1fr);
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

.panel-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.open-bar {
  display: flex;
  justify-content: flex-end;
}

.rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
  margin-top: 12px;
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

.lb {
  flex: 0 0 88px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.sel {
  flex: 1;
  min-width: 0;
}

.num {
  width: 130px;
}

.output-panel {
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding-top: 0;
  }
}

.code-wrap {
  height: 460px;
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
