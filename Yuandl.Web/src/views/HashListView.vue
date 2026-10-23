<script setup lang="ts">

/**
 * 文件校验批量生成 —— 选/拖目录 → 宿主流式哈希（MD5/SHA1/SHA256/SHA512）→ 清单表格 + CSV 导出
 * 发布安装包核对用；单文件超限跳过不中断
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { FolderOpened, Download, CopyDocument } from '@element-plus/icons-vue'
import { hostApi } from '@/api/host'
import type { HashDirectoryRow } from '@/types/host'
defineOptions({ name: "management-hash-list" });


const dir = ref('')
const recursive = ref(true)
const pattern = ref('')
const algorithms = ref<string[]>(['SHA256'])
const maxBytesMb = ref(512)
const loading = ref(false)
const result = ref<HashDirectoryRow[]>([])
const meta = ref<{ directory: string; fileCount: number; totalBytes: number; elapsedMs: number; errors: string[] } | null>(null)
const shownAlg = ref('SHA256')

const ALG_OPTS = ['MD5', 'SHA1', 'SHA256', 'SHA512']

function fmtSize(n: number): string {
  if (n < 1024) return `${n} B`
  if (n < 1024 ** 2) return `${(n / 1024).toFixed(1)} KB`
  if (n < 1024 ** 3) return `${(n / 1024 ** 2).toFixed(1)} MB`
  return `${(n / 1024 ** 3).toFixed(2)} GB`
}

async function pickDir() {
  try {
    const r = await hostApi.file.pickFolder({ title: '选择要生成哈希清单的目录' })
    if (!r.canceled && r.path) {
      dir.value = r.path
      void scan()
    }
  } catch (e) {
    ElMessage.error(`打开目录对话框失败：${(e as Error).message}`)
  }
}

function dropLoad(ev: DragEvent) {
  ev.preventDefault()
  const f = ev.dataTransfer?.files?.[0]
  // 浏览器只能拿到文件名拿不到完整路径；目录拖拽走宿主文件桥不可行，提示用选择按钮
  void f
  ElMessage.info('浏览器安全模型拿不到拖入项的完整路径，请用「选择目录」按钮（系统对话框）')
}

async function scan() {
  if (!dir.value.trim()) {
    ElMessage.warning('请先选择目录')
    return
  }
  if (algorithms.value.length === 0) {
    ElMessage.warning('至少选择一种算法')
    return
  }
  loading.value = true
  result.value = []
  meta.value = null
  try {
    const r = await hostApi.file.hashDirectory({
      path: dir.value.trim(),
      recursive: recursive.value,
      algorithms: algorithms.value,
      pattern: pattern.value.trim() || undefined,
      maxBytes: maxBytesMb.value * 1024 * 1024,
    })
    result.value = r.files
    shownAlg.value = algorithms.value[0]!
    meta.value = {
      directory: r.directory,
      fileCount: r.fileCount,
      totalBytes: r.totalBytes,
      elapsedMs: r.elapsedMs,
      errors: r.errors ?? [],
    }
    if (r.files.length === 0) ElMessage.info('目录中没有可处理的文件')
    else ElMessage.success(`已计算 ${r.fileCount} 个文件（${fmtSize(r.totalBytes)}，${(r.elapsedMs / 1000).toFixed(1)}s）`)
  } catch (e) {
    ElMessage.error(`扫描失败：${(e as Error).message}`)
  } finally {
    loading.value = false
  }
}

const tableRows = computed(() =>
  result.value.map((r, i) => ({ idx: i + 1, ...r, hash: r.hashes[shownAlg.value] ?? '—' })),
)

function exportCsv(alg?: string) {
  if (!result.value.length) return
  const useAlgs = alg ? [alg] : algorithms.value
  const header = ['文件名', '相对路径', '大小(字节)', ...useAlgs]
  const base = meta.value?.directory ?? ''
  const lines = [header.join(',')]
  for (const r of result.value) {
    const rel = r.path.startsWith(base) ? r.path.slice(base.length).replace(/^\\/, '') : r.path
    const cells = [r.name, rel, String(r.size), ...useAlgs.map((a) => r.hashes[a] ?? '')]
    lines.push(cells.map((c) => `"${c.replace(/"/g, '""')}"`).join(','))
  }
  const blob = new Blob(['\uFEFF' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = `哈希清单_${alg ?? 'ALL'}_${new Date().toISOString().slice(0, 10)}.csv`
  a.click()
  URL.revokeObjectURL(a.href)
}

async function copyHash(row: HashDirectoryRow & { hash: string }) {
  try {
    await navigator.clipboard.writeText(`${row.hash} *${row.name}`)
    ElMessage.success('已复制（sha256sum 校验格式：哈希 *文件名）')
  } catch {
    ElMessage.error('复制失败')
  }
}

function copyAll(alg: string) {
  void copyBulk(alg)
}

async function copyBulk(alg: string) {
  const lines = result.value.map((r) => `${r.hashes[alg] ?? ''} *${r.name}`)
  try {
    await navigator.clipboard.writeText(lines.join('\n'))
    ElMessage.success(`已复制 ${lines.length} 行（${alg} 校验格式）`)
  } catch {
    ElMessage.error('复制失败')
  }
}
</script>

<template>
  <div class="hashlist-page" @dragover.prevent @drop="dropLoad">
    <el-card shadow="never">
      <div class="opt-bar">
        <el-button type="primary" :icon="FolderOpened" @click="pickDir">选择目录</el-button>
        <code v-if="dir" class="mono dir-label">{{ dir }}</code>
        <el-checkbox v-model="recursive">含子目录</el-checkbox>
        <el-input v-model="pattern" placeholder="文件名筛选，如 *.zip（可空）" clearable class="pattern-input mono" />
        <span class="dim">算法</span>
        <el-checkbox-group v-model="algorithms">
          <el-checkbox v-for="a in ALG_OPTS" :key="a" :value="a">{{ a }}</el-checkbox>
        </el-checkbox-group>
        <span class="dim">单文件上限</span>
        <el-input-number v-model="maxBytesMb" :min="1" :max="4096" size="small" />
        <span class="dim">MB</span>
        <el-button :loading="loading" @click="scan">开始计算</el-button>
      </div>
      <div class="dim tip">浏览器拖拽拿不到目录的完整路径（安全沙箱），请用系统对话框选择目录；哈希在宿主侧流式计算，1MB 缓冲顺序读，不阻塞界面</div>
    </el-card>

    <el-card v-if="meta" shadow="never">
      <template #header>
        <div class="head">
          <span>
            {{ meta.fileCount }} 个文件 · 共 {{ fmtSize(meta.totalBytes) }} · 耗时 {{ (meta.elapsedMs / 1000).toFixed(1) }}s
            <el-tag v-if="meta.errors.length" size="small" type="warning" class="ml">{{ meta.errors.length }} 个跳过/失败</el-tag>
          </span>
          <div class="ops">
            <el-radio-group v-model="shownAlg" size="small">
              <el-radio-button v-for="a in algorithms" :key="a" :value="a">{{ a }}</el-radio-button>
            </el-radio-group>
            <el-button :icon="CopyDocument" size="small" @click="copyAll(shownAlg)">复制全部（校验格式）</el-button>
            <el-dropdown @command="exportCsv">
              <el-button type="primary" :icon="Download" size="small">导出 CSV</el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item :command="shownAlg">仅 {{ shownAlg }} 列</el-dropdown-item>
                  <el-dropdown-item :command="undefined" divided>全部算法列</el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </div>
        </div>
      </template>
      <el-alert v-if="meta.errors.length" type="warning" :closable="false" class="err-list">
        <div v-for="(e, i) in meta.errors.slice(0, 5)" :key="i" class="mono err-line">{{ e }}</div>
        <div v-if="meta.errors.length > 5" class="dim">…等 {{ meta.errors.length }} 条</div>
      </el-alert>
      <el-table :data="tableRows" stripe size="small" height="460" v-loading="loading">
        <el-table-column prop="idx" label="#" width="64" />
        <el-table-column prop="name" label="文件名" min-width="200" show-overflow-tooltip />
        <el-table-column label="大小" width="100">
          <template #default="{ row }">{{ fmtSize(row.size) }}</template>
        </el-table-column>
        <el-table-column prop="hash" :label="shownAlg" min-width="320">
          <template #default="{ row }">
            <code class="mono hash">{{ row.hash }}</code>
          </template>
        </el-table-column>
        <el-table-column width="70" align="right">
          <template #default="{ row }">
            <el-button :icon="CopyDocument" text size="small" @click="copyHash(row)" />
          </template>
        </el-table-column>
      </el-table>
    </el-card>
    <el-empty v-else-if="!loading" description="选择目录后开始生成哈希清单；发布安装包核对场景建议导出全部算法列的 CSV 随包发布" />
  </div>
</template>

<style scoped lang="scss">
.hashlist-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;

  .ops {
    display: flex;
    align-items: center;
    gap: 10px;
    flex-wrap: wrap;
  }
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: 13px;
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.ml {
  margin-left: 8px;
}

.opt-bar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;

  .dir-label {
    padding: 4px 10px;
    background: var(--el-fill-color-light);
    border-radius: 4px;
    max-width: 320px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .pattern-input {
    width: 200px;
  }
}

.tip {
  margin-top: 10px;
}

.hash {
  word-break: break-all;
}

.err-list {
  margin-bottom: 10px;

  .err-line {
    font-size: 12px;
  }
}
</style>
