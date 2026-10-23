<script setup lang="ts">

/**
 * EXIF 查看 / 隐私清除 —— 纯前端（utils/exif.ts 自写 JPEG EXIF 解析）：
 * 列出相机/时间/GPS 等元数据，敏感项标红；清除后重新编码（删 APP1/APPn/COM）导出或另存
 */
import { ref, computed, onMounted, onBeforeUnmount } from 'vue'
import { ElMessage } from 'element-plus'
import { UploadFilled, Delete, Brush, Download } from '@element-plus/icons-vue'
import { hostApi } from '@/api/host'
import { parseExif, parsePngMeta, stripSensitiveSegments, stripPngMeta, gpsToDecimal, type ExifItem } from '@/utils/exif'
defineOptions({ name: "mediaing-exif" });

const file = ref<File | null>(null)
const items = ref<ExifItem[]>([])
const hasXmp = ref(false)
/** 当前文件是否 PNG（决定解析/剥离走哪套 chunk 结构） */
const isPng = ref(false)
const cleanedUrl = ref('')
const cleanedSize = ref(0)
const rawBuffer = ref<ArrayBuffer | null>(null)

const gpsDecimal = computed(() => {
  const lat = items.value.find((i) => i.name === 'GPS 纬度')
  const lon = items.value.find((i) => i.name === 'GPS 经度')
  if (!lat || !lon) return null
  const la = gpsToDecimal(lat.value)
  const lo = gpsToDecimal(lon.value)
  if (Number.isNaN(la) || Number.isNaN(lo)) return null
  return { lat: la, lon: lo }
})

const previewUrl = computed(() => (file.value ? URL.createObjectURL(file.value) : ''))

const sensitiveCount = computed(() => items.value.filter((i) => i.sensitive).length + (hasXmp.value ? 1 : 0))

async function load(file0: File): Promise<void> {
  const png = file0.type === 'image/png'
  if (file0.type !== 'image/jpeg' && !png) {
    ElMessage.warning('EXIF 解析仅支持 JPEG / PNG（WebP/HEIC 等结构不同）')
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
      ElMessage.info('该文件不是 PNG')
      return
    }
    items.value = r.items
    hasXmp.value = false
  } else {
    const r = parseExif(buf)
    if (!r) {
      items.value = []
      hasXmp.value = false
      ElMessage.info('该文件不是 JPEG 或不含 EXIF')
      return
    }
    items.value = r.items
    hasXmp.value = r.hasXmp
  }
  cleanedUrl.value = ''
}

function onFileChange(e: Event): void {
  const f = (e.target as HTMLInputElement).files?.[0]
  if (f) void load(f)
}

function onDrop(e: DragEvent): void {
  e.preventDefault()
  const f = e.dataTransfer?.files[0]
  if (f) void load(f)
}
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
      ElMessage.warning(`清理完成，但仍有 ${remain} 条敏感项残留（结构较特殊的 chunk）`)
    } else {
      ElMessage.success('清理完成：元数据 chunk 已全部剥离（无损）')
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
    ElMessage.warning(`清理完成，但仍有 ${remain} 条敏感项残留（结构较特殊的 EXIF）`)
  } else {
    ElMessage.success('清理完成：敏感段已全部剥离')
  }
}

async function saveCleaned(): Promise<void> {
  if (!cleanedUrl.value) return
  const ext = isPng.value ? 'png' : 'jpg'
  const base = (file.value?.name ?? 'image.jpg').replace(/\.(jpe?g|png)$/i, '')
  const pick = await hostApi.file.pickSave({
    title: '保存清理后的图片',
    fileName: `${base}-clean.${ext}`,
    filter: isPng.value ? 'PNG (*.png)|*.png|所有文件 (*.*)|*.*' : 'JPEG (*.jpg)|*.jpg|所有文件 (*.*)|*.*',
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
  ElMessage.success(`已保存到 ${pick.path}`)
}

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
        <p>拖入 JPEG / PNG 图片到此处，或</p>
        <label class="pick-btn">选择图片<input type="file" accept="image/jpeg,image/png" hidden @change="onFileChange" /></label>
      </div>
    </el-card>

    <template v-else>
      <el-card shadow="never">
        <div class="head">
          <span class="fname">{{ file.name }}（{{ (file.size / 1024).toFixed(1) }} KB）</span>
          <el-tag v-if="sensitiveCount > 0" type="danger" size="small">发现 {{ sensitiveCount }} 处敏感信息</el-tag>
          <el-tag v-else type="success" size="small">未发现敏感信息</el-tag>
          <el-button :icon="Brush" type="warning" :disabled="sensitiveCount === 0" @click="clean">清除隐私并重编码</el-button>
          <template v-if="cleanedUrl">
            <el-tag type="success" size="small">清理后 {{ (cleanedSize / 1024).toFixed(1) }} KB</el-tag>
            <el-button :icon="Download" @click="downloadCleaned">下载</el-button>
            <el-button :icon="Delete" type="success" @click="saveCleaned">另存到…</el-button>
          </template>
          <label class="pick-btn">换图<input type="file" accept="image/jpeg,image/png" hidden @change="onFileChange" /></label>
        </div>
      </el-card>

      <div class="body">
        <el-card shadow="never" class="meta-card">
          <template #header>元数据（{{ items.length }} 条）</template>
          <el-table :data="items" size="small" height="100%">
            <el-table-column prop="group" label="分组" width="90" />
            <el-table-column prop="name" label="标签" width="160" show-overflow-tooltip />
            <el-table-column prop="value" label="值" min-width="240" show-overflow-tooltip>
              <template #default="{ row }">
                <span :class="{ sensitive: row.sensitive }">{{ row.value }}</span>
              </template>
            </el-table-column>
            <el-table-column label="敏感" width="70" align="center">
              <template #default="{ row }">
                <el-tag v-if="row.sensitive" type="danger" size="small">是</el-tag>
              </template>
            </el-table-column>
          </el-table>
          <el-alert v-if="items.length === 0" title="未解析到 EXIF 条目" type="info" :closable="false" class="mt" />
        </el-card>

        <el-card shadow="never">
          <template #header>预览</template>
          <div class="preview">
            <img :src="previewUrl" alt="原图" />
            <div v-if="gpsDecimal" class="gps">
              GPS：{{ gpsDecimal.lat.toFixed(6) }}, {{ gpsDecimal.lon.toFixed(6) }}
              <a :href="`https://map.baidu.com/?latlng=${gpsDecimal.lat},${gpsDecimal.lon}`" target="_self">（坐标已给出，请自行到地图粘贴查询）</a>
            </div>
            <el-alert
              v-if="hasXmp"
              title="含 XMP 元数据段（可能带编辑软件/版权信息），清除时会一并剥离"
              type="warning"
              :closable="false"
            />
            <el-alert
              :title="isPng
                ? '清除 = 重写 PNG chunk 流：删除 eXIf / tEXt / iTXt / zTXt / tIME 元数据块，图像数据不变（无损）'
                : '清除 = 重写 JPEG 字节流：删除 APP1(EXIF/XMP)、其它 APPn 与 COM 注释段，保留画质不变（无损）'"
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
  font-size: 13px;
}

.head {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .fname {
    font-size: 13px;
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
      font-size: 13px;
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
