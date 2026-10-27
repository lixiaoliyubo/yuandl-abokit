# UI/UX 优化与重构实施清单（18 项）

> 本文档面向**执行型 AI**：每一项都给出「现状定位 → 改法 → 验收」，按顺序照做即可，不需要再做方案设计。
> 文中路径均相对仓库根目录 `e:\Yuandl.ToolsApp.Vue`。

## 目录

- [0. 通用执行约定（每一条都必须遵守）](#0-通用执行约定每一条都必须遵守)
- [1. 实体类生成（SQL → 实体）高度没有自适应铺满](#1-实体类生成sql--实体高度没有自适应铺满)
- [2. 页面切换时闪一下](#2-页面切换时闪一下)
- [3. 页面打开时增加 Skeleton 骨架屏与加载动画](#3-页面打开时增加-skeleton-骨架屏与加载动画)
- [4. 软件管理「打开位置」错误地打开了文件](#4-软件管理打开位置错误地打开了文件)
- [5. 操作列按钮超过 1 个改下拉菜单，且必须带图标](#5-操作列按钮超过-1-个改下拉菜单且必须带图标)
- [6. 目录对比页「目录」「文件」按钮重叠](#6-目录对比页目录文件按钮重叠)
- [7. 音乐播放器左侧菜单宽度太窄（+50px）](#7-音乐播放器左侧菜单宽度太窄50px)
- [8. `<summary>` 之前必须换行（含参数说明）](#8-summary-之前必须换行含参数说明)
- [9. 正则表达式很长时，可视化图与文字变得很小](#9-正则表达式很长时可视化图与文字变得很小)
- [10. 番茄钟倒计时结束可设置闹铃与闹铃时间](#10-番茄钟倒计时结束可设置闹铃与闹铃时间)
- [11. 服务与计划任务页增加「添加 / 修改自启动服务」](#11-服务与计划任务页增加添加--修改自启动服务)
- [12. 数据库同步 / 垃圾清理：已确认的问题与修复](#12-数据库同步--垃圾清理已确认的问题与修复)
- [13. 快捷键必须以 Win / Ctrl / Alt / Shift 开头，且不占用系统快捷键、全局钩子不拦截](#13-快捷键必须以-win--ctrl--alt--shift-开头且不占用系统快捷键全局钩子不拦截)
- [14. 日历信息页右侧详情 item 高度缩短](#14-日历信息页右侧详情-item-高度缩短)
- [15. `cm-editor` 高度不要产生页面级滚动](#15-cm-editor-高度不要产生页面级滚动)
- [16. 加密工具箱页 `el-tabs` 增加内边距](#16-加密工具箱页-el-tabs-增加内边距)
- [17. 日志全部统一使用 NLog](#17-日志全部统一使用-nlog)
- [18. 菜单重新分类，并让宿主 Bridge / 前端 locales / views 按分类存放](#18-菜单重新分类并让宿主-bridge--前端-locales--views-按分类存放)
- [附录 A：建议执行顺序](#附录-a建议执行顺序)
- [附录 B：统一验证命令](#附录-b统一验证命令)
- [附录 C：本清单涉及的关键文件索引](#附录-c本清单涉及的关键文件索引)

---

## 0. 通用执行约定（每一条都必须遵守）

1. **技术栈**：Vue 3 + TypeScript + SCSS + Element Plus；宿主 C# / .NET（WPF + WebView2）。
2. **文案规则**：宿主永远不产生界面文案，只回 `code + messageKey + messageParams`；界面文案 100% 在前端 `src/locales/pages/*.ts`（zh/en 同文件同构）。
3. **样式规则**：禁止裸色值，必须用主题变量（`--el-*` / `--yd-*`），否则 `tools/check-hardcoded-colors.mjs` 会失败。
4. **注释规则**：
   - C#：`<summary>` / `<param>` / `<returns>` / `<remarks>` 标签**独占一行**，内容另起一行，禁止单行写法。
   - TS/Vue：JSDoc 的 `/**` 后换行、`*/` 前换行。
   - 所有新增方法必须有中文注释；方法内关键逻辑用 `//` 说明。
5. **每完成一项必须跑**（在 `Yuandl.Web` 目录下执行后三项）：

```powershell
dotnet build Yuandl.DevTools/Yuandl.DevTools.csproj
cd Yuandl.Web
npm run type-check
node tools/check-host-message-keys.cjs
node tools/check-i18n-refs.cjs
node tools/check-i18n-special-chars.cjs
node tools/check-menu-consistency.cjs
node tools/check-hardcoded-colors.mjs
npx vite build
```

6. **新增词条必须 zh + en 成对**，键名按页面命名空间就近放置；新增协议字段必须可选，保持向后兼容。
7. **不允许顺手大改**：每一项只改与该项相关的文件，避免把重构混进修 bug。
，8. **完成标记（每完成一项立即标记，不要攒到最后）**：
   - **正文标题**：在条目编号前加 `✅`，用删除线包住整行标题，再整体套一层浅灰：

     ```md
     ## <span style="color:#9ca3af">✅ ~~1. 实体类生成（SQL → 实体）高度没有自适应铺满~~</span>
     ```

   - **目录项同步**：加上删除线与 ✅，链接保留（仍可跳转）：

     ```md
     - ~~[1. 实体类生成（SQL → 实体）高度没有自适应铺满](#1-实体类生成sql--实体高度没有自适应铺满)~~ ✅
     ```

   - **只标记标题与目录项，不划掉正文**：方案内容要保持可读，下一个执行者可能还要照着改。
   - **未完成的条目保持原格式**，不要提前加 ✅。
   - 若渲染器过滤内联样式（如 GitHub），至少保留 `✅` + `~~删除线~~`，浅灰色只是增强。
   - **验收**：`Select-String -Path docs/UI_UX_OPTIMIZATION_PLAN.md -Pattern '^## <span style="color:#9ca3af">✅'` 的行数 == 已完成条目数。

---

## 1. 实体类生成（SQL → 实体）高度没有自适应铺满

### 现状定位

- `Yuandl.Web/src/views/JsonToCodeView.vue`
  - 第 ~207 行 `<el-tabs v-model="activeTab">`，直接包 `<el-tab-pane>`；SQL 页签内是 `<SqlToEntityPanel />`。
  - scoped 样式里 `.json-to-code`、`.json-tab` 都写了 `height: 100%; min-height: 0`，但 **`.el-tabs__content` / `.el-tab-pane` 没有高度**，所以子级的 `height:100%` 找不到参照，塌陷成内容高度。
- `Yuandl.Web/src/components/entity/SqlToEntityPanel.vue`
  - 根 `.sql-to-entity { height:100%; min-height:0 }`，`.panes { flex:1; min-height:0 }`，`.editor { flex:1; min-height:0 }` —— 子级写法是对的，问题只在父级。

### 修改步骤

1. 给 `JsonToCodeView.vue` 的 `<el-tabs>` 加一个类名（例如 `class="page-tabs"`），并在 scoped 样式补高度链：

```scss
// el-tabs 本身要成为纵向 flex 容器，content 才能吃到剩余高度
.json-to-code :deep(.el-tabs) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.json-to-code :deep(.el-tabs__content) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.json-to-code :deep(.el-tab-pane) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}
```

2. 确认 `.json-to-code` 的父级（`App.vue` 的 `.shell__main`）高度是确定的；`.shell__main` 已由 `el-main` 撑满，无需改。
3. JSON 页签的根节点（`.json-tab`）已有 `height:100%`，保持；SQL 页签的 `SqlToEntityPanel` 根节点同样保持。

### 验收

- 1280×800 与 1920×1080 下：SQL 页签左右两个编辑器底边贴住内容区底部，页面本身**没有纵向滚动条**。
- 拖动窗口高度时，编辑器高度同步伸缩，只有编辑器内部滚动。
- 切到 JSON 页签再切回 SQL，高度不塌陷。

---

## 2. 页面切换时闪一下

### 现状定位

- `Yuandl.Web/src/App.vue` 内容区：

```html
<router-view v-else v-slot="{ Component }">
  <transition name="fade">
    <keep-alive :include="tabCacheNames">
      <component :is="Component" :key="route.path" />
    </keep-alive>
  </transition>
</router-view>
```

- 注释明确写了**不能加 `mode="out-in"`**：Markdown 编辑器（Vditor）离场销毁链很长，`after-leave` 被打断会让队列永久卡住、全站白屏。
- 现在的 `fade` 是「新旧页面同时存在」的默认过渡：旧页在淡出、新页在淡入，首帧会出现背景透出 / 叠影，视觉上就是"闪一下"。

### 修改步骤（按推荐顺序，只选一种）

**方案 A（推荐，风险最低）：移除过渡，仅保留 keep-alive**

```html
<router-view v-else v-slot="{ Component }">
  <keep-alive :include="tabCacheNames">
    <component :is="Component" :key="route.path" />
  </keep-alive>
</router-view>
```

**方案 B（保留极轻的入场动画）：只做 enter，不做 leave**

```html
<transition name="page-in">
  <keep-alive :include="tabCacheNames">
    <component :is="Component" :key="route.path" />
  </keep-alive>
</transition>
```

```scss
/* 只做入场：不产生离场等待，不会触发 Vditor 的销毁链阻塞 */
.page-in-enter-active {
  transition: opacity 80ms ease-out;
}

.page-in-enter-from {
  opacity: 0.85;
}

/* 明确禁用离场动画 */
.page-in-leave-active {
  transition: none;
}
```

同时给 `.shell__main` 增加：

```scss
.shell__main {
  background: var(--el-bg-color);
  contain: layout paint;
}
```

（`contain` 减少整页重绘；背景色避免过渡期透出宿主窗口底色。）

**禁止**：`<transition mode="out-in">`、`<transition mode="in-out">`、超过 150ms 的整页透明度过渡。

### 验收

- 在 10 个不同页面间来回切换，肉眼无闪烁、无白屏、无叠影。
- 打开 Markdown 编辑器 → 切走 → 再切回，编辑器正常、无卡死。
- 关闭标签页会释放 keep-alive 缓存（行为不变）。

---

## 3. 页面打开时增加 Skeleton 骨架屏与加载动画

### 现状

- 没有通用骨架屏组件；页面首屏是「空白 → 内容突然出现」。
- 路由组件全部是 `() => import('@/views/Xxx.vue')` 懒加载（`src/router/index.ts`），首次进入有 chunk 加载空窗。

### 修改步骤

**3.1 新增组件 `Yuandl.Web/src/components/PageSkeleton.vue`**

```vue
<script setup lang="ts">
/**
 * 页面级骨架屏。
 * 路由 chunk 加载 / 页面首屏请求期间替代空白，避免"白屏 → 内容"的突兀跳变。
 */
withDefaults(
  defineProps<{
    /** 骨架行数（列表类页面用） */
    rows?: number;
    /** 形态：卡片（默认）/ 列表 / 编辑器 */
    variant?: "card" | "list" | "editor";
  }>(),
  { rows: 6, variant: "card" },
);
</script>

<template>
  <div class="page-skeleton" :class="`page-skeleton--${variant}`">
    <el-skeleton animated>
      <template #template>
        <el-skeleton-item variant="rect" class="page-skeleton__toolbar" />
        <div v-if="variant === 'card'" class="page-skeleton__cards">
          <el-skeleton-item
            v-for="i in rows"
            :key="i"
            variant="rect"
            class="page-skeleton__card"
          />
        </div>
        <el-skeleton-item
          v-else-if="variant === 'list'"
          v-for="i in rows"
          :key="i"
          variant="text"
          class="page-skeleton__line"
        />
        <el-skeleton-item v-else variant="rect" class="page-skeleton__editor" />
      </template>
    </el-skeleton>
  </div>
</template>

<style scoped lang="scss">
.page-skeleton {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  padding: 16px;

  &__toolbar {
    height: 40px;
    border-radius: var(--el-border-radius-base);
  }

  &__cards {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(240px, 1fr));
    gap: 12px;
  }

  &__card {
    height: 96px;
    border-radius: var(--el-border-radius-base);
  }

  &__line {
    height: 18px;
  }

  &__editor {
    flex: 1;
    min-height: 0;
    border-radius: var(--el-border-radius-base);
  }
}
</style>
```

**3.2 路由级加载态**

在 `src/router/index.ts` 增加全局守卫；在 `App.vue` 消费：

```ts
// router/index.ts
import { ref } from "vue";

/** 路由 chunk 加载中（供 App.vue 显示骨架屏） */
export const routeLoading = ref(false);

router.beforeEach(() => {
  routeLoading.value = true;
});

router.afterEach(() => {
  // 150ms 内的快速切换不闪骨架屏
  window.setTimeout(() => {
    routeLoading.value = false;
  }, 120);
});

router.onError(() => {
  routeLoading.value = false;
});
```

`App.vue` 内容区（记得 `import PageSkeleton from '@/components/PageSkeleton.vue'` 与 `import { routeLoading } from '@/router'`）：

```html
<el-main class="shell__main">
  <PageSkeleton v-if="routeLoading" variant="card" :rows="4" />
  <template v-else>
    <!-- 现有的 routeError / router-view 分支 -->
  </template>
</el-main>
```

> 注意：`routeLoading` 引用必须从 `@/router` 导入，不要复制一份独立 ref。

**3.3 页面内数据加载态**

对以下"首屏要读数据"的页面，把 `v-loading` 换成骨架屏（`v-if="loading"` → `<PageSkeleton variant="list" :rows="8" />`）：

- `WinServicesView.vue`（服务/任务列表）
- `SoftManageView.vue`
- `ProcessView.vue`
- `JunkCleanerView.vue`（扫描中保留现有进度条，只替换首次进入）
- `DatabaseSyncView.vue`
- `DiskUsageView.vue`
- `AdbView.vue`（设备列表）
- `MusicView.vue`（本地歌曲列表）

**3.4 词条**

骨架屏本身无文字，不需要新增词条；若某页确需"加载中"文字，复用 `pages.common.loading`（若不存在则在 `pages/common.ts` 增加 zh/en）。

### 验收

- 首次打开重页面：先出现骨架屏，数据到达后替换为内容，过程无白屏。
- 快速连点两个菜单：不出现骨架屏闪烁（120ms 阈值生效）。
- 页面内部刷新不清空整页结构（骨架屏只在 `loading` 为 true 时替换内容）。

---

## 4. 软件管理「打开位置」错误地打开了文件

### 现状定位

- `Yuandl.Web/src/views/SoftManageView.vue` 的 `openLocation()`：

```ts
await hostApi.native.openPath(app.installLocation);
```

- 宿主 `Yuandl.DevTools/Bridge/NativeBridge.cs` 的 `OpenPath()` 是「用系统默认程序打开」：
  路径是目录 → 打开目录；路径是 **exe 文件 → 直接启动该程序**。
- `InstallLocation` 来自注册表：多数应用是目录，但**部分应用把 `InstallLocation` 写成 exe 路径**（或回落自 `UninstallString` 去掉文件名失败），于是点「打开位置」变成了启动程序。

### 修改步骤

**4.1 宿主：扩展 `RevealInExplorerJson()`**

文件：`Yuandl.DevTools/Bridge/NativeBridge.PortManager.cs`（方法 `RevealInExplorerJson`）。

当前只支持文件（`File.Exists` 否则 NotFound）。改为同时支持文件与目录：

```csharp
internal static string RevealInExplorerJson(string path)
{
    if (string.IsNullOrWhiteSpace(path))
    {
        return BridgeResult.FailJson("InvalidPath", string.Empty, "pages.host.errors.InvalidPath");
    }

    bool isFile = File.Exists(path);
    bool isDir = Directory.Exists(path);

    if (!isFile && !isDir)
    {
        return BridgeResult.FailJson("NotFound", string.Empty, "pages.host.errors.NotFound");
    }

    try
    {
        // 文件 → 打开所在目录并选中；目录 → 直接打开该目录
        ProcessStartInfo startInfo = isFile
            ? new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true,
            }
            : new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true,
            };

        Process.Start(startInfo)?.Dispose();

        // 🔴 explorer.exe 对已运行实例会返回非 0 退出码，不能用退出码判断失败
        return BridgeResult.OkJson(new { revealed = true, isDirectory = isDir });
    }
    catch (Exception ex)
    {
        return BridgeResult.FailJson("LaunchFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
    }
}
```

**4.2 前端：改调 reveal**

```ts
/** 在资源管理器中定位安装位置（文件则选中，目录则打开）。 */
async function openLocation(app: InstalledApp): Promise<void> {
  if (!app.installLocation) {
    ElMessage.error(t("pages.softManage.folderMissing"));
    return;
  }
  try {
    await hostApi.native.revealInExplorer(app.installLocation);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.softManage.openFailed", { msg: formatHostError(cause) }),
    );
  }
}
```

**4.3 词条微调**

- `pages.softManage.folderMissing`：中文改为「未记录安装位置」，英文 `No install location recorded`。
- 若 `openFailed` 文案是「打开失败」，改为「定位失败」更准确（zh/en 同步）。

### 验收

- `InstallLocation` 为目录：打开资源管理器并进入该目录。
- `InstallLocation` 为 exe：打开所在目录并选中该 exe（不启动程序）。
- `InstallLocation` 为空或不存在：提示「未记录安装位置」/「路径不存在」，不弹系统错误。

---

## 5. 操作列按钮超过 1 个改下拉菜单，且必须带图标

### 现状

- 已有通用组件 `src/components/RowActionMenu.vue`，`RowActionItem` 已支持 `icon?: Component`。
- 已接入该组件的页面只有 6 个：`PortProxyView`、`MusicView`、`WinStartupView`、`RemoteDesktopView`、`RegistryScanView`、`PortManagerView`。
- 仍用多个 `el-button link` 的操作列（需改）：`WinServicesView`、`ProcessView`、`SshView`、`AdbView`、`FileSearchView`、`BookmarkView`、`ImageConvertView`、`SoftManageView`。

### 统一规范

| 动作数量 | 形态                                   |
| -------- | -------------------------------------- |
| 0        | 不渲染操作列                           |
| 1        | `el-button link` + `:icon`             |
| ≥2       | `RowActionMenu`，每项**必须**有 `icon` |

- 列宽统一 `width="110"`、`align="center"`、`fixed="right"`。
- 危险动作（删除/卸载/强制结束）放最后，并加分隔线。
- 图标统一从 `@element-plus/icons-vue` 取，语义对照：

| 动作        | 图标                         |
| ----------- | ---------------------------- |
| 启动 / 运行 | `VideoPlay`                  |
| 停止 / 结束 | `VideoPause` / `CircleClose` |
| 重启        | `RefreshRight`               |
| 启用        | `SwitchButton`               |
| 禁用        | `TurnOff`                    |
| 删除 / 卸载 | `Delete`                     |
| 打开 / 定位 | `FolderOpened`               |
| 复制        | `CopyDocument`               |
| 编辑 / 修改 | `Edit`                       |
| 下载        | `Download`                   |
| 详情 / 查看 | `View`                       |

### 各页映射（照抄）

**WinServicesView（服务表）**

| command     | label key                                | icon           |
| ----------- | ---------------------------------------- | -------------- |
| `start`     | `pages.winServices.actionStart`          | `VideoPlay`    |
| `stop`      | `pages.winServices.actionStop`           | `VideoPause`   |
| `restart`   | `pages.winServices.actionRestart`        | `RefreshRight` |
| `startMode` | 新增 `pages.winServices.actionStartMode` | `Setting`      |

**WinServicesView（计划任务表）**：`run/CaretRight`、`end/CircleClose`、`enable/SwitchButton`、`disable/TurnOff`、`delete/Delete`。

**ProcessView**：结束进程 `CircleClose`、打开所在目录 `FolderOpened`、复制 PID `CopyDocument`。

**SshView**：连接 `Connection`、断开 `SwitchButton`、编辑 `Edit`、删除 `Delete`。

**AdbView（应用列表）**：卸载 `Delete`、详情 `View`、导出 APK `Download`。

**FileSearchView**：打开文件 `Document`、打开目录 `FolderOpened`、复制路径 `CopyDocument`。

**BookmarkView**：打开 `TopRight`、编辑 `Edit`、删除 `Delete`。

**ImageConvertView**：下载 `Download`、删除 `Delete`。

**SoftManageView**：定位 `FolderOpened`、卸载 `Delete`。

### 组件补强（可选但建议）

`RowActionMenu.vue` 的 `RowActionItem` 增加两个可选字段，避免各页重复：

```ts
export interface RowActionItem {
  command: string;
  label: string;
  icon?: Component;
  /** 是否禁用 */
  disabled?: boolean;
  /** 是否在其上方加分隔线（危险动作分组） */
  divided?: boolean;
}
```

模板里 `<el-dropdown-item :disabled="item.disabled" :divided="item.divided">`。

### 验收

- 8 个页面操作列都变成「操作 ▾」下拉，每一项左侧有图标。
- 中英文下按钮不换行、行高一致；操作列宽度统一 110。
- 键盘可操作（`el-dropdown` 原生支持）。

---

## 6. 目录对比页「目录」「文件」按钮重叠

### 现状定位

`Yuandl.Web/src/views/DirectoryDiffView.vue` 的模板：

```html
<el-input v-model="leftPath" ...>
  <template #append>
    <el-button @click="pickFolder('left')">目录</el-button>
    <el-button @click="pickFile('left')">文件</el-button>
  </template>
</el-input>
```

Element Plus 的 `el-input-group__append` 按**一个**附加控件布局，放两个按钮会重叠/挤在一起。

### 修改方案（推荐方案 A）

**方案 A：把两个按钮移出 append，放到输入框右侧的按钮组**

```html
<div class="path-row">
  <span class="option-label">{{ t("pages.directoryDiff.colLeft") }}</span>
  <el-input
    v-model="leftPath"
    class="path-input"
    :placeholder="t('pages.directoryDiff.placeholderLeft')"
    clearable
  />
  <el-button-group class="path-actions">
    <el-button
      :icon="FolderOpened"
      :disabled="!fileBridgeAvailable"
      @click="pickFolder('left')"
    >
      {{ t("pages.directoryDiff.btnFolder") }}
    </el-button>
    <el-button
      :icon="Document"
      :disabled="!fileBridgeAvailable"
      @click="pickFile('left')"
    >
      {{ t("pages.directoryDiff.btnFile") }}
    </el-button>
  </el-button-group>
</div>
```

右侧路径同样处理。样式：

```scss
.path-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.path-row .option-label {
  flex-shrink: 0;
  white-space: nowrap;
}

.path-input {
  flex: 1;
  min-width: 0;
}

.path-actions {
  flex-shrink: 0;
}
```

**方案 B：合并为一个下拉**

```html
<el-dropdown trigger="click" @command="(c: string) => pick(c, 'left')">
  <el-button :icon="FolderOpened" :disabled="!fileBridgeAvailable">
    {{ t("pages.directoryDiff.btnPick") }}<el-icon class="el-icon--right"
      ><ArrowDown
    /></el-icon>
  </el-button>
  <template #dropdown>
    <el-dropdown-menu>
      <el-dropdown-item command="folder" :icon="FolderOpened"
        >{{ t("pages.directoryDiff.btnFolder") }}</el-dropdown-item
      >
      <el-dropdown-item command="file" :icon="Document"
        >{{ t("pages.directoryDiff.btnFile") }}</el-dropdown-item
      >
    </el-dropdown-menu>
  </template>
</el-dropdown>
```

方案 B 需新增词条 `pages.directoryDiff.btnPick`（zh「选择」/ en `Choose`）。

### 验收

- 1280 / 1024 / 900 宽度下：左右两侧的「目录」「文件」按钮不重叠、不换行。
- 英文界面下输入框不被按钮组挤没（最小保留 240px）。
- 点「目录」弹目录选择器，点「文件」弹文件选择器，选择结果正确回填。

---

## 7. 音乐播放器左侧菜单宽度太窄（+50px）

### 现状定位

`Yuandl.Web/src/views/MusicView.vue` scoped 样式：

```scss
.menu-card {
  width: 140px;
}
```

### 修改

```scss
.menu-card {
  /* 原 140px：中英文菜单项 + 计数标签挤在一行，英文下换行更明显 */
  width: 190px;
  min-width: 190px;
  flex-shrink: 0;
}
```

同时检查菜单项内部：

```scss
:deep(.el-menu-item) {
  display: flex;
  align-items: center;
  gap: 8px;
  white-space: nowrap;
}

.menu-count {
  margin-left: auto;
  flex-shrink: 0;
}
```

### 验收

- 中文/英文、四个主题下：菜单项一行显示，图标、标题、计数三者不重叠。
- 右侧歌曲列表宽度相应减小，但不出现横向滚动条。
- 1280×720 下整体仍可用。

---

## 8. `<summary>` 之前必须换行（含参数说明）

> 该规则已写入全局记忆与项目记忆，执行者只需按此格式整改代码。

### 规则

```csharp
/// <summary>
/// 做什么。
/// </summary>
/// <param name="value">
/// 参数说明。
/// </param>
/// <returns>
/// 返回值说明。
/// </returns>
```

禁止：

```csharp
/// <summary>做什么。</summary>          ❌
/// <param name="value">参数说明。</param> ❌
```

TypeScript/Vue 的 JSDoc 同理：

```ts
/**
 * 做什么。
 *
 * @param value 参数说明
 */
```

### 整改步骤

1. 全仓扫描单行 XML 注释：

```powershell
# 在仓库根目录执行，先看数量
Select-String -Path (Get-ChildItem -Recurse -Include *.cs -Path Yuandl.DevTools,Yuandl.Extensions,Yuandl.Entity,Yuandl.Common).FullName `
  -Pattern '/// <(summary|param|returns|remarks)>[^<>\r\n]'
```

2. 逐个改为多行格式；纯注释改动，不影响编译。
3. 新增方法一律按新格式写。

### 验收

- 上述扫描命令结果为空（或只剩合法的一行开标签，如 `/// <summary>` 后直接换行）。
- `dotnet build` 通过。

---

## 9. 正则表达式很长时，可视化图与文字变得很小

### 现状定位

- `Yuandl.Web/src/views/RegexVizView.vue`：

```ts
const result = renderRailroad(pattern.value, 980, railroadLabels.value);
```

```html
<svg
  :width="layout.width"
  :height="layout.height"
  :viewBox="`0 0 ${layout.width} ${layout.height}`"
></svg>
```

- `renderRailroad(pattern, maxWidth, labels)` 的第二个参数是**布局可用宽度**。固定 980 会让长表达式在 980 宽度内被压缩排布（节点变窄、文字被挤），而不是产生横向滚动。
- 容器 `.diagram-card` / `.diagram-scroll` 已有 `overflow: auto` 与 `min-width: max-content`。

### 修改方案（A + B 组合）

**A. 布局宽度按表达式长度自适应**

```ts
/** 可视化布局宽度：短表达式用舒适宽度，长表达式线性放宽（上限 8000）。 */
const layoutWidth = computed(() => {
  const len = pattern.value.length;
  return Math.min(8000, Math.max(980, len * 26));
});

const layout = computed(() => {
  try {
    return renderRailroad(
      pattern.value,
      layoutWidth.value,
      railroadLabels.value,
    );
  } catch (e) {
    errorMsg.value = e instanceof RailroadParseError ? e.message : String(e);
    return null;
  }
});
```

**B. 增加缩放控制（不改变布局，只改显示比例）**

在工具栏加：

```html
<span class="label">{{ t("pages.regexViz.zoom") }}</span>
<el-radio-group v-model="zoom" size="small">
  <el-radio-button :value="0.75">75%</el-radio-button>
  <el-radio-button :value="1">100%</el-radio-button>
  <el-radio-button :value="1.25">125%</el-radio-button>
  <el-radio-button :value="1.5">150%</el-radio-button>
</el-radio-group>
```

```ts
const zoom = ref(1);
```

```html
<svg
  :width="layout.width * zoom"
  :height="layout.height * zoom"
  :viewBox="`0 0 ${layout.width} ${layout.height}`"
></svg>
```

**C. 保证字号不被压缩**

检查 `utils/railroad.ts` 中文字是否用固定 `font-size="12"`（当前是）。若是，则 A 之后文字不会变小；若发现内部按 `maxWidth` 做了缩放，把该缩放逻辑删掉，改为纯宽度扩展。

**D. 词条**

新增 `pages.regexViz.zoom`（zh「缩放」/ en `Zoom`）。

### 验收

- 输入 300+ 字符的正则：图横向滚动，文字仍然是 12px（不缩小）。
- 输入 10 字符的正则：图仍铺满、居中，不出现大片空白。
- 75% / 150% 下图形与文字同比缩放，滚动条正常。

---

## 10. 番茄钟倒计时结束可设置闹铃与闹铃时间

### 现状定位

`Yuandl.Web/src/views/PomodoroView.vue`：

- 已有 `soundOn` 开关与 `beep(times = 2)`（Web Audio 合成蜂鸣，单次约 0.45 秒）。
- `tickAccurate()` 在 `remaining <= 0` 时**已经调用 `beep(3)`**（固定 3 声）。
- 设置区只有：工作时长、短休、长休、长休间隔、声音开关。
- 缺少：闹铃时长 / 次数可配置、定时提醒（指定时间响铃）。

> 因此本条**不要重写 tick 逻辑**，只做「蜂鸣参数化 + 新增设置项 + 定时提醒」。

### 修改步骤

**10.1 新增设置项（设置区 `el-divider` 之后）**

```html
<div class="set-row">
  <span>{{ t('pages.pomodoro.labelAlarm') }}</span>
  <el-switch v-model="alarmEnabled" />
</div>
<div class="set-row">
  <span>{{ t('pages.pomodoro.labelAlarmDuration') }}</span>
  <el-input-number v-model="alarmDuration" :min="1" :max="30" size="small" />
  {{ t('pages.pomodoro.unitSeconds') }}
</div>
<div class="set-row">
  <span>{{ t('pages.pomodoro.labelAlarmRepeat') }}</span>
  <el-input-number v-model="alarmRepeat" :min="1" :max="10" size="small" />
  {{ t('pages.pomodoro.unitTimes') }}
</div>
<div class="set-row">
  <span>{{ t('pages.pomodoro.labelAlarmAt') }}</span>
  <el-time-picker
    v-model="alarmAt"
    format="HH:mm"
    placeholder="--:--"
    clearable
  />
</div>
```

**10.2 状态与持久化**

```ts
const ALARM_KEY = "pomodoro:alarm";

const alarmEnabled = ref(true);
const alarmDuration = ref(5); // 秒
const alarmRepeat = ref(3); // 次数
const alarmAt = ref<Date | null>(null);

/** 读取闹铃设置。 */
function loadAlarmSettings(): void {
  try {
    const raw = localStorage.getItem(ALARM_KEY);
    if (!raw) return;
    const saved = JSON.parse(raw) as {
      enabled?: boolean;
      duration?: number;
      repeat?: number;
    };
    alarmEnabled.value = saved.enabled ?? true;
    alarmDuration.value = saved.duration ?? 5;
    alarmRepeat.value = saved.repeat ?? 3;
  } catch {
    /* 忽略损坏数据 */
  }
}

/** 保存闹铃设置（任一字段变化时调用）。 */
function saveAlarmSettings(): void {
  try {
    localStorage.setItem(
      ALARM_KEY,
      JSON.stringify({
        enabled: alarmEnabled.value,
        duration: alarmDuration.value,
        repeat: alarmRepeat.value,
      }),
    );
  } catch {
    /* 忽略 */
  }
}

watch([alarmEnabled, alarmDuration, alarmRepeat], saveAlarmSettings);
```

**10.3 改造蜂鸣**

```ts
/** 播放闹铃：单次约 0.45 秒，按次数循环；AudioContext 用完即关。 */
function beep(): void {
  if (!soundOn.value || !alarmEnabled.value) return;

  try {
    const ctx = new AudioContext();
    const repeat = Math.max(1, alarmRepeat.value);
    const period = 0.6;
    const tone = 0.45;

    for (let i = 0; i < repeat; i++) {
      const start = ctx.currentTime + i * period;
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.connect(gain);
      gain.connect(ctx.destination);
      osc.type = "sine";
      osc.frequency.value = 880;
      gain.gain.setValueAtTime(0.001, start);
      gain.gain.exponentialRampToValueAtTime(0.3, start + 0.05);
      gain.gain.exponentialRampToValueAtTime(0.001, start + tone);
      osc.start(start);
      osc.stop(start + tone);
    }

    // alarmDuration 是整段闹铃的期望时长：次数不足时按次数为准，多出来的时间不延长单次蜂鸣
    const totalMs =
      Math.min(alarmDuration.value * 1000, repeat * period * 1000) + 500;
    window.setTimeout(() => void ctx.close(), totalMs);
  } catch {
    /* 音频不可用时静默 */
  }
}
```

**10.4 触发点**

- `tickAccurate()` 中原本的 `beep(3)` 改为无参 `beep()`。
- 若 `soundOn` 与 `alarmEnabled` 语义重复：`soundOn` 作为「总开关」，`alarmEnabled` 作为「阶段结束闹铃」，两者都开才响。

**10.5 定时提醒（闹铃时间）**

```ts
let alarmTimer: ReturnType<typeof setInterval> | null = null;
let alarmFiredFor = "";

/** 每分钟检查一次「定时提醒」。 */
function startAlarmClock(): void {
  alarmTimer = setInterval(() => {
    if (!alarmEnabled.value || !alarmAt.value) return;

    const now = new Date();
    const target = alarmAt.value;
    const key = `${now.toDateString()}-${target.getHours()}:${target.getMinutes()}`;

    if (
      now.getHours() === target.getHours() &&
      now.getMinutes() === target.getMinutes() &&
      alarmFiredFor !== key
    ) {
      alarmFiredFor = key;
      beep();
      ElNotification({
        title: t("pages.pomodoro.notifyAlarm"),
        message: t("pages.pomodoro.notifyAlarmMsg"),
        type: "warning",
        duration: 10000,
      });
    }
  }, 30_000);
}

onMounted(() => {
  loadAlarmSettings();
  startAlarmClock();
});

onBeforeUnmount(() => {
  if (alarmTimer) clearInterval(alarmTimer);
});
```

**10.6 新增词条（zh/en 成对）**

```
labelAlarm: "结束闹铃" / "End-of-phase alarm"
labelAlarmDuration: "响铃时长" / "Alarm duration"
labelAlarmRepeat: "响铃次数" / "Alarm repeats"
labelAlarmAt: "定时提醒" / "Scheduled reminder"
unitSeconds: "秒" / "s"
unitTimes: "次" / "times"
notifyAlarm: "定时提醒" / "Scheduled reminder"
notifyAlarmMsg: "到设定时间了" / "It is the time you scheduled"
```

### 验收

- 关闭「结束闹铃」→ 倒计时归零不响。
- 开启并设 5 秒 / 3 次 → 归零后响 3 声，总时长约 5 秒。
- 设置 10:30 定时提醒 → 10:30（±1 分钟）弹通知并响铃一次，当天不重复。
- 刷新页面后闹铃设置保留。

---

## 11. 服务与计划任务页增加「添加 / 修改自启动服务」

### 现状定位

- 前端 `Yuandl.Web/src/views/WinServicesView.vue`：两张表（服务 / 计划任务），操作列是 `start/stop/restart` 与任务控制。
- 宿主 `Yuandl.DevTools/Bridge/NativeBridge.Services.cs`：只有
  - `ServiceList()`
  - `ServiceAction(name, action)`（start/stop/restart）
  - `TaskList()` / `TaskAction()`
- **没有**创建服务、修改启动类型、删除服务的能力。

### 修改步骤

**11.1 宿主新增 API（建议放在 `NativeBridge.Services.cs`）**

1. `ServiceSetStartMode`：修改启动类型。

```csharp
/// <summary>
/// 修改 Windows 服务的启动类型。
/// </summary>
/// <param name="name">
/// 服务名（ServiceName，不是显示名）。
/// </param>
/// <param name="mode">
/// 启动类型：<c>auto</c> / <c>delayed-auto</c> / <c>manual</c> / <c>disabled</c>。
/// </param>
/// <returns>
/// BridgeResult JSON：<c>{ ok, startType }</c>。
/// </returns>
public async Task<string> ServiceSetStartMode(string name, string mode)
```

实现要点：

- 校验服务名：`^[A-Za-z0-9_.\-]{1,256}$`，失败 `InvalidParams`。
- 校验 mode 枚举，映射到 `sc.exe`：
  - `auto` → `start= auto`
  - `delayed-auto` → 先 `start= delayed-auto`（`sc config` 支持）
  - `manual` → `start= demand`
  - `disabled` → `start= disabled`
- 先做管理员检测（`WindowsPrincipal.IsInRole(WindowsBuiltInRole.Administrator)`），非管理员直接返回
  `FailJson("ElevationRequired", string.Empty, "pages.winServices.errors.elevationRequired")`。
- 执行 `sc.exe config "<name>" start= <value>`；非 0 退出码 → `ServiceConfigFailed` + `{detail}`。
- 成功后回 `{ ok = true, startType = mode }`。

2. `ServiceCreate`：创建服务。

```csharp
/// <summary>
/// 创建一个新的 Windows 服务。
/// </summary>
/// <param name="optionsJson">
/// JSON：<c>{ name, displayName, binPath, startMode, description }</c>。
/// </param>
/// <returns>
/// BridgeResult JSON：<c>{ ok, name }</c>。
/// </returns>
public async Task<string> ServiceCreate(string optionsJson)
```

实现要点：

- `name` 必填、正则校验；已存在 → `ServiceExists`。
- `binPath` 必须是已存在的 `.exe` 绝对路径；含空格时 `sc` 参数要用 `binPath= "\"C:\a b\x.exe\""` 形式。
- `displayName` 为空时用 `name`。
- `startMode` 同 11.1 映射。
- 命令：`sc.exe create "<name>" binPath= "<path>" start= <mode> DisplayName= "<display>"`。
- `description` 非空时追加 `sc.exe description "<name>" "<desc>"`。
- 全程要求管理员；失败回 `ServiceCreateFailed` + `{detail}`。

3. `ServiceDelete`：删除服务。

```csharp
/// <summary>
/// 删除一个 Windows 服务。
/// </summary>
/// <param name="name">
/// 服务名。
/// </param>
public Task<string> ServiceDelete(string name)
```

- 管理员检测 → `sc.exe delete "<name>"`。
- 前端必须二次确认（输入服务名）后才调用。

**11.2 前端 UI**

- 工具栏：新增「新建服务」`el-button`（icon `Plus`）。
- 服务表操作列改为 `RowActionMenu`（见第 5 条），增加：
  - `startMode` → 打开「启动类型」弹窗（`el-radio-group`：自动 / 延迟自动 / 手动 / 禁用）。
  - `edit` → 打开编辑弹窗（显示名、描述、启动类型）。
  - `delete` → 危险动作，输入服务名确认。
- 弹窗表单：
  - 服务名（新建时可填；编辑时只读）
  - 显示名
  - 可执行文件路径（新建时必填；带「浏览」按钮 → `hostApi.file.pickOpen({ filters: [{ name: 'exe', extensions: ['exe'] }] })`）
  - 启动类型（单选）
  - 描述（多行）
- 计划任务本期**不做**新建，只在文档标注「后续」。

**11.3 词条（zh/en）**

```
pages.winServices.btnCreateService: "新建服务" / "New service"
pages.winServices.dialogCreateTitle: "新建 Windows 服务" / "New Windows service"
pages.winServices.dialogEditTitle: "修改服务" / "Edit service"
pages.winServices.labelServiceName: "服务名" / "Service name"
pages.winServices.labelDisplayName: "显示名" / "Display name"
pages.winServices.labelBinPath: "可执行文件" / "Executable"
pages.winServices.labelDescription: "描述" / "Description"
pages.winServices.labelStartMode: "启动类型" / "Startup type"
pages.winServices.startModeAuto: "自动" / "Automatic"
pages.winServices.startModeDelayed: "延迟自动" / "Automatic (delayed)"
pages.winServices.startModeManual: "手动" / "Manual"
pages.winServices.startModeDisabled: "禁用" / "Disabled"
pages.winServices.confirmDeleteService: "输入服务名以确认删除：{name}" / "Type the service name to confirm deletion: {name}"
pages.winServices.errors.elevationRequired: "该操作需要管理员权限，请以管理员身份重新启动程序" / "Administrator privileges are required; restart the application as administrator"
```

### 验收

- 非管理员：点「新建服务」→ 明确提示需要管理员权限，不弹系统错误。
- 管理员：新建一个指向 `notepad.exe` 的服务 → 出现在列表，`services.msc` 可见；改启动类型 → 刷新后生效；删除 → 列表消失。
- 输入非法服务名 / 不存在的 exe → 表单内校验拦截，不发请求。
- 所有错误提示走 `formatHostError`。

---

## 12. 数据库同步 / 垃圾清理：已确认的问题与修复

> 以下 **1、2、4、5、6** 为代码级已确认缺陷；**3、7、8** 需按验收步骤复现后修。

### 12.1 垃圾清理：删除失败仍被计为成功（已确认）

**位置**：`Yuandl.DevTools/Services/Cleanup/FileCleanupService.cs`

- `ExecuteCleanup()` 内 `CleanupFileHelper.DeleteFile/DeleteDirectory` 返回 `false` 时只 `Debug.WriteLine`，**不抛异常、不记录失败项**。
- 上层 `Clean()`（约 340 行）在 `ExecuteCleanup` 返回后无条件执行：

```csharp
command.Details = command.Details.Where(d => !d.IsSelected).ToList();
command.Size = command.Details.Sum(d => d.Size);
summary.SuccessItems++;
```

→ 被占用/无权限的文件**没删掉却被移出列表**，进度报 `Completed`，用户以为空间已释放。

**修复**：

1. `ExecuteCleanup` 改为返回结果对象：

```csharp
/// <summary>
/// 单条清理命令的执行结果。
/// </summary>
/// <param name="Deleted">
/// 成功删除的明细数量。
/// </param>
/// <param name="Failed">
/// 删除失败的明细数量。
/// </param>
/// <param name="FreedBytes">
/// 实际释放的字节数（按成功删除项累加）。
/// </param>
/// <param name="Failures">
/// 失败明细（路径 + 原因），用于界面标红。
/// </param>
internal sealed record CleanupExecutionResult(
    int Deleted,
    int Failed,
    long FreedBytes,
    IReadOnlyList<CleanupFailure> Failures);

/// <summary>
/// 单条删除失败的明细。
/// </summary>
/// <param name="FullPath">
/// 失败的完整路径。
/// </param>
/// <param name="Detail">
/// 失败原因（异常原文 / "文件被占用" / "无权限"）。
/// </param>
internal sealed record CleanupFailure(string FullPath, string Detail);
```

2. 明细循环内逐项 `try/catch`，成功 `Deleted++`、`FreedBytes += size`；失败 `Failed++`、记录路径与异常原文。
3. 上层只移除**成功删除**的明细：

```csharp
HashSet<string> removed = result.Failures.Select(f => f.FullPath).ToHashSet();
command.Details = command.Details
    .Where(d => !d.IsSelected || removed.Contains(d.FullPath))
    .ToList();
```

4. `CleanupProgress` 增加 `DeletedCount` / `FailedCount` / `FreedBytes`；`Status` 增加 `PartiallyCompleted`。
5. 前端 `JunkCleanerView.vue` 的进度行渲染新字段；失败项在结果表标红并显示 `{detail}`。

**验收**：对一个只读文件执行清理 → 该项仍在列表、标红、提示原因；总释放空间不含它。

---

### 12.2 垃圾清理：特殊项清理忽略返回值与退出码（已确认）

**位置**：`FileCleanupService.CleanSpecialItem()` 与 `RunElevated()`

- `DeleteWindowsOld` 分支忽略 `CleanupFileHelper.DeleteDirectory` 的返回值。
- `RunElevated("vssadmin.exe" / "powercfg.exe")` 不检查 `Process.ExitCode`，失败也报成功。

**修复**：

- `CleanSpecialItem` 返回 `CleanupExecutionResult`（同 12.1）。
- `RunElevated` 返回 `(int ExitCode, string StdOut, string StdErr)`；非 0 时抛 `HostMessageException`：
  - 还原点：`pages.junkCleaner.log.restorePointsFailed` + `{detail}`
  - 休眠：`pages.junkCleaner.log.hibernateFailed` + `{detail}`
  - Windows.old：`pages.junkCleaner.log.windowsOldFailed` + `{detail}`
- 需要管理员权限的项，在扫描结果里标注 `requiresElevation`，前端禁用并提示。

---

### 12.3 注册表清理无备份（需复现后修）

**位置**：`Services/Cleanup/RegistryCleanupService.cs`（`DeleteValue` / `DeleteSubKeyTree`）

- 直接删除，没有导出备份、没有回滚。

**修复**：

1. 清理前把待删项导出：

```csharp
// reg export "HKCU\Software\Xxx" "%TEMP%\Yuandl\junkcleaner\20261027-153000.reg" /y
```

2. 备份目录固定为 `%TEMP%\Yuandl\junkcleaner\`，文件名带时间戳；结果里回传 `backupPath`。
3. 前端结果面板增加「打开备份目录」按钮（`native.revealInExplorer`）。
4. 删除前再次确认项仍存在（扫描与清理之间存在时间差）。

**验收**：清理后能找到 `.reg` 备份；双击可还原。

---

### 12.4 数据库同步：整表无事务（已确认）

**位置**：`Services/DatabaseSync/DatabaseSyncService.cs` 的 `SyncTableAsync()`

流程是：`TruncateTable`（失败 fallback `DELETE`）→ 分页查询源表 → 批量插入目标表。**没有任何事务**。

→ 中途断网 / 异常 / 取消：目标表原有数据已被清空，只插入了一部分。

**修复（先做事务版）**：

```csharp
try
{
    targetDb.Ado.BeginTran();
    // 清空 + 分页插入
    targetDb.Ado.CommitTran();
}
catch
{
    targetDb.Ado.RollbackTran();
    throw;
}
```

注意：

- MySQL/TiDB 的 `TRUNCATE` 是 DDL，**会隐式提交**，不能放在事务里。需要把 `TruncateTable` 改为 `DELETE FROM`（事务内可回滚），或采用「临时表 + 原子换名」方案。
- Oracle/PostgreSQL 同理，DDL 隐式提交。
- 推荐最终方案：写入 `<table>__sync_tmp` → 校验行数一致 → `RENAME TABLE` 原子替换（MySQL）；其他库用事务 + DELETE。

**验收**：同步 10 万行表，中途拔网 → 目标表数据保持同步前状态（行数与内容不变）。

---

### 12.5 数据库同步：分页无 OrderBy（已确认）

**位置**：`SyncTableAsync()` 的分页查询：

```csharp
sourceDb.Queryable<object>().AS(table).Skip(offset).Take(pageSize)
```

无 `ORDER BY` 时，数据库不保证跨页顺序稳定 → 可能**重复行 / 漏行**，且 `Skip` 越深越慢。

**修复**：

1. 读取目标表主键（`DbMaintenance.GetColumnInfosByTableName(...).Where(c => c.IsPrimarykey)`）。
2. 有主键：`.OrderBy(string.Join(",", primaryKeys))`。
3. 无主键：改为「按全列排序」代价高 → 建议禁用分页，改 `ToDataTableAsync()` 一次读取（限制行数）或提示用户加主键。
4. 大表用游标/键集分页（`WHERE pk > lastPk ORDER BY pk LIMIT n`）替代 `OFFSET`。

**验收**：同一张 5 万行表连续同步两次，目标表行数等于源表，且无重复主键。

---

### 12.6 数据库同步：进度计算除零 / 越界（已确认）

```csharp
taskProgress.OverallProgress = (double)syncedRows / totalRows * 100;
```

`totalRows == 0` → `NaN`；同步过程中源表继续写入 → 可能 `> 100`。

**修复**：

```csharp
taskProgress.OverallProgress = totalRows <= 0
    ? 0
    : Math.Min(100, (double)syncedRows / totalRows * 100);
```

前端 `DatabaseSyncView.vue` 对 `NaN`/负值做兜底（`Number.isFinite` 判断）。

---

### 12.7 数据库同步：任务与取消令牌泄漏（需复现后修）

**位置**：`Bridge/NativeBridge.DatabaseSync.cs`

- `_cancellationTokenSources` 在任务结束/异常时是否 `TryRemove + Dispose`。
- `Task.Run` 内部未捕获异常是否会把任务永久留在「运行中」。

**修复**：

```csharp
_ = Task.Run(async () =>
{
    try
    {
        await service.ExecuteSyncAsync(...);
    }
    catch (OperationCanceledException)
    {
        // 上报 Canceled
    }
    catch (Exception ex)
    {
        // 上报 Failed + 日志
    }
    finally
    {
        if (_cancellationTokenSources.TryRemove(taskId, out var cts))
        {
            cts.Dispose();
        }
    }
});
```

前端增加「清理僵尸任务」入口（状态为 Running 但宿主已无该 taskId）。

---

### 12.8 垃圾清理：长路径与不可访问目录（需复现后修）

- `ScanPath` 中 `EnumerateFiles/EnumerateDirectories` 在未启用长路径策略的机器上会抛 `PathTooLongException`，当前可能整项中断。
- 建议：
  - 每个条目独立 `try/catch`，失败计入 `warnings`（已有 `OutcomeWarning`）。
  - 统一启用 `\\?\` 前缀或应用清单 `longPathAware`。
  - `EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }` 统一使用。

**验收**：在深层嵌套目录（> 260 字符）上扫描不崩，结果里给出告警。

---

## 13. 快捷键必须以 Win / Ctrl / Alt / Shift 开头，且不占用系统快捷键、全局钩子不拦截

### 现状（已实现大部分，不要重写）

- `Yuandl.DevTools/Models/HotkeyCode.cs`
  - `IsValid()`：要求至少一个修饰键 + 主键，排除 Tab / Shift+Tab，排除系统保留组合。
  - `GetSystemReservedReason()`：系统保留组合表 + Win 方向键 + Win 单键（Win+E/R/D/L/I/S/X/1..9）。
  - `IsAccessibleShortcut()`：排除 Tab / Shift+Tab。
- `NativeBridge.Home.cs`：
  - `HomeDescribeShortcut` 回 `valid / accessible / systemReserved / reservedKey / savable`。
  - `HomeSetShortcut` 已按顺序校验：`GlobalHookActive` → `SystemReservedShortcut` → `InvalidShortcut` → `HotkeyDuplicate` → `HotkeyOccupied`（真值试注册）。
- 前端 `MouseKeyView.vue` 已有 `shortcutInvalid` 与 `shortcutReservedReason` 展示。
- 全局钩子 `Interop/GlobalKeyboardHook.cs` / `GlobalMouseHook.cs` 的回调**始终 `CallNextHookEx`**，不拦截按键（类注释也写明了这一点）。

### 本期只需要做 4 件事

**13.1 前端保存按钮与宿主校验保持一致（只改前端，别重复加宿主校验）**

核对保存按钮的 disabled 条件，必须覆盖宿主全部拒绝分支：

```ts
const canSaveShortcut = computed(() => {
  const desc = shortcutDescription.value;
  if (!desc) return false;
  // 系统保留（Win+E 等）与"无效组合"都直接禁用，不依赖提交后的报错
  return !desc.systemReserved && (desc.savable || desc.valid);
});
```

`systemReserved` 为真时按钮禁用，并在弹窗内显示 `pages.common.shortcutReserved.reasons.<reservedKey>`（已有 `shortcutReservedReason`）。

> 宿主 `HomeSetShortcut` 已经做了 `IsValid()` / `GetSystemReservedReason()` 校验，**不要重复添加**。

**13.2 录制层过滤（前端）**

在按键回调里，只有满足「至少一个修饰键 + 有主键」才写入 `shortcutPress`：

```ts
function onKeyPressed(press: ShortcutKeyPress): void {
  const hasModifier = press.ctrl || press.alt || press.shift || press.win;
  if (!hasModifier || !press.code) {
    // 不写入，交给界面显示"无效快捷键"
    return;
  }
  shortcutPress.value = press;
}
```

（若现有后端已返回 `hasMainKey`，用返回值判断即可，不要重复造逻辑。）

**13.3 全局钩子：已满足，只做回归验证**

- **不要修改** `GlobalKeyboardHook.cs` / `GlobalMouseHook.cs` 的 `CallNextHookEx` 返回逻辑。
- 回归验证：录制热键期间按 `Win`、`Alt+Tab`、`Ctrl+Shift+Esc`，系统功能必须正常；录制结束后同样正常。
- 确认录制结束/取消时一定执行 `Unhook`（检查 `Dispose` 与取消分支）。

**13.4 补测试**

新增 `tests/HotkeyCodeTests.cs`（xUnit）覆盖：

| 组合                | 期望                 |
| ------------------- | -------------------- |
| `A`                 | 无效（无修饰键）     |
| `Shift+A`           | 有效（不占用系统键） |
| `Ctrl+Shift+K`      | 有效                 |
| `Win+E`             | 无效（系统保留）     |
| `Win+Shift+S`       | 无效（截图）         |
| `Alt+Tab`           | 无效（系统保留）     |
| `Ctrl+Alt+Del`      | 无效                 |
| `Tab` / `Shift+Tab` | 无效（辅助功能）     |
| 空组合              | `IsEmpty` 为 true    |

### 验收

- 只按 `A`：保存按钮禁用，提示「无效快捷键」。
- 按 `Win+E`：提示「被系统占用」（`pages.common.shortcutReserved.reasons.winShell`）。
- 按 `Ctrl+Shift+K`：可保存，注册成功后实际生效。
- 录制期间按 `Win` 键：系统开始菜单正常弹出；录制结束 Win 键行为不变。
- 重启后快捷键仍生效（持久化正常）。

---

## 14. 日历信息页右侧详情 item 高度缩短

### 现状定位

`Yuandl.Web/src/views/CalendarView.vue`：

```scss
.detail-card .kv {
  display: flex;
  /* ... */
  padding: 6px 0;
}
```

### 修改

```scss
.detail-card .kv {
  padding: 2px 0;
  line-height: 1.4;
  align-items: flex-start;
}

.detail-card .kv .k {
  flex-shrink: 0;
  width: 96px;
  color: var(--el-text-color-secondary);
}

.detail-card .kv .v {
  flex: 1;
  min-width: 0;
  word-break: break-word;
}
```

### 验收

- 右侧详情卡在 800px 高度内可多显示 1–2 行。
- 英文长值（如 "Lunar calendar"）不挤出卡片、不换行错位。
- 四个主题下分隔线与文字间距协调。

---

## 15. `cm-editor` 高度不要产生页面级滚动

### 现状定位

- `src/styles/code-editor.scss`：

```scss
.code-editor {
  display: flex;
  flex: 1;
  min-width: 0;
  min-height: 0;
  overflow: hidden;

  .cm-editor {
    flex: 1;
    min-width: 0;
    height: 100%;
  }

  .cm-scroller {
    overflow: auto;
  }
}
```

组件本身是对的。出现「页面级滚动」的根因是**父级没有确定高度**：`flex: 1` 在高度为 auto 的父级里无效，CM 会按内容撑高整页。

### 统一高度链（所有含 CodeEditor 的页面必须满足）

```scss
/* 1. 页面根 */
.page-root {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  overflow: hidden; /* 页面自身不滚 */
}

/* 2. 中间卡片 */
.pane {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
  }
}

/* 3. 编辑器 */
.editor {
  flex: 1;
  min-height: 0; /* 不要写 height: 60vh / max-height */
}
```

### 首批排查与修正页面

- `JsonToCodeView.vue`（含第 1 条）
- `JsonSchemaView.vue`
- `SqlFormatView.vue`
- `XmlFormatView.vue`
- `YamlFormatView.vue`
- `HtmlSanitizeView.vue`
- `ApiClientView.vue`（请求/响应两个编辑器）
- `GraphqlFormatView.vue`
- `JsFormatView.vue`
- `CssFormatView.vue`

逐页检查：页面根是否有 `height:100%; min-height:0`；中间层是否 `flex:1; min-height:0`；编辑器是否只写 `flex:1; min-height:0`。

### 新增门禁脚本 `tools/check-editor-height.cjs`

规则：

1. 扫描 `src/**/*.vue` 中含 `<CodeEditor` 的文件。
2. 同一文件的 `<style>` 中必须同时出现：
   - 页面根级 `height: 100%`
   - `min-height: 0`
3. 不允许出现 `:style="{ height: '...vh' }"` 或 `height: \d+px` 直接绑在编辑器上。
4. 失败时列出文件与缺失项。

挂到 `npm run build` 前置（与 `check-host-message-keys.cjs` 同处）。

### 验收

- 任意窗口高度下，页面**本身**没有纵向滚动条；滚动只发生在 `.cm-scroller` 内部。
- 编辑器获得焦点后按 PageDown/End，只有编辑器内部滚动。
- 拖拽窗口缩放时编辑器跟随，不出现「先撑高再回弹」。

---

## 16. 加密工具箱页 `el-tabs` 增加内边距

### 现状定位

`Yuandl.Web/src/views/CryptoToolboxView.vue`：

```html
<el-tabs v-model="activeTab"> ... </el-tabs>
```

内容区默认无内边距，卡片/表单贴住 tab 下划线。

### 修改

给根节点加类（若已有可复用），补：

```scss
.crypto-toolbox :deep(.el-tabs__content) {
  padding: 12px 4px 0;
}

.crypto-toolbox :deep(.el-tab-pane) {
  padding-bottom: 4px;
}
```

若页面根不是 `.crypto-toolbox`，用现有根类名替换。

### 验收

- 四个主题下 tab 内容与下划线之间有 12px 间距，不贴边。
- 英文界面下无横向滚动条。
- AES / RSA / Hash 三个 tab 的顶部间距一致。

---

## 17. 日志全部统一使用 NLog

### 现状

- `Web/StartupDiagnostics.cs`：自写日志（启动/桥接/异常）。
- `Services/DatabaseSync/DbSyncLog.cs`：`System.Diagnostics.Debug.WriteLine`。
- 散落 `Console.WriteLine` / `Debug.WriteLine`（GIF、音频、Win32 等）。
- 部分服务注入 `ILogger<T>`，但不少用 `NullLogger<T>.Instance`（等于不落盘）。

### 修改步骤

**17.1 引入依赖**

`Yuandl.DevTools/Yuandl.DevTools.csproj`：

```xml
<PackageReference Include="NLog" Version="5.3.4" />
<PackageReference Include="NLog.Extensions.Logging" Version="5.3.4" />
```

**17.2 新增 `nlog.config`**（放在 `Yuandl.DevTools/`，并设置 `CopyToOutputDirectory=PreserveNewest`）

```xml
<?xml version="1.0" encoding="utf-8" ?>
<nlog xmlns="http://www.nlog-project.org/schemas/NLog.xsd"
      xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
      autoReload="true"
      internalLogLevel="Warn">

  <targets async="true">
    <target xsi:type="File"
            name="appFile"
            fileName="${var:logDir}/${shortdate}.log"
            layout="${longdate}|${level:uppercase=true}|${logger}|${message} ${exception:format=tostring}"
            archiveAboveSize="10485760"
            maxArchiveFiles="14"
            keepFileOpen="true"
            encoding="utf-8" />

    <target xsi:type="Debugger" name="debugger"
            layout="${longdate}|${level:uppercase=true}|${logger}|${message}" />
  </targets>

  <rules>
    <logger name="Microsoft.*" minlevel="Warn" writeTo="appFile" final="true" />
    <logger name="*" minlevel="Info" writeTo="appFile,debugger" />
  </rules>
</nlog>
```

`csproj` 增加：

```xml
<ItemGroup>
  <None Update="nlog.config">
    <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
  </None>
</ItemGroup>
```

**17.3 启动时初始化（`App.xaml.cs` 最前面）**

> 若需要「安装目录不可写时回落到 `%LOCALAPPDATA%`」，直接用 **17.8** 的完整代码替换本节，二者不要同时写。

```csharp
// NLog：越早越好，保证启动期异常也能落盘
string nlogPath = Path.Combine(AppContext.BaseDirectory, "nlog.config");
LogManager.Setup().LoadConfigurationFromFile(nlogPath);
```

**17.4 `StartupDiagnostics` 改为 NLog 转发（保留静态 API，避免改所有调用点）**

```csharp
private static readonly Logger Logger = LogManager.GetLogger("Startup");

/// <summary>
/// 写入一条启动诊断日志。
/// </summary>
/// <param name="message">
/// 日志正文。
/// </param>
public static void Write(string message) => Logger.Info(message);
```

**17.5 `DbSyncLog` 改为 NLog（保留静态 API）**

```csharp
private static readonly Logger Logger = LogManager.GetLogger("DatabaseSync");

public static void Debug(string message) => Logger.Debug(message);
public static void Info(string message) => Logger.Info(message);
public static void Warn(string message) => Logger.Warn(message);
public static void Warn(Exception ex, string message) => Logger.Warn(ex, message);
public static void Error(string message) => Logger.Error(message);
public static void Error(Exception ex, string message) => Logger.Error(ex, message);
```

**17.6 清理散落写法**

- `Console.WriteLine`：`#if DEBUG` 保留或删除。
- `Debug.WriteLine`：改为 `Logger.Debug`（用对应模块的 logger 名）。
- `NullLogger<T>.Instance`：替换为真实 `ILogger<T>`（容器里 `AddNLog()`）。

**17.7 容器注册**

在现有 `ServiceCollection` 处：

```csharp
services.AddLogging(builder =>
{
    builder.ClearProviders();
    builder.AddNLog();
});
```

**17.8 日志目录降级**

若 `basedir` 不可写（Program Files），NLog 会抛内部错误。采用「启动时探测 + 变量替换」两步：

1. `nlog.config` 的 `fileName` 改为变量形式：

```xml
<target xsi:type="File"
        name="appFile"
        fileName="${var:logDir}/${shortdate}.log"
        ... />
```

2. `App.xaml.cs` 加载配置后设置变量：

```csharp
// 先探测可写目录，再套到 nlog.config 的 ${var:logDir}
string appLogDir = Path.Combine(AppContext.BaseDirectory, "logs");
try
{
    Directory.CreateDirectory(appLogDir);
    // 实际写一个探针文件，确认不是"目录能建但文件不能写"
    File.WriteAllText(Path.Combine(appLogDir, ".probe"), string.Empty);
    File.Delete(Path.Combine(appLogDir, ".probe"));
}
catch
{
    appLogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl", "logs");
    Directory.CreateDirectory(appLogDir);
}

LogManager.Setup().LoadConfigurationFromFile(
    Path.Combine(AppContext.BaseDirectory, "nlog.config"));
LogManager.Configuration.Variables["logDir"] = appLogDir;
LogManager.ReconfigExistingLoggers();
```

> 注意：`LoadConfigurationFromFile` 之后再设置 `Variables`，并调用 `ReconfigExistingLoggers()`，否则已创建的 logger 仍指向旧路径。

**17.9 脱敏**

- 数据库连接串：`AppDatabase.Description` 已脱敏，确认 `Problem`/`Warning` 也脱敏。
- AI Key、Token：不得写日志；需要记录时只记 `key=***`。

### 验收

- 启动后 `logs/yyyy-MM-dd.log` 存在，包含启动、桥接、异常行。
- 触发一个异常（如同一操作重复）→ 日志里有 `Exception.ToString()`。
- 日志按 10MB 滚动、保留 14 个文件。
- 非管理员安装目录（Program Files）下日志落到 `%LOCALAPPDATA%\Yuandl\logs`。
- 全仓搜不到 `Debug.WriteLine` / `Console.WriteLine`（除 `#if DEBUG`）。

---

## 18. 菜单重新分类，并让宿主 Bridge / 前端 locales / views 按分类存放

### 目标

以「分类」为唯一维度，让三处目录一一对应：

```
A 常用/宿主      B 编码转换     C 字符串      D 数据格式
E 转换器         F 实用工具     G 调试        H 系统管理     I 多媒体
```

### 18.1 目标目录结构

```
Yuandl.Web/src/views/
├─ A-common/        HomeView.vue, HostBridgeView.vue, SettingsView.vue, NotFoundView.vue
├─ B-encoding/      Base64View.vue, BaseFamilyView.vue, UrlCodecView.vue, ...
├─ C-string/        StringUtilitiesToolView.vue, RegexMatchView.vue, ...
├─ D-dataformat/    JsonFormatView.vue, XmlFormatView.vue, ...
├─ E-converters/    NumberBaseView.vue, UnitConvertView.vue, JsonToCodeView.vue, ...
├─ F-utility/       UuidGeneratorView.vue, TimestampToolView.vue, ...
├─ G-debugging/     ApiClientView.vue, SocketDebugView.vue, ...
├─ H-management/    WinServicesView.vue, SoftManageView.vue, ...
└─ I-mediaing/      GifRecorderView.vue, MusicView.vue, ...

Yuandl.Web/src/locales/pages/
├─ A-common/        home.ts, hostBridge.ts, settings.ts, ...
├─ B-encoding/      base64.ts, baseFamily.ts, ...
├─ ...
└─ index.ts         聚合（若用 import.meta.glob 则只改 glob 路径）

Yuandl.DevTools/Bridge/
├─ A-Common/        NativeBridge.cs, BridgeResult.cs, HostEventHub.cs, HostMessageException.cs, ShellBridge.cs, ...
├─ B-Encoding/      NativeBridge.Data.cs（编码/哈希/证书）...
├─ ...
└─ （命名空间保持 Yuandl.DevTools.Bridge 不变）
```

> 宿主 Bridge **只移动文件、不改 namespace**（C# 的 namespace 与文件夹不强制绑定），避免大面积 `using` 变更。

### 18.2 分类映射表（先评审再动手）

新建 `docs/MENU_TAXONOMY.md`，逐行列出：

| route              | 页面组件   | 分类 | 新路径                      | 词条文件               | Bridge partial                  |
| ------------------ | ---------- | ---- | --------------------------- | ---------------------- | ------------------------------- |
| `/`                | HomeView   | A    | `A-common/HomeView.vue`     | `A-common/home.ts`     | `A-Common/NativeBridge.Home.cs` |
| `/encoding/base64` | Base64View | B    | `B-encoding/Base64View.vue` | `B-encoding/base64.ts` | —                               |

（全量 130+ 行；由执行 AI 按 `src/router/index.ts` + `src/navigation/menu.ts` 自动生成表格后再人工确认。）

### 18.3 迁移步骤（必须按顺序，每步可回滚）

1. **冻结**：先提交一次基线 commit。
2. **建目录**：`git mv` 移动文件（保留历史），**不改文件内容**。
3. **改引用**：
   - `router/index.ts` 的 `import('@/views/...')` 路径；
   - 组件内 `@/components/...` 不受影响；
   - 跨页 import（如 `@/views/Xxx.vue`）用全局搜索修正。
4. **改词条聚合**：
   - 若 `locales/pages/index.ts` 用 `import.meta.glob('./*.ts')`，改为 `import.meta.glob('./*/*.ts')`；
   - 若是显式 import 表，按新路径更新。
5. **移动宿主 Bridge 文件**：`git mv` 到分类目录；`csproj` 的 `<Compile Include>` 若是通配则无需改；发版前跑 `dotnet build`。
6. **更新门禁脚本**：把「扫描根」从固定目录改为递归：
   - `check-i18n-refs.cjs`
   - `check-menu-consistency.cjs`
   - `check-host-message-keys.cjs`
   - `check-catalog-integrity.mjs`
7. **新增门禁**：`tools/check-taxonomy.cjs` —— 校验 `views/<分类>/X.vue` 与 `router` 的 `meta.category` 一致；`locales/pages/<分类>/` 与 views 分类一致。
8. **菜单分组**：`menu.ts` 的 `groupKey` 与分类对齐；允许一个分类拆多个子组（例如 F 拆「时间 / 文本 / 系统」），但 `groupKey` 前缀必须相同（`f-time` / `f-text` / `f-system`）。

### 18.4 词条 key 不变原则

- `pages.xxx.*` 的 key **不因目录迁移而变化**（迁移只改文件位置）。
- 否则全仓 `t('pages.xxx')` 都要改，风险极高。

### 18.5 验收

- 130+ 页面逐个能打开，无 404 / 白屏。
- `npm run type-check`、全部门禁、`vite build` 通过。
- 侧边菜单分组与目录结构一致；`check-taxonomy.cjs` 通过。
- 词条在中文/英文下均能解析（`check-i18n-refs.cjs` 无 missing）。
- `dotnet build` 通过，宿主功能无回归（桥接域名、消息名不变）。

### 18.6 风险与规避

| 风险                                        | 规避                                                         |
| ------------------------------------------- | ------------------------------------------------------------ |
| `import.meta.glob` 路径深度变化导致词条全丢 | 先改 glob 并跑 `check-i18n-refs.cjs`，确认 0 missing 再继续  |
| 路由路径变化导致收藏/历史失效               | **不改 route path**，只改文件位置                            |
| 宿主 namespace 大面积改动                   | 只移动文件，不改 namespace                                   |
| 门禁脚本硬编码目录                          | 先改脚本为递归，再迁移                                       |
| IDE 缓存导致 import 报红                    | 迁移后重启 IDE / 重新 `npm i` 无必要，执行 `type-check` 为准 |

---

## 附录 A：建议执行顺序

1. **纯样式（低风险）**：7 → 14 → 16 → 1 → 6
2. **交互体验**：2 → 3 → 5 → 15
3. **功能增强**：4 → 9 → 10 → 11 → 13
4. **缺陷修复**：12
5. **基础设施**：17
6. **大重构**：18（必须最后做，且单独分支）

---

## 附录 B：统一验证命令

```powershell
# 宿主
dotnet build Yuandl.DevTools/Yuandl.DevTools.csproj

# 前端
cd Yuandl.Web
npm run type-check
node tools/check-host-message-keys.cjs
node tools/check-i18n-refs.cjs
node tools/check-i18n-special-chars.cjs
node tools/check-menu-consistency.cjs
node tools/check-hardcoded-colors.mjs
node tools/check-catalog-integrity.mjs
npx vite build
```

---

## 附录 C：本清单涉及的关键文件索引

| 项  | 关键文件                                                                                                                                           |
| --- | -------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1   | `src/views/JsonToCodeView.vue`、`src/components/entity/SqlToEntityPanel.vue`                                                                       |
| 2   | `src/App.vue`、`src/styles/_base.scss`                                                                                                             |
| 3   | 新增 `src/components/PageSkeleton.vue`、`src/router/index.ts`、`src/App.vue`                                                                       |
| 4   | `src/views/SoftManageView.vue`、`Yuandl.DevTools/Bridge/NativeBridge.PortManager.cs`                                                               |
| 5   | `src/components/RowActionMenu.vue`、8 个列表页                                                                                                     |
| 6   | `src/views/DirectoryDiffView.vue`                                                                                                                  |
| 7   | `src/views/MusicView.vue`                                                                                                                          |
| 8   | 全仓 `.cs` / `.ts` 注释                                                                                                                            |
| 9   | `src/views/RegexVizView.vue`、`src/utils/railroad.ts`                                                                                              |
| 10  | `src/views/PomodoroView.vue`、`src/locales/pages/pomodoro.ts`                                                                                      |
| 11  | `src/views/WinServicesView.vue`、`Yuandl.DevTools/Bridge/NativeBridge.Services.cs`                                                                 |
| 12  | `Services/Cleanup/*`、`Services/DatabaseSync/*`、`Bridge/NativeBridge.DatabaseSync.cs`                                                             |
| 13  | `Models/HotkeyCode.cs`、`Interop/GlobalKeyboardHook.cs`、`Interop/GlobalMouseHook.cs`、`Bridge/NativeBridge.Home.cs`、`src/views/MouseKeyView.vue` |
| 14  | `src/views/CalendarView.vue`                                                                                                                       |
| 15  | `src/styles/code-editor.scss`、10 个含 CodeEditor 的页面                                                                                           |
| 16  | `src/views/CryptoToolboxView.vue`                                                                                                                  |
| 17  | `Yuandl.DevTools.csproj`、新增 `nlog.config`、`Web/StartupDiagnostics.cs`、`Services/DatabaseSync/DbSyncLog.cs`、`App.xaml.cs`                     |
| 18  | `src/router/index.ts`、`src/navigation/menu.ts`、`src/views/`、`src/locales/pages/`、`Yuandl.DevTools/Bridge/`、`tools/check-*.cjs`                |

