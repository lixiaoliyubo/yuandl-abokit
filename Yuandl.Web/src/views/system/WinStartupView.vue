<script setup lang="ts">
import { formatHostError } from "@/api/bridge";
import { computed, onMounted, ref, watch } from "vue";
import { useRouter } from "vue-router";
import { ElMessage, ElMessageBox } from "element-plus";
import { useI18n } from "vue-i18n";
import { Check, Delete, Edit, FolderOpened, InfoFilled, Position, Refresh, SetUp, VideoPlay } from "@element-plus/icons-vue";
import FileIcon from "@/components/FileIcon.vue";
import RowActionMenu from "@/components/RowActionMenu.vue";
import { preloadFileIcons, retryFileIcons } from "@/composables/useFileIcons";
import { hostApi, isDomainAvailable, winServices } from "@/api/host";
import type { FileDetails, StartupItem, WinTaskItem } from "@/types/host";
defineOptions({ name: "management-win-startup" });

const router = useRouter();

/**
 * Windows 启动项管理
 * ----------------------------------------------------------------------------
 * 核心是注册表 Run 键 + StartupApproved 键读写 → 走桥接（`native.ListStartupItems` 等）。
 * 简化：只做注册表启动项，跳过启动文件夹/任务计划/启动耗时评估等高级功能
 * （启动文件夹部分见 README 登记；本条与旧「简化」说明保持一致）。
 *
 * 本轮（#155）补齐旧页缺失的 6 项交互：
 *   浏览选程序、编辑启动项、打开所在注册表、打开所在文件位置、打开文件属性、文件详细信息。
 *   前两项对应旧 `OnBrowseFileButton` / `OnModifyStartupItem`，后四项对应旧右键菜单四连。
 *
 * 图标列/详情图标（24px 列内 + 50px 详情）：图标像素取**启动程序 exe 的图标**，
 * 来源为宿主随列表返回的 `path`，走 `native.GetFileIcons` 批量通道（见 `useFileIcons`）。
 */

const nativeBridgeAvailable = isDomainAvailable("native");
const { t, te } = useI18n();

const items = ref<StartupItem[]>([]);
const loading = ref(false);

/** 添加/编辑对话框共用一份表单（编辑时 mode='edit'）。 */
const dialogVisible = ref(false);
const dialogMode = ref<"add" | "edit">("add");
const form = ref({ name: "", path: "", arguments: "", allUsers: false });
/** 编辑态的原始条目（用于定位要删除的注册表值）。 */
const editing = ref<StartupItem | null>(null);

/** 文件详细信息对话框 */
const detailsVisible = ref(false);
const details = ref<FileDetails | null>(null);
const detailsLoading = ref(false);
/** 详情对话框对应的启动项（用于显示程序图标与名称） */
const detailsItem = ref<StartupItem | null>(null);

/**
 * 视图分组：注册表启动项 / 登录触发的计划任务。
 *
 * 计划任务部分**只读** —— 启停、删除都去「服务与计划任务」页做，
 * 这里不重复造一套（两处写同一份计划任务，出问题难定位）。
 */
const activeTab = ref<"registry" | "tasks">("registry");

/** 触发器含 Logon 的计划任务（开机登录时会拉起） */
const logonTasks = ref<WinTaskItem[]>([]);
const tasksLoading = ref(false);
/** 只成功拉取一次：切 tab 反复重查没有意义，用户可点刷新强制重载 */
const tasksLoaded = ref(false);

/** 拉取计划任务并筛出登录触发的那些 */
async function loadLogonTasks(force = false): Promise<void> {
  if (!nativeBridgeAvailable || tasksLoading.value) return;
  if (tasksLoaded.value && !force) return;
  tasksLoading.value = true;
  try {
    const result = await winServices.taskList();
    // 🔴 触发器是宿主给的稳定标识（逗号分隔，如 `Daily,Logon`），
    //    不解析本地化文本，避免中文系统 / 英文系统两套匹配逻辑。
    logonTasks.value = (result.tasks ?? []).filter((item) =>
      /logon/i.test(item.triggers ?? ""),
    );
    tasksLoaded.value = true;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winStartup.taskLoadFailed", { msg: formatHostError(cause) }),
    );
  } finally {
    tasksLoading.value = false;
  }
}

/** 切到计划任务 tab 时按需加载 */
watch(activeTab, (value) => {
  if (value === "tasks") {
    void loadLogonTasks();
  }
});

/**
 * 计划任务状态 → 词条。
 * 宿主给的是稳定标识（Ready / Running / Disabled …），未知值原样显示。
 */
function taskStatusLabel(status: string): string {
  if (!status) return "—";
  const key = `pages.winStartup.taskStatus${status}`;
  return te(key) ? t(key) : status;
}

/** 状态对应的标签色 */
function taskStatusType(status: string): "success" | "warning" | "info" | "danger" {
  if (status === "Running") return "success";
  if (status === "Disabled") return "info";
  if (status === "Queued") return "warning";
  return "info";
}

/**
 * 触发器稳定标识 → 词条。
 * 🔴 已知标识才翻译（Logon / Boot / Daily…），未知值原样显示 ——
 *    触发器种类随 Windows 版本增加，穷举不了就别硬翻。
 */
function triggerLabel(triggers: string): string {
  if (!triggers) return "—";
  return triggers
    .split(",")
    .map((item) => {
      const key = `pages.winStartup.trig${item.trim()}`;
      return te(key) ? t(key) : item.trim();
    })
    .join(", ");
}

/** 跳到「服务与计划任务」页的任务标签（那边负责启停与删除） */
function openTaskManager(): void {
  void router.push({ path: "/management/win-services", query: { tab: "tasks" } });
}

/** 任务完整路径（文件夹 + 名称），用于提示与复制 */
function taskFullPath(task: WinTaskItem): string {
  const folder = task.location && task.location !== "\\" ? task.location : "";
  return `${folder}\\${task.name}`;
}

const dialogTitle = computed(() =>
  dialogMode.value === "add"
    ? t("pages.winStartup.addStartup")
    : t("pages.winStartup.dialogTitleEdit"),
);

/**
 * 原生「打开文件」对话框的过滤器。
 *
 * 🔴 `|` 是 vue-i18n 的**复数分隔符** —— 词条里不能直接写竖线，
 *    所以拆成「描述」「通配符」两条，再由页面拼回去（见 `pages.winStartup.pickFilter*`）。
 */
const pickFilter = computed(() =>
  [
    t("pages.winStartup.pickFilterExe"),
    t("pages.winStartup.pickFilterExePattern"),
    t("pages.winStartup.pickFilterDll"),
    t("pages.winStartup.pickFilterDllPattern"),
    t("pages.winStartup.pickFilterBatch"),
    t("pages.winStartup.pickFilterBatchPattern"),
    t("pages.winStartup.pickFilterLink"),
    t("pages.winStartup.pickFilterLinkPattern"),
    t("pages.winStartup.pickFilterAll"),
    t("pages.winStartup.pickFilterAllPattern"),
  ].join("|"),
);

/** 刷新数据。 */
async function refresh(): Promise<void> {
  if (!nativeBridgeAvailable) return;
  loading.value = true;
  try {
    const list = await hostApi.native.listStartupItems();
    items.value = list;
    // 图标是列表的装饰信息：放行上轮失败的路径，并主动批量预取（不等模板逐行入队）
    retryFileIcons();
    preloadFileIcons(list.map((item) => item.path));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winStartup.refreshFailed", { msg: formatHostError(cause) }),
    );
  } finally {
    loading.value = false;
  }
}

onMounted(refresh);

/** 打开添加。 */
function openAdd(): void {
  dialogMode.value = "add";
  editing.value = null;
  form.value = { name: "", path: "", arguments: "", allUsers: false };
  dialogVisible.value = true;
}

/**
 * 打开编辑对话框。
 * 预填时把注册表值数据（完整命令行）拆成「程序路径」+「启动参数」两段 ——
 * （不能整条命令行当作参数回填，否则保存后会拼出重复路径）。
 */
function openEdit(row: StartupItem): void {
  dialogMode.value = "edit";
  editing.value = row;
  form.value = {
    name: row.name,
    path: row.path,
    arguments: extractArguments(row.command, row.path),
    allUsers: row.allUsers,
  };
  dialogVisible.value = true;
}

/** 提取 Arguments。 */
function extractArguments(command: string, path: string): string {
  const trimmed = command.trim();
  if (trimmed.startsWith('"')) {
    const closing = trimmed.indexOf('"', 1);
    return closing >= 0 ? trimmed.slice(closing + 1).trim() : "";
  }
  return trimmed.toLowerCase().startsWith(path.toLowerCase())
    ? trimmed.slice(path.length).trim()
    : "";
}

/** 响应浏览事件。 */
async function onBrowse(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.winStartup.pickTitle"),
      filter: pickFilter.value,
    });
    const pickedPath = picked.paths[0];
    if (!picked.canceled && pickedPath) {
      form.value.path = pickedPath;
      const fileName = pickedPath.split(/[\\/]/).pop() ?? "";
      const dot = fileName.lastIndexOf(".");
      form.value.name = dot > 0 ? fileName.slice(0, dot) : fileName;
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winStartup.pickFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 响应提交事件。 */
async function onSubmit(): Promise<void> {
  if (!form.value.name || !form.value.path) {
    ElMessage.warning(t("pages.winStartup.needNameAndPath"));
    return;
  }
  try {
    if (dialogMode.value === "add") {
      await hostApi.native.addStartupItem(
        form.value.name,
        buildCommandLine(),
        form.value.allUsers,
      );
      ElMessage.success(
        t("pages.winStartup.addSucceeded", { name: form.value.name }),
      );
    } else if (editing.value) {
      const row = editing.value;
      await hostApi.native.modifyStartupItem({
        oldName: row.name,
        oldAllUsers: row.allUsers,
        oldRegistryPath: row.registryPath,
        enabled: row.enabled,
        newName: form.value.name,
        newPath: form.value.path,
        newArguments: form.value.arguments,
        newAllUsers: form.value.allUsers,
      });
      ElMessage.success(
        t("pages.winStartup.editSucceeded", {
          oldName: row.name,
          newName: form.value.name,
        }),
      );
    }
    dialogVisible.value = false;
    await refresh();
  } catch (cause: unknown) {
    const msg = formatHostError(cause);
    ElMessage.error(
      dialogMode.value === "add"
        ? t("pages.winStartup.addFailed", { msg })
        : t("pages.winStartup.editFailed", { msg }),
    );
  }
}

/** 构建命令行。 */
function buildCommandLine(): string {
  const quoted = form.value.path.includes(" ")
    ? `"${form.value.path}"`
    : form.value.path;
  return form.value.arguments ? `${quoted} ${form.value.arguments}` : quoted;
}

/** 响应删除事件。 */
async function onDelete(item: StartupItem): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t("pages.winStartup.deleteConfirm", { name: item.name }),
      t("pages.winStartup.deleteConfirmTitle"),
      { type: "warning" },
    );
  } catch {
    return;
  }
  try {
    await hostApi.native.deleteStartupItem(item.name, item.allUsers);
    ElMessage.success(
      t("pages.winStartup.deleteSucceeded", { name: item.name }),
    );
    await refresh();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winStartup.deleteFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 响应切换事件。 */
async function onToggle(item: StartupItem): Promise<void> {
  try {
    await hostApi.native.setStartupEnabled(
      item.name,
      item.allUsers,
      item.enabled,
    );
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winStartup.toggleFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 响应打开注册表事件。 */
async function onOpenRegistry(item: StartupItem): Promise<void> {
  const hive = item.allUsers ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
  try {
    await hostApi.native.openRegistryLocation(`${hive}\\${item.registryPath}`);
    ElMessage.success(t("pages.winStartup.registryOpened"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winStartup.openRegistryFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 响应打开文件位置事件。 */
async function onOpenFileLocation(item: StartupItem): Promise<void> {
  try {
    await hostApi.native.revealInExplorer(item.path);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winStartup.openLocationFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 响应打开文件属性事件。 */
async function onOpenFileProperties(item: StartupItem): Promise<void> {
  try {
    const r = await hostApi.native.showFileProperties(item.path);
    if (r.fallback) {
      ElMessage.warning(t("pages.winStartup.comFallback"));
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winStartup.openPropertiesFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 响应显示详情事件。 */
async function onShowDetails(item: StartupItem): Promise<void> {
  detailsVisible.value = true;
  detailsLoading.value = true;
  details.value = null;
  detailsItem.value = item;
  try {
    details.value = await hostApi.native.getFileDetails(item.path);
  } catch (cause: unknown) {
    detailsVisible.value = false;
    ElMessage.error(
      t("pages.winStartup.readDetailsFailed", { msg: formatHostError(cause) }),
    );
  } finally {
    detailsLoading.value = false;
  }
}

/** 响应 More 事件。 */
async function onMore(command: string, row: StartupItem): Promise<void> {
  switch (command) {
    case "edit":
      openEdit(row);
      break;
    case "registry":
      await onOpenRegistry(row);
      break;
    case "location":
      await onOpenFileLocation(row);
      break;
    case "properties":
      await onOpenFileProperties(row);
      break;
    case "details":
      await onShowDetails(row);
      break;
    case "delete":
      await onDelete(row);
      break;
    default:
      break;
  }
}

/** 文件类型受控标识 → 当前语言文案（已知类型走词条，其余按扩展名套模板）。 */
function fileTypeText(code: string): string {
  if (!code) return t("pages.winStartup.fileType.unknown");
  const key = `pages.winStartup.fileType.${code}`;
  return te(key)
    ? t(key)
    : t("pages.winStartup.fileType.generic", { ext: code.toUpperCase() });
}

/** 返回详情行。 */
function detailRows(d: FileDetails): Array<[string, string]> {
  return [
    [t("pages.winStartup.detailFileType"), fileTypeText(d.fileType)],
    [t("pages.winStartup.detailProductName"), d.productName],
    [t("pages.winStartup.detailCopyright"), d.legalCopyright],
    [t("pages.winStartup.detailDescription"), d.description],
    [t("pages.winStartup.detailLanguage"), d.language],
    [t("pages.winStartup.detailSize"), d.size],
    [t("pages.winStartup.detailFileVersion"), d.fileVersion],
    [t("pages.winStartup.detailProductVersion"), d.productVersion],
    [t("pages.winStartup.detailOriginalFilename"), d.originalFilename],
    [t("pages.winStartup.detailLocation"), d.location],
    [t("pages.winStartup.detailCreationTime"), d.creationTime],
    [t("pages.winStartup.detailLastWriteTime"), d.lastWriteTime],
    [t("pages.winStartup.detailLastAccessTime"), d.lastAccessTime],
    [
      t("pages.winStartup.detailReadOnly"),
      d.isReadOnly ? t("pages.winStartup.yes") : t("pages.winStartup.no"),
    ],
  ];
}
</script>

<template>
  <div class="win-startup">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button
          type="primary"
          :disabled="activeTab === 'tasks'"
          :icon="VideoPlay"
          @click="openAdd"
          >{{ t("pages.winStartup.addStartup") }}</el-button
        >
        <el-button :loading="loading" :icon="Refresh" @click="refresh">{{
          t("pages.winStartup.refresh")
        }}</el-button>
      </div>
    </el-card>

    <!-- 两组启动项：注册表 Run 键 / 登录触发的计划任务。
         🔴 计划任务只读：启停、删除统一去「服务与计划任务」页，
            两处都能改会让状态互相打架。 -->
    <el-tabs v-model="activeTab" class="startup-tabs">
      <el-tab-pane name="registry" :label="t('pages.winStartup.tabRegistry')">
        <el-table :data="items" size="small" border height="100%">
      <!-- 图标列 56px：与进程管理/软件管理同宽（项目内既有先例）。
           图标来源 = 启动程序 exe 的图标（旧的 Image Source="{Binding Icon}"） -->
      <el-table-column
        :label="t('pages.winStartup.colIcon')"
        width="56"
        align="center"
      >
        <template #default="{ row }">
          <FileIcon :source="row.path" />
        </template>
      </el-table-column>
      <el-table-column
        :label="t('pages.winStartup.colName')"
        prop="name"
        min-width="180"
        show-overflow-tooltip
      />
      <el-table-column
        :label="t('pages.winStartup.colCommand')"
        prop="command"
        min-width="280"
        show-overflow-tooltip
      />
      <el-table-column :label="t('pages.winStartup.colScope')" width="100">
        <template #default="{ row }">
          {{
            row.allUsers
              ? t("pages.winStartup.scopeAllUsers")
              : t("pages.winStartup.scopeCurrentUser")
          }}
        </template>
      </el-table-column>
      <el-table-column :label="t('pages.winStartup.colEnabled')" width="80">
        <template #default="{ row }">
          <el-switch v-model="row.enabled" @change="onToggle(row)" />
        </template>
      </el-table-column>
      <el-table-column
        :label="t('pages.winStartup.colActions')"
        width="110"
        fixed="right"
      >
        <template #default="{ row }">
          <RowActionMenu
            :items="[
              {
                command: 'edit',
                label: t('pages.winStartup.actionEdit'),
                icon: Edit,
              },
              {
                command: 'registry',
                label: t('pages.winStartup.actionOpenRegistry'),
                icon: SetUp,
              },
              {
                command: 'location',
                label: t('pages.winStartup.actionOpenFileLocation'),
                icon: Position,
              },
              {
                command: 'properties',
                label: t('pages.winStartup.actionOpenFileProperties'),
                icon: FolderOpened,
              },
              {
                command: 'details',
                label: t('pages.winStartup.actionFileDetails'),
                icon: InfoFilled,
              },
              {
                command: 'delete',
                label: t('pages.winStartup.actionDelete'),
                icon: Delete,
                danger: true,
                divided: true,
              },
            ]"
            @command="(c: string) => onMore(c, row)"
          />
        </template>
      </el-table-column>
        </el-table>
      </el-tab-pane>

      <!-- 登录触发的计划任务（只读 + 跳转管理） -->
      <el-tab-pane name="tasks">
        <template #label>
          <span class="tab-label">
            {{ t("pages.winStartup.tabTasks") }}
            <span v-if="tasksLoaded" class="tab-count">{{
              logonTasks.length
            }}</span>
          </span>
        </template>

        <div class="tasks-pane">
          <div class="tasks-note">
            <span class="tasks-note-text">{{
              t("pages.winStartup.tasksNote")
            }}</span>
            <el-button
              link
              type="primary"
              size="small"
              @click="openTaskManager"
              >{{ t("pages.winStartup.tasksManage") }}</el-button
            >
            <el-button
              link
              type="primary"
              size="small"
              :loading="tasksLoading"
              :icon="Refresh"
              @click="loadLogonTasks(true)"
              >{{ t("pages.winStartup.refresh") }}</el-button
            >
          </div>

          <el-table
            v-loading="tasksLoading"
            :data="logonTasks"
            size="small"
            border
            height="100%"
          >
            <el-table-column
              :label="t('pages.winStartup.taskColName')"
              min-width="200"
              show-overflow-tooltip
            >
              <template #default="{ row }">
                <span class="task-name">{{ row.name }}</span>
                <span class="task-path">{{ taskFullPath(row) }}</span>
              </template>
            </el-table-column>
            <el-table-column
              :label="t('pages.winStartup.taskColTriggers')"
              width="190"
              show-overflow-tooltip
            >
              <template #default="{ row }">{{
                triggerLabel(row.triggers)
              }}</template>
            </el-table-column>
            <el-table-column
              :label="t('pages.winStartup.taskColStatus')"
              width="100"
            >
              <template #default="{ row }">
                <el-tag
                  size="small"
                  effect="plain"
                  :type="taskStatusType(row.status)"
                  >{{ taskStatusLabel(row.status) }}</el-tag
                >
              </template>
            </el-table-column>
            <el-table-column
              :label="t('pages.winStartup.taskColNextRun')"
              width="170"
            >
              <template #default="{ row }">{{ row.nextRun || "—" }}</template>
            </el-table-column>
            <el-table-column
              :label="t('pages.winStartup.taskColDescription')"
              min-width="220"
              show-overflow-tooltip
            >
              <template #default="{ row }">{{
                row.description || "—"
              }}</template>
            </el-table-column>
            <el-table-column
              :label="t('pages.winStartup.colActions')"
              width="110"
              align="center"
              fixed="right"
            >
              <template #default>
                <el-button link type="primary" size="small" @click="openTaskManager">{{
                  t("pages.winStartup.tasksGo")
                }}</el-button>
              </template>
            </el-table-column>
          </el-table>
        </div>
      </el-tab-pane>
    </el-tabs>

    <el-dialog v-model="dialogVisible" :title="dialogTitle" width="560px">
      <el-form label-width="90px">
        <el-form-item :label="t('pages.winStartup.colName')">
          <el-input
            v-model="form.name"
            :placeholder="t('pages.winStartup.namePlaceholder')"
          />
        </el-form-item>
        <el-form-item :label="t('pages.winStartup.fieldPath')">
          <div class="path-row">
            <el-input
              v-model="form.path"
              :placeholder="t('pages.winStartup.pathPlaceholder')"
            />
            <el-button :icon="FolderOpened" @click="onBrowse">{{
              t("pages.winStartup.browse")
            }}</el-button>
          </div>
        </el-form-item>
        <el-form-item :label="t('pages.winStartup.fieldArguments')">
          <el-input
            v-model="form.arguments"
            :placeholder="t('pages.winStartup.argumentsPlaceholder')"
          />
        </el-form-item>
        <el-form-item :label="t('pages.winStartup.colScope')">
          <el-checkbox v-model="form.allUsers">{{
            t("pages.winStartup.scopeHklm")
          }}</el-checkbox>
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="dialogVisible = false">{{
          t("pages.winStartup.cancel")
        }}</el-button>
        <el-button type="primary" :icon="Check" @click="onSubmit">
          {{
            dialogMode === "add"
              ? t("pages.winStartup.confirm")
              : t("pages.winStartup.save")
          }}
        </el-button>
      </template>
    </el-dialog>

    <el-dialog
      v-model="detailsVisible"
      :title="t('pages.winStartup.detailsTitle')"
      width="620px"
    >
      <!-- 程序图标 + 名称 -->
      <div v-if="detailsItem" class="details-head">
        <FileIcon :source="detailsItem.path" :size="40" />
        <div class="details-head-text">
          <div class="details-head-name">{{ detailsItem.name }}</div>
          <div class="details-head-path">{{ detailsItem.path }}</div>
        </div>
      </div>
      <div v-loading="detailsLoading" class="details">
        <template v-if="details">
          <div
            v-for="[label, value] in detailRows(details)"
            :key="label"
            class="detail-row"
          >
            <span class="detail-label">{{ label }}</span>
            <span class="detail-value">{{ value || "—" }}</span>
          </div>
        </template>
      </div>
      <template #footer>
        <el-button type="primary" :icon="Check" @click="detailsVisible = false">{{
          t("pages.winStartup.confirm")
        }}</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.win-startup {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  gap: 8px;
}

/* tabs 要撑满剩余高度：三层 flex 缺一层，表格就会塌成几十像素 */
.startup-tabs {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-tabs__header) {
    flex-shrink: 0;
    margin-bottom: 8px;
  }

  :deep(.el-tabs__content) {
    flex: 1;
    min-height: 0;
  }

  :deep(.el-tab-pane) {
    height: 100%;
  }
}

.tab-label {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.tab-count {
  padding: 0 6px;
  border-radius: 8px;
  background: var(--el-fill-color);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.tasks-pane {
  display: flex;
  flex-direction: column;
  gap: 8px;
  height: 100%;
  min-height: 0;
}

.tasks-note {
  display: flex;
  flex: none;
  align-items: center;
  gap: 10px;

  .tasks-note-text {
    font-size: var(--yd-font-xs);
    line-height: 1.6;
    color: var(--el-text-color-secondary);
  }
}

.tasks-pane > .el-table {
  flex: 1;
  min-height: 0;
}

/* 任务名与完整路径两行：名称是主体，路径弱化（同名任务在不同文件夹很常见） */
.task-name {
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.task-path {
  display: block;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.path-row {
  display: flex;
  gap: 8px;
  width: 100%;
}

.details {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-height: 120px;
}

/* 详情头部：程序图标 + 名称/路径（只用极浅底色差区分，与全局区域口径一致） */
.details-head {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 10px;
  margin-bottom: 8px;
  background: var(--el-fill-color-lighter);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
}

.details-head-text {
  min-width: 0;
}

.details-head-name {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.details-head-path {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  word-break: break-all;
}

.detail-row {
  display: flex;
  gap: 12px;
  padding: 4px 0;
  border-bottom: 1px solid var(--el-border-color-lighter);
  font-size: var(--yd-font-xs);
}

.detail-label {
  flex: 0 0 84px;
  color: var(--el-text-color-secondary);
}

.detail-value {
  flex: 1;
  word-break: break-all;
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.win-startup > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
