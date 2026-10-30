<script setup lang="ts">
/**
 * AI 提示词模板库（#47）。
 *
 * 数据落 `AiPrompt_Info`（走 data 域通用 CRUD，与书签同一条路）。
 * 正文里的占位符统一用 `{{name}}` 形式，复制时可逐个填值再生成最终文本。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { formatHostError } from '@/api/bridge'
import { copyText as copyToClipboard, dataStore } from '@/api/web'
import type { AiPromptDto } from '@/types/host'
import { CopyDocument, Delete, DocumentChecked, EditPen, MagicStick } from '@element-plus/icons-vue'
import RowActionMenu from '@/components/RowActionMenu.vue'

defineOptions({ name: 'ai-prompt-library' })

const { t } = useI18n()

const TABLE = 'AiPrompt_Info'

const loading = ref(false)
const rows = ref<AiPromptDto[]>([])
const keyword = ref('')
const activeCategory = ref('')

/** 编辑对话框 */
const editorVisible = ref(false)
const saving = ref(false)
const editingId = ref(0)
const form = ref({ name: '', category: '', content: '', description: '', tags: '' })

/** 占位符填写对话框 */
const fillVisible = ref(false)
const filling = ref<AiPromptDto | null>(null)
const fillValues = ref<Record<string, string>>({})

/** 分类列表 */
const categories = computed(() => {
  const set = new Set<string>()
  for (const row of rows.value) {
    if (row.category) {
      set.add(row.category)
    }
  }

  return [...set].sort()
})

/** 过滤后的列表 */
const filtered = computed(() => {
  const text = keyword.value.trim().toLowerCase()
  return rows.value.filter((row) => {
    if (activeCategory.value && row.category !== activeCategory.value) {
      return false
    }

    if (!text) {
      return true
    }

    return [row.name, row.category, row.description, row.tags, row.content].some((value) =>
      value.toLowerCase().includes(text),
    )
  })
})

/** 当前编辑内容的占位符 */
const formPlaceholders = computed(() => extractPlaceholders(form.value.content))

/** 提取 `{{name}}` 占位符（去重保序） */
function extractPlaceholders(content: string): string[] {
  const result: string[] = []
  const pattern = /\{\{\s*([A-Za-z0-9_\u4e00-\u9fa5]+)\s*\}\}/g
  let match: RegExpExecArray | null = pattern.exec(content)
  while (match) {
    const name = match[1]
    if (!result.includes(name)) {
      result.push(name)
    }

    match = pattern.exec(content)
  }

  return result
}

/** 加载 */
async function load(): Promise<void> {
  loading.value = true
  try {
    rows.value = await dataStore.list<AiPromptDto>(TABLE)
  } catch (error) {
    ElMessage.error(t('pages.aiPromptLibrary.loadFailed', { msg: formatHostError(error) }))
  } finally {
    loading.value = false
  }
}

/** 新增 */
function openCreate(): void {
  editingId.value = 0
  form.value = { name: '', category: activeCategory.value, content: '', description: '', tags: '' }
  editorVisible.value = true
}

/** 编辑 */
function openEdit(row: AiPromptDto): void {
  editingId.value = row.id
  form.value = {
    name: row.name,
    category: row.category,
    content: row.content,
    description: row.description,
    tags: row.tags,
  }
  editorVisible.value = true
}

/** 保存（同名视为同一条，前端先拦截提示） */
async function save(): Promise<void> {
  const name = form.value.name.trim()
  if (!name) {
    ElMessage.warning(t('pages.aiPromptLibrary.nameRequired'))
    return
  }

  if (!form.value.content.trim()) {
    ElMessage.warning(t('pages.aiPromptLibrary.contentRequired'))
    return
  }

  const duplicated = rows.value.find(
    (row) => row.id !== editingId.value && row.name.toLowerCase() === name.toLowerCase(),
  )
  if (duplicated) {
    ElMessage.warning(t('pages.aiPromptLibrary.nameDuplicated', { name }))
    return
  }

  saving.value = true
  try {
    const payload = {
      name,
      category: form.value.category.trim(),
      content: form.value.content,
      description: form.value.description.trim(),
      tags: form.value.tags.trim(),
    }

    if (editingId.value) {
      await dataStore.update(TABLE, { id: editingId.value, ...payload })
    } else {
      await dataStore.insert(TABLE, { ...payload, useCount: 0, lastUsedTime: null })
    }

    editorVisible.value = false
    ElMessage.success(t('pages.aiPromptLibrary.saved'))
    await load()
  } catch (error) {
    ElMessage.error(t('pages.aiPromptLibrary.saveFailed', { msg: formatHostError(error) }))
  } finally {
    saving.value = false
  }
}

/** 删除 */
async function remove(row: AiPromptDto): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t('pages.aiPromptLibrary.deleteConfirm', { name: row.name }),
      t('pages.aiPromptLibrary.deleteTitle'),
      {
        type: 'warning',
        confirmButtonText: t('pages.aiPromptLibrary.delete'),
        cancelButtonText: t('pages.aiPromptLibrary.cancel'),
      },
    )
  } catch {
    return
  }

  try {
    await dataStore.remove(TABLE, row.id)
    ElMessage.success(t('pages.aiPromptLibrary.deleted'))
    await load()
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 复制正文；有占位符时先弹填写框 */
function startCopy(row: AiPromptDto): void {
  const placeholders = extractPlaceholders(row.content)
  if (placeholders.length === 0) {
    void copyText(row, row.content)
    return
  }

  filling.value = row
  fillValues.value = Object.fromEntries(placeholders.map((name) => [name, '']))
  fillVisible.value = true
}

/** 操作列下拉分发（复制 / 编辑 / 删除）。 */
function onRowAction(command: string, row: AiPromptDto): void {
  if (command === 'copy') startCopy(row)
  else if (command === 'edit') openEdit(row)
  else if (command === 'delete') void remove(row)
}

/** 用填好的值替换占位符并复制 */
async function confirmFill(): Promise<void> {
  if (!filling.value) {
    return
  }

  let text = filling.value.content
  for (const [name, value] of Object.entries(fillValues.value)) {
    text = text.replaceAll(`{{${name}}}`, value)
    // 兼容带空格的 `{{ name }}`
    text = text.replace(new RegExp(`\\{\\{\\s*${name}\\s*\\}\\}`, 'g'), value)
  }

  const row = filling.value
  fillVisible.value = false
  filling.value = null
  await copyText(row, text)
}

/** 复制并累计使用次数 */
async function copyText(row: AiPromptDto, text: string): Promise<void> {
  try {
    await copyToClipboard(text)
    const nextCount = row.useCount + 1
    await dataStore.update(TABLE, {
      id: row.id,
      useCount: nextCount,
      lastUsedTime: new Date().toISOString(),
    })
    const target = rows.value.find((item) => item.id === row.id)
    if (target) {
      target.useCount = nextCount
      target.lastUsedTime = new Date().toISOString()
    }

    ElMessage.success(t('pages.aiPromptLibrary.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 格式化时间 */
function formatTime(value: string | null | undefined): string {
  if (!value) {
    return '—'
  }

  const date = new Date(value)
  if (Number.isNaN(date.getTime())) {
    return '—'
  }

  const pad = (item: number): string => String(item).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`
}

/** 标签串 → 数组 */
function tagList(tags: string): string[] {
  return tags
    .split(',')
    .map((item) => item.trim())
    .filter((item) => item.length > 0)
}

onMounted(() => {
  void load()
})
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        
        
        <div class="toolbar-actions">
          <el-input
            v-model="keyword"
            class="search"
            :placeholder="t('pages.aiPromptLibrary.searchPlaceholder')"
            clearable
          />
          <el-select
            v-model="activeCategory"
            class="category-filter"
            :placeholder="t('pages.aiPromptLibrary.allCategories')"
            clearable
          >
            <el-option v-for="category in categories" :key="category" :label="category" :value="category" />
          </el-select>
          <el-button size="small" type="primary" :icon="MagicStick" @click="openCreate">
            {{ t('pages.aiPromptLibrary.create') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="body-card" v-loading="loading">
      <el-table :data="filtered" size="small" stripe height="100%">
        <template #empty>
          <div class="empty">{{ keyword || activeCategory ? t('pages.aiPromptLibrary.noMatch') : t('pages.aiPromptLibrary.empty') }}</div>
        </template>
        <el-table-column prop="name" :label="t('pages.aiPromptLibrary.colName')" min-width="180" show-overflow-tooltip />
        <el-table-column :label="t('pages.aiPromptLibrary.colCategory')" width="120">
          <template #default="{ row }">
            <el-tag v-if="row.category" size="small" disable-transitions>{{ row.category }}</el-tag>
            <span v-else class="muted">—</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.aiPromptLibrary.colContent')" min-width="260" show-overflow-tooltip>
          <template #default="{ row }">
            <span class="preview">{{ row.content }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.aiPromptLibrary.colPlaceholders')" width="150">
          <template #default="{ row }">
            <span v-if="extractPlaceholders(row.content).length === 0" class="muted">—</span>
            <el-tag
              v-for="name in extractPlaceholders(row.content)"
              :key="name"
              size="small"
              type="warning"
              class="tag"
              disable-transitions
            >
              {{ name }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.aiPromptLibrary.colTags')" width="140">
          <template #default="{ row }">
            <span v-if="!row.tags" class="muted">—</span>
            <template v-else>
              <el-tag v-for="tag in tagList(row.tags)" :key="tag" size="small" type="info" class="tag" disable-transitions>
                {{ tag }}
              </el-tag>
            </template>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.aiPromptLibrary.colUseCount')" width="90" align="right">
          <template #default="{ row }">{{ row.useCount }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.aiPromptLibrary.colLastUsed')" width="140">
          <template #default="{ row }">
            <span class="mono">{{ formatTime(row.lastUsedTime) }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.aiPromptLibrary.colActions')" width="110" fixed="right">
          <template #default="{ row }">
            <RowActionMenu
              :items="[
                { command: 'copy', label: t('pages.aiPromptLibrary.copy'), icon: CopyDocument },
                { command: 'edit', label: t('pages.aiPromptLibrary.edit'), icon: EditPen },
                { command: 'delete', label: t('pages.aiPromptLibrary.delete'), icon: Delete, danger: true, divided: true },
              ]"
              @command="(c: string) => onRowAction(c, row)"
            />
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <!-- 编辑 -->
    <el-dialog
      v-model="editorVisible"
      :title="editingId ? t('pages.aiPromptLibrary.editTitle') : t('pages.aiPromptLibrary.createTitle')"
      width="640px"
      append-to-body
    >
      <el-form label-width="80px" label-position="right">
        <el-form-item :label="t('pages.aiPromptLibrary.fieldName')" required>
          <el-input v-model="form.name" size="small" maxlength="100" :placeholder="t('pages.aiPromptLibrary.namePlaceholder')" />
        </el-form-item>
        <div class="two-col">
          <el-form-item :label="t('pages.aiPromptLibrary.fieldCategory')">
            <el-select
              v-model="form.category"
              size="small"
              class="full"
              :placeholder="t('pages.aiPromptLibrary.categoryPlaceholder')"
              allow-create
              filterable
              clearable
            >
              <el-option v-for="category in categories" :key="category" :label="category" :value="category" />
            </el-select>
          </el-form-item>
          <el-form-item :label="t('pages.aiPromptLibrary.fieldTags')">
            <el-input v-model="form.tags" size="small" maxlength="200" :placeholder="t('pages.aiPromptLibrary.tagsPlaceholder')" />
          </el-form-item>
        </div>
        <el-form-item :label="t('pages.aiPromptLibrary.fieldContent')" required>
          <el-input
            v-model="form.content"
            type="textarea"
            :rows="10"
            class="mono-input"
            :placeholder="t('pages.aiPromptLibrary.contentPlaceholder')"
          />
        </el-form-item>
        <div v-if="formPlaceholders.length > 0" class="placeholder-hint">
          {{ t('pages.aiPromptLibrary.placeholderHint') }}
          <el-tag v-for="name in formPlaceholders" :key="name" size="small" type="warning" class="tag" disable-transitions>
            {{ name }}
          </el-tag>
        </div>
        <el-form-item :label="t('pages.aiPromptLibrary.fieldDescription')">
          <el-input
            v-model="form.description"
            size="small"
            maxlength="500"
            :placeholder="t('pages.aiPromptLibrary.descriptionPlaceholder')"
          />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button size="small" @click="editorVisible = false">{{ t('pages.aiPromptLibrary.cancel') }}</el-button>
        <el-button size="small" type="primary" :loading="saving" :icon="DocumentChecked" @click="save">
          {{ t('pages.aiPromptLibrary.save') }}
        </el-button>
      </template>
    </el-dialog>

    <!-- 占位符填写 -->
    <el-dialog v-model="fillVisible" :title="t('pages.aiPromptLibrary.fillTitle')" width="480px" append-to-body>
      <div class="fill-hint">{{ t('pages.aiPromptLibrary.fillHint') }}</div>
      <el-form label-width="120px" label-position="right">
        <el-form-item v-for="(_, name) in fillValues" :key="name" :label="String(name)">
          <el-input v-model="fillValues[name]" size="small" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button size="small" @click="fillVisible = false">{{ t('pages.aiPromptLibrary.cancel') }}</el-button>
        <el-button size="small" type="primary" :icon="CopyDocument" @click="confirmFill">
          {{ t('pages.aiPromptLibrary.fillAndCopy') }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.header-card {
  flex: none;

  :deep(.el-card__body) {
    padding: var(--yd-space-3) var(--el-card-padding, 16px);
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.toolbar-actions {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.search {
  width: 200px;
}

.category-filter {
  width: 140px;
}

.body-card {
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    height: 100%;
    min-height: 0;
    padding: var(--yd-space-2) var(--el-card-padding, 16px);
  }
}

.empty {
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
  padding: var(--yd-space-4) 0;
}

.muted {
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.preview {
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
}

.mono-input :deep(textarea) {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.tag {
  margin-right: 4px;
}

.two-col {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--yd-space-3);
}

.full {
  width: 100%;
}

.placeholder-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  margin: -6px 0 var(--yd-space-2) 80px;
}

.fill-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  margin-bottom: var(--yd-space-2);
}
</style>
