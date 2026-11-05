<!--
  工具：屏幕明暗调节（菜单：系统工具）
  路由：/management/screen-adjust
  形态：桌面专属（浏览器不可用：SetDeviceGammaRamp 是进程级 GDI 调用）
  前后端链路：hostApi.screenAdjust.apply/reset/getConfig/saveConfig
             → native.ScreenAdjustApply / ScreenAdjustReset / ScreenAdjustGetConfig / ScreenAdjustSaveConfig
             → Yuandl.Services/System/ScreenGammaService.cs
-->

<script setup lang="ts">
/**
 * 屏幕明暗调节页。
 *
 * GDI Gamma Ramp 系统级全屏调节：亮度 / 对比度 / 伽马 / 色温 / 饱和度（近似）+ RGB 通道微调。
 * 🔴 调节作用于**整个屏幕**（含本应用）：拖动滑杆即时生效，「复位」一键还原；
 *    若把手柄调到看不见，切到此页后滑杆仍在原位，复位按钮位置固定可盲操作。
 */

import { hostApi } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import { APP_TABLES, describeDataError } from '@/api/appData'
import { Check, Delete, Plus, RefreshLeft } from '@element-plus/icons-vue'
import type { ScreenAdjustParamsDto } from '@/types/host'

defineOptions({ name: 'management-screen-adjust' })

const { t } = useI18n()

/** 当前参数（默认全中性） */
const params = ref<ScreenAdjustParamsDto>({
  brightness: 100,
  contrast: 0,
  gamma: 1,
  kelvin: 6500,
  saturation: 0,
  red: 0,
  green: 0,
  blue: 0,
})

/** 应用中（防抖标志） */
const applying = ref(false)
/** 驱动降级提示（floor > 0 时展示） */
const degradedFloor = ref(0)

/** 开机恢复开关（保存进 appsettings） */
const restoreOnStart = ref(false)

/** 色温档（预设快捷） */
const KELVIN_PRESETS = [3400, 4500, 5600, 6500, 7500] as const

/** 防抖计时器（滑杆连续拖动只落最后一次；本机未装 VueUse，本地实现） */
let applyTimer: ReturnType<typeof setTimeout> | undefined

/**
 * 应用当前参数（防抖 120ms；全中性时宿主侧自动复位）。
 */
function applyNow(): void {
  clearTimeout(applyTimer)
  applyTimer = setTimeout(() => {
    void (async () => {
      applying.value = true
      try {
        const res = await hostApi.screenAdjust.apply(params.value)
        degradedFloor.value = res.floor
        if (res.error) {
          ElMessage.warning(res.error)
        }
      } catch (cause) {
        ElMessage.error(formatHostError(cause))
      } finally {
        applying.value = false
      }
    })()
  }, 120)
}

/**
 * 复位全部显示器到原始曲线（滑杆也回默认值）。
 */
async function reset(): Promise<void> {
  try {
    await hostApi.screenAdjust.reset()
    params.value = {
      brightness: 100,
      contrast: 0,
      gamma: 1,
      kelvin: 6500,
      saturation: 0,
      red: 0,
      green: 0,
      blue: 0,
    }
    degradedFloor.value = 0
    ElMessage.success(t('pages.screenAdjust.resetDone'))
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/**
 * 快速切到色温预设档。
 * @param kelvin 目标色温
 */
function setKelvin(kelvin: number): void {
  params.value.kelvin = kelvin
  applyNow()
}

/**
 * 保存当前档位为持久化配置（含开机恢复开关）。
 */
async function saveConfig(): Promise<void> {
  try {
    await hostApi.screenAdjust.saveConfig({
      Brightness: params.value.brightness,
      Contrast: params.value.contrast,
      Gamma: params.value.gamma,
      Kelvin: params.value.kelvin,
      Saturation: params.value.saturation,
      Red: params.value.red,
      Green: params.value.green,
      Blue: params.value.blue,
      RestoreOnStart: restoreOnStart.value,
    })
    ElMessage.success(
      restoreOnStart.value
        ? t('pages.screenAdjust.savedWithRestore')
        : t('pages.screenAdjust.saved'),
    )
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/* 快捷场景 */

/** 场景参数（与滑杆同构） */
type SceneParams = ScreenAdjustParamsDto

/** 场景条目：内置场景没有 id，自定义场景的 key 用 `db-<主键>` */
interface ScreenScene {
  key: string
  /** 数据库主键（内置场景无） */
  id?: number
  name: string
  params: SceneParams
  /** 内置场景不落库、不可删除 */
  builtin: boolean
}

/**
 * 自定义场景在 `Keyboard_Info` 里的定位标签。
 *
 * 🔴 为什么复用这张表而不是新建一张：它是**页面级键值表**
 * （`PageType` + `ActionType` + `PageTitle` + `Value` 四件套），
 * 新建表要给远程生产库做 DDL —— 本项目明确规定不对生产库改结构。
 * 场景参数序列化后约 110 字符，塞得进 `Value`（nvarchar 255）。
 * 现有消费者只有 MouseKeyPage（按 `PageType='MouseKeyPage'` 过滤），互不干扰。
 */
const SCENE_PAGE_TYPE = 'ScreenAdjust'
const SCENE_ACTION_TYPE = 'scene'

/** `Keyboard_Info` 行（camelCase，与宿主 BridgeJson.Api 一致） */
interface SceneRow {
  id: number
  value: string
  defaultValue: string
  pageTitle: string
  pageType: string
  actionType: string
  isSystem: boolean
  status: boolean
  keyType: number
}

/** 内置场景（参数固定，任何环境都可一键套用） */
const BUILTIN_SCENES: readonly { key: string; nameKey: string; params: SceneParams }[] = [
  {
    key: 'day',
    nameKey: 'sceneDay',
    params: { brightness: 100, contrast: 0, gamma: 1, kelvin: 6500, saturation: 0, red: 0, green: 0, blue: 0 },
  },
  {
    key: 'office',
    nameKey: 'sceneOffice',
    params: { brightness: 92, contrast: 6, gamma: 0.98, kelvin: 6000, saturation: -8, red: 0, green: 0, blue: 0 },
  },
  {
    key: 'night',
    nameKey: 'sceneNight',
    params: { brightness: 74, contrast: -6, gamma: 1.06, kelvin: 4500, saturation: -14, red: 0, green: 0, blue: 0 },
  },
  {
    key: 'midnight',
    nameKey: 'sceneMidnight',
    params: { brightness: 52, contrast: -12, gamma: 1.14, kelvin: 3400, saturation: -22, red: 0, green: 0, blue: 0 },
  },
  {
    key: 'reading',
    nameKey: 'sceneReading',
    params: { brightness: 86, contrast: 12, gamma: 1.02, kelvin: 5600, saturation: -30, red: 0, green: 0, blue: 0 },
  },
  {
    key: 'movie',
    nameKey: 'sceneMovie',
    params: { brightness: 100, contrast: 18, gamma: 1.1, kelvin: 7000, saturation: 22, red: 0, green: 0, blue: 0 },
  },
]

/** 数据库里的自定义场景 */
const dbScenes = ref<ScreenScene[]>([])

/** 数据库是否可用（读失败时置 false，页面给出提示并禁用保存） */
const sceneDbAvailable = ref(true)

/** 保存场景对话框 */
const sceneDialogVisible = ref(false)
const sceneName = ref('')
const savingScene = ref(false)

/** 合并内置 + 自定义场景（名称走 t()，切语言即时生效） */
const scenes = computed<ScreenScene[]>(() => [
  ...BUILTIN_SCENES.map((item) => ({
    key: item.key,
    name: t(`pages.screenAdjust.${item.nameKey}`),
    params: item.params,
    builtin: true,
  })),
  ...dbScenes.value,
])

/** 参数数值兜底（防止库里存了脏数据把滑杆顶飞） */
function num(value: unknown, min: number, max: number, fallback: number): number {
  return typeof value === 'number' && Number.isFinite(value)
    ? Math.min(max, Math.max(min, value))
    : fallback
}

/**
 * 把数据库行还原成场景。
 *
 * @param row `Keyboard_Info` 一行。
 * @returns 解析成功的场景；`Value` 不是合法 JSON 时返回 null（跳过该行，不炸整页）。
 */
function parseSceneRow(row: SceneRow): ScreenScene | null {
  try {
    const parsed = JSON.parse(row.value) as Partial<SceneParams>
    if (!parsed || typeof parsed !== 'object') return null
    return {
      key: `db-${row.id}`,
      id: row.id,
      name: row.pageTitle,
      builtin: false,
      params: {
        brightness: num(parsed.brightness, 20, 100, 100),
        contrast: num(parsed.contrast, -50, 100, 0),
        gamma: num(parsed.gamma, 0.2, 3, 1),
        kelvin: num(parsed.kelvin, 1500, 12000, 6500),
        saturation: num(parsed.saturation, -100, 100, 0),
        red: num(parsed.red, -100, 100, 0),
        green: num(parsed.green, -100, 100, 0),
        blue: num(parsed.blue, -100, 100, 0),
      },
    }
  } catch {
    return null
  }
}

/** 载入自定义场景；数据库不可用时只保留内置场景并提示 */
async function loadScenes(): Promise<void> {
  try {
    const rows = await hostApi.data.list<SceneRow>(APP_TABLES.keyboardInfo)
    dbScenes.value = rows
      .filter((row) => row.pageType === SCENE_PAGE_TYPE && row.actionType === SCENE_ACTION_TYPE && row.status !== false)
      .map(parseSceneRow)
      .filter((scene): scene is ScreenScene => scene !== null)
    sceneDbAvailable.value = true
  } catch {
    // 读不到库不是致命错误：内置场景与手动调节照常可用，页面上给一条提示
    sceneDbAvailable.value = false
  }
}

/** 场景摘要文案（明暗 / 对比 / 色温 / 饱和一眼可见） */
function sceneSummary(p: SceneParams): string {
  // 正数带 + 号，负数自带 - 号，0 显示 0
  const signed = (value: number): string => (value > 0 ? `+${value}` : String(value))
  return `${p.brightness}% · ${t('pages.screenAdjust.contrast')} ${signed(p.contrast)} · ${p.kelvin}K · ${t('pages.screenAdjust.saturation')} ${signed(p.saturation)}`
}

/** 当前参数是否正好等于该场景 */
function isSceneActive(scene: ScreenScene): boolean {
  const keys = ['brightness', 'contrast', 'gamma', 'kelvin', 'saturation', 'red', 'green', 'blue'] as const
  return keys.every((key) => params.value[key] === scene.params[key])
}

/**
 * 一键套用场景。
 *
 * @param scene 目标场景。
 */
function applyScene(scene: ScreenScene): void {
  params.value = { ...scene.params }
  applyNow()
  ElMessage.success(t('pages.screenAdjust.sceneApplied', { name: scene.name }))
}

/** 打开「保存为场景」对话框 */
function openSceneDialog(): void {
  sceneName.value = ''
  sceneDialogVisible.value = true
}

/** 把当前参数存成场景（同名则覆盖） */
async function confirmSaveScene(): Promise<void> {
  const name = sceneName.value.trim()
  if (!name) {
    ElMessage.warning(t('pages.screenAdjust.sceneNameRequired'))
    return
  }

  savingScene.value = true
  try {
    const existing = dbScenes.value.find((scene) => scene.name.toLowerCase() === name.toLowerCase())
    if (existing?.id) {
      await hostApi.data.update<SceneRow>(APP_TABLES.keyboardInfo, {
        id: existing.id,
        value: JSON.stringify(params.value),
        defaultValue: '',
        pageTitle: name,
        pageType: SCENE_PAGE_TYPE,
        actionType: SCENE_ACTION_TYPE,
        isSystem: false,
        status: true,
        keyType: 0,
      })
      existing.name = name
      existing.params = { ...params.value }
    } else {
      const id = await hostApi.data.insert(APP_TABLES.keyboardInfo, {
        value: JSON.stringify(params.value),
        defaultValue: '',
        pageTitle: name,
        pageType: SCENE_PAGE_TYPE,
        actionType: SCENE_ACTION_TYPE,
        isSystem: false,
        status: true,
        keyType: 0,
      })
      dbScenes.value.push({ key: `db-${id}`, id, name, params: { ...params.value }, builtin: false })
    }

    sceneDialogVisible.value = false
    ElMessage.success(t('pages.screenAdjust.sceneSaved', { name }))
  } catch (cause) {
    ElMessage.error(describeDataError(cause, t('pages.screenAdjust.sceneSave')))
  } finally {
    savingScene.value = false
  }
}

/**
 * 删除自定义场景（内置场景不可删）。
 *
 * @param scene 目标场景。
 */
async function removeScene(scene: ScreenScene): Promise<void> {
  if (!scene.id) return

  try {
    await ElMessageBox.confirm(
      t('pages.screenAdjust.sceneDeleteConfirm', { name: scene.name }),
      t('pages.screenAdjust.sceneDeleteTitle'),
      { type: 'warning', confirmButtonText: t('pages.screenAdjust.dialogSave'), cancelButtonText: t('pages.screenAdjust.dialogCancel') },
    )
  } catch {
    return
  }

  try {
    await hostApi.data.remove(APP_TABLES.keyboardInfo, scene.id)
    dbScenes.value = dbScenes.value.filter((item) => item.id !== scene.id)
    ElMessage.success(t('pages.screenAdjust.sceneDeleted', { name: scene.name }))
  } catch (cause) {
    ElMessage.error(describeDataError(cause, t('pages.screenAdjust.sceneDeleteTitle')))
  }
}

// 页面打开时回读持久化配置（若配置非中性且未恢复，提示可一键恢复）
onMounted(async () => {
  try {
    const res = await hostApi.screenAdjust.getConfig()
    const c = res.config ?? {}
    restoreOnStart.value = c.RestoreOnStart === true
    if (!restoreOnStart.value && c.Brightness !== undefined) {
      // 有存档但没开恢复：滑杆对齐存档（不自动应用，避免页面一开就改屏幕）
      params.value = {
        brightness: c.Brightness ?? 100,
        contrast: c.Contrast ?? 0,
        gamma: c.Gamma ?? 1,
        kelvin: c.Kelvin ?? 6500,
        saturation: c.Saturation ?? 0,
        red: c.Red ?? 0,
        green: c.Green ?? 0,
        blue: c.Blue ?? 0,
      }
    }
  } catch {
    // 读不到配置就用默认中性档
  }

  // 场景与配置互不阻塞：谁先回来先渲染
  void loadScenes()
})

// 离开页面不复位：屏幕调节本就该常驻（用户调暗后切走仍要保持）
const isNeutral = computed(
  () =>
    params.value.brightness === 100 &&
    params.value.contrast === 0 &&
    params.value.gamma === 1 &&
    params.value.kelvin === 6500 &&
    params.value.saturation === 0 &&
    params.value.red === 0 &&
    params.value.green === 0 &&
    params.value.blue === 0,
)
</script>

<template>
  <div class="page">
    <el-alert
      type="warning"
      :title="t('pages.screenAdjust.fullScreenWarn')"
      :closable="false"
      show-icon
      class="warn"
    />

    <el-card shadow="never" class="panel">
      <template #header>
        <div class="bar">
          <span class="panel-title">{{ t('pages.screenAdjust.sceneTitle') }}</span>
          <el-button :icon="Plus" :disabled="!sceneDbAvailable" @click="openSceneDialog">
            {{ t('pages.screenAdjust.sceneSave') }}
          </el-button>
        </div>
      </template>

      <p class="scene-hint">{{ t('pages.screenAdjust.sceneHint') }}</p>

      <div class="scene-grid">
        <div
          v-for="scene in scenes"
          :key="scene.key"
          class="scene-chip"
          :class="{ 'is-active': isSceneActive(scene) }"
          role="button"
          tabindex="0"
          @click="applyScene(scene)"
          @keydown.enter.prevent="applyScene(scene)"
          @keydown.space.prevent="applyScene(scene)"
        >
          <span class="scene-head">
            <el-icon v-if="isSceneActive(scene)" class="scene-check"><Check /></el-icon>
            <span class="scene-name">{{ scene.name }}</span>
          </span>
          <span class="scene-meta">{{ sceneSummary(scene.params) }}</span>
          <el-button
            v-if="!scene.builtin"
            class="scene-del"
            :icon="Delete"
            text
            :title="t('pages.screenAdjust.sceneDeleteTitle')"
            @click.stop="removeScene(scene)"
          />
        </div>
      </div>

      <el-alert
        v-if="!sceneDbAvailable"
        type="info"
        :title="t('pages.screenAdjust.sceneDbHint')"
        :closable="false"
        show-icon
        class="scene-alert"
      />
    </el-card>

    <el-card shadow="never" class="panel">
      <template #header>
        <div class="bar">
          <span class="panel-title">{{ t('pages.screenAdjust.title') }}</span>
          <div class="bar-right">
            <el-button :icon="RefreshLeft" :disabled="isNeutral" @click="reset">
              {{ t('pages.screenAdjust.reset') }}
            </el-button>
          </div>
        </div>
      </template>

      <div class="sliders">
        <div class="slider-row">
          <span class="slider-label">{{ t('pages.screenAdjust.brightness') }}</span>
          <el-slider
            v-model="params.brightness"
            :min="20"
            :max="100"
            :step="1"
            class="slider"
            @input="applyNow"
          />
          <span class="slider-value">{{ params.brightness }}%</span>
        </div>

        <div class="slider-row">
          <span class="slider-label">{{ t('pages.screenAdjust.contrast') }}</span>
          <el-slider
            v-model="params.contrast"
            :min="-50"
            :max="100"
            :step="1"
            class="slider"
            @input="applyNow"
          />
          <span class="slider-value">{{ params.contrast > 0 ? '+' : '' }}{{ params.contrast }}</span>
        </div>

        <div class="slider-row">
          <span class="slider-label">{{ t('pages.screenAdjust.gamma') }}</span>
          <el-slider
            v-model="params.gamma"
            :min="0.2"
            :max="3"
            :step="0.05"
            class="slider"
            @input="applyNow"
          />
          <span class="slider-value">{{ params.gamma.toFixed(2) }}</span>
        </div>

        <div class="slider-row">
          <span class="slider-label">{{ t('pages.screenAdjust.kelvin') }}</span>
          <el-slider
            v-model="params.kelvin"
            :min="1500"
            :max="12000"
            :step="100"
            class="slider kelvin"
            :style="{ '--el-slider-runway-bg-color': 'transparent' }"
            @input="applyNow"
          />
          <span class="slider-value">{{ params.kelvin }}K</span>
        </div>

        <div class="kelvin-presets">
          <el-button
            v-for="k in KELVIN_PRESETS"
            :key="k"
            size="small"
            :type="params.kelvin === k ? 'primary' : 'default'"
            plain
            @click="setKelvin(k)"
          >
            {{ k }}K
          </el-button>
        </div>

        <div class="slider-row">
          <span class="slider-label">{{ t('pages.screenAdjust.saturation') }}</span>
          <el-slider
            v-model="params.saturation"
            :min="-100"
            :max="100"
            :step="1"
            class="slider"
            @input="applyNow"
          />
          <span class="slider-value">{{ params.saturation > 0 ? '+' : '' }}{{ params.saturation }}</span>
        </div>

        <el-divider class="divider" />

        <div class="slider-row">
          <span class="slider-label channel red-label">R</span>
          <el-slider
            v-model="params.red"
            :min="-100"
            :max="100"
            :step="1"
            class="slider"
            @input="applyNow"
          />
          <span class="slider-value">{{ params.red > 0 ? '+' : '' }}{{ params.red }}</span>
        </div>
        <div class="slider-row">
          <span class="slider-label channel green-label">G</span>
          <el-slider
            v-model="params.green"
            :min="-100"
            :max="100"
            :step="1"
            class="slider"
            @input="applyNow"
          />
          <span class="slider-value">{{ params.green > 0 ? '+' : '' }}{{ params.green }}</span>
        </div>
        <div class="slider-row">
          <span class="slider-label channel blue-label">B</span>
          <el-slider
            v-model="params.blue"
            :min="-100"
            :max="100"
            :step="1"
            class="slider"
            @input="applyNow"
          />
          <span class="slider-value">{{ params.blue > 0 ? '+' : '' }}{{ params.blue }}</span>
        </div>
      </div>

      <el-alert
        v-if="degradedFloor > 0"
        type="info"
        :title="t('pages.screenAdjust.degraded', { floor: degradedFloor })"
        :closable="false"
        show-icon
        class="degraded"
      />

      <template #footer>
        <div class="footer">
          <el-checkbox v-model="restoreOnStart">
            {{ t('pages.screenAdjust.restoreOnStart') }}
          </el-checkbox>
          <el-button type="primary" :disabled="applying" @click="saveConfig">
            {{ t('pages.screenAdjust.saveConfig') }}
          </el-button>
        </div>
      </template>
    </el-card>

    <el-dialog
      v-model="sceneDialogVisible"
      :title="t('pages.screenAdjust.sceneSaveTitle')"
      width="420px"
      append-to-body
    >
      <el-form label-position="top" @submit.prevent>
        <el-form-item :label="t('pages.screenAdjust.sceneNameLabel')">
          <el-input
            v-model="sceneName"
            maxlength="40"
            show-word-limit
            :placeholder="t('pages.screenAdjust.sceneNamePlaceholder')"
            @keyup.enter="confirmSaveScene"
          />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="sceneDialogVisible = false">
          {{ t('pages.screenAdjust.dialogCancel') }}
        </el-button>
        <el-button type="primary" :loading="savingScene" @click="confirmSaveScene">
          {{ t('pages.screenAdjust.dialogSave') }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow: auto;
}

.warn {
  flex-shrink: 0;
}

.panel {
  :deep(.el-card__body) {
    padding: 16px 20px;
  }
}

.bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.scene-hint {
  margin: 0 0 12px;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
  line-height: 1.6;
}

.scene-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(200px, 1fr));
  gap: 10px;
}

.scene-chip {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 10px 12px;
  border-radius: var(--ydl-radius-md);
  background: var(--ydl-seg-bg);
  color: var(--el-text-color-regular);
  cursor: pointer;
  transition:
    background var(--ydl-dur-fast) var(--ydl-ease-standard),
    color var(--ydl-dur-fast) var(--ydl-ease-standard);

  &:hover {
    background: var(--ydl-seg-hover);
  }

  &:focus-visible {
    outline: 2px solid var(--ydl-focus-ring);
    outline-offset: 2px;
  }

  &.is-active {
    background: var(--ydl-seg-active-bg);
    color: var(--el-color-primary);
    box-shadow: var(--ydl-seg-shadow);
  }
}

.scene-head {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: var(--ydl-font-base);
  font-weight: 600;
}

.scene-check {
  color: var(--el-color-primary);
}

.scene-meta {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  font-variant-numeric: tabular-nums;
}

.scene-del {
  position: absolute;
  top: 2px;
  right: 2px;
  opacity: 0;
  transition: opacity var(--ydl-dur-fast) var(--ydl-ease-standard);
}

.scene-chip:hover .scene-del,
.scene-chip:focus-within .scene-del {
  opacity: 1;
}

.scene-alert {
  margin-top: 12px;
}

.panel-title {
  font-weight: 600;
}

.bar-right {
  display: flex;
  align-items: center;
  gap: 8px;
}

.sliders {
  display: flex;
  flex-direction: column;
  gap: 18px;
}

.slider-row {
  display: grid;
  grid-template-columns: 88px 1fr 64px;
  align-items: center;
  gap: 12px;
}

.slider-label {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-regular);
  text-align: right;

  &.channel {
    font-weight: 600;
  }
}

.red-label {
  color: var(--el-color-danger);
}

.green-label {
  color: var(--el-color-success);
}

.blue-label {
  color: var(--el-color-primary);
}

.slider-value {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
  font-variant-numeric: tabular-nums;
}

.slider.kelvin {
  // 🔴 色温滑杆的渐变轨道：ElSlider 轨道用 CSS 变量注入渐变（纯展示，不参与状态着色）
  :deep(.el-slider__runway) {
    background: linear-gradient(
      to right,
      rgb(255, 137, 18),
      rgb(255, 190, 110),
      rgb(255, 235, 215),
      rgb(225, 235, 255),
      rgb(170, 205, 255)
    );
  }
}

.kelvin-presets {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  margin-top: -6px;
}

.divider {
  margin: 4px 0;
}

.degraded {
  margin-top: 12px;
}

.footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
</style>
