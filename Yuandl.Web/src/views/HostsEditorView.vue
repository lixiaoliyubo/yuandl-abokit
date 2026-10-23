<script setup lang="ts">

/**
 * Hosts 文件编辑器 —— 解析条目表格编辑（行级生效开关）+ 原文视图 + 保存 + flushdns
 * 保存由宿主完成：管理员直写；否则落临时文件 + UAC copy（用户确认授权）
 */
import { ref, computed, onMounted } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Delete, Plus, RefreshRight } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { HostsReadResult } from '@/types/host'
defineOptions({ name: "debugging-hosts-editor" });

interface HostsEntry {
  key: number
  /** 是否生效（false = 行前有 #，但结构仍有效） */
  enabled: boolean
  ip: string
  domain: string
  /** 行尾注释 */
  comment: string
}

const nativeBridgeAvailable = isDomainAvailable('native')
const raw = ref<HostsReadResult | null>(null)
const loading = ref(false)
const entries = ref<HostsEntry[]>([])
const comments = ref<string[]>([]) // 顶层注释/空行等非条目行按序保留
let keySeq = 1

// ---- 解析 / 序列化 ----
const ENTRY_RE = /^#?\s*([0-9a-fA-F.:]+)\s+([^\s#]+)\s*(?:#\s*(.*))?$/

function parseHosts(text: string): void {
  entries.value = []
  comments.value = []
  for (const line of text.split(/\r?\n/)) {
    const t = line.trim()
    if (!t) {
      comments.value.push('')
      continue
    }
    // 生效条目：非 # 开头；停用条目：# 开头但去掉后仍是 IP+域名结构
    const tryLine = t.startsWith('#') ? t.slice(1).trim() : t
    const m = ENTRY_RE.exec(tryLine)
    if (m && /^[0-9a-fA-F.:]+$/.test(m[1]!)) {
      entries.value.push({
        key: keySeq++,
        enabled: !t.startsWith('#'),
        ip: m[1]!,
        domain: m[2]!,
        comment: m[3] ?? '',
      })
    } else {
      comments.value.push(line)
    }
  }
}

function serialize(): string {
  const lines: string[] = [...comments.value]
  for (const e of entries.value) {
    if (!e.ip.trim() || !e.domain.trim()) continue
    const body = `${e.ip.trim()}\t${e.domain.trim()}${e.comment.trim() ? ' # ' + e.comment.trim() : ''}`
    lines.push(e.enabled ? body : `# ${body}`)
  }
  return lines.join('\r\n') + '\r\n'
}

const activeCount = computed(() => entries.value.filter((e) => e.enabled && e.ip && e.domain).length)

async function load(): Promise<void> {
  if (!nativeBridgeAvailable) return
  loading.value = true
  try {
    raw.value = await hostApi.native.hostsRead()
    parseHosts(raw.value.content)
  } catch (e) {
    ElMessage.error(`读取 hosts 失败：${(e as Error).message}`)
  } finally {
    loading.value = false
  }
}

function addEntry(): void {
  entries.value.push({ key: keySeq++, enabled: true, ip: '127.0.0.1', domain: '', comment: '' })
}

async function save(): Promise<void> {
  if (!raw.value) return
  const content = serialize()
  try {
    await ElMessageBox.confirm(
      `将写入 ${raw.value.path}（${activeCount.value} 条生效映射）。保存后 DNS 解析立即受影响，确定继续？`,
      '保存 hosts',
      { confirmButtonText: '保存', cancelButtonText: '取消', type: 'warning' },
    )
  } catch {
    return
  }
  try {
    const r = await hostApi.native.hostsWrite(content, true)
    if (r.flushError) ElMessage.warning(`已保存，但 flushdns 异常：${r.flushError}`)
    else ElMessage.success(r.flushed ? '已保存并刷新 DNS 缓存' : '已保存')
    await load()
  } catch (e) {
    ElMessage.error(`保存失败：${(e as Error).message}`)
  }
}

function deleteEntry(key: number): void {
  entries.value = entries.value.filter((e) => e.key !== key)
}

onMounted(load)
</script>

<template>
  <div class="hosts-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button :icon="RefreshRight" :loading="loading" @click="load">重新加载</el-button>
        <el-button type="primary" :icon="Plus" @click="addEntry">新增映射</el-button>
        <el-tag :type="raw?.writable ? 'success' : 'warning'" size="small">
          {{ raw?.writable ? '宿主可直接写入' : '保存时将弹 UAC 授权' }}
        </el-tag>
        <span class="dim">{{ raw?.path }}</span>
        <span class="count">生效 {{ activeCount }} / 共 {{ entries.length }}</span>
        <el-button type="warning" class="save-btn" @click="save">保存并刷新 DNS</el-button>
      </div>
    </el-card>

    <el-card v-if="entries.length" shadow="never" class="entries-card">
      <el-table :data="entries" size="default" height="100%" class="entries-table">
        <el-table-column label="生效" width="80">
          <template #default="{ row }">
            <el-switch v-model="row.enabled" size="small" />
          </template>
        </el-table-column>
        <el-table-column label="IP" min-width="160">
          <template #default="{ row }">
            <el-input v-model="row.ip" class="mono" placeholder="127.0.0.1" />
          </template>
        </el-table-column>
        <el-table-column label="域名" min-width="220">
          <template #default="{ row }">
            <el-input v-model="row.domain" class="mono" placeholder="dev.example.com" />
          </template>
        </el-table-column>
        <el-table-column label="备注" min-width="160">
          <template #default="{ row }">
            <el-input v-model="row.comment" placeholder="可选" />
          </template>
        </el-table-column>
        <el-table-column width="60" align="right">
          <template #default="{ row }">
            <el-button :icon="Delete" text size="small" type="danger" @click="deleteEntry(row.key)" />
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card shadow="never" class="raw-card">
      <template #header>
        <div class="head">
          <span>hosts 原文（条目行之外的内容：注释块、空行等保存时原样保留）</span>
          <el-button size="small" @click="load(); parseHosts(raw?.content ?? '')">从原文重建表格</el-button>
        </div>
      </template>
      <el-input v-if="raw" v-model="raw.content" type="textarea" :rows="14" class="mono" spellcheck="false" />
      <el-skeleton v-else :rows="6" animated />
      <div v-if="raw" class="save-raw">
        <el-button type="warning" size="small" @click="save">保存上方原文（不做表格解析）</el-button>
        <span class="dim">表格编辑会以「新增映射」后的表格为准；直接改原文请用此按钮，两种方式二选一</span>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.hosts-page {
  /*
   * 🔴 自适应铺满：原来只有 flex-direction:column，三个卡片按内容自然高度排，
   *    下面留一大截空白。改成纵向 flex 链：
   *    工具条卡固定高，条目表格卡 flex:1 撑满剩余，原文卡固定高。
   */
  display: flex;
  flex-direction: column;
  gap: 14px;
  height: 100%;
  min-height: 0;
  box-sizing: border-box;
}

/* 条目表撑满剩余高度（:deep 让 el-card body 变成可分配高度的 flex 容器） */
.entries-card {
  flex: 1;
  min-height: 240px;
  overflow: hidden;

  :deep(.el-card__body) {
    height: 100%;
    display: flex;
    flex-direction: column;
    min-height: 0;
    box-sizing: border-box;
  }
}

.entries-table {
  flex: 1;
  min-height: 0;
}

/* 原文卡固定收缩：textarea 6 行左右即可滚动，把空间让给条目表 */
.raw-card {
  flex-shrink: 0;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;

  .count {
    color: var(--el-text-color-secondary);
    font-size: 13px;
  }

  .save-btn {
    margin-left: auto;
  }
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: 13px;
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.save-raw {
  margin-top: 10px;
  display: flex;
  align-items: center;
  gap: 10px;
}
</style>
