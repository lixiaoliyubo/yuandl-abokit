<script setup lang="ts">
/**
 * API 密钥保险箱（#48）。
 *
 * 明文只在两种时刻离开宿主：编辑回填（本页拿一次，关掉对话框即丢）与复制
 * （宿主直接写剪贴板，前端全程不知道内容）。列表永远只有掩码。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type { SecretVaultItemDto, SecretVaultSnapshotDto } from '@/types/host'
import { CopyDocument, Delete, DocumentChecked, EditPen, MagicStick, Position } from '@element-plus/icons-vue'
import RowActionMenu from '@/components/RowActionMenu.vue'

defineOptions({ name: 'utility-vault' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))
const loading = ref(false)
const snapshot = ref<SecretVaultSnapshotDto | null>(null)
const keyword = ref('')
const activeKind = ref('')

/** 编辑对话框 */
const editorVisible = ref(false)
const saving = ref(false)
const editingId = ref('')
const form = ref({ name: '', kind: '', value: '', note: '', tags: '' })

/** 查看明文对话框 */
const revealVisible = ref(false)
const revealedValue = ref('')
const revealedName = ref('')

/** 类型下拉候选（自由文本，允许自定义） */
const KIND_OPTIONS = ['AK/SK', 'Token', 'Password', 'Database', 'SSH', 'Certificate'] as const

/** 全部类型（用于筛选） */
const kinds = computed(() => {
  const set = new Set<string>()
  for (const item of snapshot.value?.items ?? []) {
    if (item.kind) {
      set.add(item.kind)
    }
  }

  return [...set].sort()
})

/** 过滤后的条目 */
const filtered = computed(() => {
  const text = keyword.value.trim().toLowerCase()
  return (snapshot.value?.items ?? []).filter((item) => {
    if (activeKind.value && item.kind !== activeKind.value) {
      return false
    }

    if (!text) {
      return true
    }

    return [item.name, item.kind, item.note, item.tags].some((value) =>
      value.toLowerCase().includes(text),
    )
  })
})

/** 刷新列表 */
async function refresh(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.vault.hostUnavailable'))
    return
  }

  loading.value = true
  try {
    snapshot.value = await hostApi.native.vaultList()
  } catch (error) {
    ElMessage.error(t('pages.vault.loadFailed', { msg: formatHostError(error) }))
  } finally {
    loading.value = false
  }
}

/** 打开新增对话框 */
function openCreate(): void {
  editingId.value = ''
  form.value = { name: '', kind: '', value: '', note: '', tags: '' }
  editorVisible.value = true
}

/** 打开编辑对话框（回填明文；取消后前端立即丢弃） */
async function openEdit(row: SecretVaultItemDto): Promise<void> {
  try {
    const value = await hostApi.native.vaultReveal(row.id)
    editingId.value = row.id
    form.value = {
      name: row.name,
      kind: row.kind,
      value,
      note: row.note,
      tags: row.tags,
    }
    editorVisible.value = true
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 保存 */
async function save(): Promise<void> {
  if (!form.value.name.trim()) {
    ElMessage.warning(t('pages.vault.nameRequired'))
    return
  }

  if (!form.value.value) {
    ElMessage.warning(t('pages.vault.valueRequired'))
    return
  }

  saving.value = true
  try {
    await hostApi.native.vaultSave({
      id: editingId.value || null,
      name: form.value.name.trim(),
      kind: form.value.kind.trim(),
      value: form.value.value,
      note: form.value.note.trim(),
      tags: form.value.tags.trim(),
    })
    editorVisible.value = false
    form.value = { name: '', kind: '', value: '', note: '', tags: '' }
    ElMessage.success(t('pages.vault.saved'))
    await refresh()
  } catch (error) {
    ElMessage.error(t('pages.vault.saveFailed', { msg: formatHostError(error) }))
  } finally {
    saving.value = false
  }
}

/** 复制到剪贴板（明文由宿主直接写入，不进前端） */
async function copySecret(row: SecretVaultItemDto): Promise<void> {
  try {
    await hostApi.native.vaultCopy(row.id)
    ElMessage.success(t('pages.vault.copied', { name: row.name }))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 查看明文 */
async function revealSecret(row: SecretVaultItemDto): Promise<void> {
  try {
    revealedValue.value = await hostApi.native.vaultReveal(row.id)
    revealedName.value = row.name
    revealVisible.value = true
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 关闭查看对话框时清空内存里的明文 */
function closeReveal(): void {
  revealVisible.value = false
  revealedValue.value = ''
  revealedName.value = ''
}

/** 操作列下拉分发（复制 / 查看明文 / 编辑 / 删除）。 */
function onRowAction(command: string, row: SecretVaultItemDto): void {
  if (command === 'copy') void copySecret(row)
  else if (command === 'reveal') void revealSecret(row)
  else if (command === 'edit') void openEdit(row)
  else if (command === 'delete') void remove(row)
}

/** 删除 */
async function remove(row: SecretVaultItemDto): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t('pages.vault.deleteConfirm', { name: row.name }),
      t('pages.vault.deleteTitle'),
      {
        type: 'warning',
        confirmButtonText: t('pages.vault.delete'),
        cancelButtonText: t('pages.vault.cancel'),
      },
    )
  } catch {
    return
  }

  try {
    await hostApi.native.vaultDelete([row.id])
    ElMessage.success(t('pages.vault.deleted'))
    await refresh()
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 格式化时间 */
function formatTime(iso: string | null | undefined): string {
  if (!iso) {
    return '—'
  }

  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) {
    return '—'
  }

  const pad = (value: number): string => String(value).padStart(2, '0')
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
  void refresh()
})
</script>

<template>
  <div v-loading="loading" class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        
        
        <div class="toolbar-actions">
          <el-input
            v-model="keyword"
            class="search-input"
            :placeholder="t('pages.vault.searchPlaceholder')"
            clearable
          />
          <el-select v-model="activeKind" class="kind-filter" :placeholder="t('pages.vault.allKinds')" clearable>
            <el-option v-for="kind in kinds" :key="kind" :label="kind" :value="kind" />
          </el-select>
          <el-button size="small" type="primary" :icon="MagicStick" @click="openCreate">{{ t('pages.vault.create') }}</el-button>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="body-card">
      <div class="storage-hint">
        <span class="hint">{{ t('pages.vault.storageHint') }}</span>
        <span class="mono path">{{ snapshot?.path || t('pages.vault.none') }}</span>
      </div>

      <el-table :data="filtered" size="small" stripe height="100%" class="table">
        <template #empty>
          <div class="empty">{{ keyword || activeKind ? t('pages.vault.noMatch') : t('pages.vault.empty') }}</div>
        </template>
        <el-table-column prop="name" :label="t('pages.vault.colName')" min-width="160" show-overflow-tooltip />
        <el-table-column :label="t('pages.vault.colKind')" width="110">
          <template #default="{ row }">
            <el-tag v-if="row.kind" size="small" type="info" disable-transitions>{{ row.kind }}</el-tag>
            <span v-else class="muted">—</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.vault.colValue')" width="150">
          <template #default="{ row }">
            <span class="mono">{{ row.masked }}</span>
            <span class="muted length">{{ row.length }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.vault.colTags')" min-width="150">
          <template #default="{ row }">
            <span v-if="!row.tags" class="muted">—</span>
            <template v-else>
              <el-tag v-for="tag in tagList(row.tags)" :key="tag" size="small" class="tag" disable-transitions>
                {{ tag }}
              </el-tag>
            </template>
          </template>
        </el-table-column>
        <el-table-column prop="note" :label="t('pages.vault.colNote')" min-width="160" show-overflow-tooltip />
        <el-table-column :label="t('pages.vault.colUpdated')" width="140">
          <template #default="{ row }">
            <span class="mono">{{ formatTime(row.updatedUtc) }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.vault.colActions')" width="110" fixed="right">
          <template #default="{ row }">
            <RowActionMenu
              :items="[
                { command: 'copy', label: t('pages.vault.copy'), icon: CopyDocument },
                { command: 'reveal', label: t('pages.vault.reveal'), icon: Position },
                { command: 'edit', label: t('pages.vault.edit'), icon: EditPen },
                { command: 'delete', label: t('pages.vault.delete'), icon: Delete, danger: true, divided: true },
              ]"
              @command="(c: string) => onRowAction(c, row)"
            />
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <!-- 新增 / 编辑 -->
    <el-dialog
      v-model="editorVisible"
      :title="editingId ? t('pages.vault.editTitle') : t('pages.vault.createTitle')"
      width="520px"
      append-to-body
      @closed="form = { name: '', kind: '', value: '', note: '', tags: '' }"
    >
      <el-form label-width="90px" label-position="right">
        <el-form-item :label="t('pages.vault.fieldName')" required>
          <el-input v-model="form.name" size="small" :placeholder="t('pages.vault.namePlaceholder')" maxlength="100" />
        </el-form-item>
        <el-form-item :label="t('pages.vault.fieldKind')">
          <el-select
            v-model="form.kind"
            size="small"
            class="full"
            :placeholder="t('pages.vault.kindPlaceholder')"
            allow-create
            filterable
            clearable
          >
            <el-option v-for="kind in KIND_OPTIONS" :key="kind" :label="kind" :value="kind" />
          </el-select>
        </el-form-item>
        <el-form-item :label="t('pages.vault.fieldValue')" required>
          <el-input
            v-model="form.value"
            type="textarea"
            :rows="3"
            class="mono-input"
            :placeholder="t('pages.vault.valuePlaceholder')"
          />
        </el-form-item>
        <el-form-item :label="t('pages.vault.fieldTags')">
          <el-input v-model="form.tags" size="small" :placeholder="t('pages.vault.tagsPlaceholder')" maxlength="200" />
        </el-form-item>
        <el-form-item :label="t('pages.vault.fieldNote')">
          <el-input v-model="form.note" size="small" :placeholder="t('pages.vault.notePlaceholder')" maxlength="500" />
        </el-form-item>
      </el-form>
      <div class="dialog-hint">{{ t('pages.vault.dialogHint') }}</div>
      <template #footer>
        <el-button size="small" @click="editorVisible = false">{{ t('pages.vault.cancel') }}</el-button>
        <el-button size="small" type="primary" :loading="saving" :icon="DocumentChecked" @click="save">{{ t('pages.vault.save') }}</el-button>
      </template>
    </el-dialog>

    <!-- 查看明文 -->
    <el-dialog v-model="revealVisible" :title="t('pages.vault.revealTitle', { name: revealedName })" width="480px" append-to-body @closed="closeReveal">
      <el-input v-model="revealedValue" type="textarea" :rows="3" readonly class="mono-input" />
      <div class="dialog-hint">{{ t('pages.vault.revealHint') }}</div>
      <template #footer>
        <el-button size="small" @click="closeReveal">{{ t('pages.vault.close') }}</el-button>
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

.search-input {
  width: 180px;
}

.kind-filter {
  width: 130px;
}

.body-card {
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    height: 100%;
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-2);
    min-height: 0;
  }
}

.storage-hint {
  display: flex;
  align-items: baseline;
  gap: var(--yd-space-2);
  flex: none;
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.path {
  color: var(--el-text-color-placeholder);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.table {
  flex: 1;
  min-height: 0;
}

.empty {
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
  padding: var(--yd-space-4) 0;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.mono-input :deep(textarea) {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.muted {
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
}

.length {
  margin-left: 6px;
}

.tag {
  margin-right: 4px;
}

.full {
  width: 100%;
}

.dialog-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.6;
}
</style>
