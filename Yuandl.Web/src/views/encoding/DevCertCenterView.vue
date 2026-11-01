<!--
  工具：本地证书颁发（菜单：编码与加密）
  路由：/encoding/dev-cert
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native、hostApi.file
-->

<script setup lang="ts">
/**
 * 本地开发证书颁发中心 —— 自签根 CA + 签发多域名服务器证书。
 * 为什么必须有宿主：证书要写进 Windows 的证书存储（个人 / 受信任的根），
 * 浏览器沙箱做不到。故本页在纯 web 环境下只显示提示，不渲染表单。
 *
 * 🔴 私钥不出宿主：列表接口只回摘要；只有用户点「导出」才取证书字节，
 *    且 PFX 允许设密码（页面对留空的做法给风险确认）。
 *
 * 🔴 安装信任会弹系统确认框：调用会一直等到用户点「是」，故按钮进入
 *    「等待系统确认…」状态，不能当成卡死。
 */
import { Delete, Download, Plus, RefreshRight } from '@element-plus/icons-vue'
import RowActionMenu, { type RowActionItem } from '@/components/RowActionMenu.vue'
import { hostApi, isHostAvailable } from '@/api/host'
import type { DevCertExportFormat, DevCertInfoDto } from '@/types/host'

defineOptions({ name: 'encoding-dev-cert' })

const { t } = useI18n()

/** 桌面宿主是否可用（纯 web 下整页降级为提示）。 */
const hostReady = isHostAvailable()

/** 可作签发者的根 CA 列表。 */
const authorities = ref<DevCertInfoDto[]>([])
/** 已签发证书列表（跟随当前选中的 CA 过滤）。 */
const issued = ref<DevCertInfoDto[]>([])
/** 当前选中的 CA 指纹。 */
const activeCa = ref('')

/** 列表加载中。 */
const loading = ref(false)
/** 创建根证书进行中。 */
const creating = ref(false)
/** 签发进行中。 */
const issuing = ref(false)
/** 正在等待系统确认的证书指纹（安装信任时用）。 */
const trustingThumbprint = ref('')

/** 创建根证书的表单。 */
const caForm = reactive({
  name: 'Yuandl Dev CA',
  years: 10,
  keyBits: 2048,
  installTrust: true,
})

/** 签发证书的表单。 */
const issueForm = reactive({
  name: '',
  sanText: 'api.myapp.local',
  years: 2,
  keyBits: 2048,
})

/** 导出的候选项（弹窗状态）。 */
const exportDialog = reactive({
  visible: false,
  thumbprint: '',
  name: '',
  password: '',
  /** 待导出的格式（弹窗内单选） */
  format: 'pfx' as DevCertExportFormat,
  busy: false,
})

/** 删除的候选项（弹窗状态）。 */
const deleteDialog = reactive({
  visible: false,
  thumbprint: '',
  name: '',
  removeTrust: true,
  busy: false,
})

/** 当前选中的 CA 对象。 */
const activeAuthority = computed(
  () => authorities.value.find((item) => item.thumbprint === activeCa.value) ?? null,
)

/** 是否已有可用 CA（没有就不允许签发）。 */
const canIssue = computed(() => activeAuthority.value !== null && activeAuthority.value.hasPrivateKey)

/** 签发时无法签的原因（用于按钮提示）。 */
const issueDisabledReason = computed(() => {
  if (!activeAuthority.value) return t('pages.devCertCenter.issueEmptyCa')
  if (!activeAuthority.value.hasPrivateKey) return t('pages.devCertCenter.statusNoKey')
  return ''
})

/** 当前所选导出格式的说明（弹窗内提示，随单选实时切换）。 */
const formatHint = computed(() => {
  switch (exportDialog.format) {
    case 'pfx':
      return t('pages.devCertCenter.exportPfxHint')
    case 'cer':
      return t('pages.devCertCenter.exportCerHint')
    default:
      return t('pages.devCertCenter.exportPemHint')
  }
})

/**
 * 加载 CA 列表与对应签发列表。
 *
 * @param keepSelection 是否保留当前选中项（首次加载传 false）
 */
async function refreshAll(keepSelection = true): Promise<void> {
  if (!hostReady) return
  loading.value = true
  try {
    const result = await hostApi.native.devCertListAuthorities(true)
    authorities.value = result.items

    // 选中项可能已被删除：回退到第一张
    const stillExists = result.items.some((item) => item.thumbprint === activeCa.value)
    if (!keepSelection || !stillExists) {
      activeCa.value = result.items[0]?.thumbprint ?? ''
    }

    await refreshIssued()
  } catch (error) {
    ElMessage.error(formatError(error, t('pages.devCertCenter.loadFailed')))
  } finally {
    loading.value = false
  }
}

/**
 * 按当前选中的 CA 重新拉取已签发列表。
 */
async function refreshIssued(): Promise<void> {
  if (!hostReady) return
  try {
    const result = await hostApi.native.devCertListIssued(activeCa.value)
    issued.value = result.items
  } catch (error) {
    ElMessage.error(formatError(error, t('pages.devCertCenter.loadFailed')))
  }
}

/**
 * 选中某张 CA 并刷新其签发列表。
 *
 * @param thumbprint CA 指纹
 */
async function selectAuthority(thumbprint: string): Promise<void> {
  if (activeCa.value === thumbprint) return
  activeCa.value = thumbprint
  await refreshIssued()
}

/**
 * 创建根证书。
 */
async function onCreateRoot(): Promise<void> {
  if (creating.value) return
  creating.value = true
  try {
    const created = await hostApi.native.devCertCreateRoot({
      commonName: caForm.name,
      years: caForm.years,
      keyBits: caForm.keyBits,
      installTrust: caForm.installTrust,
    })
    ElMessage.success(t('pages.devCertCenter.created'))
    activeCa.value = created.thumbprint
    await refreshAll()
  } catch (error) {
    ElMessage.error(formatError(error, t('pages.devCertCenter.loadFailed')))
  } finally {
    creating.value = false
  }
}

/**
 * 签发服务器证书。
 */
async function onIssue(): Promise<void> {
  if (issuing.value || !canIssue.value) return
  const san = parseSanInput(issueForm.sanText)
  if (san.length === 0) {
    ElMessage.warning(t('pages.devCertCenter.sanHint'))
    return
  }

  issuing.value = true
  try {
    // CN 留空时用第一个域名，避免用户为了省事填重复内容
    const commonName = issueForm.name.trim() || san[0]
    await hostApi.native.devCertIssue({
      caThumbprint: activeCa.value,
      commonName,
      san,
      years: issueForm.years,
      keyBits: issueForm.keyBits,
    })
    ElMessage.success(t('pages.devCertCenter.issued'))
    await refreshIssued()
  } catch (error) {
    ElMessage.error(formatError(error, t('pages.devCertCenter.loadFailed')))
  } finally {
    issuing.value = false
  }
}

/**
 * 把 CA 装进信任存储。
 *
 * @param row 目标 CA
 */
async function onTrust(row: DevCertInfoDto): Promise<void> {
  if (trustingThumbprint.value) return
  trustingThumbprint.value = row.thumbprint
  try {
    await hostApi.native.devCertTrust(row.thumbprint)
    ElMessage.success(t('pages.devCertCenter.trusted'))
    await refreshAll()
  } catch (error) {
    ElMessage.error(formatError(error, t('pages.devCertCenter.loadFailed')))
  } finally {
    trustingThumbprint.value = ''
  }
}

/**
 * 打开导出弹窗。
 *
 * @param row 目标证书
 */
function openExport(row: DevCertInfoDto): void {
  exportDialog.visible = true
  exportDialog.thumbprint = row.thumbprint
  exportDialog.name = row.subjectCn
  exportDialog.password = ''
  // 有私钥的直接给 PFX（最常用）；纯公钥证书只能导公钥格式
  exportDialog.format = row.hasPrivateKey ? 'pfx' : 'cer'
}

/**
 * 执行导出：先问保存路径，再取字节写入。
 *
 * 🔴 格式在弹窗里选（`exportDialog.format`），不再由按钮决定 ——
 *    之前由按钮决定时，弹窗只放了 PFX/CER 两个按钮，导致
 *    「导出 PEM」这个菜单项永远导不出 PEM。
 */
async function doExport(): Promise<void> {
  if (exportDialog.busy) return
  const format = exportDialog.format

  // 不加密的 PFX 等于把私钥明文交出去，必须二次确认
  if (format === 'pfx' && exportDialog.password.length === 0) {
    try {
      await ElMessageBox.confirm(
        t('pages.devCertCenter.exportEmptyPassword'),
        t('pages.devCertCenter.exportPasswordTitle'),
        { type: 'warning', confirmButtonText: t('pages.devCertCenter.exportConfirm'), cancelButtonText: t('pages.devCertCenter.exportCancel') },
      )
    } catch {
      return
    }
  }

  exportDialog.busy = true
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.devCertCenter.export'),
      filter: buildSaveFilter(format),
      fileName: `${exportDialog.name || 'dev-cert'}.${format}`,
    })
    if (picked.canceled || !picked.path) return

    const { base64 } = await hostApi.native.devCertExport({
      thumbprint: exportDialog.thumbprint,
      format,
      password: format === 'pfx' ? exportDialog.password : '',
    })
    await hostApi.file.writeBase64(picked.path, base64)
    ElMessage.success(t('pages.devCertCenter.exported'))
    exportDialog.visible = false
  } catch (error) {
    ElMessage.error(formatError(error, t('pages.devCertCenter.loadFailed')))
  } finally {
    exportDialog.busy = false
  }
}

/**
 * 打开删除确认。
 *
 * @param row 目标证书
 */
function openDelete(row: DevCertInfoDto): void {
  deleteDialog.visible = true
  deleteDialog.thumbprint = row.thumbprint
  deleteDialog.name = row.subjectCn
  deleteDialog.removeTrust = row.isAuthority
}

/**
 * 执行删除。
 */
async function doDelete(): Promise<void> {
  if (deleteDialog.busy) return
  deleteDialog.busy = true
  try {
    await hostApi.native.devCertDelete({
      thumbprint: deleteDialog.thumbprint,
      removeTrust: deleteDialog.removeTrust,
    })
    ElMessage.success(t('pages.devCertCenter.deleted'))
    deleteDialog.visible = false
    await refreshAll()
  } catch (error) {
    ElMessage.error(formatError(error, t('pages.devCertCenter.loadFailed')))
  } finally {
    deleteDialog.busy = false
  }
}

/**
 * 证书行的操作下拉项。
 *
 * @param row 当前行
 * @returns 操作项（多于一个动作，按规范全部收进下拉）
 */
function rowActions(row: DevCertInfoDto): RowActionItem[] {
  const items: RowActionItem[] = [
    { command: 'export', label: t('pages.devCertCenter.export'), icon: Download },
  ]
  if (row.isAuthority && !row.isTrusted) {
    items.push({
      command: 'trust',
      label: t('pages.devCertCenter.trust'),
      icon: RefreshRight,
      divided: true,
      disabled: trustingThumbprint.value === row.thumbprint,
    })
  }
  items.push({ command: 'delete', label: t('pages.devCertCenter.delete'), icon: Delete, danger: true, divided: true })
  return items
}

/**
 * 分发操作列命令。
 *
 * @param command 命令标识
 * @param row 目标行
 */
async function onRowCommand(command: string, row: DevCertInfoDto): Promise<void> {
  switch (command) {
    case 'export':
      openExport(row)
      return
    case 'trust':
      await onTrust(row)
      return
    case 'delete':
      openDelete(row)
      return
    default:
      return
  }
}

/**
 * 域名输入按行/逗号/空格拆分并去重。
 *
 * @param text 原始输入
 * @returns 去重后的条目
 */
function parseSanInput(text: string): string[] {
  const seen = new Set<string>()
  const result: string[] = []
  for (const raw of text.split(/[\s,;]+/)) {
    const entry = raw.trim()
    if (entry.length === 0 || seen.has(entry.toLowerCase())) continue
    seen.add(entry.toLowerCase())
    result.push(entry)
  }
  return result
}

/**
 * 生成保存对话框的文件过滤器。
 *
 * @param format 导出格式
 * @returns Win32 过滤器语法
 */
function buildSaveFilter(format: DevCertExportFormat): string {
  switch (format) {
    case 'pfx':
      return 'PKCS#12 (*.pfx)|*.pfx|所有文件 (*.*)|*.*'
    case 'cer':
      return 'DER 证书 (*.cer)|*.cer|所有文件 (*.*)|*.*'
    default:
      return 'PEM 证书 (*.pem;*.crt)|*.pem;*.crt|所有文件 (*.*)|*.*'
  }
}

/**
 * 状态标签的类型与文案。
 *
 * @param row 当前行
 * @returns Element Plus 标签类型与文案
 */
function statusOf(row: DevCertInfoDto): { type: 'success' | 'warning' | 'danger' | 'info'; text: string } {
  if (row.daysLeft < 0) return { type: 'danger', text: t('pages.devCertCenter.statusExpired') }
  if (row.isAuthority && !row.isTrusted) return { type: 'warning', text: t('pages.devCertCenter.statusUntrusted') }
  if (row.daysLeft <= 30) return { type: 'warning', text: t('pages.devCertCenter.statusExpiring') }
  return { type: 'success', text: t('pages.devCertCenter.statusValid') }
}

/**
 * 剩余天数的展示文案。
 *
 * @param days 剩余天数
 * @returns 本地化文案
 */
function daysText(days: number): string {
  if (days === 0) return t('pages.devCertCenter.daysToday')
  if (days < 0) return t('pages.devCertCenter.daysExpired', { days: Math.abs(days) })
  return t('pages.devCertCenter.daysLeft', { days })
}

/**
 * 把宿主错误转成可读文案（优先按词条键渲染）。
 *
 * @param error 捕获到的异常
 * @param fallback 兜底文案
 * @returns 展示用文案
 */
function formatError(error: unknown, fallback: string): string {
  const message = error instanceof Error ? error.message : String(error ?? '')
  if (!message) return fallback
  // 宿主回的是词条键时按当前语言渲染，否则原样展示
  if (message.startsWith('pages.')) {
    const translated = t(message)
    return translated === message ? fallback : translated
  }
  return message
}

onMounted(() => {
  void refreshAll(false)
})
</script>

<template>
  <div class="dev-cert">
    <el-alert
      v-if="!hostReady"
      class="host-alert"
      type="info"
      show-icon
      :closable="false"
      :title="t('pages.devCertCenter.hostOnly')"
      :description="t('pages.devCertCenter.hostOnlyDetail')"
    />

    <template v-else>
      <div class="layout">
        <!-- 左栏：根 CA 列表 + 创建 -->
        <section class="panel">
          <header class="panel-head">
            <span class="panel-title">{{ t('pages.devCertCenter.caTitle') }}</span>
            <el-button
              class="head-action"
              link
              :icon="RefreshRight"
              :loading="loading"
              @click="refreshAll()"
              >{{ t('pages.devCertCenter.caRefresh') }}</el-button
            >
          </header>

          <div v-if="!authorities.length" class="empty-block">
            <div class="empty-title">{{ t('pages.devCertCenter.caEmpty') }}</div>
            <div class="empty-hint">{{ t('pages.devCertCenter.caEmptyHint') }}</div>
          </div>

          <div v-else class="ca-list">
            <button
              v-for="ca in authorities"
              :key="ca.thumbprint"
              type="button"
              class="ca-card"
              :class="{ 'is-active': ca.thumbprint === activeCa }"
              @click="selectAuthority(ca.thumbprint)"
            >
              <div class="ca-main">
                <span class="ca-name">{{ ca.subjectCn }}</span>
                <el-tag :type="statusOf(ca).type" size="small" effect="light">{{ statusOf(ca).text }}</el-tag>
              </div>
              <div class="ca-meta">
                <span class="dim">{{ daysText(ca.daysLeft) }}</span>
                <span class="dim">RSA {{ ca.keySize }}</span>
                <span v-if="!ca.hasPrivateKey" class="warn-text">{{ t('pages.devCertCenter.statusNoKey') }}</span>
              </div>
            </button>
          </div>

          <el-divider class="divider" />

          <div class="form-title">{{ t('pages.devCertCenter.caCreateTitle') }}</div>
          <el-form label-position="top" class="form">
            <el-form-item :label="t('pages.devCertCenter.name')">
              <el-input v-model="caForm.name" :placeholder="t('pages.devCertCenter.namePlaceholder')" />
            </el-form-item>
            <div class="inline-grid">
              <el-form-item :label="t('pages.devCertCenter.years')">
                <el-input-number v-model="caForm.years" :min="1" :max="20" controls-position="right" />
              </el-form-item>
              <el-form-item :label="t('pages.devCertCenter.keyBits')">
                <el-select v-model="caForm.keyBits">
                  <el-option :value="2048" label="2048" />
                  <el-option :value="3072" label="3072" />
                  <el-option :value="4096" label="4096" />
                </el-select>
              </el-form-item>
            </div>
            <el-form-item>
              <el-checkbox v-model="caForm.installTrust">{{ t('pages.devCertCenter.installTrust') }}</el-checkbox>
              <div v-if="caForm.installTrust" class="field-hint">{{ t('pages.devCertCenter.trustHint') }}</div>
            </el-form-item>
            <el-button type="primary" :icon="Plus" :loading="creating" class="submit" @click="onCreateRoot">
              {{ creating ? t('pages.devCertCenter.creating') : t('pages.devCertCenter.createBtn') }}
            </el-button>
            <div v-if="creating" class="field-hint">{{ t('pages.devCertCenter.createTip') }}</div>
          </el-form>
        </section>

        <!-- 右栏：签发 + 已签发 -->
        <section class="panel">
          <header class="panel-head">
            <span class="panel-title">{{ t('pages.devCertCenter.issueTitle') }}</span>
            <span v-if="activeAuthority" class="head-meta">{{ activeAuthority.subjectCn }}</span>
          </header>

          <div v-if="!canIssue" class="empty-block">
            <div class="empty-hint">{{ issueDisabledReason }}</div>
          </div>

          <el-form v-else label-position="top" class="form">
            <div class="inline-grid">
              <el-form-item :label="t('pages.devCertCenter.issueName')">
                <el-input v-model="issueForm.name" :placeholder="t('pages.devCertCenter.issueNamePlaceholder')" />
              </el-form-item>
              <el-form-item :label="t('pages.devCertCenter.years')">
                <el-input-number v-model="issueForm.years" :min="1" :max="20" controls-position="right" />
              </el-form-item>
            </div>
            <el-form-item :label="t('pages.devCertCenter.sanLabel')">
              <el-input
                v-model="issueForm.sanText"
                type="textarea"
                :rows="3"
                :placeholder="t('pages.devCertCenter.sanPlaceholder')"
              />
              <div class="field-hint">{{ t('pages.devCertCenter.sanHint') }}</div>
            </el-form-item>
            <el-button type="primary" :loading="issuing" class="submit" @click="onIssue">
              {{ issuing ? t('pages.devCertCenter.issuing') : t('pages.devCertCenter.issueBtn') }}
            </el-button>
          </el-form>

          <el-divider class="divider" />

          <div class="form-title">{{ t('pages.devCertCenter.issuedTitle') }}</div>
          <el-table
            v-if="issued.length"
            :data="issued"
            class="yd-zebra issued-table"
            size="small"
            max-height="420"
            row-key="thumbprint"
          >
            <el-table-column :label="t('pages.devCertCenter.colName')" min-width="150">
              <template #default="{ row }">
                <span class="mono">{{ row.subjectCn }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.devCertCenter.colDomains')" min-width="180">
              <template #default="{ row }">
                <span class="dim san-cell" :title="row.san.join('\n')">{{ row.san.join(', ') }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.devCertCenter.colExpire')" width="130">
              <template #default="{ row }">
                <span class="dim">{{ row.notAfter }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.devCertCenter.colDays')" width="110">
              <template #default="{ row }">
                <span :class="row.daysLeft < 0 ? 'danger-text' : 'dim'">{{ daysText(row.daysLeft) }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.devCertCenter.colStatus')" width="100">
              <template #default="{ row }">
                <el-tag :type="statusOf(row).type" size="small" effect="light">{{ statusOf(row).text }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.devCertCenter.colActions')" width="90" align="right">
              <template #default="{ row }">
                <RowActionMenu :items="rowActions(row)" @command="(cmd: string) => onRowCommand(cmd, row)" />
              </template>
            </el-table-column>
          </el-table>

          <div v-else class="empty-block">
            <div class="empty-title">{{ t('pages.devCertCenter.issuedEmpty') }}</div>
            <div class="empty-hint">{{ t('pages.devCertCenter.issuedEmptyHint') }}</div>
          </div>
        </section>
      </div>

      <!-- 底部：本地 HTTPS 落地步骤 -->
      <section class="usage">
        <div class="usage-title">{{ t('pages.devCertCenter.usageTitle') }}</div>
        <ol class="usage-steps">
          <li>{{ t('pages.devCertCenter.usageStep1') }}</li>
          <li>{{ t('pages.devCertCenter.usageStep2') }}</li>
          <li>{{ t('pages.devCertCenter.usageStep3') }}</li>
        </ol>
        <div class="usage-hint mono">{{ t('pages.devCertCenter.hostsHint') }}</div>
      </section>
    </template>

    <!-- 导出弹窗 -->
    <el-dialog v-model="exportDialog.visible" :title="t('pages.devCertCenter.export')" width="440px">
      <div class="dialog-name mono">{{ exportDialog.name }}</div>
      <el-form label-position="top">
        <el-form-item :label="t('pages.devCertCenter.exportFormat')">
          <el-radio-group v-model="exportDialog.format" class="plain-radio-group">
            <el-radio value="pfx">{{ t('pages.devCertCenter.exportPfx') }}</el-radio>
            <el-radio value="cer">{{ t('pages.devCertCenter.exportCer') }}</el-radio>
            <el-radio value="pem">{{ t('pages.devCertCenter.exportPem') }}</el-radio>
          </el-radio-group>
          <div class="field-hint">{{ formatHint }}</div>
        </el-form-item>
        <el-form-item v-if="exportDialog.format === 'pfx'" :label="t('pages.devCertCenter.exportPasswordLabel')">
          <el-input
            v-model="exportDialog.password"
            type="password"
            show-password
            :placeholder="t('pages.devCertCenter.exportPasswordPlaceholder')"
          />
          <div class="field-hint">{{ t('pages.devCertCenter.exportPasswordHint') }}</div>
        </el-form-item>
      </el-form>
      <template #footer>
        <div class="dialog-actions">
          <el-button :disabled="exportDialog.busy" @click="exportDialog.visible = false">
            {{ t('pages.devCertCenter.exportCancel') }}
          </el-button>
          <el-button type="primary" :loading="exportDialog.busy" @click="doExport">
            {{ t('pages.devCertCenter.exportConfirm') }}
          </el-button>
        </div>
      </template>
    </el-dialog>

    <!-- 删除确认 -->
    <el-dialog v-model="deleteDialog.visible" :title="t('pages.devCertCenter.deleteConfirmTitle')" width="440px">
      <div class="danger-text dialog-warn">
        {{ t('pages.devCertCenter.deleteConfirm', { name: deleteDialog.name }) }}
      </div>
      <el-checkbox v-if="deleteDialog.removeTrust" v-model="deleteDialog.removeTrust" class="dialog-check">
        {{ t('pages.devCertCenter.deleteWithTrust') }}
      </el-checkbox>
      <template #footer>
        <div class="dialog-actions">
          <el-button :disabled="deleteDialog.busy" @click="deleteDialog.visible = false">
            {{ t('pages.devCertCenter.deleteCancel') }}
          </el-button>
          <el-button type="danger" :loading="deleteDialog.busy" @click="doDelete">
            {{ t('pages.devCertCenter.deleteConfirmBtn') }}
          </el-button>
        </div>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.dev-cert {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.host-alert {
  flex-shrink: 0;
}

.layout {
  display: grid;
  grid-template-columns: minmax(320px, 1fr) minmax(420px, 1.25fr);
  gap: 12px;
  align-items: start;
}

.panel {
  display: flex;
  flex-direction: column;
  padding: 12px 14px 14px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.panel-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 10px;
}

.panel-title {
  font-size: var(--ydl-font-md);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.head-meta {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.head-action {
  font-size: var(--ydl-font-xs);
}

.empty-block {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 4px;
  padding: 22px 12px;
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  text-align: center;
}

.empty-title {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-regular);
}

.empty-hint {
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.ca-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.ca-card {
  display: flex;
  flex-direction: column;
  gap: 5px;
  width: 100%;
  padding: 9px 11px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--ydl-surface);
  text-align: left;
  cursor: pointer;
  transition: border-color 0.15s ease;

  &:hover {
    border-color: var(--el-border-color);
  }

  &.is-active {
    border-color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
  }
}

.ca-main {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.ca-name {
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ca-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  font-size: var(--ydl-font-xs);
}

.divider {
  margin: 14px 0 10px;
}

.form-title {
  margin-bottom: 8px;
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.form {
  display: flex;
  flex-direction: column;
}

.inline-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
  gap: 0 12px;
}

.field-hint {
  margin-top: 3px;
  font-size: var(--ydl-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}

.submit {
  align-self: flex-start;
  margin-top: 2px;
}

.issued-table {
  width: 100%;
}

.san-cell {
  display: inline-block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.usage {
  flex-shrink: 0;
  padding: 11px 14px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.usage-title {
  margin-bottom: 6px;
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.usage-steps {
  margin: 0;
  padding-left: 18px;
  font-size: var(--ydl-font-xs);
  line-height: 1.8;
  color: var(--el-text-color-secondary);
}

.usage-hint {
  margin-top: 4px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.dialog-name {
  margin-bottom: 10px;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-primary);
  word-break: break-all;
}

.dialog-warn {
  font-size: var(--ydl-font-sm);
  line-height: 1.6;
}

.dialog-check {
  margin-top: 10px;
}

.dialog-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}

.mono {
  font-family: var(--ydl-font-mono);
}

.dim {
  color: var(--el-text-color-secondary);
}

.warn-text {
  color: var(--el-color-warning);
}

.danger-text {
  color: var(--el-color-danger);
}
</style>
