<!--
  工具：时间戳工具（菜单：时间与日程）
  路由：/utility/timestamp
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native、@/api/bridge
-->

<script setup lang="ts">
import { formatHostError } from "@/api/bridge";

import { hostApi, isDomainAvailable } from "@/api/host";
import type { TimeZoneItem, TimestampConvertResult } from "@/types/host";
import { CopyDocument, DocumentCopy } from '@element-plus/icons-vue';
defineOptions({ name: "utility-timestamp" });

const { t, te } = useI18n();

/**
 * 时间戳工具
 * 时区数据库是系统数据（Windows 时区 ID + DST 规则）→ 转换逻辑全部留在 C# 侧走桥接
 * （`native.ListTimeZones` / `native.ConvertTimestamp`），前端只做表单展示。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const timezones = ref<TimeZoneItem[]>([]);
const selectedTz = ref("");
const state = ref<TimestampConvertResult | null>(null);
const timestampInput = ref("");
const loading = ref(false);

/** 夏令时状态（受控标识）→ 当前语言文案；未知状态不显示，避免露出生标识符。 */
function dstText(value: string | undefined): string {
  if (!value) return "";
  const key = `pages.timestampTool.dst.${value}`;
  return te(key) ? t(key) : "";
}

// 6 个字段的本地缓冲（避免输入过程中被回填覆盖）
const year = ref(1);
const month = ref(1);
const day = ref(1);
const hour = ref(0);
const minute = ref(0);
const second = ref(0);

interface FieldDef {
  /** 字段标识，同时也是对应 `ref` 的名字（加减按钮按它找目标） */
  key: "year" | "month" | "day" | "hour" | "minute" | "second";
  /** 字段标签的词条 key（`pages.timestampTool.*`），视图里用 `t()` 翻译 */
  labelKey: string;
  /** 输入允许的下限；月 / 日特意留 0，方便先输入再进位规范化 */
  min: number;
  /** 输入允许的上限；月 / 日特意多留 1，方便先输入再进位规范化 */
  max: number;
  /** 当前值（与对应 `ref` 同步，仅用于渲染输入框） */
  value: number;
}

const fields = computed<FieldDef[]>(() => [
  {
    key: "year",
    labelKey: "pages.timestampTool.year",
    min: 1,
    max: 9999,
    value: year.value,
  },
  {
    key: "month",
    labelKey: "pages.timestampTool.month",
    min: 0,
    max: 13,
    value: month.value,
  },
  {
    key: "day",
    labelKey: "pages.timestampTool.day",
    min: 0,
    max: 32,
    value: day.value,
  },
  {
    key: "hour",
    labelKey: "pages.timestampTool.hour",
    min: -1,
    max: 24,
    value: hour.value,
  },
  {
    key: "minute",
    labelKey: "pages.timestampTool.minute",
    min: -1,
    max: 60,
    value: minute.value,
  },
  {
    key: "second",
    labelKey: "pages.timestampTool.second",
    min: -1,
    max: 60,
    value: second.value,
  },
]);

/** 返回当前时间秒。 */
function nowSeconds(): number {
  return Math.floor(Date.now() / 1000);
}

/** 转换。 */
async function convert(input: {
  timestamp: number;
  timezoneId: string;
  changeField?: string;
  changeValue?: number;
}): Promise<void> {
  if (!nativeBridgeAvailable) return;
  try {
    state.value = await hostApi.native.convertTimestamp(input);
    applyState(state.value);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.timestampTool.convertFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 应用状态。 */
function applyState(s: TimestampConvertResult): void {
  timestampInput.value = String(s.timestamp);
  year.value = s.year;
  month.value = s.month;
  day.value = s.day;
  hour.value = s.hour;
  minute.value = s.minute;
  second.value = s.second;
}

/** 返回当前 Timezone Id。 */
function currentTimezoneId(): string {
  return (
    timezones.value.find((t) => t.displayName === selectedTz.value)?.id ?? ""
  );
}

/** 响应 Timezone 改变事件。 */
function onTimezoneChange(): void {
  const id = currentTimezoneId();
  if (!id || !state.value) return;
  convert({ timestamp: state.value.timestamp, timezoneId: id });
}

/** 响应时间戳改变事件。 */
function onTimestampChange(): void {
  const id = currentTimezoneId();
  if (!id) return;
  const value = Number(timestampInput.value);
  if (Number.isNaN(value)) return;
  convert({ timestamp: value, timezoneId: id });
}

/** 响应字段改变事件。 */
function onFieldChange(
  field: "year" | "month" | "day" | "hour" | "minute" | "second",
  value: number,
): void {
  const id = currentTimezoneId();
  if (!id || !state.value) return;
  convert({
    timestamp: state.value.timestamp,
    timezoneId: id,
    changeField: field,
    changeValue: value,
  });
}

/** 响应当前事件。 */
function onNow(): void {
  const id = currentTimezoneId();
  if (!id) return;
  convert({ timestamp: nowSeconds(), timezoneId: id });
}

/** 响应复制事件。 */
async function onCopy(): Promise<void> {
  if (!timestampInput.value) return;
  try {
    await navigator.clipboard.writeText(timestampInput.value);
    ElMessage.success(t("pages.timestampTool.copied"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.timestampTool.copyFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 响应粘贴事件。 */
async function onPaste(): Promise<void> {
  const id = currentTimezoneId();
  if (!id) return;
  try {
    const result = await hostApi.native.readClipboardText();
    const text = result.text ?? "";
    const value = Number(text);
    if (Number.isNaN(value)) {
      ElMessage.error(t("pages.timestampTool.notANumber"));
      return;
    }
    convert({ timestamp: value, timezoneId: id });
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.timestampTool.pasteFailed", { msg: formatHostError(cause) }),
    );
  }
}

onMounted(async () => {
  if (!nativeBridgeAvailable) return;
  loading.value = true;
  try {
    const result = await hostApi.native.listTimeZones();
    timezones.value = result.timezones;
    selectedTz.value = result.localDisplayName;
    const id = currentTimezoneId();
    if (id) {
      await convert({ timestamp: nowSeconds(), timezoneId: id });
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.timestampTool.tzLoadFailed", { msg: formatHostError(cause) }),
    );
  } finally {
    loading.value = false;
  }
});
</script>

<template>
  <div class="timestamp-tool">
    <el-alert
      v-if="state?.isInputInvalid"
      :title="$t('pages.timestampTool.invalidValue')"
      type="warning"
      show-icon
      :closable="false"
    />

    <el-card shadow="never">
      <div class="block">
        <div class="label">{{ $t("pages.timestampTool.timezone") }}</div>
        <el-select
          v-model="selectedTz"
          filterable
          class="tz-select"
          :loading="loading"
          @change="onTimezoneChange"
        >
          <el-option
            v-for="tz in timezones"
            :key="tz.id"
            :label="tz.displayName"
            :value="tz.displayName"
          />
        </el-select>
      </div>
    </el-card>

    <el-card v-if="state" shadow="never" class="info-panel">
      <div class="dst-message">{{ dstText(state.dstState) }}</div>
      <el-descriptions :column="2" size="small" border>
        <el-descriptions-item :label="$t('pages.timestampTool.offset')">{{
          state.dstOffsetValue
        }}</el-descriptions-item>
        <el-descriptions-item :label="$t('pages.timestampTool.utcTicks')">{{
          state.dstUtcTicks
        }}</el-descriptions-item>
        <el-descriptions-item
          :label="$t('pages.timestampTool.localDateTime')"
          >{{ state.dstLocalDateTime }}</el-descriptions-item
        >
        <el-descriptions-item :label="$t('pages.timestampTool.utcDateTime')">{{
          state.dstUtcDateTime
        }}</el-descriptions-item>
      </el-descriptions>
    </el-card>

    <el-card shadow="never">
      <div class="block">
        <div class="label">{{ $t("pages.timestampTool.timestamp") }}</div>
        <div class="btn-row">
          <el-button size="small" @click="onNow">{{
            $t("pages.timestampTool.now")
          }}</el-button>
          <el-button size="small" :icon="DocumentCopy" @click="onPaste">{{
            $t("pages.timestampTool.paste")
          }}</el-button>
          <el-button size="small" :icon="CopyDocument" @click="onCopy">{{
            $t("pages.timestampTool.copy")
          }}</el-button>
        </div>
      </div>
      <el-input
        v-model="timestampInput"
        :placeholder="$t('pages.timestampTool.unixPlaceholder')"
        @change="onTimestampChange"
        @keyup.enter="onTimestampChange"
      />
    </el-card>

    <el-card shadow="never">
      <div class="field-grid">
        <div v-for="f in fields" :key="f.key" class="field">
          <div class="label">{{ $t(f.labelKey) }}</div>
          <el-input-number
            :model-value="f.value"
            :min="f.min"
            :max="f.max"
            :controls="false"
            @change="
              (val: number | undefined) =>
                val != null && onFieldChange(f.key, val)
            "
          />
        </div>
      </div>
    </el-card>

    <el-empty
      v-if="!nativeBridgeAvailable"
      :description="$t('pages.timestampTool.bridgeUnavailable')"
    />
  </div>
</template>

<style scoped lang="scss">
.timestamp-tool {
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow: auto;
}

.block {
  display: flex;
  align-items: center;
  gap: 16px;
}

.label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  flex-shrink: 0;
}

.tz-select {
  flex: 1;
  max-width: 480px;
}

.btn-row {
  display: flex;
  gap: 8px;
}

.dst-message {
  font-size: var(--ydl-font-base);
  margin-bottom: 12px;
}

.field-grid {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 16px 20px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
</style>
