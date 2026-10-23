<script setup lang="ts">
/**
 * 大文件切分 / 合并 —— 走宿主 FileSplitService（几十 GB 也不吃内存）
 * ----------------------------------------------------------------------------
 * 两个 Tab：切分（一个文件 → 多个 .partNNN + 清单）与合并（分片组 → 原文件 + SHA-256 校验）。
 */
import { ref, computed } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { FolderOpened, Scissor, Refresh, CopyDocument, FolderAdd } from '@element-plus/icons-vue'
import { fileSplit, hostApi, isDomainAvailable } from '@/api/host'
import type { FileSplitProbeResult, FileSplitResult, FileSplitGroup, FileSplitMergeResult } from '@/types/host'

const tab = ref<'split' | 'merge'>('split')
const busy = ref(false)
const bridgeOk = isDomainAvailable('native')

/* ---------------- 切分 ---------------- */

const source = ref<FileSplitProbeResult | null>(null)
const mode = ref<'size' | 'count'>('size')
const partMb = ref(512)
const partCount = ref(4)
const outDir = ref('')
const computeHash = ref(true)
const splitResult = ref<FileSplitResult | null>(null)

const estimatedParts = computed(() => {
  if (!source.value?.exists) return 0
  const size = source.value.size
  if (mode.value === 'count') return Math.max(2, partCount.value)
  const bytes = Math.max(4096, partMb.value) * 1024 * 1024
  return Math.max(2, Math.ceil(size / bytes))
})

const estimatedPartSize = computed(() => {
  if (!source.value?.exists || estimatedParts.value === 0) return '—'
  return formatBytes(Math.ceil(source.value.size / estimatedParts.value))
})

async function pickSource(): Promise<void> {
  if (!bridgeOk) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  try {
    const r = await hostApi.file.pickOpen({ title: '选择要大文件切分的源文件' })
    if (r.canceled || r.paths.length === 0) return
    busy.value = true
    const probe = await fileSplit.probe(r.paths[0])
    if (!probe.exists) {
      ElMessage.warning(probe.error || '文件不存在')
      return
    }
    source.value = probe
    splitResult.value = null
    outDir.value = r.paths[0].replace(/[\\/][^\\/]+$/, '')
    // 建议块大小：能整除成 2–16 份的 2 的幂（MB），否则用默认 512
    partMb.value = 512
    partCount.value = probe.suggestedParts
    ElMessage.success(`${probe.fileName} · ${probe.sizeText}`)
  } catch (e) {
    ElMessage.error(`读取失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

async function pickOutDir(): Promise<void> {
  try {
    const r = await hostApi.file.pickFolder({ title: '选择分片输出目录' })
    if (!r.canceled && r.path) outDir.value = r.path
  } catch (e) {
    ElMessage.error((e as Error).message)
  }
}

async function doSplit(): Promise<void> {
  if (!source.value?.exists) return
  const value = mode.value === 'count' ? partCount.value : partMb.value
  if (mode.value === 'count' && (value < 2 || value > 4096)) {
    ElMessage.warning('份数需在 2–4096 之间')
    return
  }
  if (mode.value === 'size' && value < 0.004) {
    ElMessage.warning('每块至少 4 KB')
    return
  }
  try {
    await ElMessageBox.confirm(
      `将把 ${source.value.sizeText} 切分为约 ${estimatedParts.value} 片，输出到：\n${outDir.value || '（与源文件同目录）'}`,
      '确认切分',
      { confirmButtonText: '开始切分', cancelButtonText: '取消' },
    )
  } catch {
    return
  }

  busy.value = true
  try {
    const r = await fileSplit.split(source.value.path, mode.value, value, outDir.value, computeHash.value)
    if (r.error) {
      ElMessage.error(r.error)
      return
    }
    splitResult.value = r
    ElMessage.success(`已切分 ${r.partCount} 片，耗时 ${(r.elapsedMs / 1000).toFixed(1)}s`)
  } catch (e) {
    ElMessage.error(`切分失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

async function copyManifestPath(): Promise<void> {
  if (!splitResult.value) return
  await navigator.clipboard.writeText(splitResult.value.manifestPath)
  ElMessage.success('已复制清单路径')
}

/* ---------------- 合并 ---------------- */

const scanDir = ref('')
const groups = ref<FileSplitGroup[]>([])
const mergeResult = ref<FileSplitMergeResult | null>(null)

async function pickScanDir(): Promise<void> {
  try {
    const r = await hostApi.file.pickFolder({ title: '选择包含分片的目录' })
    if (r.canceled || !r.path) return
    scanDir.value = r.path
    await scanGroups()
  } catch (e) {
    ElMessage.error((e as Error).message)
  }
}

async function scanGroups(): Promise<void> {
  if (!scanDir.value) return
  busy.value = true
  try {
    const r = await fileSplit.list(scanDir.value)
    groups.value = r.groups
    if (r.groups.length === 0) ElMessage.info('该目录下没有找到带清单的分片组')
  } catch (e) {
    ElMessage.error(`扫描失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

async function pickFirstPart(): Promise<void> {
  try {
    const r = await hostApi.file.pickOpen({ title: '选择任一分片文件（如 xxx.part001）' })
    if (r.canceled || r.paths.length === 0) return
    await doMerge(r.paths[0], '')
  } catch (e) {
    ElMessage.error((e as Error).message)
  }
}

async function mergeGroup(group: FileSplitGroup): Promise<void> {
  if (!group.complete) {
    ElMessage.warning(`分片不完整（${group.presentCount}/${group.partCount}），无法合并`)
    return
  }
  const outputDir = group.directory
  await doMerge(`${group.directory}\\${group.fileName}.part001`, `${outputDir}\\${group.fileName}`)
}

async function doMerge(firstPart: string, output: string): Promise<void> {
  busy.value = true
  try {
    const r = await fileSplit.merge(firstPart, output)
    if (r.error) {
      ElMessage.error(r.error)
      return
    }
    mergeResult.value = r
    if (r.originalHash) {
      if (r.hashMatched) {
        ElMessage.success(`合并完成，SHA-256 校验一致（${formatBytes(r.size)}）`)
      } else {
        ElMessage.error('合并完成但 SHA-256 不一致，请检查分片是否被改动过')
      }
    } else {
      ElMessage.success(`合并完成（${formatBytes(r.size)}），清单未记录哈希，未做校验`)
    }
  } catch (e) {
    ElMessage.error(`合并失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

function formatBytes(bytes: number): string {
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let index = 0
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024
    index++
  }
  return index === 0 ? `${value} B` : `${value.toFixed(2)} ${units[index]}`
}
</script>

<template>
  <div class="fs-page">
    <el-card shadow="never">
      <el-tabs v-model="tab">
        <el-tab-pane label="切分" name="split" />
        <el-tab-pane label="合并" name="merge" />
      </el-tabs>
      <el-alert
        v-if="!bridgeOk"
        type="error"
        :closable="false"
        title="宿主桥接不可用：本页需要宿主按字节读写磁盘，无法在前端完成"
      />
    </el-card>

    <!-- 切分 -->
    <template v-if="tab === 'split'">
      <el-card shadow="never">
        <div class="toolbar">
          <el-button type="primary" :icon="FolderOpened" :loading="busy" @click="pickSource">选择源文件</el-button>
          <span v-if="source" class="file-info">
            <b>{{ source.fileName }}</b>
            <span class="mono">{{ source.sizeText }}</span>
            <span class="dim mono">{{ source.path }}</span>
          </span>
          <span v-else class="dim">未选择文件</span>
        </div>

        <el-form v-if="source?.exists" label-width="110px" class="mt">
          <el-form-item label="切分方式">
            <el-radio-group v-model="mode" size="small">
              <el-radio-button value="size">按块大小</el-radio-button>
              <el-radio-button value="count">按份数均分</el-radio-button>
            </el-radio-group>
          </el-form-item>
          <el-form-item v-if="mode === 'size'" label="每块大小">
            <el-input-number v-model="partMb" :min="0.004" :max="102400" :step="64" controls-position="right" style="width: 160px" />
            <span class="unit">MB</span>
          </el-form-item>
          <el-form-item v-else label="分成份数">
            <el-input-number v-model="partCount" :min="2" :max="4096" :step="1" controls-position="right" style="width: 160px" />
            <span class="unit">份</span>
          </el-form-item>
          <el-form-item label="输出目录">
            <el-input v-model="outDir" placeholder="留空则与源文件同目录" style="width: 420px" clearable />
            <el-button :icon="FolderAdd" class="ml" @click="pickOutDir">选择</el-button>
          </el-form-item>
          <el-form-item label="记录校验值">
            <el-switch v-model="computeHash" />
            <span class="dim ml">
              计算 SHA-256 写入清单，合并时自动校验完整性（几十 GB 文件会多读一遍，耗时翻倍）
            </span>
          </el-form-item>
          <el-form-item label="预计">
            <span class="mono">{{ estimatedParts }} 片 × 约 {{ estimatedPartSize }}</span>
          </el-form-item>
          <el-form-item>
            <el-button type="primary" :icon="Scissor" :loading="busy" @click="doSplit">开始切分</el-button>
          </el-form-item>
        </el-form>
      </el-card>

      <el-card v-if="splitResult" shadow="never">
        <template #header>
          <div class="hdr">
            <span>
              切分完成 · {{ splitResult.partCount }} 片 · 耗时 {{ (splitResult.elapsedMs / 1000).toFixed(2) }}s
            </span>
            <el-button size="small" :icon="CopyDocument" @click="copyManifestPath">复制清单路径</el-button>
          </div>
        </template>
        <div class="meta">
          <div class="row"><label>源文件</label><span class="mono">{{ splitResult.sourcePath }}</span></div>
          <div class="row"><label>原始大小</label><span class="mono">{{ formatBytes(splitResult.sourceSize) }}</span></div>
          <div class="row">
            <label>SHA-256</label>
            <span class="mono">{{ splitResult.sourceHash || '（未计算）' }}</span>
          </div>
          <div class="row"><label>清单文件</label><span class="mono">{{ splitResult.manifestPath }}</span></div>
        </div>
        <el-table :data="splitResult.parts" size="small" max-height="320">
          <el-table-column prop="index" label="#" width="60" />
          <el-table-column prop="fileName" label="分片文件名" min-width="220">
            <template #default="{ row }"><span class="mono">{{ row.fileName }}</span></template>
          </el-table-column>
          <el-table-column prop="sizeText" label="大小" width="110" />
        </el-table>
      </el-card>

      <el-card v-else shadow="never">
        <div class="tips">
          <p><b>规则说明</b></p>
          <ul>
            <li>分片命名为 <span class="mono">原文件名.part001 / .part002 …</span>，同目录生成 <span class="mono">原文件名.splitinfo.json</span> 清单</li>
            <li>严格按<b>字节</b>切分，不做编码假设 —— 文本多字节字符不会被切开，合并后与原始文件逐字节一致</li>
            <li>开启「记录校验值」后，合并时自动重算 SHA-256 比对，能发现分片损坏或被改动</li>
            <li>单文件上限取决于磁盘；分片数上限 4096（防止误设 1 KB 切出十万片）</li>
          </ul>
        </div>
      </el-card>
    </template>

    <!-- 合并 -->
    <template v-else>
      <el-card shadow="never">
        <div class="toolbar">
          <el-button :icon="Refresh" :loading="busy" @click="pickScanDir">扫描目录里的分片组</el-button>
          <el-button :icon="FolderOpened" @click="pickFirstPart">直接选一个分片文件合并</el-button>
          <span v-if="scanDir" class="dim mono">{{ scanDir }}</span>
        </div>
      </el-card>

      <el-card v-if="groups.length > 0" shadow="never">
        <template #header>找到 {{ groups.length }} 个分片组</template>
        <el-table :data="groups" size="small">
          <el-table-column prop="fileName" label="原始文件名" min-width="200" show-overflow-tooltip />
          <el-table-column label="原始大小" width="110">
            <template #default="{ row }"><span class="mono">{{ row.sizeText }}</span></template>
          </el-table-column>
          <el-table-column label="分片" width="110">
            <template #default="{ row }">
              <span :class="row.complete ? 'ok' : 'bad'" class="mono">{{ row.presentCount }}/{{ row.partCount }}</span>
            </template>
          </el-table-column>
          <el-table-column prop="createdTime" label="切分时间" width="165" />
          <el-table-column label="校验" width="90">
            <template #default="{ row }">
              <el-tag :type="row.sourceHash ? 'success' : 'info'" size="small" effect="plain">
                {{ row.sourceHash ? '有' : '无' }}
              </el-tag>
            </template>
          </el-table-column>
          <el-table-column width="110" align="right">
            <template #default="{ row }">
              <el-button size="small" type="primary" text :disabled="!row.complete || busy" @click="mergeGroup(row)">
                合并
              </el-button>
            </template>
          </el-table-column>
        </el-table>
      </el-card>

      <el-card v-if="mergeResult" shadow="never">
        <template #header>合并结果</template>
        <div class="meta">
          <div class="row"><label>输出文件</label><span class="mono">{{ mergeResult.outputPath }}</span></div>
          <div class="row"><label>大小</label><span class="mono">{{ formatBytes(mergeResult.size) }}</span></div>
          <div class="row"><label>分片数</label><span class="mono">{{ mergeResult.partCount }}</span></div>
          <div class="row">
            <label>SHA-256</label>
            <span class="mono">{{ mergeResult.hash || '（清单未记录，未计算）' }}</span>
          </div>
          <div v-if="mergeResult.originalHash" class="row">
            <label>校验结果</label>
            <span :class="mergeResult.hashMatched ? 'ok' : 'bad'">
              {{ mergeResult.hashMatched ? '✓ 与清单记录一致' : '✗ 不一致，分片可能已损坏或被改动' }}
            </span>
          </div>
          <div class="row"><label>耗时</label><span class="mono">{{ (mergeResult.elapsedMs / 1000).toFixed(2) }}s</span></div>
        </div>
      </el-card>

      <el-card v-if="groups.length === 0" shadow="never">
        <div class="tips">
          <p><b>怎么合并</b></p>
          <ul>
            <li>推荐「扫描目录里的分片组」：自动读清单，展示完整性并一键合并</li>
            <li>也可以「直接选一个分片文件」：任选一片即可，按清单或文件名序号自动找齐其余分片</li>
            <li>输出文件名默认取清单里记录的原始文件名；若与某片同名会被拒绝，避免边读边写自我覆盖</li>
            <li>没有清单时按 <span class="mono">.partN</span> 数字序号升序拼接</li>
          </ul>
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
.fs-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.file-info {
  display: flex;
  align-items: baseline;
  gap: 10px;
  font-size: 13px;
  min-width: 0;

  .mono {
    font-family: Consolas, monospace;
    font-size: 12px;
  }
}

.hdr {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-size: 13px;
}

.meta {
  margin-bottom: 12px;

  .row {
    display: flex;
    gap: 12px;
    font-size: 13px;
    line-height: 2;
    word-break: break-all;

    label {
      width: 90px;
      flex-shrink: 0;
      color: var(--el-text-color-secondary);
    }
  }
}

.unit {
  margin-left: 8px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.dim {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: Consolas, monospace;
  font-size: 12px;
}

.ok {
  color: var(--el-color-success);
}

.bad {
  color: var(--el-color-danger);
}

.ml {
  margin-left: 8px;
}

.mt {
  margin-top: 12px;
}

.tips {
  font-size: 13px;
  line-height: 1.9;
  color: var(--el-text-color-secondary);

  p {
    margin: 0 0 6px;
  }

  ul {
    padding-left: 18px;
    margin: 0;
  }
}
</style>
