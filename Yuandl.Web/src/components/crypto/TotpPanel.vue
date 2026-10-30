<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { generateTotp, parseSecretInput, type TotpAccount } from '@/utils/totp'
import { Delete, Plus } from '@element-plus/icons-vue'

/**
 * TOTP 动态验证码面板（哈希生成器页 Tab）
 * ----------------------------------------------------------------------------
 * RFC 6238 + WebCrypto HMAC-SHA1/256/512，零依赖。
 * 多账号列表 localStorage 持久化；圆环倒计时 + 一键复制当前码。
 *
 * 🔴 词条挂在 `pages.hashGenerator.totp.*` 下 —— 本组件只被哈希生成器页使用。
 */

const { t } = useI18n()

const STORE_KEY = 'yd-totp-accounts'

interface AccountRow extends TotpAccount {
  code: string
  remaining: number
  error: string
}

const accounts = ref<AccountRow[]>(loadAccounts())
const newSecret = ref('')
const newLabel = ref('')

/** 加载账号。 */
function loadAccounts(): AccountRow[] {
  try {
    const raw = JSON.parse(localStorage.getItem(STORE_KEY) ?? '[]') as TotpAccount[]
    return raw.map((a) => ({ ...a, code: '', remaining: a.period, error: '' }))
  } catch {
    return []
  }
}

/** 持久化。 */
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

/** 返回用户 ID。 */
function uid(): string {
  return `${Date.now().toString(36)}${Math.random().toString(36).slice(2, 8)}`
}

/** 响应添加事件。 */
function onAdd(): void {
  if (!newSecret.value.trim()) {
    ElMessage.warning(t('pages.hashGenerator.totp.needSecret'))
    return
  }
  try {
    const parsed = parseSecretInput(newSecret.value)
    accounts.value.push({
      id: uid(),
      label: newLabel.value.trim() || parsed.issuer || parsed.label || t('pages.hashGenerator.totp.unnamed'),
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

/** 响应移除事件。 */
function onRemove(id: string): void {
  accounts.value = accounts.value.filter((a) => a.id !== id)
  persist()
}

/** 复制代码。 */
async function copyCode(row: AccountRow): Promise<void> {
  if (!row.code) return
  try {
    await navigator.clipboard.writeText(row.code)
    ElMessage.success(t('pages.hashGenerator.totp.copied', { code: row.code }))
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.hashGenerator.totp.copyFailed', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    )
  }
}

/* ------------------------- 计时刷新 ------------------------- */

let timer: ReturnType<typeof setInterval> | null = null

/** 刷新全部。 */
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

/** 返回环形偏移量。 */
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
      :title="t('pages.hashGenerator.totp.notice')"
    />

    <el-card shadow="never">
      <div class="add-row">
        <el-input v-model="newLabel" class="w-160" :placeholder="t('pages.hashGenerator.totp.labelPlaceholder')" />
        <el-input v-model="newSecret" class="secret-input" :placeholder="t('pages.hashGenerator.totp.secretPlaceholder')" />
        <el-button type="primary" :icon="Plus" @click="onAdd">{{ t('pages.hashGenerator.totp.add') }}</el-button>
      </div>
    </el-card>

    <el-empty v-if="!hasAccounts" :description="t('pages.hashGenerator.totp.empty')" :image-size="72" />

    <div v-else class="account-list">
      <div v-for="row in accounts" :key="row.id" class="account-card">
        <div class="account-info">
          <span class="account-label">{{ row.label }}</span>
          <span class="account-meta">SHA{{ row.algorithm === 'SHA1' ? '1' : row.algorithm.slice(3) }} · {{ row.digits }} {{ t('pages.hashGenerator.totp.digitsUnit') }} · {{ row.period }}s</span>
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

        <button class="code mono" :title="row.error || t('pages.hashGenerator.totp.clickToCopy')" @click="copyCode(row)">
          {{ row.error ? '— —' : row.code.slice(0, 3) + ' ' + row.code.slice(3) }}
        </button>

        <el-button size="small" text type="danger" :icon="Delete" @click="onRemove(row.id)">{{ t('pages.hashGenerator.totp.remove') }}</el-button>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.ring-text {
  font-size: var(--yd-font-xs);
  fill: var(--el-text-color-secondary);
}

.code {
  min-width: 110px;
  padding: 8px 14px;
  border: 1px dashed var(--el-border-color);
  border-radius: var(--el-border-radius-base);
  background: var(--el-fill-color);
  color: var(--el-text-color-primary);
  font-size: var(--yd-font-lg);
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
