<script setup lang="ts">

/**
 * EXIF 查看 / 隐私清除 —— 纯前端（utils/exif.ts 自写 JPEG EXIF 解析）：
 * 列出相机/时间/GPS 等元数据，敏感项标红；清除后重新编码（删 APP1/APPn/COM）导出或另存
 */
import { ref, computed, onMounted, onBeforeUnmount } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { UploadFilled, Delete, Brush, Download } from '@element-plus/icons-vue'
import { hostApi } from '@/api/host'
import { parseExif, parsePngMeta, stripSensitiveSegments, stripPngMeta, gpsToDecimal, type ExifItem } from '@/utils/exif'
defineOptions({ name: "mediaing-exif" });

const { t } = useI18n()

const file = ref<File | null>(null)
const items = ref<ExifItem[]>([])
const hasXmp = ref(false)
/** 当前文件是否 PNG（决定解析/剥离走哪套 chunk 结构） */
const isPng = ref(false)
const cleanedUrl = ref('')
const cleanedSize = ref(0)
const rawBuffer = ref<ArrayBuffer | null>(null)

const gpsDecimal = computed(() => {
  const lat = items.value.find((i) => i.name === 'gpsLatitude')
  const lon = items.value.find((i) => i.name === 'gpsLongitude')
  if (!lat || !lon) return null
  const la = gpsToDecimal(lat.value)
  const lo = gpsToDecimal(lon.value)
  if (Number.isNaN(la) || Number.isNaN(lo)) return null
  return { lat: la, lon: lo }
})

/**
 * 标签名 → 成品文案。
 * 🔴 `utils/exif.ts` 产出的是**ASCII key**（如 `cameraMake`），这里查词条表翻译。
 *    未知标签（`tag<hex>`）走 `unknownTag` 词条，避免直接显示裸 key。
 */
function tagLabel(item: ExifItem): string {
  let text: string
  if (item.name.startsWith('tag')) {
    text = t('pages.exif.unknownTag', { id: item.name.slice(3) })
  } else {
    text = t(`pages.exif.tags.${item.name}`)
  }
  return item.detail ? `${text} (${item.detail})` : text
}

/** 值的成品文案（不同 valueKind 有不同的渲染形态） */
function valueLabel(item: ExifItem): string {
  if (item.valueKind === 'binary') return t('pages.exif.valueBinary', { count: item.value })
  if (item.valueKind === 'compressed') return t('pages.exif.valueCompressed', { count: item.value })
  if (item.valueKind === 'ppm' && item.dims) {
    const unit = item.unitKey === 'pixelsPerMeter'
      ? t('pages.exif.unitPixelsPerMeter')
      : t('pages.exif.unitUnknown')
    return t('pages.exif.valueResolution', { x: item.dims[0], y: item.dims[1], unit })
  }
  return item.value
}

/** 分组名 → 成品文案 */
function groupLabel(group: ExifItem['group']): string {
  return t(`pages.exif.groups.${group}`) as string
}

const previewUrl = computed(() => (file.value ? URL.createObjectURL(file.value) : ''))

const sensitiveCount = computed(() => items.value.filter((i) => i.sensitive).length + (hasXmp.value ? 1 : 0))

/** 加载内容。 */
async function load(file0: File): Promise<void> {
  const png = file0.type === 'image/png'
  if (file0.type !== 'image/jpeg' && !png) {
    ElMessage.warning(t('pages.exif.warnUnsupported'))
    return
  }
  const buf = await file0.arrayBuffer()
  rawBuffer.value = buf
  file.value = file0
  isPng.value = png
  if (png) {
    const r = parsePngMeta(buf)
    if (!r) {
      items.value = []
      ElMessage.info(t('pages.exif.warnNotPng'))
      return
    }
    items.value = r.items
    hasXmp.value = false
  } else {
    const r = parseExif(buf)
    if (!r) {
      items.value = []
      hasXmp.value = false
      ElMessage.info(t('pages.exif.warnNotJpeg'))
      return
    }
    items.value = r.items
    hasXmp.value = r.hasXmp
  }
  cleanedUrl.value = ''
}

/** 响应文件改变事件。 */
function onFileChange(e: Event): void {
  const f = (e.target as HTMLInputElement).files?.[0]
  if (f) void load(f)
}

/** 响应丢弃事件。 */
function onDrop(e: DragEvent): void {
  e.preventDefault()
  const f = e.dataTransfer?.files[0]
  if (f) void load(f)
}
/** 处理阻止 Nav。 */
function preventNav(e: DragEvent): void {
  e.preventDefault()
}
onMounted(() => {
  window.addEventListener('dragover', preventNav)
  window.addEventListener('drop', preventNav)
})
onBeforeUnmount(() => {
  window.removeEventListener('dragover', preventNav)
  window.removeEventListener('drop', preventNav)
})

/** 返回干净的。 */
async function clean(): Promise<void> {
  if (!rawBuffer.value) return
  if (isPng.value) {
    // PNG：删除 eXIf/tEXt/iTXt/zTXt/tIME chunk（无损，不改图像数据）
    const stripped = stripPngMeta(rawBuffer.value)
    const r = parsePngMeta(stripped.buffer as ArrayBuffer)
    const remain = r ? r.items.filter((i) => i.sensitive).length : 0
    const blob = new Blob([stripped.buffer as ArrayBuffer], { type: 'image/png' })
    cleanedUrl.value = URL.createObjectURL(blob)
    cleanedSize.value = blob.size
    if (remain > 0) {
      ElMessage.warning(t('pages.exif.cleanRemainPng', { count: remain }))
    } else {
      ElMessage.success(t('pages.exif.cleanDonePng'))
    }
    return
  }
  const stripped = stripSensitiveSegments(rawBuffer.value)
  const r = parseExif(stripped.buffer as ArrayBuffer)
  const remain = r ? r.items.filter((i) => i.sensitive).length : 0
  const blob = new Blob([stripped.buffer as ArrayBuffer], { type: 'image/jpeg' })
  cleanedUrl.value = URL.createObjectURL(blob)
  cleanedSize.value = blob.size
  if (remain > 0) {
    ElMessage.warning(t('pages.exif.cleanRemainJpeg', { count: remain }))
  } else {
    ElMessage.success(t('pages.exif.cleanDoneJpeg'))
  }
}

/**
 * 文件对话框的 filter。
 * 🔴 词条里拆成「描述」「通配符」两段（不含 `|`），
 *    这里用 `|` 拼回去 —— `|` 在 vue-i18n 里是复数分隔符，不能直接进词条。
 */
function buildFilter(): string {
  const head = isPng.value
    ? [t('pages.exif.filterPngDesc'), t('pages.exif.filterPngPattern')]
    : [t('pages.exif.filterJpegDesc'), t('pages.exif.filterJpegPattern')]
  return [...head, t('pages.exif.filterAllDesc'), t('pages.exif.filterAllPattern')].join('|')
}

/** 保存 Cleaned。 */
async function saveCleaned(): Promise<void> {
  if (!cleanedUrl.value) return
  const ext = isPng.value ? 'png' : 'jpg'
  const base = (file.value?.name ?? 'image.jpg').replace(/\.(jpe?g|png)$/i, '')
  const pick = await hostApi.file.pickSave({
    title: t('pages.exif.pickSaveTitle'),
    fileName: `${base}-clean.${ext}`,
    filter: buildFilter(),
  })
  if (!pick.path) return
  const b64 = await fetch(cleanedUrl.value)
    .then((r) => r.blob())
    .then(
      (b) =>
        new Promise<string>((resolve, reject) => {
          const fr = new FileReader()
          fr.onload = () => resolve((fr.result as string).split(',')[1]!)
          fr.onerror = reject
          fr.readAsDataURL(b)
        }),
    )
  await hostApi.file.writeBase64(pick.path, b64)
  ElMessage.success(t('pages.exif.saved', { path: pick.path }))
}

/** 下载 Cleaned。 */
function downloadCleaned(): void {
  if (!cleanedUrl.value) return
  const ext = isPng.value ? 'png' : 'jpg'
  const a = document.createElement('a')
  a.href = cleanedUrl.value
  a.download = (file.value?.name ?? 'image.jpg').replace(/\.(jpe?g|png)$/i, '') + `-clean.${ext}`
  a.click()
}
</script>

<template>
  <div class="exif-page">
    <el-card shadow="never" v-if="!file" class="drop-card">
      <div class="drop-zone" @drop="onDrop($event)">
        <el-icon :size="48"><UploadFilled /></el-icon>
        <p>{{ t('pages.exif.dropHint') }}</p>
        <label class="pick-btn">{{ t('pages.exif.pickImage') }}<input type="file" accept="image/jpeg,image/png" hidden @change="onFileChange" /></label>
      </div>
    </el-card>

    <template v-else>
      <el-card shadow="never">
        <div class="head">
          <span class="fname">{{ file.name }}（{{ (file.size / 1024).toFixed(1) }} KB）</span>
          <el-tag v-if="sensitiveCount > 0" type="danger" size="small">{{ t('pages.exif.sensitiveFound', { count: sensitiveCount }) }}</el-tag>
          <el-tag v-else type="success" size="small">{{ t('pages.exif.noSensitive') }}</el-tag>
          <el-button :icon="Brush" type="warning" :disabled="sensitiveCount === 0" @click="clean">{{ t('pages.exif.clean') }}</el-button>
          <template v-if="cleanedUrl">
            <el-tag type="success" size="small">{{ t('pages.exif.cleanedSize', { size: (cleanedSize / 1024).toFixed(1) }) }}</el-tag>
            <el-button :icon="Download" @click="downloadCleaned">{{ t('pages.exif.download') }}</el-button>
            <el-button :icon="Delete" type="success" @click="saveCleaned">{{ t('pages.exif.saveAs') }}</el-button>
          </template>
          <label class="pick-btn">{{ t('pages.exif.changeImage') }}<input type="file" accept="image/jpeg,image/png" hidden @change="onFileChange" /></label>
        </div>
      </el-card>

      <div class="body">
        <el-card shadow="never" class="meta-card">
          <template #header>{{ t('pages.exif.metaTitle', { count: items.length }) }}</template>
          <el-table :data="items" size="small" height="100%">
            <el-table-column prop="group" :label="t('pages.exif.colGroup')" width="90">
              <template #default="{ row }">{{ groupLabel(row.group) }}</template>
            </el-table-column>
            <el-table-column prop="name" :label="t('pages.exif.colTag')" width="180" show-overflow-tooltip>
              <template #default="{ row }">{{ tagLabel(row) }}</template>
            </el-table-column>
            <el-table-column prop="value" :label="t('pages.exif.colValue')" min-width="240" show-overflow-tooltip>
              <template #default="{ row }">
                <span :class="{ sensitive: row.sensitive }">{{ valueLabel(row) }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.exif.colSensitive')" width="80" align="center">
              <template #default="{ row }">
                <el-tag v-if="row.sensitive" type="danger" size="small">{{ t('pages.exif.sensitiveYes') }}</el-tag>
              </template>
            </el-table-column>
          </el-table>
          <el-alert v-if="items.length === 0" :title="t('pages.exif.noExifItems')" type="info" :closable="false" class="mt" />
        </el-card>

        <el-card shadow="never">
          <template #header>{{ t('pages.exif.previewTitle') }}</template>
          <div class="preview">
            <img :src="previewUrl" :alt="t('pages.exif.originalAlt')" />
            <div v-if="gpsDecimal" class="gps">
              {{ t('pages.exif.gpsPrefix') }}：{{ gpsDecimal.lat.toFixed(6) }}, {{ gpsDecimal.lon.toFixed(6) }}
              <a :href="`https://map.baidu.com/?latlng=${gpsDecimal.lat},${gpsDecimal.lon}`" target="_self">{{ t('pages.exif.gpsHint') }}</a>
            </div>
            <el-alert
              v-if="hasXmp"
              :title="t('pages.exif.hasXmp')"
              type="warning"
              :closable="false"
            />
            <el-alert
              :title="isPng ? t('pages.exif.cleanInfoPng') : t('pages.exif.cleanInfoJpeg')"
              type="info"
              :closable="false"
            />
          </div>
        </el-card>
      </div>
    </template>
  </div>
</template>

<style scoped lang="scss">
.exif-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.drop-card .drop-zone {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 12px;
  padding: 60px 0;
  border: 2px dashed var(--el-border-color);
  border-radius: 10px;
  color: var(--el-text-color-secondary);
}

.pick-btn {
  display: inline-flex;
  padding: 7px 14px;
  border-radius: 6px;
  background: var(--el-color-primary);
  color: var(--el-color-white);
  cursor: pointer;
  font-size: var(--yd-font-xs);
}

.head {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .fname {
    font-size: var(--yd-font-xs);
    font-weight: 600;
  }
}

.body {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: 1.4fr 1fr;
  gap: 12px;

  .meta-card {
    min-height: 0;
    display: flex;
    flex-direction: column;

    :deep(.el-card__body) {
      flex: 1;
      min-height: 0;
    }
  }

  .preview {
    display: flex;
    flex-direction: column;
    gap: 10px;

    img {
      max-width: 100%;
      max-height: 320px;
      object-fit: contain;
      border-radius: 8px;
      background: var(--el-fill-color-light);
    }

    .gps {
      font-size: var(--yd-font-xs);
      color: var(--el-color-danger);
    }
  }
}

.mt {
  margin-top: 10px;
}

.sensitive {
  color: var(--el-color-danger);
}
</style>
