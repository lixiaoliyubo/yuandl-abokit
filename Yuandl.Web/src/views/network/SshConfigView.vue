<script setup lang="ts">
/**
 * SSH config 生成器 —— 纯前端：按条目维护主机别名、跳板机与端口转发，
 * 生成可直接落到 `~/.ssh/config` 的文本，并给出常见配置错误提示。
 *
 * 🔴 生成的是**文本**，写盘交给用户自己（宿主的 file 域写盘另有桥接口径）：
 *    直接改用户的 ~/.ssh/config 风险太高——路径、权限、已有条目都可能被覆盖。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Delete, DocumentCopy, Plus } from '@element-plus/icons-vue'

defineOptions({ name: 'debugging-ssh-config' })

const { t } = useI18n()

/** 一个 Host 条目 */
interface SshHost {
  /** 内部标识（不用对象引用做选中态，避免列表重排后错位） */
  id: string
  /** Host 别名（ssh 命令里用的名字） */
  alias: string
  /** 真实地址或域名 */
  hostName: string
  user: string
  port: number
  /** 私钥路径，支持 ~ 开头 */
  identityFile: string
  /** 跳板机（ProxyJump），可写别名 */
  proxyJump: string
  /** 本地端口转发：本地端口:目标地址:目标端口 */
  localForward: string
}

/** 自增 id 计数器 */
let seq = 0
/** 生成一个不重复的条目 id */
function nextId(): string {
  seq += 1
  return `h${seq}`
}

/** 默认示例条目：字段值是示例数据，不是文案 */
const hosts = ref<SshHost[]>([
  {
    id: nextId(),
    alias: 'prod',
    hostName: '203.0.113.10',
    user: 'deploy',
    port: 22,
    identityFile: '~/.ssh/id_ed25519',
    proxyJump: '',
    localForward: '',
  },
  {
    id: nextId(),
    alias: 'bastion',
    hostName: '198.51.100.7',
    user: 'ops',
    port: 22,
    identityFile: '~/.ssh/id_ed25519',
    proxyJump: '',
    localForward: '',
  },
  {
    id: nextId(),
    alias: 'db-tunnel',
    hostName: '10.0.3.21',
    user: 'ubuntu',
    port: 22,
    identityFile: '~/.ssh/id_ed25519',
    proxyJump: 'bastion',
    localForward: '5433:127.0.0.1:5432',
  },
])

/** 兜底空条目：只在极端情况下用到（hosts 被清空），让模板不必层层判空 */
const EMPTY_HOST: SshHost = {
  id: 'empty',
  alias: '',
  hostName: '',
  user: '',
  port: 22,
  identityFile: '',
  proxyJump: '',
  localForward: '',
}

const activeId = ref(hosts.value[0].id)
/** 当前编辑的条目（找不到时回落到第一条） */
const active = computed<SshHost>(
  () => hosts.value.find((h) => h.id === activeId.value) ?? hosts.value[0] ?? EMPTY_HOST,
)

/** Host * 的全局默认值 */
const aliveInterval = ref(60)
const addKeysToAgent = ref(true)
const tcpKeepAlive = ref(true)
const identitiesOnly = ref(true)

/** 字段对齐宽度：最长键名 ProxyJump / LocalForward / IdentityFile 都不超过这个宽度 */
const KEY_WIDTH = 20

/** 生成一行 `  Key  Value`（值按需加引号） */
function kv(key: string, value: string): string {
  const text = value.trim()
  // 含空格的路径必须整体加引号，否则 ssh 从空格处截断
  const rendered = text.includes(' ') ? `"${text}"` : text
  return `  ${key.padEnd(KEY_WIDTH)}${rendered}`
}

/** 新增条目 */
function addHost(): void {
  const host: SshHost = {
    id: nextId(),
    alias: `host${hosts.value.length + 1}`,
    hostName: '',
    user: '',
    port: 22,
    identityFile: '~/.ssh/id_ed25519',
    proxyJump: '',
    localForward: '',
  }
  hosts.value.push(host)
  activeId.value = host.id
}

/** 删除条目（至少保留一条，避免界面空转） */
function removeHost(id: string): void {
  if (hosts.value.length <= 1) {
    return
  }
  const index = hosts.value.findIndex((h) => h.id === id)
  hosts.value = hosts.value.filter((h) => h.id !== id)
  if (activeId.value === id) {
    const next = hosts.value[Math.max(0, index - 1)]
    activeId.value = next.id
  }
}

/** 复制当前条目 */
function duplicateHost(id: string): void {
  const source = hosts.value.find((h) => h.id === id)
  if (!source) {
    return
  }
  const copy: SshHost = { ...source, id: nextId(), alias: `${source.alias}-copy` }
  const index = hosts.value.findIndex((h) => h.id === id)
  hosts.value.splice(index + 1, 0, copy)
  activeId.value = copy.id
}

/* -------------------------------------------------------------------------- */
/* 校验                                                                        */
/* -------------------------------------------------------------------------- */

/** 校验问题 */
interface Issue {
  id: string
  text: string
}

/** 别名是否合法：只允许字母数字与 . _ - *（* 用于通配分组） */
function isValidAlias(alias: string): boolean {
  return /^[A-Za-z0-9._*-]+$/.test(alias)
}

/** 全部校验问题（文案在 computed 里取，切语言会实时重算） */
const issues = computed<Issue[]>(() => {
  const list: Issue[] = []
  const seen = new Set<string>()

  for (const host of hosts.value) {
    const alias = host.alias.trim()
    if (!alias) {
      list.push({ id: `${host.id}-empty`, text: t('pages.sshConfig.issueAliasEmpty') })
      continue
    }
    if (!isValidAlias(alias)) {
      list.push({ id: `${host.id}-bad`, text: t('pages.sshConfig.issueAliasInvalid', { alias }) })
    }
    if (seen.has(alias)) {
      list.push({ id: `${host.id}-dup`, text: t('pages.sshConfig.issueAliasDup', { alias }) })
    }
    seen.add(alias)

    if (!host.hostName.trim()) {
      list.push({ id: `${host.id}-host`, text: t('pages.sshConfig.issueHostName', { alias }) })
    } else if (/\s/.test(host.hostName.trim())) {
      list.push({ id: `${host.id}-hostspace`, text: t('pages.sshConfig.issueHostNameSpace', { alias }) })
    }

    if (host.port < 1 || host.port > 65535) {
      list.push({ id: `${host.id}-port`, text: t('pages.sshConfig.issuePort', { alias }) })
    }

    const jump = host.proxyJump.trim()
    if (jump && !isValidAlias(jump)) {
      list.push({ id: `${host.id}-jump`, text: t('pages.sshConfig.issueProxyJump', { alias }) })
    }

    const forward = host.localForward.trim()
    if (forward && forward.split(':').length !== 3) {
      list.push({ id: `${host.id}-fwd`, text: t('pages.sshConfig.issueForward', { alias }) })
    }
  }

  return list
})

/* -------------------------------------------------------------------------- */
/* 生成                                                                        */
/* -------------------------------------------------------------------------- */

/** 生成的 ~/.ssh/config 文本 */
const configText = computed(() => {
  const lines: string[] = [t('pages.sshConfig.fileHeader'), '']

  for (const host of hosts.value) {
    const alias = host.alias.trim() || 'host'
    lines.push(`Host ${alias}`)
    if (host.hostName.trim()) {
      lines.push(kv('HostName', host.hostName))
    }
    if (host.user.trim()) {
      lines.push(kv('User', host.user))
    }
    lines.push(kv('Port', String(host.port || 22)))
    if (host.identityFile.trim()) {
      lines.push(kv('IdentityFile', host.identityFile))
    }
    if (host.proxyJump.trim()) {
      lines.push(kv('ProxyJump', host.proxyJump))
    }
    if (host.localForward.trim()) {
      lines.push(kv('LocalForward', host.localForward))
    }
    lines.push('')
  }

  // Host * 放最后：ssh 取「第一个匹配到的值」，前面的具体配置优先生效
  lines.push('Host *')
  lines.push(kv('ServerAliveInterval', String(aliveInterval.value)))
  lines.push(kv('TCPKeepAlive', tcpKeepAlive.value ? 'yes' : 'no'))
  lines.push(kv('AddKeysToAgent', addKeysToAgent.value ? 'yes' : 'no'))
  lines.push(kv('IdentitiesOnly', identitiesOnly.value ? 'yes' : 'no'))
  lines.push('')

  return lines.join('\n')
})

/** 复制生成的配置 */
async function copyConfig(): Promise<void> {
  await navigator.clipboard.writeText(configText.value)
  ElMessage.success(t('pages.sshConfig.copied'))
}

/** 复制单条连接命令 */
async function copyConnect(): Promise<void> {
  const alias = active.value.alias.trim()
  if (!alias) {
    return
  }
  await navigator.clipboard.writeText(`ssh ${alias}`)
  ElMessage.success(t('pages.sshConfig.copied'))
}
</script>

<template>
  <div class="ssh-page">
    <div class="main">
      <el-card shadow="never" class="left">
        <template #header>
          <div class="head">
            <span>{{ t('pages.sshConfig.hostsTitle') }}</span>
            <el-button :icon="Plus" link type="primary" size="small" @click="addHost">
              {{ t('pages.sshConfig.add') }}
            </el-button>
          </div>
        </template>

        <div class="host-list">
          <div
            v-for="host in hosts"
            :key="host.id"
            class="host-item"
            :class="{ on: host.id === activeId }"
            @click="activeId = host.id"
          >
            <div class="host-main">
              <span class="alias">{{ host.alias || t('pages.sshConfig.untitled') }}</span>
              <span class="target">
                {{ host.user ? `${host.user}@` : '' }}{{ host.hostName || '—' }}:{{ host.port }}
              </span>
            </div>
            <div class="host-actions">
              <el-button :icon="DocumentCopy" link size="small" @click.stop="duplicateHost(host.id)" />
              <el-button
                :icon="Delete"
                link
                type="danger"
                size="small"
                :disabled="hosts.length <= 1"
                @click.stop="removeHost(host.id)"
              />
            </div>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="right">
        <template #header>
          <div class="head">
            <span>{{ t('pages.sshConfig.detailTitle') }}</span>
            <el-button link type="primary" size="small" :icon="CopyDocument" @click="copyConnect">
              {{ t('pages.sshConfig.copyConnect') }}
            </el-button>
          </div>
        </template>

        <div class="form">
          <div class="field">
            <span class="lb">{{ t('pages.sshConfig.alias') }}</span>
            <el-input v-model="active.alias" size="small" class="mono" :placeholder="t('pages.sshConfig.aliasPlaceholder')" />
          </div>
          <div class="field">
            <span class="lb">{{ t('pages.sshConfig.hostName') }}</span>
            <el-input v-model="active.hostName" size="small" class="mono" placeholder="203.0.113.10" />
          </div>
          <div class="field">
            <span class="lb">{{ t('pages.sshConfig.user') }}</span>
            <el-input v-model="active.user" size="small" class="mono" placeholder="deploy" />
          </div>
          <div class="field">
            <span class="lb">{{ t('pages.sshConfig.port') }}</span>
            <el-input-number v-model="active.port" size="small" :min="1" :max="65535" controls-position="right" class="num" />
          </div>
          <div class="field wide">
            <span class="lb">{{ t('pages.sshConfig.identityFile') }}</span>
            <el-input v-model="active.identityFile" size="small" class="mono" placeholder="~/.ssh/id_ed25519" />
          </div>
          <div class="field">
            <span class="lb">{{ t('pages.sshConfig.proxyJump') }}</span>
            <el-input v-model="active.proxyJump" size="small" class="mono" :placeholder="t('pages.sshConfig.proxyJumpPlaceholder')" />
          </div>
          <div class="field wide">
            <span class="lb">{{ t('pages.sshConfig.localForward') }}</span>
            <el-input v-model="active.localForward" size="small" class="mono" placeholder="5433:127.0.0.1:5432" />
          </div>
        </div>

        <div class="global">
          <div class="global-title">{{ t('pages.sshConfig.globalTitle') }}</div>
          <div class="global-row">
            <span class="lb">ServerAliveInterval</span>
            <el-input-number v-model="aliveInterval" size="small" :min="10" :max="600" :step="10" controls-position="right" class="num" />
            <el-checkbox v-model="tcpKeepAlive" size="small">TCPKeepAlive</el-checkbox>
            <el-checkbox v-model="addKeysToAgent" size="small">AddKeysToAgent</el-checkbox>
            <el-checkbox v-model="identitiesOnly" size="small">IdentitiesOnly</el-checkbox>
          </div>
        </div>

        <div v-if="issues.length" class="issue-box">
          <div class="issue-title">{{ t('pages.sshConfig.issueTitle') }}</div>
          <div v-for="issue in issues" :key="issue.id" class="issue-line">{{ issue.text }}</div>
        </div>

        <div class="code-block">
          <div class="code-head">
            <span class="lb">~/.ssh/config</span>
            <el-button :icon="CopyDocument" link type="primary" size="small" @click="copyConfig">
              {{ t('pages.sshConfig.copy') }}
            </el-button>
          </div>
          <pre class="selectable">{{ configText }}</pre>
        </div>

        <div class="tip">{{ t('pages.sshConfig.tip') }}</div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.ssh-page {
  min-height: 0;
}

.main {
  display: grid;
  grid-template-columns: 260px minmax(0, 1fr);
  gap: 12px;
  align-items: start;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.host-list {
  max-height: calc(100vh - 250px);
  overflow-y: auto;

  .host-item {
    display: flex;
    align-items: center;
    gap: 6px;
    padding: 8px 8px;
    border-radius: 6px;
    cursor: pointer;

    &:hover {
      background: var(--el-fill-color-light);
    }

    &.on {
      background: var(--el-color-primary-light-9);
    }

    .host-main {
      min-width: 0;
      flex: 1;
      display: flex;
      flex-direction: column;
      gap: 2px;
    }

    .alias {
      font-size: var(--yd-font-xs);
      font-weight: 600;
      color: var(--el-text-color-primary);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .target {
      font-family: Consolas, monospace;
      font-size: var(--yd-font-xs);
      color: var(--el-text-color-secondary);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .host-actions {
      display: flex;
      align-items: center;
      flex-shrink: 0;
      opacity: 0;
      transition: opacity 0.15s;
    }

    &:hover .host-actions,
    &.on .host-actions {
      opacity: 1;
    }
  }
}

.form {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px 14px;

  .field {
    display: flex;
    flex-direction: column;
    gap: 4px;
    min-width: 0;

    &.wide {
      grid-column: span 2;
    }
  }

  .num {
    width: 100%;
  }
}

.global {
  margin-top: 14px;
  padding-top: 12px;
  border-top: 1px solid var(--el-border-color-lighter);

  .global-title {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    margin-bottom: 8px;
  }

  .global-row {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 10px 14px;

    .num {
      width: 96px;
    }
  }
}

.issue-box {
  margin-top: 12px;
  padding: 8px 10px;
  border-radius: 6px;
  border: 1px solid var(--el-color-warning-light-7);
  background: var(--el-color-warning-light-9);
  font-size: var(--yd-font-xs);
  line-height: 1.8;
  color: var(--el-color-warning);

  .issue-title {
    font-weight: 600;
  }
}

.code-block {
  margin-top: 14px;

  .code-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 4px;
  }

  pre {
    margin: 0;
    padding: 10px 12px;
    border-radius: 8px;
    border: 1px solid var(--el-border-color-lighter);
    background: var(--el-fill-color-lighter);
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.7;
    color: var(--el-text-color-primary);
    white-space: pre;
    overflow: auto;
    max-height: calc(100vh - 470px);
    min-height: 140px;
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

@media (max-width: 1100px) {
  .main {
    grid-template-columns: 1fr;
  }

  .host-list {
    max-height: 220px;
  }

  .form {
    grid-template-columns: 1fr;

    .field.wide {
      grid-column: span 1;
    }
  }
}
</style>
