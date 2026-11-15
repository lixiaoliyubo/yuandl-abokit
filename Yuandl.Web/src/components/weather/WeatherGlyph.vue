<script setup lang="ts">
/**
 * 天气现象图标（内联 SVG，无外部图标依赖）。
 *
 * 只在天气页内部使用：按「现象 + 昼夜」二选一取图形，颜色一律 `currentColor`
 * （由调用方给主题 token，禁硬编码色）。晴天/多云在夜间自动换月亮分支。
 */
import type { WeatherCondition } from '@/utils/weather'

const props = withDefaults(
  defineProps<{
    /** 天气现象（由 WMO 代码归一化而来） */
    condition: WeatherCondition
    /** 是否白天；夜间时晴/多云换成月亮 */
    isDay?: boolean
    /** 边长（像素） */
    size?: number
  }>(),
  { isDay: true, size: 24 },
)

/** 线宽随尺寸微调：小图标太细会糊成一团 */
const strokeWidth = computed(() => (props.size >= 40 ? 1.5 : 1.7))
</script>

<template>
  <svg
    :width="size"
    :height="size"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    :stroke-width="strokeWidth"
    stroke-linecap="round"
    stroke-linejoin="round"
    aria-hidden="true"
  >
    <template v-if="condition === 'clear'">
      <template v-if="isDay">
        <circle cx="12" cy="12" r="4.1" />
        <path
          d="M12 3.1v2.3M12 18.6v2.3M3.1 12h2.3M18.6 12h2.3M5.8 5.8l1.7 1.7M16.5 16.5l1.7 1.7M18.2 5.8l-1.7 1.7M7.5 16.5l-1.7 1.7"
        />
      </template>
      <path v-else d="M20.3 14.6A8.6 8.6 0 0 1 9.4 3.7a8.6 8.6 0 1 0 10.9 10.9Z" />
    </template>

    <template v-else-if="condition === 'partly'">
      <template v-if="isDay">
        <circle cx="9" cy="7.6" r="2.8" />
        <path d="M9 2.6v1.3M3.6 7.6h1.3M5.2 3.8l.9.9M12.8 3.8l-.9.9" />
      </template>
      <path v-else d="M14.4 9.2a5.7 5.7 0 0 1-7.2-7.2 5.7 5.7 0 1 0 7.2 7.2Z" />
      <path d="M7.2 19.4h10.1a3.2 3.2 0 0 0 .2-6.3 4.7 4.7 0 0 0-8.9-1.1 3.6 3.6 0 0 0-1.4 7.4Z" />
    </template>

    <path
      v-else-if="condition === 'cloudy'"
      d="M6.6 18.2h10.6a3.3 3.3 0 0 0 .2-6.5 4.8 4.8 0 0 0-9.1-1.1 3.7 3.7 0 0 0-1.7 7.6Z"
    />

    <template v-else-if="condition === 'fog'">
      <g transform="translate(0 -2.2)">
        <path
          d="M6.6 17h10.6a3.3 3.3 0 0 0 .2-6.5 4.8 4.8 0 0 0-9.1-1.1A3.7 3.7 0 0 0 6.6 17Z"
        />
      </g>
      <path d="M4.4 19.1h11.2M7.6 21.6h11.2" />
    </template>

    <template v-else-if="condition === 'drizzle'">
      <g transform="translate(0 -3.2)">
        <path
          d="M6.6 17h10.6a3.3 3.3 0 0 0 .2-6.5 4.8 4.8 0 0 0-9.1-1.1A3.7 3.7 0 0 0 6.6 17Z"
        />
      </g>
      <path d="M9.4 17.6l-.6 1.9M13.6 17.6l-.6 1.9" />
    </template>

    <template v-else-if="condition === 'rain'">
      <g transform="translate(0 -3.6)">
        <path
          d="M6.6 17h10.6a3.3 3.3 0 0 0 .2-6.5 4.8 4.8 0 0 0-9.1-1.1A3.7 3.7 0 0 0 6.6 17Z"
        />
      </g>
      <path d="M8.5 16.4l-1 3.1M12.2 16.4l-1 3.1M15.9 16.4l-1 3.1" />
    </template>

    <template v-else-if="condition === 'snow'">
      <g transform="translate(0 -3.6)">
        <path
          d="M6.6 17h10.6a3.3 3.3 0 0 0 .2-6.5 4.8 4.8 0 0 0-9.1-1.1A3.7 3.7 0 0 0 6.6 17Z"
        />
      </g>
      <path
        d="M8.4 17.8l1.1 2M9.5 17.8l-1.1 2M12.1 17.8l1.1 2M13.2 17.8l-1.1 2M15.8 17.8l1.1 2M16.9 17.8l-1.1 2"
      />
    </template>

    <template v-else-if="condition === 'thunder'">
      <g transform="translate(0 -3.6)">
        <path
          d="M6.6 17h10.6a3.3 3.3 0 0 0 .2-6.5 4.8 4.8 0 0 0-9.1-1.1A3.7 3.7 0 0 0 6.6 17Z"
        />
      </g>
      <path d="M12.7 16l-2.4 3.6h2.4l-1.2 3" />
    </template>

    <template v-else>
      <circle cx="12" cy="12" r="7.4" />
      <path d="M9.6 12h4.8" />
    </template>
  </svg>
</template>
