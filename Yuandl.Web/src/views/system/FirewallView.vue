<!--
  工具：防火墙规则（菜单：系统管理）
  路由：/management/firewall
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native、@/api/bridge
-->

<script setup lang="ts">
/**
 * Windows 防火墙规则管理（B-14，hostOnly）。
 * 读走 FwPolicy2 COM（普通用户即可）；启停/删除/新建需要管理员（服务端校验）。
 * 规则身份键由后端组合生成，删除按名字进行（同名规则一并删除，行上有提示）。
 */
import { ElMessage, ElMessageBox } from 'element-plus'
import { Delete, Plus, Refresh } from '@element-plus/icons-vue'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { hostApi, isHostAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import RowActionMenu, { type RowActionItem } from '@/components/RowActionMenu.vue'
import type { FwRuleDto, FwStatusDto } from '@/types/host'

const { t } = useI18n()
const hostReady = isHostAvailable()

const loading = ref(false)
const isAdmin = ref(false)
const status = ref<FwStatusDto | null>(null)
const rules = ref<FwRuleDto[]>([])
const totalCount = ref(0)
const truncated = ref(false)

const keyword = ref('')
const direction = ref('')
const action = ref('')
/** 协议过滤：0 = 全部（el-option 的 value 不能是 undefined，会触发 prop 类型告警） */
const protocol = ref(0)
const enabledOnly = ref(false)

/** 当前生效配置文件掩码下的高亮（1 域 / 2 专用 / 4 公用） */
const activeMask = computed(() => status.value?.activeProfiles ?? 0)

/** 三张配置文件卡的静态元数据（动态 t() 键会被词条门禁拦，这里显式映射）。 */
const profileCards = computed(() => [
  { key: 'domain', title: t('pages.firewall.profileDomain'), active: (activeMask.value & 1) !== 0, data: status.value?.domain },
  { key: 'private', title: t('pages.firewall.profilePrivate'), active: (activeMask.value & 2) !== 0, data: status.value?.private },
  { key: 'public', title: t('pages.firewall.profilePublic'), active: (activeMask.value & 4) !== 0, data: status.value?.public },
])

/** 动作名（allow/block）的词条。 */
function actionText(value: string | undefined): string {
  return value === 'allow' ? t('pages.firewall.actionAllow') : t('pages.firewall.actionBlock')
}

/** 加载状态卡 + 规则列表。 */
async function load(): Promise<void> {
  loading.value = true
  try {
    status.value = await hostApi.native.fwGetStatus()
    const result = await hostApi.native.fwListRules({
      keyword: keyword.value.trim(),
      direction: direction.value,
      action: action.value,
      protocol: protocol.value > 0 ? protocol.value : undefined,
      enabledOnly: enabledOnly.value,
      maxCount: 500,
    })
    rules.value = result.items
    totalCount.value = result.total
    truncated.value = result.truncated
  } catch (error) {
    ElMessage.error(formatHostError(error, 'pages.host.unknown'))
  } finally {
    loading.value = false
  }
}

/** 行操作：仅剩删除（启停走状态列开关）。 */
function rowActions(_row: FwRuleDto): RowActionItem[] {
  return [
    {
      command: 'delete',
      label: t('pages.firewall.delete'),
      icon: Delete,
      danger: true,
      disabled: !isAdmin.value,
    },
  ]
}

/** 删除规则：同名一并删除时显式提示。 */
async function onDelete(row: FwRuleDto): Promise<void> {
  const extra = row.sameNameCount > 1
    ? t('pages.firewall.confirmDeleteSameName', { count: row.sameNameCount })
    : ''
  try {
    await ElMessageBox.confirm(
      t('pages.firewall.confirmDelete', { name: row.name, extra }),
      t('pages.firewall.confirmDeleteTitle'),
      { type: 'warning' },
    )
  } catch {
    return
  }

  try {
    const { removed } = await hostApi.native.fwDeleteRule(row.key)
    ElMessage.success(t('pages.firewall.deleted', { count: removed }))
    await load()
  } catch (error) {
    ElMessage.error(formatHostError(error, 'pages.host.unknown'))
  }
}

/** 启停开关：失败即刷新回真实状态。 */
async function onToggle(row: FwRuleDto, enabled: boolean): Promise<void> {
  try {
    await hostApi.native.fwSetRuleEnabled(row.key, enabled)
    row.enabled = enabled
    ElMessage.success(enabled ? t('pages.firewall.toggledOn') : t('pages.firewall.toggledOff'))
  } catch (error) {
    ElMessage.error(formatHostError(error, 'pages.host.unknown'))
    await load()
  }
}

/** 分发行命令。 */
async function onRowCommand(command: string, row: FwRuleDto): Promise<void> {
  if (command === 'delete') await onDelete(row)
}

// 新建端口规则

const createDialog = ref(false)
const createForm = ref({
  name: '',
  description: '',
  protocol: 'tcp',
  localPorts: '',
  direction: 'in',
  action: 'allow',
})
const creating = ref(false)

/** 提交新建；后端校验名字冲突与参数合法性。 */
async function onCreate(): Promise<void> {
  if (creating.value) return
  creating.value = true
  try {
    await hostApi.native.fwCreatePortRule({
      name: createForm.value.name.trim(),
      description: createForm.value.description.trim(),
      protocol: createForm.value.protocol,
      localPorts: createForm.value.localPorts.trim(),
      direction: createForm.value.direction,
      action: createForm.value.action,
      profiles: 0x7fffffff,
    })
    ElMessage.success(t('pages.firewall.created'))
    createDialog.value = false
    createForm.value = { name: '', description: '', protocol: 'tcp', localPorts: '', direction: 'in', action: 'allow' }
    await load()
  } catch (error) {
    ElMessage.error(formatHostError(error, 'pages.host.unknown'))
  } finally {
    creating.value = false
  }
}

onMounted(async () => {
  if (!hostReady) return
  try {
    isAdmin.value = (await hostApi.native.fwIsAdmin()).isAdmin
  } catch {
    isAdmin.value = false
  }
  await load()
})
</script>

<template>
  <div class="page-shell firewall-page">
    <template v-if="hostReady">
      <!-- 配置文件状态 -->
      <div v-loading="loading" class="profiles">
        <div
          v-for="card in profileCards"
          :key="card.key"
          class="profile-card"
          :class="{ active: card.active }"
        >
          <div class="profile-head">
            <span class="profile-name">{{ card.title }}</span>
            <el-tag v-if="card.active" size="small" type="success">
              {{ t('pages.firewall.activeNow') }}
            </el-tag>
          </div>
          <div class="profile-line">
            <el-tag :type="card.data?.enabled ? 'success' : 'info'" size="small">
              {{ card.data?.enabled ? t('pages.firewall.firewallOn') : t('pages.firewall.firewallOff') }}
            </el-tag>
          </div>
          <div class="profile-line muted">
            {{ t('pages.firewall.inboundDefault') }}: {{ actionText(card.data?.defaultInboundAction) }}
            ·
            {{ t('pages.firewall.outboundDefault') }}: {{ actionText(card.data?.defaultOutboundAction) }}
          </div>
          <div v-if="card.data?.blockAllInboundTraffic" class="profile-line danger">
            {{ t('pages.firewall.blockAll') }}
          </div>
        </div>
        <div class="profile-card count-card">
          <div class="profile-head">
            <span class="profile-name">{{ t('pages.firewall.ruleCountLabel') }}</span>
          </div>
          <div class="count-number">{{ status?.ruleCount ?? '—' }}</div>
        </div>
      </div>

      <el-alert
        v-if="!isAdmin"
        :title="t('pages.firewall.adminRequiredHint')"
        type="info"
        :closable="false"
        class="admin-alert"
      />

      <!-- 规则列表 -->
      <div class="rules-card">
        <div class="filter-bar">
          <el-input
            v-model="keyword"
            :placeholder="t('pages.firewall.searchPlaceholder')"
            clearable
            class="filter-input"
            @keyup.enter="load"
            @clear="load"
          />
          <el-select v-model="direction" class="filter-select" @change="load">
            <el-option :label="t('pages.firewall.directionAll')" value="" />
            <el-option :label="t('pages.firewall.directionIn')" value="in" />
            <el-option :label="t('pages.firewall.directionOut')" value="out" />
          </el-select>
          <el-select v-model="action" class="filter-select" @change="load">
            <el-option :label="t('pages.firewall.actionAll')" value="" />
            <el-option :label="t('pages.firewall.actionAllow')" value="allow" />
            <el-option :label="t('pages.firewall.actionBlock')" value="block" />
          </el-select>
          <el-select v-model="protocol" class="filter-select narrow" @change="load">
            <el-option :label="t('pages.firewall.protocolAll')" :value="0" />
            <el-option label="TCP" :value="6" />
            <el-option label="UDP" :value="17" />
          </el-select>
          <el-checkbox v-model="enabledOnly" @change="load">
            {{ t('pages.firewall.enabledOnly') }}
          </el-checkbox>
          <div class="filter-spacer" />
          <el-button type="primary" :icon="Plus" :disabled="!isAdmin" @click="createDialog = true">
            {{ t('pages.firewall.create') }}
          </el-button>
          <el-button :icon="Refresh" @click="load">{{ t('pages.firewall.refresh') }}</el-button>
        </div>

        <div class="rules-table-wrap">
          <el-table v-loading="loading" :data="rules" class="rules-table" size="default" height="100%">
          <el-table-column :label="t('pages.firewall.colName')" min-width="240">
            <template #default="{ row }">
              <div class="rule-name" :title="row.description">{{ row.name }}</div>
              <div class="rule-sub">{{ row.groupName }}</div>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.firewall.colProtocol')" width="90">
            <template #default="{ row }">{{ row.protocolName }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.firewall.colPorts')" width="130">
            <template #default="{ row }">
              <span class="mono">{{ row.localPorts || t('pages.firewall.anyPort') }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.firewall.colApp')" min-width="160">
            <template #default="{ row }">
              <span class="rule-app" :title="row.applicationName">{{ row.applicationName || t('pages.firewall.anyApp') }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.firewall.colDirection')" width="88">
            <template #default="{ row }">
              <el-tag :type="row.direction === 'in' ? 'warning' : 'primary'" size="small">
                {{ row.direction === 'in' ? t('pages.firewall.directionIn') : t('pages.firewall.directionOut') }}
              </el-tag>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.firewall.colAction')" width="80">
            <template #default="{ row }">
              <el-tag :type="row.action === 'allow' ? 'success' : 'danger'" size="small">
                {{ actionText(row.action) }}
              </el-tag>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.firewall.colStatus')" width="90">
            <template #default="{ row }">
              <el-switch
                :model-value="row.enabled"
                :disabled="!isAdmin"
                @change="(value: string | number | boolean) => onToggle(row, Boolean(value))"
              />
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.firewall.colOps')" width="90" align="center">
            <template #default="{ row }">
              <RowActionMenu :items="rowActions(row)" @command="(cmd: string) => onRowCommand(cmd, row)" />
            </template>
          </el-table-column>
          <template #empty>
            <el-empty :description="t('pages.firewall.empty')" />
          </template>
        </el-table>
        </div>

        <div v-if="truncated" class="truncated-hint">
          {{ t('pages.firewall.truncatedHint', { total: totalCount }) }}
        </div>
      </div>

      <!-- 新建端口规则 -->
      <el-dialog v-model="createDialog" :title="t('pages.firewall.createTitle')" width="480px">
        <el-form label-position="top">
          <el-form-item :label="t('pages.firewall.fieldName')" required>
            <el-input v-model="createForm.name" :placeholder="t('pages.firewall.fieldNamePlaceholder')" />
          </el-form-item>
          <el-form-item :label="t('pages.firewall.fieldDescription')">
            <el-input v-model="createForm.description" />
          </el-form-item>
          <div class="form-row">
            <el-form-item :label="t('pages.firewall.fieldProtocol')">
              <el-radio-group v-model="createForm.protocol">
                <el-radio-button value="tcp">TCP</el-radio-button>
                <el-radio-button value="udp">UDP</el-radio-button>
              </el-radio-group>
            </el-form-item>
            <el-form-item :label="t('pages.firewall.fieldDirection')">
              <el-radio-group v-model="createForm.direction">
                <el-radio-button value="in">{{ t('pages.firewall.directionIn') }}</el-radio-button>
                <el-radio-button value="out">{{ t('pages.firewall.directionOut') }}</el-radio-button>
              </el-radio-group>
            </el-form-item>
            <el-form-item :label="t('pages.firewall.fieldAction')">
              <el-radio-group v-model="createForm.action">
                <el-radio-button value="allow">{{ t('pages.firewall.actionAllow') }}</el-radio-button>
                <el-radio-button value="block">{{ t('pages.firewall.actionBlock') }}</el-radio-button>
              </el-radio-group>
            </el-form-item>
          </div>
          <el-form-item :label="t('pages.firewall.fieldPorts')" required>
            <el-input v-model="createForm.localPorts" :placeholder="t('pages.firewall.fieldPortsPlaceholder')" class="mono" />
          </el-form-item>
        </el-form>
        <template #footer>
          <el-button :disabled="creating" @click="createDialog = false">{{ t('pages.firewall.createCancel') }}</el-button>
          <el-button type="primary" :loading="creating" @click="onCreate">{{ t('pages.firewall.createConfirm') }}</el-button>
        </template>
      </el-dialog>
    </template>

    <el-empty v-else :description="t('pages.firewall.hostUnavailable')" />
  </div>
</template>

<style lang="scss" scoped>
.firewall-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.profiles {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 12px;
}

.profile-card {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-extra-light);
  padding: 12px 14px;
  display: flex;
  flex-direction: column;
  gap: 6px;

  &.active {
    border-color: var(--el-color-success-light-5);
  }
}

.profile-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.profile-name {
  font-weight: 600;
}

.profile-line {
  font-size: var(--ydl-font-sm);

  &.muted {
    color: var(--el-text-color-secondary);
  }

  &.danger {
    color: var(--el-color-danger);
  }
}

.count-card .count-number {
  font-size: 26px;
  font-weight: 600;
  line-height: 1.2;
}

.admin-alert {
  --el-alert-padding: 8px 12px;
}

.rules-card {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: 12px 14px;
  display: flex;
  flex-direction: column;
  gap: 10px;
  flex: 1;
  min-height: 0;
}

// 表格容器撑满剩余高度，表体内部滚动（表头固定），不再撑高整页
.rules-table-wrap {
  flex: 1;
  min-height: 0;
}

.filter-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.filter-input {
  width: 260px;
}

.filter-select {
  width: 120px;

  &.narrow {
    width: 96px;
  }
}

.filter-spacer {
  flex: 1;
}

.rules-table {
  :deep(.rule-name) {
    font-weight: 500;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  :deep(.rule-sub) {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  :deep(.rule-app) {
    display: block;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
}

.truncated-hint {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.form-row {
  display: flex;
  gap: 16px;
  flex-wrap: wrap;
}
</style>
