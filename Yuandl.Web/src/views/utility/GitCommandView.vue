<script setup lang="ts">
/**
 * Git 命令构建器 —— 纯前端：按场景填参数生成命令，危险操作显式标红。
 *
 * 🔴 场景表只存「命令模板 + 词条 key」，不存翻译结果：
 *    否则运行时切语言会留下旧语言的快照。
 * 🔴 命令里的分支名/哈希是用户数据，不加引号；提交说明含空格时才加双引号。
 */
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, RefreshLeft, Search } from '@element-plus/icons-vue'

defineOptions({ name: 'utility-git-command' })

const { t } = useI18n()

/** 一行输出：命令本体 + 可选说明（说明走词条，避免把中文写进数据表） */
interface CmdLine {
  cmd: string
  noteKey?: string
}

/** 参数定义 */
interface ParamDef {
  /** 字段名，参与 build 里取值 */
  key: string
  /** 参数名（走 pages.gitCommand.p.* 词条） */
  labelKey: string
  /** 默认值：示例数据，不是文案 */
  value: string
  /** 数字输入用 number，其它用 text */
  kind?: 'text' | 'number'
  /** 输入框宽度（ch） */
  width?: number
}

/** 场景分组 */
type Group = 'undo' | 'stash' | 'transfer' | 'rescue'

/** 场景定义 */
interface Scenario {
  key: string
  group: Group
  /** 0 安全 / 1 改写历史或改动工作区 / 2 破坏性、可能不可恢复 */
  risk: 0 | 1 | 2
  /** 场景名词条 */
  nameKey: string
  params: ParamDef[]
  /** 由参数拼出命令 */
  build: (v: Record<string, string>) => CmdLine[]
}

/** 取正整数参数（非法回落到 1，避免拼出 HEAD~0 或 NaN） */
function posInt(raw: string): number {
  const value = Number.parseInt(raw, 10)
  return Number.isFinite(value) && value > 0 ? value : 1
}

/** 给可能含空格的文本加双引号（内部双引号转义） */
function quote(raw: string): string {
  const text = raw.trim()
  if (!text) {
    return '""'
  }
  return `"${text.replace(/"/g, '\\"')}"`
}

/** 通用参数：提交数量 */
const P_COUNT = (value = '1'): ParamDef => ({
  key: 'count',
  labelKey: 'pages.gitCommand.p.count',
  value,
  kind: 'number',
  width: 7,
})

/** 通用参数：提交哈希 */
const P_HASH = (value = 'a1b2c3d'): ParamDef => ({
  key: 'hash',
  labelKey: 'pages.gitCommand.p.hash',
  value,
  width: 14,
})

/** 通用参数：文件路径 */
const P_FILE = (value = 'src/App.vue'): ParamDef => ({
  key: 'file',
  labelKey: 'pages.gitCommand.p.file',
  value,
  width: 26,
})

/** 通用参数：分支名 */
const P_BRANCH = (value = 'feature/login'): ParamDef => ({
  key: 'branch',
  labelKey: 'pages.gitCommand.p.branch',
  value,
  width: 20,
})

/**
 * 全部场景。命令是 Git 官方语法，不翻译；只有场景名与说明走词条。
 */
const SCENARIOS: Scenario[] = [
  /* ------------------------------ 撤销与修正 ------------------------------ */
  {
    key: 'undoKeep',
    group: 'undo',
    risk: 0,
    nameKey: 'pages.gitCommand.s.undoKeep',
    params: [P_COUNT()],
    build: (v) => [
      { cmd: `git reset --soft HEAD~${posInt(v.count)}`, noteKey: 'pages.gitCommand.n.undoKeep' },
    ],
  },
  {
    key: 'undoUnstage',
    group: 'undo',
    risk: 1,
    nameKey: 'pages.gitCommand.s.undoUnstage',
    params: [P_COUNT()],
    build: (v) => [
      { cmd: `git reset HEAD~${posInt(v.count)}`, noteKey: 'pages.gitCommand.n.undoUnstage' },
    ],
  },
  {
    key: 'undoDiscard',
    group: 'undo',
    risk: 2,
    nameKey: 'pages.gitCommand.s.undoDiscard',
    params: [P_COUNT()],
    build: (v) => [
      { cmd: `git reset --hard HEAD~${posInt(v.count)}`, noteKey: 'pages.gitCommand.n.undoDiscard' },
    ],
  },
  {
    key: 'amend',
    group: 'undo',
    risk: 1,
    nameKey: 'pages.gitCommand.s.amend',
    params: [
      { key: 'message', labelKey: 'pages.gitCommand.p.message', value: '', width: 30 },
    ],
    build: (v) => {
      const message = v.message.trim()
      return [
        { cmd: 'git add -A' },
        {
          cmd: message ? `git commit --amend -m ${quote(message)}` : 'git commit --amend --no-edit',
          noteKey: 'pages.gitCommand.n.amend',
        },
      ]
    },
  },
  {
    key: 'restoreFile',
    group: 'undo',
    risk: 1,
    nameKey: 'pages.gitCommand.s.restoreFile',
    params: [P_FILE()],
    build: (v) => [
      { cmd: `git restore ${v.file.trim()}` },
      { cmd: `git restore --staged ${v.file.trim()}`, noteKey: 'pages.gitCommand.n.restoreFile' },
    ],
  },

  /* ------------------------------ 暂存与恢复 ------------------------------ */
  {
    key: 'stashPush',
    group: 'stash',
    risk: 0,
    nameKey: 'pages.gitCommand.s.stashPush',
    params: [
      { key: 'message', labelKey: 'pages.gitCommand.p.message', value: '', width: 26 },
      {
        key: 'untracked',
        labelKey: 'pages.gitCommand.p.untracked',
        value: 'yes',
        kind: 'text',
        width: 6,
      },
    ],
    build: (v) => {
      const parts = ['git stash push']
      if (v.untracked === 'yes') {
        parts.push('-u')
      }
      const message = v.message.trim()
      if (message) {
        parts.push(`-m ${quote(message)}`)
      }
      return [{ cmd: parts.join(' '), noteKey: 'pages.gitCommand.n.stashPush' }]
    },
  },
  {
    key: 'stashList',
    group: 'stash',
    risk: 0,
    nameKey: 'pages.gitCommand.s.stashList',
    params: [],
    build: () => [{ cmd: 'git stash list', noteKey: 'pages.gitCommand.n.stashList' }],
  },
  {
    key: 'stashPop',
    group: 'stash',
    risk: 1,
    nameKey: 'pages.gitCommand.s.stashPop',
    params: [{ key: 'index', labelKey: 'pages.gitCommand.p.index', value: '0', kind: 'number', width: 6 }],
    build: (v) => [
      {
        cmd: `git stash pop stash@{${Math.max(0, Number.parseInt(v.index, 10) || 0)}}`,
        noteKey: 'pages.gitCommand.n.stashPop',
      },
    ],
  },
  {
    key: 'stashDrop',
    group: 'stash',
    risk: 2,
    nameKey: 'pages.gitCommand.s.stashDrop',
    params: [{ key: 'index', labelKey: 'pages.gitCommand.p.index', value: '0', kind: 'number', width: 6 }],
    build: (v) => [
      {
        cmd: `git stash drop stash@{${Math.max(0, Number.parseInt(v.index, 10) || 0)}}`,
        noteKey: 'pages.gitCommand.n.stashDrop',
      },
    ],
  },
  {
    key: 'stashBranch',
    group: 'stash',
    risk: 0,
    nameKey: 'pages.gitCommand.s.stashBranch',
    params: [{ key: 'branch', labelKey: 'pages.gitCommand.p.branch', value: 'hotfix/cache', width: 20 }],
    build: (v) => [
      { cmd: `git stash branch ${v.branch.trim()}`, noteKey: 'pages.gitCommand.n.stashBranch' },
    ],
  },

  /* ------------------------------ 提交搬运 ------------------------------ */
  {
    key: 'cherryPick',
    group: 'transfer',
    risk: 1,
    nameKey: 'pages.gitCommand.s.cherryPick',
    params: [P_HASH()],
    build: (v) => [{ cmd: `git cherry-pick ${v.hash.trim()}` }],
  },
  {
    key: 'cherryPickRange',
    group: 'transfer',
    risk: 2,
    nameKey: 'pages.gitCommand.s.cherryPickRange',
    params: [
      { key: 'from', labelKey: 'pages.gitCommand.p.from', value: 'a1b2c3d', width: 12 },
      { key: 'to', labelKey: 'pages.gitCommand.p.to', value: 'e4f5g6h', width: 12 },
    ],
    build: (v) => [
      {
        cmd: `git cherry-pick ${v.from.trim()}^..${v.to.trim()}`,
        noteKey: 'pages.gitCommand.n.cherryPickRange',
      },
    ],
  },
  {
    key: 'rebaseOnto',
    group: 'transfer',
    risk: 2,
    nameKey: 'pages.gitCommand.s.rebaseOnto',
    params: [
      { key: 'target', labelKey: 'pages.gitCommand.p.target', value: 'origin/main', width: 20 },
    ],
    build: (v) => [
      { cmd: 'git fetch --all --prune' },
      { cmd: `git rebase ${v.target.trim()}`, noteKey: 'pages.gitCommand.n.rebaseOnto' },
    ],
  },
  {
    key: 'rebaseSquash',
    group: 'transfer',
    risk: 1,
    nameKey: 'pages.gitCommand.s.rebaseSquash',
    params: [P_COUNT('3')],
    build: (v) => [
      {
        cmd: `git rebase -i HEAD~${posInt(v.count)}`,
        noteKey: 'pages.gitCommand.n.rebaseSquash',
      },
    ],
  },
  {
    key: 'revert',
    group: 'transfer',
    risk: 1,
    nameKey: 'pages.gitCommand.s.revert',
    params: [P_HASH()],
    build: (v) => [
      { cmd: `git revert ${v.hash.trim()}`, noteKey: 'pages.gitCommand.n.revert' },
      { cmd: `git revert -m 1 ${v.hash.trim()}`, noteKey: 'pages.gitCommand.n.revertMerge' },
    ],
  },

  /* ------------------------------ 救援与清理 ------------------------------ */
  {
    key: 'reflog',
    group: 'rescue',
    risk: 0,
    nameKey: 'pages.gitCommand.s.reflog',
    params: [],
    build: () => [{ cmd: 'git reflog -n 30', noteKey: 'pages.gitCommand.n.reflog' }],
  },
  {
    key: 'rescueBranch',
    group: 'rescue',
    risk: 0,
    nameKey: 'pages.gitCommand.s.rescueBranch',
    params: [P_HASH('HEAD@{3}'), P_BRANCH('rescue/branch')],
    build: (v) => [
      { cmd: 'git reflog' },
      {
        cmd: `git branch ${v.branch.trim()} ${quote(v.hash.trim())}`,
        noteKey: 'pages.gitCommand.n.rescueBranch',
      },
    ],
  },
  {
    key: 'recoverFile',
    group: 'rescue',
    risk: 1,
    nameKey: 'pages.gitCommand.s.recoverFile',
    params: [P_FILE(), P_HASH('HEAD~1')],
    build: (v) => [
      { cmd: `git log --oneline --all -- ${v.file.trim()}` },
      {
        cmd: `git checkout ${v.hash.trim()} -- ${v.file.trim()}`,
        noteKey: 'pages.gitCommand.n.recoverFile',
      },
    ],
  },
  {
    key: 'fileHistory',
    group: 'rescue',
    risk: 0,
    nameKey: 'pages.gitCommand.s.fileHistory',
    params: [P_FILE()],
    build: (v) => [
      { cmd: `git log --follow -p -- ${v.file.trim()}`, noteKey: 'pages.gitCommand.n.fileHistory' },
    ],
  },
  {
    key: 'deleteMerged',
    group: 'rescue',
    risk: 2,
    nameKey: 'pages.gitCommand.s.deleteMerged',
    params: [
      { key: 'mergedInto', labelKey: 'pages.gitCommand.p.mergedInto', value: 'main', width: 14 },
    ],
    build: (v) => [
      { cmd: `git branch --merged ${v.mergedInto.trim()}` },
      { cmd: 'git branch -d <branch-name>', noteKey: 'pages.gitCommand.n.deleteMerged' },
    ],
  },
  {
    key: 'cleanUntracked',
    group: 'rescue',
    risk: 2,
    nameKey: 'pages.gitCommand.s.cleanUntracked',
    params: [],
    build: () => [
      { cmd: 'git clean -nd' },
      { cmd: 'git clean -fd', noteKey: 'pages.gitCommand.n.cleanUntracked' },
    ],
  },
  {
    key: 'syncFork',
    group: 'rescue',
    risk: 2,
    nameKey: 'pages.gitCommand.s.syncFork',
    params: [
      { key: 'upstreamUrl', labelKey: 'pages.gitCommand.p.upstreamUrl', value: 'https://github.com/owner/repo.git', width: 34 },
      { key: 'branch', labelKey: 'pages.gitCommand.p.branch', value: 'main', width: 14 },
    ],
    build: (v) => [
      { cmd: `git remote add upstream ${v.upstreamUrl.trim()}` },
      { cmd: 'git fetch upstream' },
      { cmd: `git checkout ${v.branch.trim()}` },
      { cmd: `git reset --hard upstream/${v.branch.trim()}` },
      {
        cmd: `git push origin ${v.branch.trim()} --force-with-lease`,
        noteKey: 'pages.gitCommand.n.syncFork',
      },
    ],
  },
]

/** 分组展示顺序 */
const GROUPS: Group[] = ['undo', 'stash', 'transfer', 'rescue']

const keyword = ref('')
const activeKey = ref(SCENARIOS[0].key)
/** 当前场景的参数值（切场景时整体重置为该场景默认值） */
const form = ref<Record<string, string>>({})

const active = computed(() => SCENARIOS.find((s) => s.key === activeKey.value) ?? SCENARIOS[0])

/** 搜索过滤后的分组结果（按场景名的当前语言文本匹配） */
const grouped = computed(() => {
  const word = keyword.value.trim().toLowerCase()
  return GROUPS.map((group) => ({
    group,
    items: SCENARIOS.filter(
      (s) => s.group === group && (!word || t(s.nameKey).toLowerCase().includes(word)),
    ),
  })).filter((g) => g.items.length > 0)
})

/** 命令输出行 */
const lines = computed<CmdLine[]>(() => active.value.build(form.value))

/** 纯命令文本（复制用；注释行带 # 前缀，粘进终端不会被当命令执行） */
const commandText = computed(() =>
  lines.value
    .map((line) => (line.noteKey ? `# ${t(line.noteKey)}\n${line.cmd}` : line.cmd))
    .join('\n'),
)

/** 重置当前场景的参数为默认值 */
function resetForm(): void {
  const next: Record<string, string> = {}
  for (const param of active.value.params) {
    next[param.key] = param.value
  }
  form.value = next
}

/** 切换场景 */
function selectScenario(key: string): void {
  activeKey.value = key
}

/** 恢复默认参数 */
function restoreDefaults(): void {
  resetForm()
}

/** 复制全部命令 */
async function copyCommand(): Promise<void> {
  await navigator.clipboard.writeText(commandText.value)
  ElMessage.success(t('pages.gitCommand.copied'))
}

/** 复制单行命令（说明行不复制） */
async function copyLine(cmd: string): Promise<void> {
  await navigator.clipboard.writeText(cmd)
  ElMessage.success(t('pages.gitCommand.copied'))
}

/** 风险等级对应的标签类型 */
function riskTagType(risk: number): 'info' | 'warning' | 'danger' {
  if (risk === 2) {
    return 'danger'
  }
  return risk === 1 ? 'warning' : 'info'
}

/** 风险等级对应的词条 */
function riskLabelKey(risk: number): string {
  if (risk === 2) {
    return 'pages.gitCommand.risk2'
  }
  return risk === 1 ? 'pages.gitCommand.risk1' : 'pages.gitCommand.risk0'
}

/** 首次加载与切场景都要重置参数（watch 而非 onMounted：切场景也要触发） */
watch(activeKey, resetForm, { immediate: true })
</script>

<template>
  <div class="git-page">
    <div class="main">
      <el-card shadow="never" class="left">
        <template #header>
          <div class="list-head">
            <span>{{ t('pages.gitCommand.listTitle') }}</span>
            <el-input
              v-model="keyword"
              size="small"
              :prefix-icon="Search"
              :placeholder="t('pages.gitCommand.search')"
              class="search"
              clearable
            />
          </div>
        </template>

        <div class="groups">
          <div v-for="g in grouped" :key="g.group" class="group">
            <div class="group-name">{{ t(`pages.gitCommand.g.${g.group}`) }}</div>
            <div
              v-for="item in g.items"
              :key="item.key"
              class="item"
              :class="{ on: item.key === activeKey }"
              @click="selectScenario(item.key)"
            >
              <span class="name">{{ t(item.nameKey) }}</span>
              <span v-if="item.risk === 2" class="dot danger" />
              <span v-else-if="item.risk === 1" class="dot warn" />
            </div>
          </div>

          <div v-if="grouped.length === 0" class="empty">{{ t('pages.gitCommand.noMatch') }}</div>
        </div>
      </el-card>

      <el-card shadow="never" class="right">
        <template #header>
          <div class="detail-head">
            <span class="title">{{ t(active.nameKey) }}</span>
            <el-tag :type="riskTagType(active.risk)" size="small" effect="plain">
              {{ t(riskLabelKey(active.risk)) }}
            </el-tag>
          </div>
        </template>

        <div class="params">
          <div v-if="active.params.length === 0" class="no-param">
            {{ t('pages.gitCommand.noParam') }}
          </div>
          <div v-for="p in active.params" :key="p.key" class="param">
            <span class="lb">{{ t(p.labelKey) }}</span>
            <el-input
              v-if="p.kind === 'number'"
              v-model="form[p.key]"
              size="small"
              type="number"
              :min="0"
              :style="{ width: `${p.width ?? 8}ch` }"
              class="mono"
            />
            <el-input
              v-else
              v-model="form[p.key]"
              size="small"
              :style="{ width: `${p.width ?? 20}ch` }"
              class="mono"
            />
          </div>
          <el-button v-if="active.params.length" link type="primary" size="small" :icon="RefreshLeft" @click="restoreDefaults">
            {{ t('pages.gitCommand.reset') }}
          </el-button>
        </div>

        <div class="out-head">
          <span class="lb">{{ t('pages.gitCommand.outputTitle') }}</span>
          <el-button link type="primary" size="small" :icon="CopyDocument" @click="copyCommand">
            {{ t('pages.gitCommand.copyAll') }}
          </el-button>
        </div>

        <div class="out">
          <div v-for="(line, index) in lines" :key="index" class="line">
            <div v-if="line.noteKey" class="note"># {{ t(line.noteKey) }}</div>
            <div class="cmd-row">
              <code>{{ line.cmd }}</code>
              <el-button link size="small" :icon="CopyDocument" @click="copyLine(line.cmd)">
                {{ t('pages.gitCommand.copy') }}
              </el-button>
            </div>
          </div>
        </div>

        <div v-if="active.risk === 2" class="warn-box">
          <span class="warn-title">{{ t('pages.gitCommand.dangerTitle') }}</span>
          <span>{{ t('pages.gitCommand.dangerText') }}</span>
        </div>

        <div class="tip">{{ t('pages.gitCommand.tip') }}</div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.git-page {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.main {
  display: grid;
  grid-template-columns: 250px minmax(0, 1fr);
  gap: 12px;
  align-items: start;
}

.list-head {
  display: flex;
  align-items: center;
  gap: 10px;

  .search {
    width: 106px;
    margin-left: auto;
  }
}

.groups {
  max-height: calc(100vh - 260px);
  overflow-y: auto;
  padding-right: 4px;

  .group-name {
    margin: 10px 0 4px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-placeholder);
    letter-spacing: 0.5px;

    &:first-child {
      margin-top: 0;
    }
  }

  .item {
    display: flex;
    align-items: center;
    gap: 6px;
    padding: 6px 8px;
    border-radius: 6px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-regular);
    cursor: pointer;

    &:hover {
      background: var(--el-fill-color-light);
    }

    &.on {
      background: var(--el-color-primary-light-9);
      color: var(--el-color-primary);
    }

    .name {
      min-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .dot {
      width: 6px;
      height: 6px;
      border-radius: 50%;
      flex-shrink: 0;

      &.warn {
        background: var(--el-color-warning);
      }

      &.danger {
        background: var(--el-color-danger);
      }
    }
  }
}

.empty {
  padding: 24px 0;
  text-align: center;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.detail-head {
  display: flex;
  align-items: center;
  gap: 8px;

  .title {
    font-size: var(--yd-font-sm);
    font-weight: 600;
    color: var(--el-text-color-primary);
  }
}

.params {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 10px 14px;
  padding-bottom: 12px;
  border-bottom: 1px solid var(--el-border-color-lighter);

  .param {
    display: flex;
    align-items: center;
    gap: 6px;
  }

  .no-param {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-placeholder);
  }
}

.out-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin: 12px 0 6px;
}

.out {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-fill-color-lighter);
  padding: 10px 12px;
  max-height: calc(100vh - 430px);
  min-height: 120px;
  overflow: auto;

  .line + .line {
    margin-top: 10px;
  }

  .note {
    font-size: var(--yd-font-xs);
    line-height: 1.6;
    color: var(--el-text-color-secondary);
  }

  .cmd-row {
    display: flex;
    align-items: flex-start;
    gap: 8px;

    code {
      flex: 1;
      min-width: 0;
      font-family: Consolas, monospace;
      font-size: var(--yd-font-xs);
      line-height: 1.7;
      color: var(--el-text-color-primary);
      white-space: pre-wrap;
      word-break: break-all;
      padding-top: 2px;
    }
  }
}

.warn-box {
  margin-top: 12px;
  padding: 8px 10px;
  border-radius: 6px;
  border: 1px solid var(--el-color-danger-light-7);
  background: var(--el-color-danger-light-9);
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-color-danger);

  .warn-title {
    font-weight: 600;
    margin-right: 6px;
  }
}

.lb {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.mono {
  :deep(.el-input__inner) {
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
  }
}

.tip {
  margin-top: 12px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

@media (max-width: 1000px) {
  .main {
    grid-template-columns: 1fr;
  }

  .groups {
    max-height: 260px;
  }
}
</style>
