<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { generateTotp, parseSecretInput, type TotpAccount } from '@/utils/totp'

/**
 * TOTP 动态验证码面板（哈希生成器页 Tab）
 * ----------------------------------------------------------------------------
 * RFC 6238 + WebCrypto HMAC-SHA1/256/512，零依赖。
 * 多账号列表 localStorage 持久化；圆环倒计时 + 一键复制当前码。
 */

const STORE_KEY = 'yd-totp-accounts'

interface AccountRow extends TotpAccount {
  code: string
  remaining: number
  error: string
}

const accounts = ref<AccountRow[]>(loadAccounts())
const newSecret = ref('')
const newLabel = ref('')

function loadAccounts(): AccountRow[] {
  try {
    const raw = JSON.parse(localStorage.getItem(STORE_KEY) ?? '[]') as TotpAccount[]
    return raw.map((a) => ({ ...a, code: '', remaining: a.period, error: '' }))
  } catch {
    return []
  }
}

function persist(): void {
  const raw: TotpAccount[] = accounts.value.map(({ id, label, secret, algorithm, digits, period }) => ({
    id,
    label,
    secret,
    algorithm,
    digits,
    period,
  }))
  localStorage.setItem(STORE_KEY, JSON.stringify(raw))
}

function uid(): string {
  return `${Date.now().toString(36)}${Math.random().toString(36).slice(2, 8)}`
}

function onAdd(): void {
  if (!newSecret.value.trim()) {
    ElMessage.warning('请粘贴 Base32 密钥或 otpauth URI')
    return
  }
  try {
    const parsed = parseSecretInput(newSecret.value)
    accounts.value.push({
      id: uid(),
      label: newLabel.value.trim() || parsed.issuer || parsed.label || '未命名账号',
      secret: parsed.secret,
      algorithm: 'SHA1',
      digits: 6,
      period: 30,
      code: '',
      remaining: 30,
      error: '',
    })
    persist()
    newSecret.value = ''
    newLabel.value = ''
    void refreshAll()
  } catch (cause: unknown) {
    ElMessage.error(cause instanceof Error ? cause.message : String(cause))
  }
}

function onRemove(id: string): void {
  accounts.value = accounts.value.filter((a) => a.id !== id)
  persist()
}

async function copyCode(row: AccountRow): Promise<void> {
  if (!row.code) return
  try {
    await navigator.clipboard.writeText(row.code)
    ElMessage.success(`已复制 ${row.code}`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/* ------------------------- 计时刷新 ------------------------- */

let timer: ReturnType<typeof setInterval> | null = null

async function refreshAll(): Promise<void> {
  const now = Date.now()
  for (const row of accounts.value) {
    try {
      const r = await generateTotp(row, now)
      row.code = r.code
      row.remaining = r.remaining
      row.error = ''
    } catch (cause: unknown) {
      row.error = cause instanceof Error ? cause.message : String(cause)
    }
  }
}

onMounted(() => {
  void refreshAll()
  timer = setInterval(() => void refreshAll(), 500)
})

onBeforeUnmount(() => {
  if (timer) clearInterval(timer)
})

/** 圆环倒计时：剩余/周期 比例（SVG stroke-dashoffset）。 */
const R = 15
const CIRC = 2 * Math.PI * R

function ringOffset(row: AccountRow): number {
  return CIRC * (1 - row.remaining / Math.max(row.period, 1))
}

const hasAccounts = computed(() => accounts.value.length > 0)
</script>

<template>
  <div class="totp-panel">
    <el-alert
      class="notice"
      type="warning"
      :closable="false"
      show-icon
      title="密钥仅保存在本机浏览器（localStorage），请勿在公用电脑上添加真实 2FA 密钥"
    />

    <el-card shadow="never">
      <div class="add-row">
        <el-input v-model="newLabel" class="w-160" placeholder="账号备注（可选）" />
        <el-input v-model="newSecret" class="secret-input" placeholder="粘贴 Base32 密钥（如 JBSWY3DPEHPK3PXP）或 otpauth:// URI" />
        <el-button type="primary" @click="onAdd">添加</el-button>
      </div>
    </el-card>

    <el-empty v-if="!hasAccounts" description="尚未添加任何账号" :image-size="72" />

    <div v-else class="account-list">
      <div v-for="row in accounts" :key="row.id" class="account-card">
        <div class="account-info">
          <span class="account-label">{{ row.label }}</span>
          <span class="account-meta">SHA{{ row.algorithm === 'SHA1' ? '1' : row.algorithm.slice(3) }} · {{ row.digits }} 位 · {{ row.period }}s</span>
        </div>

        <svg class="ring" width="40" height="40" viewBox="0 0 40 40">
          <circle cx="20" cy="20" :r="R" fill="none" stroke="var(--el-border-color-lighter)" stroke-width="3" />
          <circle
            cx="20"
            cy="20"
            :r="R"
            fill="none"
            :stroke="row.remaining <= 5 ? 'var(--el-color-danger)' : 'var(--el-color-primary)'"
            stroke-width="3"
            stroke-linecap="round"
            :stroke-dasharray="CIRC"
            :stroke-dashoffset="ringOffset(row)"
            transform="rotate(-90 20 20)"
          />
          <text x="20" y="24" text-anchor="middle" class="ring-text">{{ row.remaining }}</text>
        </svg>

        <button class="code mono" :title="row.error || '点击复制'" @click="copyCode(row)">
          {{ row.error ? '— —' : row.code.slice(0, 3) + ' ' + row.code.slice(3) }}
        </button>

        <el-button size="small" text type="danger" @click="onRemove(row.id)">删除</el-button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.totp-panel {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.notice {
  flex-shrink: 0;
}

.add-row {
  display: flex;
  gap: 10px;
  flex-wrap: wrap;
}

.w-160 {
  width: 160px;
}

.secret-input {
  flex: 1;
  min-width: 260px;
}

.account-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.account-card {
  display: flex;
  align-items: center;
  gap: 16px;
  padding: 12px 16px;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: var(--el-border-radius-base);
}

.account-info {
  display: flex;
  flex-direction: column;
  gap: 2px;
  flex: 1;
  min-width: 0;
}

.account-label {
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.account-meta {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.ring-text {
  font-size: 9px;
  fill: var(--el-text-color-secondary);
}

.code {
  min-width: 110px;
  padding: 8px 14px;
  border: 1px dashed var(--el-border-color);
  border-radius: var(--el-border-radius-base);
  background: var(--el-fill-color);
  color: var(--el-text-color-primary);
  font-size: 20px;
  font-weight: 700;
  letter-spacing: 2px;
  cursor: pointer;
  transition: border-color 0.15s ease;

  &:hover {
    border-color: var(--el-color-primary);
    color: var(--el-color-primary);
  }
}

.mono {
  font-family: Consolas, monospace;
}
</style>
