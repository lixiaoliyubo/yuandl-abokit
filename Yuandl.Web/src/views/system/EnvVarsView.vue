<script setup lang="ts">
import { formatHostError } from "@/api/bridge";
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import { hostApi, isDomainAvailable } from "@/api/host";
import type {
  EnvOutcome,
  EnvPathVariable,
  EnvVariableEntry,
  HostWarning,
} from "@/types/host";
import { useI18n } from "vue-i18n";
import { CopyDocument, Refresh } from '@element-plus/icons-vue';

const { t, te } = useI18n();

/**
 * 渲染宿主返回的提示项：宿主只给词条键 + 参数，文案由前端词条决定。
 * 词条缺失时直接显示键名，便于发现漏配。
 */
function warningText(warn: HostWarning): string {
  return te(warn.messageKey)
    ? t(warn.messageKey, warn.messageParams ?? {})
    : warn.messageKey;
}
defineOptions({ name: "management-env-vars" });

/**
 * 环境变量可视化
 * ----------------------------------------------------------------------------
 * 开发者最常见的三类环境问题，这个页面各给一块：
 *   1. **改了没生效** —— 三层（进程/用户/系统）分开列，生效值按 进程 > 用户 > 系统
 *      取，多层值不同的行会标出来；
 *   2. **PATH 里有死目录** —— 逐条判断是否存在、是否重复、是否含空格没加引号；
 *   3. **命令跑的不是想要的那个** —— 同名 .exe/.cmd 落在多个 PATH 目录里，
 *      按 PATH 顺序第一个才是生效的，这里直接列出来。
 *
 * 修改能力（v2）：用户/系统层支持右键修改/删除，PATH 条目可右键打开目录、
 * 删除；工具条提供「一键处理问题」（清理用户层 PATH 的不存在/空/重复条目）。
 * 进程层是本会话继承的快照，一律只读；系统层写入需要管理员身份，失败时
 * 宿主原样回传错误。写完自动重新收集，界面即刻反映最新状态。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable("native"));

const loading = ref(false);
const outcome = ref<EnvOutcome | null>(null);

const activeTab = ref<"path" | "vars" | "conflicts">("path");
const keyword = ref("");
const showShadowedOnly = ref(false);

/* -------------------------------------------------------------------------- */
/* 数据                                                                        */
/* -------------------------------------------------------------------------- */

async function load(): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    ElMessage.warning(t("pages.envVars.notInHost"));
    return;
  }
  loading.value = true;
  try {
    outcome.value = await hostApi.native.envCollect();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.envVars.readFailed", { p0: formatHostError(cause) }),
    );
  } finally {
    loading.value = false;
  }
}

onMounted(load);

/* -------------------------------------------------------------------------- */
/* 派生                                                                        */
/* -------------------------------------------------------------------------- */

const shadowedSet = computed(() => new Set(outcome.value?.shadowed ?? []));

const variables = computed(() => {
  const list = outcome.value?.variables ?? [];
  const trimmed = keyword.value.trim().toLowerCase();
  return list.filter((item) => {
    if (showShadowedOnly.value && !shadowedSet.value.has(item.name)) {
      return false;
    }
    if (!trimmed) {
      return true;
    }
    return (
      item.name.toLowerCase().includes(trimmed) ||
      item.value.toLowerCase().includes(trimmed) ||
      item.expanded.toLowerCase().includes(trimmed)
    );
  });
});

const pathIssues = computed<EnvPathVariable[]>(() =>
  (outcome.value?.pathDetails ?? []).filter((item) => item.issues.length > 0),
);

/** 一键处理可清理的条目数（missing / empty / duplicate 三类） */
const cleanableCount = computed(
  () =>
    pathIssues.value.filter((p) =>
      p.issues.some(
        (i) => i === "missing" || i === "empty" || i === "duplicate",
      ),
    ).length,
);

const pathStats = computed(() => {
  const details = outcome.value?.pathDetails ?? [];
  return {
    total: details.length,
    missing: details.filter((item) => item.issues.includes("missing")).length,
    duplicate: details.filter((item) => item.issues.includes("duplicate"))
      .length,
    spaces: details.filter((item) => item.issues.includes("spaces")).length,
    empty: details.filter((item) => item.issues.includes("empty")).length,
    nonAscii: details.filter((item) => item.issues.includes("nonAscii")).length,
    healthy: details.filter((item) => item.issues.length === 0).length,
  };
});

/** 返回作用域标签。 */
function scopeLabel(scope: string): string {
  if (scope === "process") return t("pages.envVars.scopeProcess");
  if (scope === "user") return t("pages.envVars.scopeUser");
  return t("pages.envVars.scopeSystem");
}

/** 返回作用域类型。 */
function scopeType(scope: string): "primary" | "warning" | "info" {
  if (scope === "process") return "primary";
  if (scope === "user") return "warning";
  return "info";
}

/** 返回问题标签。 */
function issueLabel(issue: string): string {
  switch (issue) {
    case "empty":
      return t("pages.envVars.issueEmpty");
    case "missing":
      return t("pages.envVars.issueDirMissing");
    case "duplicate":
      return t("pages.envVars.issueDuplicate");
    case "spaces":
      return t("pages.envVars.issueUnquotedSpace");
    case "nonAscii":
      return t("pages.envVars.issueNonAscii");
    case "relative":
      return t("pages.envVars.issueRelative");
    default:
      return issue;
  }
}

/** 返回问题类型。 */
function issueType(issue: string): "danger" | "warning" | "info" {
  if (issue === "missing" || issue === "empty") return "danger";
  if (issue === "duplicate" || issue === "spaces") return "warning";
  return "info";
}

/** 返回 filtered 路径。 */
function filteredPaths(): EnvPathVariable[] {
  const list = outcome.value?.pathDetails ?? [];
  const trimmed = keyword.value.trim().toLowerCase();
  if (activeTab.value !== "path" || !trimmed) {
    return list;
  }
  return list.filter((item) => item.expanded.toLowerCase().includes(trimmed));
}

/** 复制值。 */
function copyValue(text: string, label: string): void {
  navigator.clipboard
    .writeText(text)
    .then(() =>
      ElMessage.success(t("pages.envVars.copiedSuffix", { p0: label })),
    )
    .catch(() => ElMessage.error(t("pages.envVars.copyFailed")));
}

/** 复制上报。 */
function copyReport(): void {
  const data = outcome.value;
  if (!data) {
    return;
  }
  const lines: string[] = [
    t("pages.envVars.reportTitle", { p0: new Date().toLocaleString() }),
    "",
    t("pages.envVars.totalCounts", {
      p0: data.processCount,
      p1: data.userCount,
      p2: data.machineCount,
    }),
    t("pages.envVars.pathEntries", {
      p0: pathStats.value.total,
      p1: pathStats.value.healthy,
      p2: pathStats.value.missing,
      p3: pathStats.value.duplicate,
    }),
    "",
    t("pages.envVars.reportSectionPath"),
  ];
  for (const item of data.pathDetails) {
    const issues = item.issues.length
      ? `  [${item.issues.map(issueLabel).join(" / ")}]`
      : "";
    lines.push(
      `${String(item.index).padStart(2, " ")}. ${item.expanded}${issues}`,
    );
  }
  if (data.conflicts.length) {
    lines.push("", t("pages.envVars.reportSectionConflicts"));
    for (const conflict of data.conflicts) {
      lines.push(`${conflict.name}`);
      for (const dir of conflict.directories) {
        lines.push(`    ${dir}`);
      }
    }
  }
  const text = lines.join("\n");
  copyValue(text, t("pages.envVars.reportLabel"));
}

/* -------------------------------------------------------------------------- */
/* 修改 / 删除 / 一键处理                                                        */
/* -------------------------------------------------------------------------- */

/** 写入后统一收尾：重新收集 + 提示 */
async function reloadAfter(action: string): Promise<void> {
  try {
    outcome.value = await hostApi.native.envCollect();
  } catch {
    /* 重读失败不掩盖写入成功的提示 */
  }
  ElMessage.success(t("pages.envVars.updateDone", { p0: action }));
}

/** 变量可写的层：用户优先于系统（进程层不可写） */
function writableScope(item: EnvVariableEntry): "user" | "machine" | null {
  if (item.scopes.includes("user")) return "user";
  if (item.scopes.includes("machine")) return "machine";
  return null;
}

/** 右键菜单状态 */
const menuVisible = ref(false);
const menuX = ref(0);
const menuY = ref(0);
type MenuTarget =
  | { kind: "var"; item: EnvVariableEntry }
  | { kind: "path"; item: EnvPathVariable };

const menuTarget = ref<MenuTarget | null>(null);
const menuItems = computed(() => {
  const target = menuTarget.value;
  if (!target) return [];
  if (target.kind === "var") {
    const scope = writableScope(target.item);
    const items: Array<{
      key: string;
      label: string;
      danger?: boolean;
      disabled?: boolean;
    }> = [{ key: "copy", label: t("pages.envVars.actionCopyValue") }];
    if (scope) {
      items.push({
        key: "edit",
        label: t("pages.envVars.editValue", {
          p0:
            scope === "user"
              ? t("pages.envVars.scopeUser")
              : t("pages.envVars.scopeSystem"),
        }),
      });
      items.push({
        key: "delete",
        label: t("pages.envVars.deleteVar", {
          p0:
            scope === "user"
              ? t("pages.envVars.scopeUser")
              : t("pages.envVars.scopeSystem"),
        }),
        danger: true,
      });
    } else {
      items.push({
        key: "edit",
        label: t("pages.envVars.actionEditValue"),
        disabled: true,
      });
    }
    return items;
  }

  // PATH 条目
  const items: Array<{
    key: string;
    label: string;
    danger?: boolean;
    disabled?: boolean;
  }> = [
    { key: "open", label: t("pages.envVars.actionOpenDir") },
    { key: "copy", label: t("pages.envVars.actionCopyPath") },
  ];
  const userRaw = outcome.value?.pathEntries ?? [];
  // 原始片段在用户层 PATH 里出现过才可删（进程层 PATH = 用户+系统合并，删系统层条目要走系统设置）
  if (target.item.raw && userRaw.includes(target.item.raw)) {
    items.push({
      key: "removePath",
      label: t("pages.envVars.actionRemoveFromUserPath"),
      danger: true,
    });
  }
  return items;
});

/** 打开菜单。 */
function openMenu(event: MouseEvent, target: MenuTarget): void {
  menuTarget.value = target;
  menuX.value = event.clientX;
  menuY.value = event.clientY;
  menuVisible.value = true;
}

/** 关闭菜单。 */
function closeMenu(): void {
  menuVisible.value = false;
}

/** 点击菜单外部关闭（菜单内部点击不关闭，留给 click 动作处理）；ESC 同理 */
function onGlobalPointerDown(event: PointerEvent): void {
  const target = event.target as HTMLElement | null;
  if (target?.closest(".ctx-menu")) return;
  closeMenu();
}
/** 响应全局按键事件。 */
function onGlobalKeydown(event: KeyboardEvent): void {
  if (event.key === "Escape") closeMenu();
}
onMounted(() => {
  document.addEventListener("pointerdown", onGlobalPointerDown, true);
  document.addEventListener("keydown", onGlobalKeydown);
});
onBeforeUnmount(() => {
  document.removeEventListener("pointerdown", onGlobalPointerDown, true);
  document.removeEventListener("keydown", onGlobalKeydown);
});

/** 响应菜单动作事件。 */
async function onMenuAction(key: string): Promise<void> {
  menuVisible.value = false;
  const target = menuTarget.value;
  if (!target) return;

  if (key === "copy") {
    const text =
      target.kind === "var" ? target.item.effective : target.item.expanded;
    copyValue(
      text,
      target.kind === "var"
        ? t("pages.envVars.labelValue")
        : t("pages.envVars.labelPath"),
    );
    return;
  }

  if (target.kind === "var") {
    const scope = writableScope(target.item);
    if (!scope) return;
    if (key === "edit") {
      await editVariable(target.item, scope);
    } else if (key === "delete") {
      await deleteVariable(target.item, scope);
    }
    return;
  }

  // PATH 条目动作
  if (key === "open") {
    if (!target.item.expanded) return;
    try {
      await hostApi.native.openPath(target.item.expanded);
    } catch (cause: unknown) {
      ElMessage.error(t("pages.envVars.openFailed", { p0: toMessage(cause) }));
    }
  } else if (key === "removePath") {
    await removePathEntry(target.item);
  }
}

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause);
}

/** 修改变量值：弹一个简单的 prompt 式对话框 */
async function editVariable(
  item: EnvVariableEntry,
  scope: "user" | "machine",
): Promise<void> {
  let value = "";
  try {
    const result = await ElMessageBox.prompt(
      t("pages.envVars.editVar", {
        p0:
          scope === "user"
            ? t("pages.envVars.scopeUser")
            : t("pages.envVars.scopeSystem"),
        p1: item.name,
      }),
      t("pages.envVars.editEnvVar"),
      {
        inputValue: item.value,
        inputType: "textarea",
        confirmButtonText: t("pages.envVars.btnSave"),
        cancelButtonText: t("pages.envVars.btnCancel"),
      },
    );
    value = result.value ?? "";
  } catch {
    return;
  }
  try {
    await hostApi.native.envSetValue(scope, item.name, value);
    await reloadAfter(t("pages.envVars.btnModify"));
  } catch (cause: unknown) {
    ElMessage.error(t("pages.envVars.editFailed", { p0: toMessage(cause) }));
  }
}

/** 删除变量。 */
async function deleteVariable(
  item: EnvVariableEntry,
  scope: "user" | "machine",
): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t("pages.envVars.confirmDelete", {
        p0:
          scope === "user"
            ? t("pages.envVars.scopeUser")
            : t("pages.envVars.scopeSystem"),
        p1: item.name,
      }),
      t("pages.envVars.deleteEnvVar"),
      {
        type: "warning",
        confirmButtonText: t("pages.envVars.btnDelete"),
        cancelButtonText: t("pages.envVars.btnCancel"),
      },
    );
  } catch {
    return;
  }
  try {
    await hostApi.native.envDeleteValue(scope, item.name);
    await reloadAfter(t("pages.envVars.btnDelete"));
  } catch (cause: unknown) {
    ElMessage.error(t("pages.envVars.deleteFailed", { p0: toMessage(cause) }));
  }
}

/** 从用户层 PATH 删除一个条目（读原始注册表值，去掉该片段后整体写回） */
async function removePathEntry(item: EnvPathVariable): Promise<void> {
  if (!item.raw) {
    ElMessage.warning(t("pages.envVars.notFromUserPath"));
    return;
  }
  try {
    await ElMessageBox.confirm(
      t("pages.envVars.removedPathEntries", { p0: item.expanded || item.raw }),
      t("pages.envVars.deletePathEntry"),
      {
        type: "warning",
        confirmButtonText: t("pages.envVars.btnDelete"),
        cancelButtonText: t("pages.envVars.btnCancel"),
      },
    );
  } catch {
    return;
  }
  cleaning.value = true;
  try {
    const rawPath = await hostApi.native.envGetUserPath();
    const parts = rawPath.split(";");
    const kept = parts.filter((part) => part.trim() !== item.raw.trim());
    if (kept.length === parts.length) {
      ElMessage.warning(t("pages.envVars.entryNotInUserPath"));
      return;
    }
    await hostApi.native.envSetUserPath(kept.join(";"));
    await reloadAfter(t("pages.envVars.deletePathEntry"));
  } catch (cause: unknown) {
    ElMessage.error(t("pages.envVars.deleteFailed", { p0: toMessage(cause) }));
  } finally {
    cleaning.value = false;
  }
}

/** 一键处理问题：清理用户层 PATH 的不存在/空/重复条目 */
const cleaning = ref(false);
/** 返回干净的路径。 */
async function cleanPath(): Promise<void> {
  const issues = pathIssues.value.filter((p) =>
    p.issues.some((i) => i === "missing" || i === "empty" || i === "duplicate"),
  );
  if (issues.length === 0) {
    ElMessage.success(t("pages.envVars.noPathIssues"));
    return;
  }
  try {
    await ElMessageBox.confirm(
      t("pages.envVars.willRemovePathEntries", {
        p0: issues.length,
        p1: issues
          .slice(0, 8)
          .map((p) => p.expanded || t("pages.envVars.emptyValue"))
          .join("\n"),
        p2: issues.length > 8 ? "\n…" : "",
      }),
      t("pages.envVars.fixAllIssues"),
      {
        type: "warning",
        confirmButtonText: t("pages.envVars.actionProcess"),
        cancelButtonText: t("pages.envVars.btnCancel"),
      },
    );
  } catch {
    return;
  }
  cleaning.value = true;
  try {
    const result = await hostApi.native.envCleanPath();
    await reloadAfter(t("pages.envVars.actionClean"));
    if (result.notes?.length) {
      ElMessage.info(
        t("pages.envVars.cleanupDetails", {
          p0: result.notes.map(warningText).join("；"),
        }),
      );
    }
  } catch (cause: unknown) {
    ElMessage.error(t("pages.envVars.cleanupFailed", { p0: toMessage(cause) }));
  } finally {
    cleaning.value = false;
  }
}
</script>

<template>
  <div class="env-vars">
    <el-card shadow="never" class="toolbar">
      <el-tabs v-model="activeTab" class="tool-tabs">
        <el-tab-pane name="path">
          <template #label>
            <span>{{ t("pages.envVars.pathCheck") }}</span>
            <el-badge
              v-if="pathIssues.length"
              :value="pathIssues.length"
              type="warning"
              class="tab-badge"
            />
          </template>
        </el-tab-pane>
        <el-tab-pane name="vars">
          <template #label>
            <span>{{ t("pages.envVars.allVars") }}</span>
            <el-badge
              v-if="outcome?.shadowed.length"
              :value="outcome.shadowed.length"
              type="primary"
              class="tab-badge"
            />
          </template>
        </el-tab-pane>
        <el-tab-pane name="conflicts">
          <template #label>
            <span>{{ t("pages.envVars.sameName") }}</span>
            <el-badge
              v-if="outcome?.conflicts.length"
              :value="outcome.conflicts.length"
              type="info"
              class="tab-badge"
            />
          </template>
        </el-tab-pane>
      </el-tabs>
      <div class="toolbar-actions">
        <el-input
          v-model="keyword"
          size="small"
          :placeholder="t('pages.envVars.filter')"
          clearable
          class="w-180"
        />
        <el-button
          text
          size="small"
          type="warning"
          :loading="cleaning"
          :disabled="!cleanableCount"
          @click="cleanPath"
          >{{ t("pages.envVars.fixAll") }}{{ cleanableCount }}）</el-button
        >
        <el-button text size="small" :loading="loading" :icon="Refresh" @click="load">{{
          t("pages.envVars.reload")
        }}</el-button>
        <el-button text size="small" :icon="CopyDocument" @click="copyReport">{{
          t("pages.envVars.copyReport")
        }}</el-button>
      </div>
    </el-card>

    <el-card v-if="outcome" shadow="never" class="summary-card">
      <div class="summary-row">
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.envVars.processVars")
          }}</span>
          <span class="summary-value">{{ outcome.processCount }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{ t("pages.envVars.userVars") }}</span>
          <span class="summary-value">{{ outcome.userCount }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{ t("pages.envVars.systemVars") }}</span>
          <span class="summary-value">{{ outcome.machineCount }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.envVars.shadowedVars")
          }}</span>
          <span
            class="summary-value"
            :class="{ 'c-warn': outcome.shadowed.length > 0 }"
            >{{ outcome.shadowed.length }}</span
          >
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{
            t("pages.envVars.pathEntries")
          }}</span>
          <span class="summary-value">{{ pathStats.total }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{ t("pages.envVars.withIssues") }}</span>
          <span
            class="summary-value"
            :class="{ 'c-warn': pathIssues.length > 0 }"
            >{{ pathIssues.length }}</span
          >
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{ t("pages.envVars.elapsed") }}</span>
          <span class="summary-value">{{ outcome.elapsedMs }}ms</span>
        </div>
      </div>
      <el-alert
        v-if="outcome.warnings.length"
        type="info"
        :closable="false"
        class="tip"
      >
        <div
          v-for="(warning, index) in outcome.warnings.slice(0, 5)"
          :key="index"
          class="warning-line"
        >
          {{ warningText(warning) }}
        </div>
      </el-alert>
    </el-card>

    <!-- ───────────────────────── PATH 体检 ───────────────────────── -->
    <el-card
      v-if="outcome"
      v-show="activeTab === 'path'"
      shadow="never"
      class="list-card"
    >
      <div class="path-table yd-zebra">
        <div class="table-head">
          <span class="col-index">#</span>
          <span class="col-path">{{ t("pages.envVars.colDir") }}</span>
          <span class="col-exe">{{ t("pages.envVars.colExecutable") }}</span>
          <span class="col-issues">{{ t("pages.envVars.colIssues") }}</span>
        </div>
        <div
          v-for="item in filteredPaths()"
          :key="item.index"
          class="table-row"
          :class="{
            'row-bad':
              item.issues.includes('missing') || item.issues.includes('empty'),
          }"
          @contextmenu.prevent="openMenu($event, { kind: 'path', item })"
        >
          <span class="col-index">{{ item.index }}</span>
          <span class="col-path">
            <span class="path-expanded">{{
              item.expanded || t("pages.envVars.emptyValue")
            }}</span>
            <span v-if="item.raw !== item.expanded && item.raw" class="path-raw"
              >{{ t("pages.envVars.rawPrefix") }}{{ item.raw }}</span
            >
          </span>
          <span class="col-exe">{{ item.executableCount || "—" }}</span>
          <span class="col-issues">
            <el-tag
              v-for="issue in item.issues"
              :key="issue"
              :type="issueType(issue)"
              size="small"
              effect="light"
              class="issue-tag"
              >{{ issueLabel(issue) }}</el-tag
            >
            <span v-if="item.issues.length === 0" class="ok-mark">{{
              t("pages.envVars.okMark")
            }}</span>
          </span>
        </div>
      </div>
    </el-card>

    <!-- ───────────────────────── 全部变量 ───────────────────────── -->
    <el-card
      v-if="outcome"
      v-show="activeTab === 'vars'"
      shadow="never"
      class="list-card"
    >
      <div class="list-toolbar">
        <el-checkbox v-model="showShadowedOnly" size="small">{{
          t("pages.envVars.onlyShadowed")
        }}</el-checkbox>
        <span class="count-text"
          >{{ t("pages.envVars.totalLabel") }} {{ variables.length
          }}{{ t("pages.envVars.itemSuffix") }}</span
        >
      </div>
      <div class="var-list yd-zebra">
        <div
          v-for="item in variables"
          :key="item.name"
          class="var-row"
          :class="{ shadowed: shadowedSet.has(item.name) }"
          @contextmenu.prevent="openMenu($event, { kind: 'var', item })"
        >
          <div class="var-head">
            <span class="var-name">{{ item.name }}</span>
            <el-tag
              v-for="scope in item.scopes"
              :key="scope"
              :type="scopeType(scope)"
              size="small"
              effect="plain"
              class="scope-tag"
              >{{ scopeLabel(scope) }}</el-tag
            >
            <el-tag
              v-if="item.kind === 'ExpandString'"
              type="success"
              size="small"
              effect="plain"
              class="scope-tag"
              >{{ t("pages.envVars.expandable") }}</el-tag
            >
            <span v-if="shadowedSet.has(item.name)" class="shadow-hint">{{
              t("pages.envVars.shadowedHint")
            }}</span>
            <el-button
              text
              size="small"
              class="copy-btn"
              @click="
                copyValue(
                  item.effective,
                  t('pages.envVars.valueOf', { p0: item.name }),
                )
              "
              >{{ t("pages.envVars.copy") }}</el-button
            >
          </div>
          <div class="var-value">
            {{ item.expanded || t("pages.envVars.emptyValue") }}
          </div>
          <div v-if="item.value !== item.expanded" class="var-raw">
            {{ t("pages.envVars.rawPrefix") }}{{ item.value }}
          </div>
        </div>
      </div>
    </el-card>

    <!-- ───────────────────────── 同名命令 ───────────────────────── -->
    <el-card
      v-if="outcome"
      v-show="activeTab === 'conflicts'"
      shadow="never"
      class="list-card"
    >
      <el-alert type="info" :closable="false" class="conflict-tip"
        >{{ t("pages.envVars.shadowedLead") }}{{ t("pages.envVars.dupNote")
        }}<b>{{ t("pages.envVars.shadowedHighlight") }}</b
        >{{ t("pages.envVars.shadowedTail")
        }}{{ t("pages.envVars.actuallyExecuted") }}
      </el-alert>
      <div class="conflict-list yd-zebra">
        <div
          v-for="conflict in outcome.conflicts"
          :key="conflict.name"
          class="conflict-row"
        >
          <span class="conflict-name">{{ conflict.name }}</span>
          <div class="conflict-dirs">
            <div
              v-for="(dir, index) in conflict.directories"
              :key="dir"
              class="conflict-dir"
              :class="{ winner: index === 0 }"
            >
              <span class="dir-order">{{ index + 1 }}</span>
              <span class="dir-path">{{ dir }}</span>
              <span v-if="index === 0" class="dir-badge">{{
                t("pages.envVars.effective")
              }}</span>
            </div>
          </div>
        </div>
      </div>
      <el-empty
        v-if="outcome.conflicts.length === 0"
        :description="t('pages.envVars.noConflicts')"
        :image-size="70"
      />
    </el-card>

    <el-card v-if="!outcome && loading" shadow="never" class="list-card">
      <el-skeleton :rows="6" animated />
    </el-card>

    <!-- 右键菜单：变量行 / PATH 行通用 -->
    <teleport to="body">
      <div
        v-if="menuVisible"
        class="ctx-menu"
        :style="{ left: `${menuX}px`, top: `${menuY}px` }"
        @contextmenu.prevent
      >
        <button
          v-for="entry in menuItems"
          :key="entry.key"
          type="button"
          class="ctx-menu__item"
          :class="{ 'is-danger': entry.danger, 'is-disabled': entry.disabled }"
          :disabled="entry.disabled"
          @click="onMenuAction(entry.key)"
        >
          {{ entry.label }}
        </button>
      </div>
    </teleport>
  </div>
</template>

<style scoped lang="scss">
.env-vars {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    align-items: center;
    padding: 4px 16px;
    width: 100%;
  }
}

.tool-tabs {
  flex: 1;

  :deep(.el-tabs__header) {
    margin: 0;
  }
}

.tab-badge {
  margin-left: 6px;

  :deep(.el-badge__content) {
    position: static;
    transform: none;
    height: 16px;
    line-height: 15px;
    padding: 0 5px;
  }
}

.toolbar-actions {
  display: flex;
  align-items: center;
  gap: 4px;
  flex-shrink: 0;
}

.w-180 {
  width: 180px;
}

.summary-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.summary-row {
  display: flex;
  gap: 28px;
  flex-wrap: wrap;
}

.summary-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.summary-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: var(--yd-font-md);
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-primary);

  &.c-warn {
    color: var(--el-color-warning);
  }
}

.tip {
  margin-top: 10px;
}

.warning-line {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.list-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  overflow: hidden;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 0;
    overflow: hidden;
  }
}

/* ── PATH 表 ── */
.path-table {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.table-head,
.table-row {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  padding: 7px 16px;
  font-size: var(--yd-font-xs);
}

.table-head {
  position: sticky;
  top: 0;
  z-index: 1;
  font-weight: 600;
  color: var(--el-text-color-secondary);
  background: var(--el-fill-color-light);
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.table-row {
  border-bottom: 1px solid var(--el-border-color-lighter);

  &.row-bad {
    background: var(--el-color-danger-light-9);
  }
}

.col-index {
  width: 32px;
  flex-shrink: 0;
  text-align: right;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-placeholder);
}

.col-path {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.col-exe {
  width: 56px;
  flex-shrink: 0;
  text-align: right;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-secondary);
}

.col-issues {
  width: 260px;
  flex-shrink: 0;
  display: flex;
  gap: 4px;
  flex-wrap: wrap;
}

.path-expanded {
  font-family: var(--yd-font-mono, Consolas, Monaco, "Courier New", monospace);
  color: var(--el-text-color-primary);
  word-break: break-all;
}

.path-raw {
  font-family: var(--yd-font-mono, Consolas, Monaco, "Courier New", monospace);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  word-break: break-all;
}

.issue-tag {
  font-size: var(--yd-font-xs);
}

.ok-mark {
  font-size: var(--yd-font-xs);
  color: var(--el-color-success);
}

/* ── 变量列表 ── */
.list-toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 16px;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.count-text {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.var-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.var-row {
  padding: 8px 16px;
  border-bottom: 1px solid var(--el-border-color-lighter);

  &.shadowed {
    border-left: 3px solid var(--el-color-primary);
  }
}

.var-head {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.var-name {
  font-family: var(--yd-font-mono, Consolas, Monaco, "Courier New", monospace);
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.scope-tag {
  height: 18px;
  font-size: var(--yd-font-xs);
}

.shadow-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-color-primary);
}

.copy-btn {
  margin-left: auto;
  height: 20px;
  padding: 0 4px;
}

.var-value {
  margin-top: 3px;
  font-family: var(--yd-font-mono, Consolas, Monaco, "Courier New", monospace);
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.var-raw {
  margin-top: 2px;
  font-family: var(--yd-font-mono, Consolas, Monaco, "Courier New", monospace);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  word-break: break-all;
}

/* ── 同名命令 ── */
.conflict-tip {
  margin: 12px 16px 0;
  font-size: var(--yd-font-xs);
}

.conflict-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding-top: 8px;
}

.conflict-row {
  display: flex;
  gap: 16px;
  padding: 8px 16px;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.conflict-name {
  width: 180px;
  flex-shrink: 0;
  font-family: var(--yd-font-mono, Consolas, Monaco, "Courier New", monospace);
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.conflict-dirs {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.conflict-dir {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);

  &.winner {
    color: var(--el-color-primary);
    font-weight: 600;
  }
}

.dir-order {
  width: 16px;
  flex-shrink: 0;
  text-align: right;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-placeholder);
}

.dir-path {
  font-family: var(--yd-font-mono, Consolas, Monaco, "Courier New", monospace);
  word-break: break-all;
}

.dir-badge {
  padding: 0 5px;
  border-radius: 3px;
  font-size: var(--yd-font-xs);
  line-height: 16px;
  color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}
</style>

<style lang="scss">
/* 右键菜单 teleport 到 body，scoped 选择器作用不到，这里用全局样式（yd- 前缀防冲突） */
.ctx-menu {
  position: fixed;
  z-index: 3000;
  min-width: 180px;
  padding: 4px;
  border-radius: 6px;
  border: 1px solid var(--el-border-color-light);
  background: var(--el-bg-color-overlay);
  box-shadow: var(--el-box-shadow-light);
  display: flex;
  flex-direction: column;
}

.ctx-menu__item {
  appearance: none;
  border: none;
  background: transparent;
  text-align: left;
  padding: 6px 12px;
  border-radius: 4px;
  font-size: var(--yd-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-primary);
  cursor: pointer;
  white-space: nowrap;

  &:hover {
    background: var(--el-fill-color);
  }

  &.is-danger {
    color: var(--el-color-danger);
  }

  &.is-disabled,
  &:disabled {
    color: var(--el-text-color-placeholder);
    cursor: not-allowed;
    background: transparent;
  }
}
</style>
