<!--
  工具：九宫格切图（菜单：多媒体）
  路由：/mediaing/nine-slice
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file
-->

<script setup lang="ts">

/**
 * 九宫格切图 —— 纯前端 Canvas：拖入/选择图片，四边切割线（像素），3×3 网格预览，
 * 导出 9 张 PNG（zip 打包下载 或 导出到宿主所选目录）
 */

import { Download, FolderOpened, UploadFilled } from '@element-plus/icons-vue'
import JSZip from 'jszip'
import { hostApi } from '@/api/host'
defineOptions({ name: "mediaing-nine-slice" });

const { t } = useI18n()

const imgEl = ref<HTMLImageElement | null>(null)
const imgLoaded = ref(false)
const natural = ref({ w: 0, h: 0 })
const srcUrl = ref('')

const cutTop = ref(0)
const cutBottom = ref(0)
const cutLeft = ref(0)
const cutRight = ref(0)

const PRESETS = [
  { labelKey: 'pages.nineSlice.presetEven3x3', top: 1 / 3, bottom: 1 / 3, left: 1 / 3, right: 1 / 3, ratio: true },
  { labelKey: 'pages.nineSlice.presetAvatarGrid', top: 1 / 3, bottom: 1 / 3, left: 1 / 3, right: 1 / 3, ratio: true, square: true },
]

/** 应用预设。 */
function applyPreset(p: (typeof PRESETS)[number]): void {
  const w = p.square ? Math.min(natural.value.w, natural.value.h) : natural.value.w
  const h = p.square ? Math.min(natural.value.w, natural.value.h) : natural.value.h
  const ox = p.square ? Math.floor((natural.value.w - w) / 2) : 0
  const oy = p.square ? Math.floor((natural.value.h - h) / 2) : 0
  offset.value = { x: ox, y: oy }
  cutTop.value = Math.round(h * p.top)
  cutBottom.value = Math.round(h * p.bottom)
  cutLeft.value = Math.round(w * p.left)
  cutRight.value = Math.round(w * p.right)
}

/** 居中裁方后的偏移（方形预设时生效） */
const offset = ref({ x: 0, y: 0 })

/** 由文件得到加载。 */
function loadFromFile(file: File): void {
  if (!file.type.startsWith('image/')) {
    ElMessage.warning(t('pages.nineSlice.pickImageFile'))
    return
  }
  const url = URL.createObjectURL(file)
  const img = new Image()
  img.onload = () => {
    natural.value = { w: img.naturalWidth, h: img.naturalHeight }
    imgEl.value = img
    imgLoaded.value = true
    offset.value = { x: 0, y: 0 }
    // 默认按三等分
    cutTop.value = Math.round(img.naturalHeight / 3)
    cutBottom.value = Math.round(img.naturalHeight / 3)
    cutLeft.value = Math.round(img.naturalWidth / 3)
    cutRight.value = Math.round(img.naturalWidth / 3)
  }
  img.src = url
  srcUrl.value = url
}

/** 响应文件改变事件。 */
function onFileChange(e: Event): void {
  const files = (e.target as HTMLInputElement).files
  if (files && files[0]) loadFromFile(files[0])
}

/** 响应丢弃事件。 */
function onDrop(e: DragEvent): void {
  e.preventDefault()
  const f = e.dataTransfer?.files[0]
  if (f) loadFromFile(f)
}

// 拖拽进页面不触发导航（外壳规则），这里仅阻止默认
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
  if (srcUrl.value) URL.revokeObjectURL(srcUrl.value)
})

interface Cell {
  /** 方格标识（`cell-1` … `cell-9`），同时用作导出文件名 */
  name: string
  /** 方格名称的本地化文案（已由 `t()` 翻译，来自 `pages.nineSlice.cell*` 词条） */
  label: string
  /** 截取区域左上角在原图中的 x 坐标（像素） */
  x: number
  /** 截取区域左上角在原图中的 y 坐标（像素） */
  y: number
  /** 截取宽度（像素），已扣除左右裁切与偏移 */
  w: number
  /** 截取高度（像素），已扣除上下裁切与偏移 */
  h: number
}

const cells = computed<Cell[]>(() => {
  if (!imgLoaded.value) return []
  const { w, h } = natural.value
  const ox = offset.value.x
  const oy = offset.value.y
  const cw = w - ox * 2
  const ch = h - oy * 2
  const xs = [ox, ox + cutLeft.value, ox + cw - cutRight.value]
  const ys = [oy, oy + cutTop.value, oy + ch - cutBottom.value]
  const ws = [cutLeft.value, cw - cutLeft.value - cutRight.value, cutRight.value]
  const hs = [cutTop.value, ch - cutTop.value - cutBottom.value, cutBottom.value]
  /** 九宫格各格的名称 —— 词条 key（位置说明随界面语言切换） */
  const nameKeys = [
    ['pages.nineSlice.cell1TopLeft', 'pages.nineSlice.cell2TopCenter', 'pages.nineSlice.cell3TopRight'],
    ['pages.nineSlice.cell4MiddleLeft', 'pages.nineSlice.cell5Center', 'pages.nineSlice.cell6MiddleRight'],
    ['pages.nineSlice.cell7BottomLeft', 'pages.nineSlice.cell8BottomCenter', 'pages.nineSlice.cell9BottomRight'],
  ]
  const out: Cell[] = []
  for (let r = 0; r < 3; r++)
    for (let c = 0; c < 3; c++)
      out.push({ name: `cell-${r * 3 + c + 1}`, label: t(nameKeys[r][c]), x: xs[c], y: ys[r], w: ws[c], h: hs[r] })
  return out
})

const invalid = computed(
  () =>
    cells.value.some((c) => c.w <= 0 || c.h <= 0) ||
    cutLeft.value + cutRight.value > natural.value.w - offset.value.x * 2 ||
    cutTop.value + cutBottom.value > natural.value.h - offset.value.y * 2,
)

/** 返回片段。 */
async function slice(cell: Cell): Promise<string> {
  const img = imgEl.value!
  const canvas = document.createElement('canvas')
  canvas.width = cell.w
  canvas.height = cell.h
  canvas.getContext('2d')!.drawImage(img, cell.x, cell.y, cell.w, cell.h, 0, 0, cell.w, cell.h)
  const dataUrl = canvas.toDataURL('image/png')
  return dataUrl.split(',')[1]!
}

const previewBases = ref<Map<string, string>>(new Map())
watch(cells, async () => {
  const map = new Map<string, string>()
  for (const c of cells.value) {
    if (c.w > 0 && c.h > 0) map.set(c.name, await slice(c))
  }
  previewBases.value = map
}, { immediate: true })

const zipName = ref('nine-slice')

/** 导出 ZIP。 */
async function exportZip(): Promise<void> {
  if (!imgLoaded.value || invalid.value) return
  const zip = new JSZip()
  for (const c of cells.value) zip.file(`${c.name}.png`, await slice(c), { base64: true })
  const blob = await zip.generateAsync({ type: 'blob' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = `${zipName.value.trim() || 'nine-slice'}.zip`
  a.click()
  URL.revokeObjectURL(a.href)
  ElMessage.success(t('pages.nineSlice.zippedOk'))
}

/** 导出文件夹。 */
async function exportFolder(): Promise<void> {
  if (!imgLoaded.value || invalid.value) return
  const pick = await hostApi.file.pickFolder({ title: t('pages.nineSlice.pickExportDir') })
  if (!pick.path) return
  for (const c of cells.value) {
    await hostApi.file.writeBase64(`${pick.path}\\${c.name}.png`, await slice(c))
  }
  ElMessage.success(t('pages.nineSlice.exportedOk', { path: pick.path }))
}
</script>

<template>
  <div class="ns-page">
    <el-card shadow="never" v-if="!imgLoaded" class="drop-card">
      <div class="drop-zone" @drop="onDrop($event)">
        <el-icon :size="48"><UploadFilled /></el-icon>
        <p>{{ $t('pages.nineSlice.dropHint') }}</p>
        <label class="pick-btn">
          {{ $t('pages.nineSlice.pickImage') }}<input type="file" accept="image/*" hidden @change="onFileChange" />
        </label>
      </div>
    </el-card>

    <template v-else>
      <el-card shadow="never">
        <div class="cfg">
          <span>{{ $t('pages.nineSlice.top') }}</span><el-input-number v-model="cutTop" :min="0" />
          <span>{{ $t('pages.nineSlice.bottom') }}</span><el-input-number v-model="cutBottom" :min="0" />
          <span>{{ $t('pages.nineSlice.left') }}</span><el-input-number v-model="cutLeft" :min="0" />
          <span>{{ $t('pages.nineSlice.right') }}</span><el-input-number v-model="cutRight" :min="0" />
          <span class="dim">{{ $t('pages.nineSlice.originalSize', { w: natural.w, h: natural.h }) }}</span>
          <el-button v-for="p in PRESETS" :key="p.labelKey" size="small" @click="applyPreset(p)">
            {{ $t(p.labelKey) }}
          </el-button>
          <el-button size="small" type="primary" :icon="Download" :disabled="invalid" @click="exportZip">
            {{ $t('pages.nineSlice.exportZip') }}
          </el-button>
          <el-button size="small" :icon="FolderOpened" :disabled="invalid" @click="exportFolder">
            {{ $t('pages.nineSlice.exportDir') }}
          </el-button>
          <label class="pick-btn">
            {{ $t('pages.nineSlice.changeImage') }}<input type="file" accept="image/*" hidden @change="onFileChange" />
          </label>
        </div>
        <el-alert
          v-if="invalid"
          :title="$t('pages.nineSlice.cutInvalid')"
          type="error"
          :closable="false"
          class="mt"
        />
      </el-card>

      <div class="grid">
        <div v-for="c in cells" :key="c.name" class="cell">
          <img
            v-if="previewBases.get(c.name)"
            :src="`data:image/png;base64,${previewBases.get(c.name)}`"
            :alt="c.label"
          />
          <span class="tag">{{ c.label }} · {{ c.w }}×{{ c.h }}</span>
        </div>
      </div>
    </template>
  </div>
</template>

<style scoped lang="scss">
.ns-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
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
  font-size: var(--ydl-font-xs);
}

.cfg {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;

  > span {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }

  .dim {
    color: var(--el-text-color-placeholder);
    font-size: var(--ydl-font-xs);
  }
}

.mt {
  margin-top: 10px;
}

.grid {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;

  .cell {
    position: relative;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 8px;
    overflow: hidden;
    background: var(--el-fill-color-lighter);

    img {
      width: 100%;
      height: 100%;
      object-fit: contain;
      display: block;
      max-height: 220px;
    }

    .tag {
      position: absolute;
      left: 0;
      bottom: 0;
      right: 0;
      padding: 2px 8px;
      font-size: var(--ydl-font-xs);
      color: var(--el-text-color-secondary);
      background: color-mix(in srgb, var(--el-bg-color) 80%, transparent);
    }
  }
}
</style>
