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
import { RefreshLeft } from '@element-plus/icons-vue'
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
