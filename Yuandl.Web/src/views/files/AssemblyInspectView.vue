<!--
  工具：程序集查看器（菜单：系统管理）
  路由：/management/assembly-inspect
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、hostApi.native、@/api/bridge、@/api/drop、@/api/web
-->

<script setup lang="ts">
/**
 * .NET 程序集查看器 —— 只读解析 dll / exe 的 PE + CLR 元数据。
 * 回答四个问题：**面向哪个框架**（TargetFrameworkAttribute）、**引了谁**（AssemblyRef）、
 * **有哪些公开类型**（TypeDef 树）、**带了什么程序集级特性**。
 *
 * 🔴 宿主侧用 MetadataReader 只读解析，不加载、不执行目标代码 —— 依赖缺失也不影响查看。
 * 🔴 页面不渲染页面级标题（菜单 / 页签已有），工具行直接从路径输入开始。
 */
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import { hasDropFiles, resolveDroppedFilePaths } from '@/api/drop'
import { copyText } from '@/api/web'
import type { AsmInspectResultDto, AsmTypeDto } from '@/types/host'
import { Document, FolderOpened, Search } from '@element-plus/icons-vue'

defineOptions({ name: 'files-assembly-inspect' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))
const path = ref('')
const includeInternal = ref(false)
const loading = ref(false)
const data = ref<AsmInspectResultDto | null>(null)

/** 类型搜索词（同时匹配命名空间与类型名） */
const typeFilter = ref('')

/** 当前展开的命名空间分组（collapse 的 v-model） */
const expandedNamespaces = ref<string[]>([])

/** 概要区的键值行（宿主原始事实 + 词条文案在模板里拼） */
const summaryRows = computed(() => {
  if (!data.value) return []
  const d = data.value
  return [
    { label: t('pages.asmInspect.fieldFile'), value: d.fileName, mono: true, copyable: true },
    { label: t('pages.asmInspect.fieldMachine'), value: d.machine, mono: true },
    { label: t('pages.asmInspect.fieldManaged'), value: d.isManaged ? t('pages.asmInspect.managedYes') : t('pages.asmInspect.managedNo'), warn: !d.isManaged },
    { label: t('pages.asmInspect.fieldKind'), value: d.isLibrary ? t('pages.asmInspect.kindDll') : t('pages.asmInspect.kindExe') },
    { label: t('pages.asmInspect.fieldAsm'), value: d.assemblyName, mono: true, copyable: d.assemblyName.length > 0 },
    { label: t('pages.asmInspect.fieldAsmVersion'), value: d.assemblyVersion, mono: true },
    { label: t('pages.asmInspect.fieldTfm'), value: d.targetFramework || '—', mono: true },
    { label: t('pages.asmInspect.fieldMetadata'), value: d.metadataVersion, mono: true },
    { label: t('pages.asmInspect.fieldCulture'), value: d.culture || t('pages.asmInspect.neutral') },
    { label: t('pages.asmInspect.fieldToken'), value: d.publicKeyToken || t('pages.asmInspect.unsigned'), mono: true },
    { label: t('pages.asmInspect.fieldFileVersion'), value: d.fileVersion || '—', mono: true },
    { label: t('pages.asmInspect.fieldProductVersion'), value: d.productVersion || '—', mono: true },
    { label: t('pages.asmInspect.fieldCompany'), value: d.company || '—' },
    { label: t('pages.asmInspect.fieldProduct'), value: d.product || '—' },
    { label: t('pages.asmInspect.fieldDesc'), value: d.fileDescription || '—' },
  ]
})

/** 概览数字格 */
const stats = computed(() => {
  if (!data.value) return []
  const d = data.value
  return [
    { label: t('pages.asmInspect.statTypes'), value: d.typeCount.toLocaleString() },
    { label: t('pages.asmInspect.statNamespaces'), value: d.namespaceCount.toLocaleString() },
    { label: t('pages.asmInspect.statRefs'), value: d.references.length.toLocaleString() },
    { label: t('pages.asmInspect.statAttrs'), value: d.attributes.length.toLocaleString() },
    { label: t('pages.asmInspect.statElapsed'), value: `${d.elapsedMs} ms` },
  ]
})

/** 搜索过滤后的类型分组（命名空间 → 类型列表，按名排序） */
const typeGroups = computed(() => {
  if (!data.value) return []
  const keyword = typeFilter.value.trim().toLowerCase()
  const matched = (item: AsmTypeDto) =>
    keyword.length === 0
      || item.name.toLowerCase().includes(keyword)
      || item.namespace.toLowerCase().includes(keyword)
      || item.nested.some((child) => child.name.toLowerCase().includes(keyword))

  const map = new Map<string, AsmTypeDto[]>()
  for (const item of data.value.types) {
    if (!matched(item)) continue
    const key = item.namespace || t('pages.asmInspect.nsEmpty')
    const bucket = map.get(key)
    if (bucket) bucket.push(item)
    else map.set(key, [item])
  }
  return [...map.entries()].map(([ns, items]) => ({ ns, items }))
})

/** 选择文件后立即解析 */
async function pickFile(): Promise<void> {
  const picked = await hostApi.file.pickOpen({
    title: t('pages.asmInspect.pick'),
    filter: t('pages.asmInspect.pickFilter'),
  })
  if (picked.canceled || picked.paths.length === 0) return
  path.value = picked.paths[0]
  await inspect()
}

/**
 * 拖入文件直接解析（WebView2 里前端拿不到路径，走宿主侧信道路径解析）。
 *
 * @param event 原生拖放事件
 */
async function onDrop(event: DragEvent): Promise<void> {
  if (!hasDropFiles(event)) return
  event.preventDefault()
  const files = event.dataTransfer ? [...event.dataTransfer.files] : []
  const paths = await resolveDroppedFilePaths(files)
  const target = paths.find((item) => /\.(dll|exe)$/i.test(item)) ?? paths[0]
  if (!target) return
  path.value = target
  await inspect()
}

/** 拖入悬停高亮由 CSS :deep 处理，这里只挡默认行为 */
function onDragOver(event: DragEvent): void {
  if (hasDropFiles(event)) {
    event.preventDefault()
  }
}

/** 勾选「包含内部类型」后：已有结果就按新口径重解析。 */
function onInternalToggle(): void {
  if (path.value.trim() && data.value) {
    void inspect()
  }
}

/** 执行解析。 */
async function inspect(): Promise<void> {
  if (loading.value) return
  if (!path.value.trim()) {
    ElMessage.warning(t('pages.asmInspect.pathPlaceholder'))
    return
  }

  loading.value = true
  try {
    data.value = await hostApi.native.assemblyInspect(path.value.trim(), {
      includeInternal: includeInternal.value,
    })
    // 默认展开前几个命名空间，避免大树初次全收起
    expandedNamespaces.value = typeGroups.value.slice(0, 5).map((group) => group.ns)
  } catch (error) {
    // 宿主业务失败带 messageKey（AsmNotFound / AsmNotManaged…），formatHostError 统一翻译
    ElMessage.error(formatHostError(error, 'pages.host.unknown'))
  } finally {
    loading.value = false
  }
}

/**
 * 类型种类的展示文案。
 *
 * @param kind 宿主回的种类标识
 */
function kindText(kind: string): string {
  const map: Record<string, string> = {
    class: t('pages.asmInspect.kindClass'),
    'static-class': t('pages.asmInspect.kindStaticClass'),
    interface: t('pages.asmInspect.kindInterface'),
    struct: t('pages.asmInspect.kindStruct'),
    enum: t('pages.asmInspect.kindEnum'),
    delegate: t('pages.asmInspect.kindDelegate'),
  }
  return map[kind] ?? kind
}

/** 类型种类的标签颜色（class 用默认主色，其余语义色） */
function kindTagType(kind: string): 'primary' | 'success' | 'warning' | 'info' | 'danger' {
  const map: Record<string, 'primary' | 'success' | 'warning' | 'info' | 'danger'> = {
    class: 'primary',
    'static-class': 'info',
    interface: 'success',
    struct: 'warning',
    enum: 'warning',
    delegate: 'danger',
  }
  return map[kind] ?? 'info'
}

/**
 * 可见性的展示文案。
 *
 * @param visibility 宿主回的可见性标识
 */
function visibilityText(visibility: string): string {
  const map: Record<string, string> = {
    internal: t('pages.asmInspect.visibilityInternal'),
    'nested-public': t('pages.asmInspect.visibilityNested'),
    'nested-internal': t('pages.asmInspect.visibilityNestedInternal'),
  }
  return map[visibility] ?? visibility
}

/**
 * 复制文本（成员摘要、完整类型名等）。
 *
 * @param text 原始文本
 */
async function copy(text: string): Promise<void> {
  await copyText(text)
  ElMessage.success(t('pages.asmInspect.copied'))
}
</script>

<template>
  <div class="asm-inspect" @dragover="onDragOver" @drop="onDrop">
    <el-card shadow="never" class="toolbar-card">
      <div class="toolbar">
        <el-input
          v-model="path"
          class="path-input"
          :placeholder="t('pages.asmInspect.pathPlaceholder')"
          clearable
          @keyup.enter="inspect"
        />
        <el-button :icon="FolderOpened" :disabled="!hostAvailable" @click="pickFile">
          {{ t('pages.asmInspect.pick') }}
        </el-button>
        <el-button type="primary" :icon="Search" :loading="loading" :disabled="!hostAvailable" @click="inspect">
          {{ t('pages.asmInspect.inspect') }}
        </el-button>
        <el-checkbox v-model="includeInternal" class="internal-switch" @change="onInternalToggle">
          {{ t('pages.asmInspect.internal') }}
        </el-checkbox>
      </div>
    </el-card>

    <div v-loading="loading" class="scroll">
      <div v-if="!data" class="placeholder">
        <el-icon class="placeholder-icon"><Document /></el-icon>
        <span>{{ t('pages.asmInspect.placeholder') }}</span>
      </div>

      <div v-else class="grid">
        <!-- 左列：概要 + 引用 + 特性 -->
        <div class="side">
          <el-card shadow="never" class="panel">
            <template #header>
              <div class="card-head">
                <span class="card-title">{{ t('pages.asmInspect.summaryCard') }}</span>
                <el-tag size="small" :type="data.isManaged ? 'success' : 'warning'" disable-transitions>
                  {{ data.machine }}
                </el-tag>
              </div>
            </template>

            <div class="stats-grid">
              <div v-for="item in stats" :key="item.label" class="stat">
                <span class="stat-value">{{ item.value }}</span>
                <span class="stat-label">{{ item.label }}</span>
              </div>
            </div>

            <div v-if="data.typesTruncated" class="truncated-hint">
              {{ t('pages.asmInspect.truncatedHint', { count: data.types.length, total: data.typeCount }) }}
            </div>

            <div class="kv-list">
              <div v-for="row in summaryRows" :key="row.label" class="kv">
                <span class="k">{{ row.label }}</span>
                <span class="v" :class="{ mono: row.mono, warn: row.warn }">{{ row.value }}</span>
                <el-button
                  v-if="row.copyable"
                  link
                  size="small"
                  class="kv-copy"
                  title="copy"
                  @click="copy(String(row.value))"
                >⧉</el-button>
              </div>
            </div>
          </el-card>

          <!-- 引用与特性并排 -->
          <div class="side-duo">
            <el-card shadow="never" class="panel">
              <template #header>
                <div class="card-head">
                  <span class="card-title">{{ t('pages.asmInspect.refsCard') }}</span>
                  <el-tag size="small" type="info" disable-transitions>{{ data.references.length }}</el-tag>
                </div>
              </template>

              <div v-if="!data.references.length" class="empty-hint">{{ t('pages.asmInspect.refsEmpty') }}</div>
              <div v-else class="ref-list yd-zebra">
                <div v-for="ref in data.references" :key="ref.name" class="ref-row">
                  <span class="mono ref-name" :title="ref.name">{{ ref.name }}</span>
                  <span class="mono dim">{{ ref.version }}</span>
                </div>
              </div>
            </el-card>

            <el-card shadow="never" class="panel">
              <template #header>
                <div class="card-head">
                  <span class="card-title">{{ t('pages.asmInspect.attrsCard') }}</span>
                  <el-tag size="small" type="info" disable-transitions>{{ data.attributes.length }}</el-tag>
                </div>
              </template>

              <div v-if="!data.attributes.length" class="empty-hint">{{ t('pages.asmInspect.attrsEmpty') }}</div>
              <div v-else class="attr-list">
                <el-tag
                  v-for="attr in data.attributes"
                  :key="attr"
                  class="attr-tag"
                  size="small"
                  effect="plain"
                  :title="attr"
                >{{ attr }}</el-tag>
              </div>
            </el-card>
          </div>
        </div>

        <!-- 右列：类型树 -->
        <el-card shadow="never" class="panel types-panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.asmInspect.typesCard') }}</span>
              <el-input
                v-model="typeFilter"
                class="type-filter"
                clearable
                :prefix-icon="Search"
                :placeholder="t('pages.asmInspect.searchPlaceholder')"
              />
            </div>
          </template>

          <div v-if="!typeGroups.length" class="empty-hint">{{ t('pages.asmInspect.typesEmpty') }}</div>
          <el-collapse v-else v-model="expandedNamespaces" class="ns-collapse">
            <el-collapse-item v-for="group in typeGroups" :key="group.ns" :name="group.ns">
              <template #title>
                <span class="ns-title mono">{{ group.ns }}</span>
                <el-tag size="small" type="info" disable-transitions class="ns-count">{{ group.items.length }}</el-tag>
              </template>

              <div v-for="item in group.items" :key="`${group.ns}.${item.name}`" class="type-block">
                <div class="type-head">
                  <el-tag :type="kindTagType(item.kind)" size="small" effect="light" disable-transitions>
                    {{ kindText(item.kind) }}
                  </el-tag>
                  <span v-if="item.visibility !== 'public'" class="vis-tag">{{ visibilityText(item.visibility) }}</span>
                  <span class="type-name mono" :title="`${group.ns}.${item.name}`" @click="copy(item.name)">{{ item.name }}</span>
                  <span class="dim members">{{ t('pages.asmInspect.membersHint', { m: item.methods, f: item.fields, p: item.properties, e: item.events }) }}</span>
                </div>
                <div v-if="item.baseType" class="type-base mono dim">
                  {{ t('pages.asmInspect.baseOf') }}: {{ item.baseType }}
                </div>
                <div v-if="item.nested.length" class="nested-list">
                  <div v-for="child in item.nested" :key="child.name" class="nested-row">
                    <el-tag size="small" effect="plain" disable-transitions class="nested-tag">
                      {{ kindText(child.kind) }}
                    </el-tag>
                    <span class="mono nested-name" @click="copy(child.name)">{{ child.name }}</span>
                    <span class="dim members">{{ t('pages.asmInspect.membersHint', { m: child.methods, f: child.fields, p: child.properties, e: child.events }) }}</span>
                  </div>
                </div>
              </div>
            </el-collapse-item>
          </el-collapse>
        </el-card>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.asm-inspect {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 14px;
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
}

.path-input {
  flex: 1;
  min-width: 0;
}

.internal-switch {
  flex-shrink: 0;
  margin-left: 4px;
}

.scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.placeholder {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 10px;
  height: 100%;
  min-height: 260px;
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-sm);
}

.placeholder-icon {
  font-size: 36px;
  color: var(--el-text-color-placeholder);
}

.grid {
  display: grid;
  grid-template-columns: minmax(320px, 0.9fr) minmax(420px, 1.4fr);
  gap: 12px;
  align-items: start;
}

.side {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}

// 引用 / 特性两张卡并排
.side-duo {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  align-items: start;
}

.panel {
  min-width: 0;

  :deep(.el-card__header) {
    padding: 9px 14px;
  }

  :deep(.el-card__body) {
    padding: 12px 14px;
  }
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.card-title {
  font-size: var(--ydl-font-md);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.type-filter {
  width: 220px;
}

.stats-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(96px, 1fr));
  gap: 8px;
  margin-bottom: 12px;
}

.stat {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 8px 10px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.stat-value {
  font-size: var(--ydl-font-md);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.stat-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.truncated-hint {
  margin-bottom: 10px;
  padding: 6px 10px;
  border-radius: 6px;
  background: var(--el-color-warning-light-9);
  color: var(--el-color-warning);
  font-size: var(--ydl-font-xs);
}

.kv-list {
  display: flex;
  flex-direction: column;
}

.kv {
  display: flex;
  align-items: baseline;
  gap: 8px;
  padding: 4px 0;
  font-size: var(--ydl-font-xs);

  & + .kv {
    border-top: 1px solid var(--el-border-color-extra-light);
  }
}

.kv .k {
  flex-shrink: 0;
  width: 88px;
  color: var(--el-text-color-secondary);
}

.kv .v {
  flex: 1;
  min-width: 0;
  color: var(--el-text-color-primary);
  word-break: break-all;
}

.kv-copy {
  flex-shrink: 0;
  padding: 0;
  color: var(--el-text-color-secondary);
}

.ref-list {
  display: flex;
  flex-direction: column;
}

.ref-row {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 8px;
  padding: 3px 0;
  font-size: var(--ydl-font-xs);

  & + .ref-row {
    border-top: 1px solid var(--el-border-color-extra-light);
  }
}

.ref-name {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--el-text-color-primary);
}

.attr-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.attr-tag {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
}

.types-panel {
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }
}

.ns-collapse {
  border-top: none;

  :deep(.el-collapse-item__header) {
    gap: 8px;
  }

  :deep(.el-collapse-item__content) {
    padding-bottom: 10px;
  }
}

.ns-title {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ns-count {
  flex-shrink: 0;
}

.type-block {
  padding: 6px 8px;
  border-radius: 6px;

  & + .type-block {
    border-top: 1px solid var(--el-border-color-extra-light);
  }

  &:hover {
    background: var(--el-fill-color-lighter);
  }
}

.type-head {
  display: flex;
  align-items: center;
  gap: 6px;
}

.vis-tag {
  flex-shrink: 0;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.type-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-primary);
  cursor: pointer;

  &:hover {
    color: var(--el-color-primary);
  }
}

.members {
  flex-shrink: 0;
  margin-left: auto;
  font-size: var(--ydl-font-xs);
}

.type-base {
  margin-top: 2px;
  padding-left: 4px;
  font-size: var(--ydl-font-xs);
  word-break: break-all;
}

.nested-list {
  margin-top: 4px;
  padding-left: 14px;
}

.nested-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 2px 0;
}

.nested-name {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  cursor: pointer;

  &:hover {
    color: var(--el-color-primary);
  }
}

.empty-hint {
  padding: 18px 12px;
  text-align: center;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--ydl-font-mono);
}

.dim {
  color: var(--el-text-color-secondary);
}

.warn {
  color: var(--el-color-warning);
}
</style>
