<script setup lang="ts">
import { computed, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import type {
  ApiCookieRow,
  ApiEnvironmentModel,
  ApiNodeModel,
  ApiVariableModel,
} from '@/utils/apiClient/model'
import { describeVariables, resolveEnvironment, type VarScope } from '@/utils/apiClient/variables'

/**
 * 变量 / 环境 / Cookie 管理面板（清单 ③）
 * ----------------------------------------------------------------------------
 * 三段职责，按作用域归属分：
 *
 * | 区段   | 数据落在哪                               | 作用范围                     |
 * |--------|-----------------------------------------|------------------------------|
 * | 变量   | 全局行 `RequestGroup_info.varsJson`      | 全部请求                     |
 * |        | 当前节点 `.varsJson`                     | 该节点及其子孙请求           |
 * | 环境   | 当前节点 `.envJson`（多套，可继承）       | 同一节点作用域，按名字启用   |
 * | Cookie | 当前节点 `.cookieJson`                    | 该集合发出的请求自动带 Cookie |
 *
 * 🔴 与环境相关的两条设计取舍：
 * 1. **环境挂在"最内层有环境的节点"上**，而不是单独一张表。旧版没有环境概念，
 *    新增一张表需要改连接串/迁移/权限；挂在既有节点上则「零 DDL 增量、随树导出」。
 * 2. **当前启用哪个环境不进库**（`activeEnv` 只是前端内存字段）。它属于"本机偏好"，
 *    落库会让两台机器互相覆盖对方的选择；与 Bruno 的做法一致（切环境是本地状态）。
 *
 * 🔴 本面板**直接改写传入的节点对象**（与 `ApiRequestPanel` 同一套约定，见其文件头），
 * 改完 `emit('dirty')` 由页面决定何时落库 —— 逐字段 emit 会写几十个分支。
 */
const props = defineProps<{
  /** 全局配置单例行（可能不存在） */
  globalNode: ApiNodeModel | null
  /** 当前请求所属节点（环境 / Cookie / 节点变量挂在它上面） */
  ownerNode: ApiNodeModel | null
  /** 已合并的作用域链（只读，用于"生效值"预览） */
  scopes: VarScope[]
}>()

/**
 * 改动上报。
 *
 * 只报「有改动」，**不带作用域**：本面板会改到两个对象（`globalNode` 与 `ownerNode`，
 * 在库里是两行），让 35 处内联输入各自判断"我属于哪一行"既脆又啰嗦
 * （el-table 的单元格作用域里拿不到"这行属于哪张表"）。改为由页面在落库时把两行都存一遍
 * —— 多一次 PATCH，换掉一个容易错的隐式约定。见 `ApiClientView.flushSidePanelSave`。
 */
const emit = defineEmits<{ (e: 'dirty'): void }>()

const tab = ref<'vars' | 'env' | 'cookie'>('vars')

const VAR_TYPES: Array<{ value: ApiVariableModel['type']; label: string }> = [
  { value: 'string', label: '字符串' },
  { value: 'number', label: '数字' },
  { value: 'boolean', label: '布尔' },
  { value: 'secret', label: '密文' },
]

/** 当前节点的环境列表可写引用（无节点时为 null，全部入口禁用） */
const environments = computed<ApiEnvironmentModel[]>(() => props.ownerNode?.environments ?? [])

/** 当前节点启用中的环境名 */
const activeEnv = computed({
  get: () => props.ownerNode?.activeEnv ?? '',
  set: (value: string) => {
    if (!props.ownerNode) return
    props.ownerNode.activeEnv = value
    emit('dirty')
  },
})

/** 打开编辑的环境名 */
const editingEnv = ref('')

/** 正在编辑的环境对象 */
const editingEnvironment = computed<ApiEnvironmentModel | null>(
  () => environments.value.find((env) => env.name === editingEnv.value) ?? null,
)

/** 生效值预览（把作用域链摊开，让用户看到最终用的是哪个值） */
const effective = computed(() => describeVariables(props.scopes))

/** 当前环境解析后的扁平表（含继承来的，用于环境页脚提示） */
const resolvedActive = computed(() => {
  if (!props.ownerNode || !activeEnv.value) return []
  const resolved = resolveEnvironment(environments.value, activeEnv.value)
  return Object.entries(resolved).sort((a, b) => a[0].localeCompare(b[0]))
})

/** 无环境时新建的名字（避免重名） */
function nextEnvName(): string {
  const used = new Set(environments.value.map((env) => env.name))
  let index = environments.value.length + 1
  while (used.has(`环境 ${index}`)) index += 1
  return `环境 ${index}`
}

// ---------------------------------------------------------------------------
// 变量增删
// ---------------------------------------------------------------------------
function addVar(list: ApiVariableModel[]): void {
  list.push({ name: '', value: '', type: 'string', enabled: true })
  emit('dirty')
}

/**
 * 删除一行变量。
 *
 * 这里**用 splice 而不是 filter 重建数组**：`list` 是从 props 拿到的响应式数组引用，
 * 直接改它能保留其它行的对象身份（Element Plus 的输入框不会丢焦点）。
 */
function removeVar(list: ApiVariableModel[], index: number): void {
  list.splice(index, 1)
  emit('dirty')
}

/** 全局变量列表的可写引用 */
const globalVars = computed<ApiVariableModel[]>(() => {
  if (!props.globalNode) return []
  return props.globalNode.vars
})

/** 当前节点变量列表的可写引用 */
const nodeVars = computed<ApiVariableModel[]>(() => props.ownerNode?.vars ?? [])

// ---------------------------------------------------------------------------
// 环境增删
// ---------------------------------------------------------------------------
async function addEnvironment(): Promise<void> {
  if (!props.ownerNode) return
  const name = nextEnvName()
  props.ownerNode.environments.push({ name, inherits: '', vars: [] })
  editingEnv.value = name
  // 新建后自动切过去（Bruno 的行为），省去用户再点一次
  props.ownerNode.activeEnv = name
  emit('dirty')
}

async function removeEnvironment(env: ApiEnvironmentModel): Promise<void> {
  if (!props.ownerNode) return

  try {
    await ElMessageBox.confirm(
      `删除环境「${env.name}」？其它环境若继承它，继承来的变量会一并失效。`,
      '友情提示',
      { confirmButtonText: '确定删除', cancelButtonText: '取消删除', type: 'warning' },
    )
  } catch {
    // 用户取消：ElMessageBox 以 reject 表达「取消」，不是错误
    return
  }

  const node = props.ownerNode
  const index = node.environments.findIndex((item) => item === env)
  if (index < 0) return

  node.environments.splice(index, 1)

  // 被删的正好是启用中的环境 → 回落到第一个（或空），否则界面上"启用环境"会指向不存在的名字
  if (node.activeEnv === env.name) {
    node.activeEnv = node.environments[0]?.name ?? ''
  }

  if (editingEnv.value === env.name) {
    editingEnv.value = node.environments[0]?.name ?? ''
  }

  emit('dirty')
}

/** 环境名不可重名（重名会让"继承"和"启用哪个"产生歧义） */
function renameEnvironment(env: ApiEnvironmentModel, name: string): void {
  const trimmed = name.trim()
  if (!trimmed || trimmed === env.name) return
  if (environments.value.some((item) => item !== env && item.name === trimmed)) {
    ElMessage.warning(`已存在名为「${trimmed}」的环境`)
    return
  }

  const previous = env.name
  env.name = trimmed

  // 改名要连带修好三处引用，否则会留下"指向已不存在环境"的悬空名字
  if (props.ownerNode?.activeEnv === previous) props.ownerNode.activeEnv = trimmed
  if (editingEnv.value === previous) editingEnv.value = trimmed
  for (const item of environments.value) {
    if (item.inherits === previous) item.inherits = trimmed
  }

  emit('dirty')
}

/** 可继承的目标环境（排除自己，否则形成自环） */
function inheritOptions(env: ApiEnvironmentModel): string[] {
  return environments.value.filter((item) => item !== env).map((item) => item.name)
}

// ---------------------------------------------------------------------------
// 环境批量导入 / 导出（清单 三.7）
// ---------------------------------------------------------------------------
const ioVisible = ref(false)
const ioText = ref('')
/** 导入模式：合并（同名覆盖）或替换 */
const ioMode = ref<'merge' | 'replace'>('merge')

/** 导出：把当前节点的环境集合序列化成 JSON（只导出环境，不含 Cookie / 变量） */
function openExport(): void {
  ioMode.value = 'merge'
  ioText.value = JSON.stringify(environments.value, null, 2)
  ioVisible.value = true
}

/** 导入：解析 JSON 后按模式落到当前节点 */
function openImport(): void {
  ioMode.value = 'merge'
  ioText.value = ''
  ioVisible.value = true
}

function confirmIo(): void {
  if (!props.ownerNode) return
  const node = props.ownerNode

  let parsed: unknown
  try {
    parsed = JSON.parse(ioText.value)
  } catch (cause: unknown) {
    ElMessage.error(`JSON 解析失败：${cause instanceof Error ? cause.message : String(cause)}`)
    return
  }

  if (!Array.isArray(parsed)) {
    ElMessage.error('期望一个环境数组（顶层必须是 [ ... ]）')
    return
  }

  // 逐项校验并归一：外部文本是不可信输入，缺字段一律补默认值而不是让界面崩
  const incoming: ApiEnvironmentModel[] = parsed
    .filter((item): item is Record<string, unknown> => !!item && typeof item === 'object')
    .map((item) => ({
      name: typeof item.name === 'string' ? item.name : '',
      inherits: typeof item.inherits === 'string' ? item.inherits : '',
      vars: Array.isArray(item.vars)
        ? (item.vars as Array<Record<string, unknown>>)
            .filter((v) => v && typeof v === 'object')
            .map<ApiVariableModel>((v) => ({
              name: typeof v.name === 'string' ? v.name : '',
              value: v.value === null || v.value === undefined ? '' : String(v.value),
              type: (['string', 'number', 'boolean', 'secret'] as const).includes(
                v.type as ApiVariableModel['type'],
              )
                ? (v.type as ApiVariableModel['type'])
                : 'string',
              enabled: v.enabled !== false,
            }))
        : [],
    }))
    .filter((env) => env.name)

  if (incoming.length === 0) {
    ElMessage.warning('没有解析到有效的环境（每项至少要有 name）')
    return
  }

  if (ioMode.value === 'replace') {
    node.environments = incoming
    node.activeEnv = incoming[0]?.name ?? ''
    editingEnv.value = node.activeEnv
  } else {
    for (const env of incoming) {
      const existing = node.environments.find((item) => item.name === env.name)
      if (existing) {
        existing.inherits = env.inherits
        existing.vars = env.vars
      } else {
        node.environments.push(env)
      }
    }
    if (!node.activeEnv) {
      node.activeEnv = node.environments[0]?.name ?? ''
      editingEnv.value = node.activeEnv
    }
  }

  ioVisible.value = false
  emit('dirty')
  ElMessage.success(
    ioMode.value === 'replace' ? `已替换为 ${incoming.length} 套环境` : `已合并 ${incoming.length} 套环境`,
  )
}

// ---------------------------------------------------------------------------
// Cookie 增删
// ---------------------------------------------------------------------------
/** 节点级 Cookie */
const cookies = computed(() => props.ownerNode?.cookies ?? [])

/** 全局 Cookie（清单 八：全局 Cookie + 集合级 Cookie） */
const globalCookies = computed(() => props.globalNode?.cookies ?? [])

function addCookie(list: ApiCookieRow[]): void {
  const stamp = Date.now().toString(36)
  list.push({
    id: `ck-${stamp}-${list.length}`,
    name: '',
    value: '',
    domain: '',
    path: '/',
    secure: false,
    httpOnly: false,
    expires: '',
  })
  emit('dirty')
}

function removeCookie(list: ApiCookieRow[], index: number): void {
  list.splice(index, 1)
  emit('dirty')
}

/** 把响应里下发的 Cookie 合并进集合 Cookie（同名同域覆盖） */
</script>

<template>
  <div class="varpanel">
    <el-tabs v-model="tab" class="varpanel__tabs">
      <!-- ── 变量 ─────────────────────────────────────────────── -->
      <el-tab-pane name="vars">
        <template #label>
          <span>变量<i class="varpanel__badge">{{ effective.length }}</i></span>
        </template>

        <div class="varpanel__section">
          <div class="varpanel__head">
            <div>
              <span class="varpanel__title">全局变量</span>
              <span class="varpanel__sub">作用于所有请求（优先级最低）</span>
            </div>
            <el-button size="small" :disabled="!globalNode" @click="addVar(globalVars)">新增</el-button>
          </div>

          <el-table v-if="globalVars.length" :data="globalVars" size="small" stripe>
            <el-table-column label="启用" width="56" align="center">
              <template #default="{ row }">
                <el-checkbox v-model="row.enabled" @change="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="名称" width="150">
              <template #default="{ row }">
                <el-input v-model="row.name" size="small" placeholder="名称" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="值">
              <template #default="{ row }">
                <el-input
                  v-model="row.value"
                  size="small"
                  :type="row.type === 'secret' ? 'password' : 'text'"
                  show-password
                  placeholder="值"
                  @input="emit('dirty')"
                />
              </template>
            </el-table-column>
            <el-table-column label="类型" width="110">
              <template #default="{ row }">
                <el-select v-model="row.type" size="small" @change="emit('dirty')">
                  <el-option v-for="t in VAR_TYPES" :key="t.value" :label="t.label" :value="t.value" />
                </el-select>
              </template>
            </el-table-column>
            <el-table-column label="" width="52" align="center">
              <template #default="{ $index }">
                <el-button link type="danger" size="small" @click="removeVar(globalVars, $index)">
                  <el-icon><Delete /></el-icon>
                </el-button>
              </template>
            </el-table-column>
          </el-table>
          <el-empty v-else :image-size="50" description="没有全局变量" />
        </div>

        <div class="varpanel__section">
          <div class="varpanel__head">
            <div>
              <span class="varpanel__title">
                节点变量<template v-if="ownerNode"> · {{ ownerNode.name }}</template>
              </span>
              <span class="varpanel__sub">作用于本节点及子孙请求，优先级高于全局与环境</span>
            </div>
            <el-button size="small" :disabled="!ownerNode" @click="addVar(nodeVars)">新增</el-button>
          </div>

          <el-table v-if="nodeVars.length" :data="nodeVars" size="small" stripe>
            <el-table-column label="启用" width="56" align="center">
              <template #default="{ row }">
                <el-checkbox v-model="row.enabled" @change="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="名称" width="150">
              <template #default="{ row }">
                <el-input v-model="row.name" size="small" placeholder="名称" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="值">
              <template #default="{ row }">
                <el-input
                  v-model="row.value"
                  size="small"
                  :type="row.type === 'secret' ? 'password' : 'text'"
                  show-password
                  placeholder="值"
                  @input="emit('dirty')"
                />
              </template>
            </el-table-column>
            <el-table-column label="类型" width="110">
              <template #default="{ row }">
                <el-select v-model="row.type" size="small" @change="emit('dirty')">
                  <el-option v-for="t in VAR_TYPES" :key="t.value" :label="t.label" :value="t.value" />
                </el-select>
              </template>
            </el-table-column>
            <el-table-column label="" width="52" align="center">
              <template #default="{ $index }">
                <el-button link type="danger" size="small" @click="removeVar(nodeVars, $index)">
                  <el-icon><Delete /></el-icon>
                </el-button>
              </template>
            </el-table-column>
          </el-table>
          <el-empty v-else :image-size="50" description="没有节点变量" />
        </div>

        <!-- 生效值预览：排错时的关键信息（同名变量到底用了哪一个） -->
        <div class="varpanel__section">
          <div class="varpanel__head">
            <div>
              <span class="varpanel__title">生效值预览</span>
              <span class="varpanel__sub">同名时按「全局 &lt; 环境 &lt; 节点 &lt; 请求」取最高优先级</span>
            </div>
          </div>

          <el-table v-if="effective.length" :data="effective" size="small" stripe>
            <el-table-column prop="name" label="变量" width="180" />
            <el-table-column prop="value" label="最终值" show-overflow-tooltip />
            <el-table-column prop="source" label="来源" width="180">
              <template #default="{ row }">
                <el-tag size="small" effect="plain" type="info">{{ row.source }}</el-tag>
              </template>
            </el-table-column>
          </el-table>
          <el-empty v-else :image-size="50" description="当前作用域内没有可用变量" />
        </div>
      </el-tab-pane>

      <!-- ── 环境 ─────────────────────────────────────────────── -->
      <el-tab-pane name="env">
        <template #label>
          <span>环境<i class="varpanel__badge">{{ environments.length }}</i></span>
        </template>

        <el-alert
          v-if="!ownerNode"
          type="info"
          :closable="false"
          show-icon
          title="请先在左侧选中一个节点，环境与 Cookie 挂在节点上"
        />

        <template v-else>
            <div class="varpanel__head">
              <div>
                <span class="varpanel__title">{{ ownerNode.name }} 的环境</span>
                <span class="varpanel__sub">启用中的环境参与变量插值；「继承」会把父环境的值作为默认</span>
              </div>
              <div class="varpanel__actions">
                <el-button size="small" @click="openImport">导入</el-button>
                <el-button size="small" @click="openExport">导出</el-button>
                <el-button size="small" type="primary" @click="addEnvironment">新建环境</el-button>
              </div>
            </div>

          <div class="varpanel__env">
            <div class="varpanel__envlist">
              <div
                v-for="env in environments"
                :key="env.name"
                class="varpanel__envitem"
                :class="{ 'is-active': env.name === editingEnv }"
                @click="editingEnv = env.name"
              >
                <el-radio v-model="activeEnv" :value="env.name" @click.stop>{{ '' }}</el-radio>
                <span class="varpanel__envname">{{ env.name }}</span>
                <el-button link type="danger" size="small" @click.stop="removeEnvironment(env)">
                  <el-icon><Delete /></el-icon>
                </el-button>
              </div>
              <el-empty v-if="!environments.length" :image-size="50" description="还没有环境" />
            </div>

            <div class="varpanel__envbody">
              <template v-if="editingEnvironment">
                <div class="varpanel__envrow">
                  <span>名称</span>
                  <el-input
                    size="small"
                    :model-value="editingEnvironment.name"
                    @change="renameEnvironment(editingEnvironment, $event)"
                  />
                </div>

                <div class="varpanel__envrow">
                  <span>继承</span>
                  <el-select
                    v-model="editingEnvironment.inherits"
                    size="small"
                    clearable
                    placeholder="不继承"
                    @change="emit('dirty')"
                  >
                    <el-option
                      v-for="name in inheritOptions(editingEnvironment)"
                      :key="name"
                      :label="name"
                      :value="name"
                    />
                  </el-select>
                </div>

                <div class="varpanel__head">
                  <span class="varpanel__title">变量</span>
                  <el-button size="small" @click="addVar(editingEnvironment.vars)">新增</el-button>
                </div>

                <el-table
                  v-if="editingEnvironment.vars.length"
                  :data="editingEnvironment.vars"
                  size="small"
                  stripe
                >
                  <el-table-column label="启用" width="56" align="center">
                    <template #default="{ row }">
                      <el-checkbox v-model="row.enabled" @change="emit('dirty')" />
                    </template>
                  </el-table-column>
                  <el-table-column label="名称" width="150">
                    <template #default="{ row }">
                      <el-input v-model="row.name" size="small" @input="emit('dirty')" />
                    </template>
                  </el-table-column>
                  <el-table-column label="值">
                    <template #default="{ row }">
                      <el-input
                        v-model="row.value"
                        size="small"
                        :type="row.type === 'secret' ? 'password' : 'text'"
                        show-password
                        @input="emit('dirty')"
                      />
                    </template>
                  </el-table-column>
                  <el-table-column label="类型" width="110">
                    <template #default="{ row }">
                      <el-select v-model="row.type" size="small" @change="emit('dirty')">
                        <el-option v-for="t in VAR_TYPES" :key="t.value" :label="t.label" :value="t.value" />
                      </el-select>
                    </template>
                  </el-table-column>
                  <el-table-column label="" width="52" align="center">
                    <template #default="{ $index }">
                      <el-button
                        link
                        type="danger"
                        size="small"
                        @click="removeVar(editingEnvironment.vars, $index)"
                      >
                        <el-icon><Delete /></el-icon>
                      </el-button>
                    </template>
                  </el-table-column>
                </el-table>
                <el-empty v-else :image-size="40" description="这个环境还没有变量" />
              </template>
              <el-empty v-else :image-size="50" description="选中左侧一个环境进行编辑" />
            </div>
          </div>

          <div v-if="resolvedActive.length" class="varpanel__section">
            <div class="varpanel__head">
              <span class="varpanel__title">
                启用环境「{{ activeEnv }}」解析后的值（{{ resolvedActive.length }} 项，含继承）
              </span>
            </div>
            <el-table :data="resolvedActive.map(([name, value]) => ({ name, value }))" size="small" stripe>
              <el-table-column prop="name" label="变量" width="200" />
              <el-table-column prop="value" label="值" show-overflow-tooltip />
            </el-table>
          </div>
        </template>
      </el-tab-pane>

      <!-- ── Cookie ───────────────────────────────────────────── -->
      <el-tab-pane name="cookie">
        <template #label>
          <span>Cookie<i class="varpanel__badge">{{ globalCookies.length + cookies.length }}</i></span>
        </template>

        <!-- 全局 Cookie（清单 八）-->
        <div class="varpanel__section">
          <div class="varpanel__head">
            <div>
              <span class="varpanel__title">全局 Cookie</span>
              <span class="varpanel__sub">对所有请求生效（与全局变量同一单例行）</span>
            </div>
            <el-button size="small" :disabled="!globalNode" @click="addCookie(globalCookies)">
              新增
            </el-button>
          </div>

          <el-table v-if="globalCookies.length" :data="globalCookies" size="small" stripe>
            <el-table-column label="名称" width="150">
              <template #default="{ row }">
                <el-input v-model="row.name" size="small" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="值">
              <template #default="{ row }">
                <el-input v-model="row.value" size="small" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="域" width="160">
              <template #default="{ row }">
                <el-input v-model="row.domain" size="small" placeholder="留空=全部" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="路径" width="90">
              <template #default="{ row }">
                <el-input v-model="row.path" size="small" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="Secure" width="70" align="center">
              <template #default="{ row }">
                <el-checkbox v-model="row.secure" @change="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="HttpOnly" width="80" align="center">
              <template #default="{ row }">
                <el-checkbox v-model="row.httpOnly" @change="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="" width="52" align="center">
              <template #default="{ $index }">
                <el-button link type="danger" size="small" @click="removeCookie(globalCookies, $index)">
                  <el-icon><Delete /></el-icon>
                </el-button>
              </template>
            </el-table-column>
          </el-table>
          <el-empty v-else :image-size="50" description="没有全局 Cookie" />
        </div>

        <!-- 集合级 Cookie -->
        <div class="varpanel__section">
          <div class="varpanel__head">
            <div>
              <span class="varpanel__title">
                集合 Cookie<template v-if="ownerNode"> · {{ ownerNode.name }}</template>
              </span>
              <span class="varpanel__sub">
                发送时自动拼成 Cookie 请求头；响应面板「Cookie」视图里的下发项可复制到这里
              </span>
            </div>
            <el-button size="small" :disabled="!ownerNode" @click="addCookie(cookies)">新增</el-button>
          </div>

          <el-table v-if="cookies.length" :data="cookies" size="small" stripe>
            <el-table-column label="名称" width="150">
              <template #default="{ row }">
                <el-input v-model="row.name" size="small" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="值">
              <template #default="{ row }">
                <el-input v-model="row.value" size="small" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="域" width="160">
              <template #default="{ row }">
                <el-input v-model="row.domain" size="small" placeholder="留空=全部" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="路径" width="90">
              <template #default="{ row }">
                <el-input v-model="row.path" size="small" @input="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="Secure" width="70" align="center">
              <template #default="{ row }">
                <el-checkbox v-model="row.secure" @change="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="HttpOnly" width="80" align="center">
              <template #default="{ row }">
                <el-checkbox v-model="row.httpOnly" @change="emit('dirty')" />
              </template>
            </el-table-column>
            <el-table-column label="" width="52" align="center">
              <template #default="{ $index }">
                <el-button link type="danger" size="small" @click="removeCookie(cookies, $index)">
                  <el-icon><Delete /></el-icon>
                </el-button>
              </template>
            </el-table-column>
          </el-table>
          <el-empty v-else :image-size="50" description="没有集合 Cookie" />
        </div>
      </el-tab-pane>
    </el-tabs>

    <!-- 环境批量导入 / 导出（清单 三.7）-->
    <el-dialog v-model="ioVisible" title="环境导入 / 导出" width="620px" append-to-body>
      <el-radio-group v-model="ioMode" size="small" class="varpanel__iomode">
        <el-radio-button value="merge">合并（同名覆盖，其余保留）</el-radio-button>
        <el-radio-button value="replace">替换（清空后写入）</el-radio-button>
      </el-radio-group>

      <el-input
        v-model="ioText"
        type="textarea"
        :rows="14"
        class="mono"
        placeholder='[ { "name": "开发", "inherits": "", "vars": [ { "name": "baseUrl", "value": "https://dev.api", "type": "string", "enabled": true } ] } ]'
      />

      <template #footer>
        <el-button @click="ioVisible = false">取消</el-button>
        <el-button type="primary" @click="confirmIo">确定</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.varpanel {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;

  &__tabs {
    display: flex;
    flex-direction: column;
    min-height: 0;
    height: 100%;

    :deep(.el-tabs__content) {
      flex: 1;
      min-height: 0;
      overflow: auto;
    }
  }

  &__badge {
    font-style: normal;
    font-size: 11px;
    margin-left: 5px;
    padding: 0 5px;
    border-radius: 8px;
    background: var(--el-fill-color);
    color: var(--el-text-color-secondary);
    line-height: 16px;
    display: inline-block;
    vertical-align: 1px;
  }

  &__section {
    margin-bottom: 20px;
  }

  &__head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    margin-bottom: 8px;
  }

  &__actions {
    display: flex;
    gap: 6px;
    flex: none;
  }

  &__iomode {
    margin-bottom: 10px;
  }

  &__title {
    font-size: 13px;
    font-weight: 600;
  }

  &__sub {
    display: block;
    font-size: 11.5px;
    color: var(--el-text-color-secondary);
    margin-top: 2px;
  }

  &__env {
    display: flex;
    gap: 12px;
    min-height: 260px;
  }

  &__envlist {
    width: 200px;
    flex: none;
    border-right: 1px solid var(--el-border-color-lighter);
    padding-right: 8px;
    overflow: auto;
    max-height: 480px;
  }

  &__envitem {
    display: flex;
    align-items: center;
    gap: 4px;
    padding: 4px 6px;
    border-radius: 5px;
    cursor: pointer;

    &:hover {
      background: var(--el-fill-color-light);
    }

    &.is-active {
      background: var(--el-color-primary-light-9);
    }

    :deep(.el-radio) {
      margin-right: 0;
    }

    :deep(.el-radio__label) {
      display: none;
    }
  }

  &__envname {
    flex: 1;
    font-size: 13px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__envbody {
    flex: 1;
    min-width: 0;
  }

  &__envrow {
    display: flex;
    align-items: center;
    gap: 10px;
    margin-bottom: 10px;

    > span {
      width: 40px;
      flex: none;
      font-size: 13px;
      color: var(--el-text-color-secondary);
    }
  }
}
</style>
