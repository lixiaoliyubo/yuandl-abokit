<script setup lang="ts">
/**
 * 缺依赖引导弹窗（B3 #12）—— 全局单例，App.vue 挂载一次。
 * 状态全部在 `composables/useDependencyGuard.ts`（模块级单例），
 * 本组件只做渲染与按钮派发，不持任何业务状态。
 *
 * 按钮显隐规则（评审结论 2026-10-30）：
 * - 「一键安装（winget）」：winget 可用 **且** 未开「只给官网链接」 **且** 全部缺失项都有 winget 包；
 * - 「打开官网下载页」恒在（winget 不可用 / 企业离线环境的兜底）；
 * - 「我稍后自己装」恒在（写 30 天静默）。
 */
import { computed } from "vue";
import { useI18n } from "vue-i18n";
import { Download, Loading, VideoPause } from "@element-plus/icons-vue";
import { useDependencyGuard } from "@/composables/useDependencyGuard";

defineOptions({ name: "dependency-guard" });

const { t } = useI18n();
const guard = useDependencyGuard();

/** 是否显示「一键安装」按钮。 */
const canWinget = computed(
  () =>
    guard.wingetAvailable.value &&
    !guard.websiteOnly.value &&
    guard.items.value.every((item) => Boolean(item.wingetId)),
);

/** 缺失原因文案。 */
function reasonText(
  item: (typeof guard.items.value)[number],
): string {
  return item.found
    ? t("pages.dependencyGuard.reasonVersion", { version: item.version })
    : t("pages.dependencyGuard.reasonMissing");
}

/** el-dialog 关闭回调：ESC / 点遮罩也要给 ensure 一个裁决（与「稍后」同义）。 */
function onClosed(): void {
  // el-dialog 的 ESC / 点遮罩关闭也要给 ensure 一个裁决
  if (guard.visible.value) {
    guard.dismiss();
  }
}
</script>

<template>
  <el-dialog
    :model-value="guard.visible.value"
    :title="t('pages.dependencyGuard.title')"
    width="560px"
    :close-on-click-modal="false"
    :append-to-body="true"
    @closed="onClosed"
  >
    <div class="guard">
      <p class="guard__intro">
        {{ t("pages.dependencyGuard.intro") }}
      </p>

      <ul class="guard__list">
        <li
          v-for="item in guard.items.value"
          :key="item.id"
          class="guard__item"
        >
          <div class="guard__item-main">
            <span class="guard__name">{{ item.displayName }}</span>
            <span class="guard__reason">{{ reasonText(item) }}</span>
          </div>
          <a
            class="guard__link"
            :href="item.downloadUrl"
            target="_blank"
            rel="noreferrer"
          >{{ t("pages.dependencyGuard.officialSite") }}</a>
        </li>
      </ul>

      <!-- 安装日志：仅安装中出现 -->
      <div
        v-if="guard.installState.value === 'installing'"
        class="guard__installing"
      >
        <div class="guard__installing-head">
          <el-icon class="is-loading"><Loading /></el-icon>
          <span>
            {{
              t("pages.dependencyGuard.installing", {
                name: guard.installTarget.value,
              })
            }}
          </span>
          <el-button size="small" text type="danger" :icon="VideoPause" @click="guard.cancelInstall()">
            {{ t("pages.dependencyGuard.cancelInstall") }}
          </el-button>
        </div>
        <div class="guard__logs mono">
          <div
            v-for="(entry, index) in guard.installLogs.value.slice(-200)"
            :key="index"
            class="guard__log-line"
            :class="{ 'guard__log-line--error': entry.level === 'error' }"
          >{{ entry.line }}</div>
        </div>
      </div>

      <el-alert
        v-if="guard.installState.value === 'failed'"
        :title="t('pages.dependencyGuard.installFailed')"
        type="error"
        :closable="false"
        show-icon
        class="guard__alert"
      />

      <el-alert
        v-if="guard.websiteOnly.value"
        :title="t('pages.dependencyGuard.websiteOnlyHint')"
        type="info"
        :closable="false"
        show-icon
        class="guard__alert"
      />
    </div>

    <template #footer>
      <div class="guard__footer">
        <el-button
          v-if="canWinget && guard.installState.value === 'idle'"
          type="primary"
          @click="guard.startInstall()"
        >{{ t("pages.dependencyGuard.installWinget") }}</el-button>
        <el-button
          :disabled="guard.installState.value === 'installing'"
          :icon="Download"
          @click="guard.openDownloadPages()"
        >{{ t("pages.dependencyGuard.openDownload") }}</el-button>
        <el-button
          :disabled="guard.installState.value === 'installing'"
          @click="guard.postpone()"
        >{{ t("pages.dependencyGuard.postpone") }}</el-button>
      </div>
    </template>
  </el-dialog>
</template>

<style scoped lang="scss">
.guard {
  &__intro {
    margin: 0 0 12px;
    color: var(--el-text-color-secondary);
    font-size: var(--yd-font-xs);
  }

  &__list {
    margin: 0;
    padding: 0;
    list-style: none;
  }

  &__item {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    padding: 8px 12px;
    border-radius: 6px;

    &:nth-child(odd) {
      background: var(--el-fill-color-lighter);
    }
  }

  &__item-main {
    display: flex;
    flex-direction: column;
    gap: 2px;
    min-width: 0;
  }

  &__name {
    font-size: var(--yd-font-sm);
    font-weight: 600;
    color: var(--el-text-color-primary);
  }

  &__reason {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  &__link {
    flex-shrink: 0;
    font-size: var(--yd-font-xs);
  }

  &__installing {
    margin-top: 12px;
  }

  &__installing-head {
    display: flex;
    align-items: center;
    gap: 8px;
    margin-bottom: 6px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-primary);
  }

  &__logs {
    max-height: 180px;
    overflow: auto;
    padding: 8px 10px;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
    background: var(--el-fill-color-lighter);
    font-size: 12px;
    line-height: 1.5;
  }

  &__log-line {
    color: var(--el-text-color-regular);
    word-break: break-all;

    &--error {
      color: var(--el-color-danger);
    }
  }

  &__alert {
    margin-top: 12px;
  }

  &__footer {
    display: flex;
    justify-content: flex-end;
    gap: 8px;
  }
}
</style>
