<script setup lang="ts">
/**
 * 浏览器书签浏览（只读）—— 读 Edge/Chrome 原生 Bookmarks JSON（宿主 file.ReadText），
 * 还原书签树、路径、统计与重复检测；不写入用户自己的书签库（导入请用「书签管理」页）
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { Refresh, FolderOpened, CopyDocument } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'

type Browser = 'edge' | 'chrome'

interface RawNode {
  type: 'url' | 'folder'
  name: string
  url?: string
  date_added?: string
  children?: RawNode[]
}

interface FlatItem {
  path: string
  name: string
  url: string
  added: string
  folder: string
}

const browser = ref<Browser>('edge')
const loading = ref(false)
const errorMsg = ref('')
const items = ref<FlatItem[]>([])
const profiles = ref<string[]>([])
const profile = ref('Default')
const keyword = ref('')
const groupByFolder = ref(true)
/** 分组折叠态：新读到的文件夹默认全部展开，便于一眼扫全 */
const openFolders = ref<string[]>([])

const bridgeOk = isDomainAvailable('native')

/** Chrome 时间戳：微秒（自 1601-01-01） */
function chromeTime(v?: string): string {
  if (!v) return ''
  const n = Number(v)
  if (!Number.isFinite(n) || n <= 0) return ''
  const ms = n / 1000 - 11644473600000
  const d = new Date(ms)
  return Number.isNaN(d.getTime()) ? '' : d.toLocaleString('zh-CN')
}

interface Tree {
  label: string
  path: string
  children?: Tree[]
  count?: number
}

const tree = ref<Tree | null>(null)
const selectedPath = ref('')

function walk(node: RawNode, base: string, out: FlatItem[]): Tree {
  const here = `${base}/${node.name}`
  if (node.type === 'url') {
    out.push({ path: here, name: node.name, url: node.url ?? '', added: chromeTime(node.date_added), folder: base || '(根)' })
    return { label: node.name, path: here }
  }
  const children: Tree[] = (node.children ?? []).map((c) => walk(c, here, out))
  return { label: node.name, path: here, children, count: (node.children ?? []).length }
}

async function load(): Promise<void> {
  if (!bridgeOk) {
    errorMsg.value = '宿主桥接不可用，无法读取本机浏览器书签'
    return
  }
  loading.value = true
  errorMsg.value = ''
  items.value = []
  tree.value = null
  try {
    const local = await hostApi.file.getSpecialFolder('localappdata')
    const dir = browser.value === 'edge' ? 'Microsoft\\Edge' : 'Google\\Chrome'
    const userData = `${local.path}\\${dir}\\User Data`

    // 列出可用 profile 目录（Default / Profile 1 / Profile 2 …）
    // 目录不可读（浏览器未安装 / 权限不足）时退回 Default，读取阶段会给出友好提示
    let profileDirs: string[] = []
    try {
      const list = await hostApi.file.list(userData)
      profileDirs = list.entries
        .filter((e) => e.isDirectory && /^(Default|Profile \d+)$/.test(e.name))
        .map((e) => e.name)
    } catch {
      profileDirs = ['Default']
    }
    profiles.value = profileDirs.length > 0 ? profileDirs : ['Default']
    if (!profiles.value.includes(profile.value)) profile.value = profiles.value[0]

    const path = `${userData}\\${profile.value}\\Bookmarks`
    const r = await hostApi.file.readText(path)
    const json = JSON.parse(r.text) as { roots?: Record<string, RawNode> }
    if (!json.roots) {
      errorMsg.value = '书签文件结构异常（缺少 roots 节点）'
      return
    }

    const out: FlatItem[] = []
    const rootNodes: Tree[] = []
    for (const key of ['bookmark_bar', 'other', 'synced']) {
      const node = json.roots[key]
      if (!node) continue
      const label = key === 'bookmark_bar' ? '书签栏' : key === 'other' ? '其它书签' : '移动端书签'
      rootNodes.push(walk({ ...node, name: label }, '', out))
    }
    tree.value = { label: `${browser.value === 'edge' ? 'Edge' : 'Chrome'} · ${profile.value}`, path: '', children: rootNodes }
    items.value = out
    // 新读到的文件夹默认全部展开，避免每次手动逐个点开
    openFolders.value = Array.from(new Set(out.map((i) => i.folder)))
    ElMessage.success(`已读取 ${out.length} 条书签`)
  } catch (e) {
    const msg = (e as Error).message
    errorMsg.value = /not found|不存在|ENOENT|路径/i.test(msg)
      ? `未找到书签文件（${browser.value === 'edge' ? 'Edge' : 'Chrome'} 可能未安装或该用户下从未使用过）`
      : msg
  } finally {
    loading.value = false
  }
}

const filtered = computed(() => {
  let list = items.value
  if (selectedPath.value) list = list.filter((i) => i.path.startsWith(selectedPath.value))
  const k = keyword.value.trim().toLowerCase()
  if (k) list = list.filter((i) => i.name.toLowerCase().includes(k) || i.url.toLowerCase().includes(k) || i.path.toLowerCase().includes(k))
  return list
})

/** 按文件夹分组视图 */
const grouped = computed(() => {
  const map = new Map<string, FlatItem[]>()
  for (const i of filtered.value) {
    const arr = map.get(i.folder) ?? []
    arr.push(i)
    map.set(i.folder, arr)
  }
  return Array.from(map.entries()).map(([folder, list]) => ({ folder, list }))
})

/** 同 URL 出现多次（导入前清理重复用） */
const duplicates = computed(() => {
  const map = new Map<string, FlatItem[]>()
  for (const i of items.value) {
    const arr = map.get(i.url) ?? []
    arr.push(i)
    map.set(i.url, arr)
  }
  return Array.from(map.entries()).filter(([, v]) => v.length > 1)
})

const domainStats = computed(() => {
  const map = new Map<string, number>()
  for (const i of items.value) {
    try {
      const host = new URL(i.url).hostname.replace(/^www\./, '')
      map.set(host, (map.get(host) ?? 0) + 1)
    } catch {
      /* 跳过非法 URL */
    }
  }
  return Array.from(map.entries())
    .sort((a, b) => b[1] - a[1])
    .slice(0, 12)
})

function selectNode(node: Tree): void {
  selectedPath.value = node.path
}

async function copyUrls(): Promise<void> {
  await navigator.clipboard.writeText(filtered.value.map((i) => i.url).join('\n'))
  ElMessage.success(`已复制 ${filtered.value.length} 条 URL`)
}

function exportCsv(): void {
  const rows = [['名称', 'URL', '文件夹', '添加时间'], ...filtered.value.map((i) => [i.name, i.url, i.folder, i.added])]
  const csv = rows.map((r) => r.map((c) => `"${(c ?? '').replace(/"/g, '""')}"`).join(',')).join('\r\n')
  const blob = new Blob(['\uFEFF' + csv], { type: 'text/csv' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = `${browser.value}-bookmarks.csv`
  a.click()
  URL.revokeObjectURL(a.href)
  ElMessage.success('已导出 CSV')
}
</script>

<template>
  <div class="bb-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-radio-group v-model="browser" size="small" @change="load">
          <el-radio-button value="edge">Edge</el-radio-button>
          <el-radio-button value="chrome">Chrome</el-radio-button>
        </el-radio-group>
        <el-select v-if="profiles.length > 1" v-model="profile" size="small" style="width: 130px" @change="load">
          <el-option v-for="p in profiles" :key="p" :label="p" :value="p" />
        </el-select>
        <el-button type="primary" :icon="Refresh" :loading="loading" @click="load">读取书签</el-button>
        <el-checkbox v-model="groupByFolder" size="small">按文件夹分组</el-checkbox>
        <el-input v-model="keyword" placeholder="搜索名称 / URL / 路径…" clearable style="width: 240px" />
        <el-button :icon="CopyDocument" :disabled="filtered.length === 0" @click="copyUrls">复制 URL</el-button>
        <el-button :icon="FolderOpened" :disabled="filtered.length === 0" @click="exportCsv">导出 CSV</el-button>
        <span class="dim">共 {{ items.length }} 条 · 当前 {{ filtered.length }} 条</span>
      </div>
      <el-alert v-if="errorMsg" :title="errorMsg" type="error" :closable="false" class="mt" />
    </el-card>

    <div class="main" v-if="items.length > 0 || loading">
      <el-card shadow="never" class="tree-card">
        <template #header>
          <div class="hdr">
            <span>书签树</span>
            <el-button size="small" text @click="selectedPath = ''">全部</el-button>
          </div>
        </template>
        <el-tree
          v-if="tree"
          :data="tree.children ?? []"
          node-key="path"
          :props="{ label: 'label', children: 'children' }"
          highlight-current
          default-expand-all
          @node-click="selectNode"
        >
          <template #default="{ data }">
            <span class="node">{{ data.label }}<em v-if="data.count !== undefined">（{{ data.count }}）</em></span>
          </template>
        </el-tree>
      </el-card>

      <div class="right">
        <el-card shadow="never" class="list-card">
          <template v-if="groupByFolder">
            <el-collapse v-model="openFolders">
              <el-collapse-item v-for="g in grouped" :key="g.folder" :name="g.folder">
                <template #title>
                  <span class="folder-title">{{ g.folder }} <em>（{{ g.list.length }}）</em></span>
                </template>
                <div v-for="i in g.list" :key="i.path + i.url" class="row">
                  <span class="nm">{{ i.name }}</span>
                  <span class="url mono">{{ i.url }}</span>
                  <span class="time">{{ i.added }}</span>
                </div>
              </el-collapse-item>
            </el-collapse>
          </template>
          <el-table v-else :data="filtered" size="small" height="100%">
            <el-table-column prop="name" label="名称" width="180" show-overflow-tooltip />
            <el-table-column prop="url" label="URL" min-width="260" show-overflow-tooltip>
              <template #default="{ row }"><span class="mono">{{ row.url }}</span></template>
            </el-table-column>
            <el-table-column prop="folder" label="文件夹" width="200" show-overflow-tooltip />
            <el-table-column prop="added" label="添加时间" width="160" />
          </el-table>
        </el-card>
      </div>
    </div>

    <div class="main" v-if="items.length > 0">
      <el-card shadow="never">
        <template #header>重复 URL（{{ duplicates.length }} 组）</template>
        <div v-if="duplicates.length === 0" class="ok">没有重复书签</div>
        <div v-for="[url, list] in duplicates" :key="url" class="dup">
          <div class="dup-url mono">{{ url }}</div>
          <div v-for="l in list" :key="l.path" class="dup-item">· {{ l.path }}</div>
        </div>
      </el-card>
      <el-card shadow="never">
        <template #header>域名 Top 12</template>
        <div v-for="[host, n] in domainStats" :key="host" class="stat">
          <span class="mono">{{ host }}</span>
          <el-progress
            :percentage="Math.round((n / (domainStats[0]?.[1] ?? 1)) * 100)"
            :show-text="false"
            :stroke-width="8"
            class="bar"
          />
          <span class="num">{{ n }}</span>
        </div>
      </el-card>
    </div>

    <el-card v-if="!items.length && !loading && !errorMsg" shadow="never">
      <div class="tips">
        <p>本页<b>只读</b>查看 Edge / Chrome 原生书签（含书签栏/其它书签/移动端书签三层树），不会写入你的书签库。</p>
        <ul>
          <li>读取路径：<span class="mono">%LOCALAPPDATA%\Microsoft\Edge\User Data\&lt;Profile&gt;\Bookmarks</span></li>
          <li>想把书签存进本工具的书签库，请去「书签管理」页用「导入」功能</li>
          <li>Firefox 书签在 places.sqlite（SQLite），本页暂不支持</li>
        </ul>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.bb-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .dim {
    margin-left: auto;
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }
}

.main {
  display: grid;
  grid-template-columns: 300px 1fr;
  gap: 12px;
  align-items: start;
}

.tree-card {
  :deep(.el-card__body) {
    max-height: 420px;
    overflow: auto;
  }
}

.hdr {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.node {
  font-size: 13px;

  em {
    font-style: normal;
    color: var(--el-text-color-placeholder);
  }
}

.list-card {
  min-height: 420px;

  :deep(.el-card__body) {
    max-height: 520px;
    overflow: auto;
  }

  .row {
    display: flex;
    gap: 12px;
    padding: 5px 8px;
    border-bottom: 1px dashed var(--el-border-color-lighter);
    font-size: 13px;

    .nm {
      width: 170px;
      flex-shrink: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .url {
      flex: 1;
      min-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      color: var(--el-color-primary);
    }

    .time {
      width: 150px;
      flex-shrink: 0;
      color: var(--el-text-color-placeholder);
      font-size: 12px;
    }
  }
}

.folder-title {
  font-size: 13px;

  em {
    font-style: normal;
    color: var(--el-text-color-placeholder);
  }
}

.dup {
  padding: 6px 0;
  border-bottom: 1px dashed var(--el-border-color-lighter);

  .dup-url {
    font-size: 12px;
    color: var(--el-color-danger);
    word-break: break-all;
  }

  .dup-item {
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }
}

.stat {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 4px 0;
  font-size: 12px;

  .mono {
    width: 160px;
    flex-shrink: 0;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .bar {
    flex: 1;
  }

  .num {
    width: 32px;
    text-align: right;
    color: var(--el-text-color-secondary);
  }
}

.ok {
  font-size: 13px;
  color: var(--el-color-success);
}

.mono {
  font-family: Consolas, monospace;
  font-size: 12px;
}

.mt {
  margin-top: 10px;
}

.tips {
  font-size: 13px;
  line-height: 1.9;
  color: var(--el-text-color-secondary);

  ul {
    padding-left: 18px;
    margin: 6px 0 0;
  }
}
</style>
