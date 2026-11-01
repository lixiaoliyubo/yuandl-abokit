# UI/UX 优化与重构实施清单（21 项）

> 本文档面向**执行型 AI**：每一项都给出「现状定位 → 改法 → 验收」，按顺序照做即可，不需要再做方案设计。  
> 文中路径均相对仓库根目录 `e:\Yuandl.ToolsApp.Vue`。

## 目录

- [0. 通用执行约定（每一条都必须遵守）](#0-通用执行约定每一条都必须遵守)
- ~~[1. 实体类生成（SQL → 实体）高度没有自适应铺满](#1-实体类生成sql--实体高度没有自适应铺满)~~ ✅
- ~~[2. 页面切换时闪一下](#2-页面切换时闪一下)~~ ✅
- ~~[3. 页面打开时增加 Skeleton 骨架屏与加载动画](#3-页面打开时增加-skeleton-骨架屏与加载动画)~~ ✅
- ~~[4. 软件管理「打开位置」错误地打开了文件](#4-软件管理打开位置错误地打开了文件)~~ ✅
- ~~[5. 操作列按钮超过 1 个改下拉菜单，且必须带图标](#5-操作列按钮超过-1-个改下拉菜单且必须带图标)~~ ✅
- ~~[6. 目录对比页「目录」「文件」按钮重叠](#6-目录对比页目录文件按钮重叠)~~ ✅
- ~~[7. 音乐播放器左侧菜单宽度太窄（+50px）](#7-音乐播放器左侧菜单宽度太窄50px)~~ ✅
- ~~[8. `<summary>` 之前必须换行（含参数说明）](#8-summary-之前必须换行含参数说明)~~ ✅
- ~~[9. 正则表达式很长时，可视化图与文字变得很小](#9-正则表达式很长时可视化图与文字变得很小)~~ ✅
- ~~[10. 番茄钟倒计时结束可设置闹铃与闹铃时间](#10-番茄钟倒计时结束可设置闹铃与闹铃时间)~~ ✅
- ~~[11. 服务与计划任务页增加「添加 / 修改自启动服务」](#11-服务与计划任务页增加添加--修改自启动服务)~~ ✅
- ~~[12. 数据库同步 / 垃圾清理：已确认的问题与修复](#12-数据库同步--垃圾清理已确认的问题与修复)~~ ✅
- ~~[13. 快捷键必须以 Win / Ctrl / Alt / Shift 开头，且不占用系统快捷键、全局钩子不拦截](#13-快捷键必须以-win--ctrl--alt--shift-开头且不占用系统快捷键全局钩子不拦截)~~ ✅
- ~~[14. 日历信息页右侧详情 item 高度缩短](#14-日历信息页右侧详情-item-高度缩短)~~ ✅
- ~~[15. `cm-editor` 高度不要产生页面级滚动](#15-cm-editor-高度不要产生页面级滚动)~~ ✅
- ~~[16. 加密工具箱页 `el-tabs` 增加内边距](#16-加密工具箱页-el-tabs-增加内边距)~~ ✅
- ~~[17. 日志全部统一使用 NLog](#17-日志全部统一使用-nlog)~~ ✅
- ~~[18. 菜单重新分类，并让宿主 Bridge / 前端 locales / views 按分类存放](#18-菜单重新分类并让宿主-bridge--前端-locales--views-按分类存放)~~ ✅
- ~~[19. 将 Yuandl.DevTools 的 Interop、Services 迁移到 Yuandl.Extensions](#19-将-yuandldevtools-的-interopservices-迁移到-yuandlextensions)~~ ✅
- ~~[20. 高度自适应补漏：JSON 差异对比、加密工具箱及其它页面](#20-高度自适应补漏json-差异对比加密工具箱及其它页面)~~ ✅
- ~~[21. 设置页新增「scrcpy 路径」，用于 ADB 投屏](#21-设置页新增scrcpy-路径用于-adb-投屏)~~ ✅
- [附录 A：建议执行顺序](#附录-a建议执行顺序)
- [附录 B：统一验证命令](#附录-b统一验证命令)
- [附录 C：本清单涉及的关键文件索引](#附录-c本清单涉及的关键文件索引)

---

## 0. 通用执行约定（每一条都必须遵守）

1. **技术栈**：Vue 3 + TypeScript + SCSS + Element Plus；宿主 C# / .NET（WPF + WebView2）。
2. **文案规则**：宿主永远不产生界面文案，只回 `code + messageKey + messageParams`；界面文案 100% 在前端 `src/locales/pages/*.ts`（zh/en 同文件同构）。
3. **样式规则**：禁止裸色值，必须用主题变量（`--el-*` / `--ydl-*`），否则 `tools/check-hardcoded-colors.mjs` 会失败。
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

1. **新增词条必须 zh + en 成对**，键名按页面命名空间就近放置；新增协议字段必须可选，保持向后兼容。
2. **不允许顺手大改**：每一项只改与该项相关的文件，避免把重构混进修 bug。  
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

## <span style="color:#9ca3af">✅ ~~1. 实体类生成（SQL → 实体）高度没有自适应铺满~~</span>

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

1. 确认 `.json-to-code` 的父级（`App.vue` 的 `.shell__main`）高度是确定的；`.shell__main` 已由 `el-main` 撑满，无需改。
2. JSON 页签的根节点（`.json-tab`）已有 `height:100%`，保持；SQL 页签的 `SqlToEntityPanel` 根节点同样保持。

### 验收

- 1280×800 与 1920×1080 下：SQL 页签左右两个编辑器底边贴住内容区底部，页面本身**没有纵向滚动条**。
- 拖动窗口高度时，编辑器高度同步伸缩，只有编辑器内部滚动。
- 切到 JSON 页签再切回 SQL，高度不塌陷。

---

## <span style="color:#9ca3af">✅ ~~2. 页面切换时闪一下~~</span>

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

## <span style="color:#9ca3af">✅ ~~3. 页面打开时增加 Skeleton 骨架屏与加载动画~~</span>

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

## <span style="color:#9ca3af">✅ ~~4. 软件管理「打开位置」错误地打开了文件~~</span>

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

## <span style="color:#9ca3af">✅ ~~5. 操作列按钮超过 1 个改下拉菜单，且必须带图标~~</span>

### 现状

- 已有通用组件 `src/components/RowActionMenu.vue`，`RowActionItem` 已支持 `icon?: Component`。
- 已接入该组件的页面只有 6 个：`PortProxyView`、`MusicView`、`WinStartupView`、`RemoteDesktopView`、`RegistryScanView`、`PortManagerView`。
- 仍用多个 `el-button link` 的操作列（需改）：`WinServicesView`、`ProcessView`、`SshView`、`AdbView`、`FileSearchView`、`BookmarkView`、`ImageConvertView`、`SoftManageView`。

### 统一规范

| 动作数量 | 形态                               |
| ---- | -------------------------------- |
| 0    | 不渲染操作列                           |
| 1    | `el-button link` + `:icon`       |
| ≥2   | `RowActionMenu`，每项**必须**有 `icon` |

- 列宽统一 `width="110"`、`align="center"`、`fixed="right"`。
- 危险动作（删除/卸载/强制结束）放最后，并加分隔线。
- 图标统一从 `@element-plus/icons-vue` 取，语义对照：

| 动作      | 图标                           |
| ------- | ---------------------------- |
| 启动 / 运行 | `VideoPlay`                  |
| 停止 / 结束 | `VideoPause` / `CircleClose` |
| 重启      | `RefreshRight`               |
| 启用      | `SwitchButton`               |
| 禁用      | `TurnOff`                    |
| 删除 / 卸载 | `Delete`                     |
| 打开 / 定位 | `FolderOpened`               |
| 复制      | `CopyDocument`               |
| 编辑 / 修改 | `Edit`                       |
| 下载      | `Download`                   |
| 详情 / 查看 | `View`                       |

### 各页映射（照抄）

**WinServicesView（服务表）**

| command     | label key                              | icon           |
| ----------- | -------------------------------------- | -------------- |
| `start`     | `pages.winServices.actionStart`        | `VideoPlay`    |
| `stop`      | `pages.winServices.actionStop`         | `VideoPause`   |
| `restart`   | `pages.winServices.actionRestart`      | `RefreshRight` |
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

## <span style="color:#9ca3af">✅ ~~6. 目录对比页「目录」「文件」按钮重叠~~</span>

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

## <span style="color:#9ca3af">✅ ~~7. 音乐播放器左侧菜单宽度太窄（+50px）~~</span>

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

## <span style="color:#9ca3af">✅ ~~8. `<summary>` 之前必须换行（含参数说明）~~</span>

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

1. 逐个改为多行格式；纯注释改动，不影响编译。
2. 新增方法一律按新格式写。

### 验收

- 上述扫描命令结果为空（或只剩合法的一行开标签，如 `/// <summary>` 后直接换行）。
- `dotnet build` 通过。

---

## <span style="color:#9ca3af">✅ ~~9. 正则表达式很长时，可视化图与文字变得很小~~</span>

### 现状定位

- `Yuandl.Web/src/views/RegexVizView.vue`：

```ts
const result = renderRailroad(pattern.value, 980, railroadLabels.value);
```

```html
![svg](data:image/svg+xml;base64,PHN2ZwogIDp3aWR0aD0ibGF5b3V0LndpZHRoIgogIDpoZWlnaHQ9ImxheW91dC5oZWlnaHQiCiAgOnZpZXdCb3g9ImAwIDAgJHtsYXlvdXQud2lkdGh9ICR7bGF5b3V0LmhlaWdodH1gIgo+PC9zdmc+)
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
![svg](data:image/svg+xml;base64,PHN2ZwogIDp3aWR0aD0ibGF5b3V0LndpZHRoICogem9vbSIKICA6aGVpZ2h0PSJsYXlvdXQuaGVpZ2h0ICogem9vbSIKICA6dmlld0JveD0iYDAgMCAke2xheW91dC53aWR0aH0gJHtsYXlvdXQuaGVpZ2h0fWAiCj48L3N2Zz4=)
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

## <span style="color:#9ca3af">✅ ~~10. 番茄钟倒计时结束可设置闹铃与闹铃时间~~</span>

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

## <span style="color:#9ca3af">✅ ~~11. 服务与计划任务页增加「添加 / 修改自启动服务」~~</span>

> **实施说明（2026-10-27 已完成）**：本项实际实现**没有使用 `sc.exe`**，改为 `advapi32` P/Invoke 直调服务控制管理器  
> （`Yuandl.DevTools/Interop/ServiceInterop.cs`）。原因有三：  
> ① `sc.exe` 输出**本地化**（中文 Windows 上是中文），解析它等于把中文塞回宿主，与全站 i18n 治理方向相反；  
> P/Invoke 直接给出 `GetLastWin32Error()` 的**数字错误码**，由前端词条渲染。  
> ② `sc create` 的 `binPath=` 含空格时需 `binPath= "\"C:\a b\x.exe\""`（外层引号 + 转义内层引号），  
> 经过 `ProcessStartInfo.Arguments` 再被 cmd 规则解析一遍，极易少/多一层引号 → 服务建出来是坏的。  
> ③ 多一次进程 spawn，且 `sc.exe` 在沙箱环境被程序黑名单拦截。
>
> 此外 `ServiceController.StartType` **分不出「延迟自动」**（只给 Automatic/Manual/Disabled），  
> 因此启动模式改为读注册表 `HKLM\SYSTEM\CurrentControlSet\Services\<name>` 的  
> `Start`(DWORD) + `DelayedAutostart`(DWORD) 自行判定。

### 现状定位

- 前端 `Yuandl.Web/src/views/WinServicesView.vue`：两张表（服务 / 计划任务），操作列是 `start/stop/restart` 与任务控制。
- 宿主 `Yuandl.DevTools/Bridge/NativeBridge.Services.cs`：只有
  - `ServiceList()`
  - `ServiceAction(name, action)`（start/stop/restart）
  - `TaskList()` / `TaskAction()`
- **没有**创建服务、修改启动类型、删除服务的能力。

### 修改步骤

**11.1 宿主新增 API（`NativeBridge.Services.cs` + 新增 `Interop/ServiceInterop.cs`）**

> ⚠️ **实施偏离（已落地）**：下文的 `sc.exe` 调用**全部替换为 `advapi32` P/Invoke**  
> （`OpenSCManagerW` / `OpenServiceW` / `CreateServiceW` / `ChangeServiceConfigW` /  
> `ChangeServiceConfig2W` / `DeleteService` / `CloseServiceHandle`）。  
> 错误处理改为映射 `GetLastWin32Error()` 数字码 → 稳定错误码：  
> `5`→`AccessDenied`、`1060`→`NotFound`、`1073`→`ServiceExists`、  
> `1072`→`ServiceMarkedForDelete`、`1052`→`ServiceAlreadyRunning`。  
> P/Invoke 集中在 `Interop/ServiceInterop.cs`（与 `NativeMethods.cs` / `PortInterop.cs` 同约定）。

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
- 校验 mode 枚举，映射到 `ChangeServiceConfig` 的启动类型常量：
  - `auto` → `SERVICE_AUTO_START`
  - `delayed-auto` → `SERVICE_AUTO_START` + `ChangeServiceConfig2(SERVICE_CONFIG_DELAYED_AUTO_START_INFO)` 置延迟标志
  - `manual` → `SERVICE_DEMAND_START`（并清掉延迟标志）
  - `disabled` → `SERVICE_DISABLED`（并清掉延迟标志）
- 先做管理员检测（`ElevationHelper.IsElevated()`），非管理员直接返回  
  `FailJson("ElevationRequired", string.Empty, "pages.winServices.errors.elevationRequired")`。
- 调 `ChangeServiceConfigW` + `ChangeServiceConfig2W`；`GetLastWin32Error()` 非 0 → 映射稳定错误码。
- 成功后回 `{ ok = true, startType = mode }`。

> 🔴 **「延迟自动」是两个独立配置项**：`ChangeServiceConfig` 改启动类型、`ChangeServiceConfig2` 单独设延迟标志，  
> 切回手动/禁用时必须**清掉**延迟标志，否则会出现「手动但仍延迟」的错配。  
> `ChangeServiceConfig2` 的 InfoLevel：`SERVICE_CONFIG_DESCRIPTION(1)` /  
> `SERVICE_CONFIG_DELAYED_AUTO_START_INFO(3)`。
>
> 🔴🔴 **`ChangeServiceConfig2` 没有「显示名」这个 InfoLevel**（实测踩坑，2026-10-28）：  
> `2` 号是 `SERVICE_CONFIG_FAILURE_ACTIONS`，它按 `SERVICE_FAILURE_ACTIONSW` 解析 `lpInfo`。  
> 曾把它当显示名用（传一个只有单个字符串指针的结构）→ 原生层按大结构体读栈上垃圾 →  
> **访问违例，进程当场崩溃、无托管异常、无日志**（「一改服务就闪退」的真凶）。  
> 改显示名只能走 **`ChangeServiceConfigW` 的最后一个参数 `lpDisplayName`**；  
> 该函数共 **11 个参数**，托管声明漏一个同样会崩（x64 下原生从栈上读垃圾当指针）。

1. `ServiceCreate`：创建服务。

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

- `name` 必填、正则校验；已存在 → `ServiceExists`（`GetLastWin32Error()` = 1073）。
- `binPath` 必须是已存在的 `.exe` 绝对路径。  
  🔴 **含空格时 `ImagePath` 必须整体加引号**，否则 SCM 从空格处截断，服务能建出来但一启动就失败。
- `displayName` 为空时用 `name`。
- `startMode` 同 11.1 映射（`CreateServiceW` 的 `dwStartType` + `ChangeServiceConfig2` 设延迟标志）。
- 调 `CreateServiceW`（注意签名**含 `dwDesiredAccess` 参数**，易漏）；描述用  
  `ChangeServiceConfig2(SERVICE_CONFIG_DESCRIPTION)` 单独设置。
- 全程要求管理员；失败按 Win32 错误码映射稳定错误码。

1. `ServiceDelete`：删除服务。

```csharp
/// <summary>
/// 删除一个 Windows 服务。
/// </summary>
/// <param name="name">
/// 服务名。
/// </param>
public Task<string> ServiceDelete(string name)
```

- 管理员检测 → `OpenService(SERVICE_DELETE)` + `DeleteService`。
- 前端必须二次确认（输入服务名）后才调用。

**11.2 前端 UI**（✅ 已实现于 `src/views/WinServicesView.vue`）

- 工具栏：新增「新建服务」`el-button`（icon `Plus`），仅在 `tab === 'services'` 时显示。
- 服务表操作列扩到 6 项：`start` / `stop` / `restart` / `startMode` / `edit` / `delete`  
  （`delete` 为 danger + divided）；用 `RowActionMenu`（见第 5 条）。
- 三个弹窗：
  - **新建服务**（520px）：服务名 / 显示名 / 可执行文件（带「浏览」按钮）/ 启动类型 / 描述。
  - **修改启动类型**（420px）：四档单选（竖排 `.mode-group`，避免四档横排撑宽弹窗）。
  - **修改服务**（480px）：显示名 / 描述 / 启动类型。
- 启动类型列改用 `startModeLabel(row)` 渲染 —— 🔴 走 `computed` 而非模块级常量，  
  否则运行时切语言后表格停在旧语言（i18n 快照陷阱）。
- 删除用 `ElMessageBox.prompt` + `inputValidator` 校验输入的服务名**完全匹配**。
- 所有错误提示走 `formatHostError(e)`。
- 计划任务本期**不做**新建，只在文档标注「后续」。

**11.3 词条（zh/en）**（✅ 已实现于 `src/locales/pages/winServices.ts`，实际键名如下）

```
pages.winServices.actionCreateService / actionSetStartMode / actionEdit / actionDeleteService
pages.winServices.dialogCreateTitle / dialogSetStartModeTitle / dialogEditTitle
pages.winServices.labelServiceName / labelDisplayName / labelBinPath / labelDescription / labelStartMode
pages.winServices.startModeAuto / startModeDelayedAuto / startModeManual / startModeDisabled / startModeUnknown
pages.winServices.btnBrowse / btnConfirm / btnCancel
pages.winServices.hintBinPath / hintServiceName / hintDelayedAuto
pages.winServices.validateServiceNameRequired / validateServiceNamePattern
pages.winServices.validateBinPathRequired / validateBinPathNotExe
pages.winServices.createOk / setStartModeOk / deleteOk
pages.winServices.confirmDeleteService / confirmDeleteServiceInput
pages.winServices.filter.exeDesc / filter.exePattern
pages.winServices.errors.*: invalidServiceName / invalidStartMode / invalidOptions /
  binPathRequired / binPathNotFound / elevationRequired / accessDenied / serviceNotFound /
  serviceExists / serviceMarkedForDelete / serviceAlreadyRunning
```

|   |   |   |
| - | - | - |

> 🔴 `filter.exeDesc` / `filter.exePattern` **不含 `|`** —— 原生文件对话框 filter 用 `|` 分隔  
> |  |  |  |  |  |  
> | --- | --- | --- | --- | --- |  
> 「描述|通配符」，而 `|` 是 vue-i18n 复数分隔符 → 词条拆成不含 `|` 的短句，页面用 `.join('|')` 拼回。

### 验收

- 非管理员：点「新建服务」→ 明确提示需要管理员权限，不弹系统错误。
- 管理员：新建一个指向 `notepad.exe` 的服务 → 出现在列表，`services.msc` 可见；改启动类型 → 刷新后生效；删除 → 列表消失。
- 输入非法服务名 / 不存在的 exe → 表单内校验拦截，不发请求。
- 所有错误提示走 `formatHostError`。

---

## <span style="color:#9ca3af">✅ ~~12. 数据库同步 / 垃圾清理：已确认的问题与修复~~</span>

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

1. 明细循环内逐项 `try/catch`，成功 `Deleted++`、`FreedBytes += size`；失败 `Failed++`、记录路径与异常原文。
2. 上层只移除**成功删除**的明细：

```csharp
HashSet<string> removed = result.Failures.Select(f => f.FullPath).ToHashSet();
command.Details = command.Details
    .Where(d => !d.IsSelected || removed.Contains(d.FullPath))
    .ToList();
```

1. `CleanupProgress` 增加 `DeletedCount` / `FailedCount` / `FreedBytes`；`Status` 增加 `PartiallyCompleted`。
2. 前端 `JunkCleanerView.vue` 的进度行渲染新字段；失败项在结果表标红并显示 `{detail}`。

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

1. 备份目录固定为 `%TEMP%\Yuandl\junkcleaner\`，文件名带时间戳；结果里回传 `backupPath`。
2. 前端结果面板增加「打开备份目录」按钮（`native.revealInExplorer`）。
3. 删除前再次确认项仍存在（扫描与清理之间存在时间差）。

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

## <span style="color:#9ca3af">✅ ~~13. 快捷键必须以 Win / Ctrl / Alt / Shift 开头，且不占用系统快捷键、全局钩子不拦截~~</span>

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

| 组合                  | 期望               |
| ------------------- | ---------------- |
| `A`                 | 无效（无修饰键）         |
| `Shift+A`           | 有效（不占用系统键）       |
| `Ctrl+Shift+K`      | 有效               |
| `Win+E`             | 无效（系统保留）         |
| `Win+Shift+S`       | 无效（截图）           |
| `Alt+Tab`           | 无效（系统保留）         |
| `Ctrl+Alt+Del`      | 无效               |
| `Tab` / `Shift+Tab` | 无效（辅助功能）         |
| 空组合                 | `IsEmpty` 为 true |

### 验收

- 只按 `A`：保存按钮禁用，提示「无效快捷键」。
- 按 `Win+E`：提示「被系统占用」（`pages.common.shortcutReserved.reasons.winShell`）。
- 按 `Ctrl+Shift+K`：可保存，注册成功后实际生效。
- 录制期间按 `Win` 键：系统开始菜单正常弹出；录制结束 Win 键行为不变。
- 重启后快捷键仍生效（持久化正常）。

---

## <span style="color:#9ca3af">✅ ~~14. 日历信息页右侧详情 item 高度缩短~~</span>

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

## <span style="color:#9ca3af">✅ ~~15. `cm-editor` 高度不要产生页面级滚动~~</span>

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

## <span style="color:#9ca3af">✅ ~~16. 加密工具箱页 `el-tabs` 增加内边距~~</span>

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

## <span style="color:#9ca3af">✅ ~~17. 日志全部统一使用 NLog~~</span>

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

1. `App.xaml.cs` 加载配置后设置变量：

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

## <span style="color:#9ca3af">✅ ~~18. 菜单重新分类，并让宿主 Bridge / 前端 locales / views 按分类存放~~</span>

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

> ✅ **宿主 Bridge 已按同一套分类归档**：`Yuandl.DevTools/Bridge` 的 52 个 partial 移入
> `common/`、`encoding/`、`string/`、`files/`、`network/`、`database/`、`media/`、`system/`、`utility/` 子目录；
> **namespace 保持 `Yuandl.DevTools.Bridge` 不变**，零 `using` 变更。没有对应 partial 的分类
> （dataformat / converters / time）不建空目录。门禁 `check-taxonomy.cjs` 已覆盖 Bridge 目录。

### 18.2 分类映射表（先评审再动手）

新建 `docs/MENU_TAXONOMY.md`，逐行列出：

| route              | 页面组件       | 分类 | 新路径                         | 词条文件                   | Bridge partial                  |
| ------------------ | ---------- | -- | --------------------------- | ---------------------- | ------------------------------- |
| `/`                | HomeView   | A  | `A-common/HomeView.vue`     | `A-common/home.ts`     | `A-Common/NativeBridge.Home.cs` |
| `/encoding/base64` | Base64View | B  | `B-encoding/Base64View.vue` | `B-encoding/base64.ts` | —                               |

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

| 风险                              | 规避                                                |
| ------------------------------- | ------------------------------------------------- |
| `import.meta.glob` 路径深度变化导致词条全丢 | 先改 glob 并跑 `check-i18n-refs.cjs`，确认 0 missing 再继续 |
| 路由路径变化导致收藏/历史失效                 | **不改 route path**，只改文件位置                          |
| 宿主 namespace 大面积改动              | 只移动文件，不改 namespace                                |
| 门禁脚本硬编码目录                       | 先改脚本为递归，再迁移                                       |
| IDE 缓存导致 import 报红              | 迁移后重启 IDE / 重新 `npm i` 无必要，执行 `type-check` 为准     |

---

## <span style="color:#9ca3af">✅ ~~19. 将 Yuandl.DevTools 的 Interop、Services 迁移到 Yuandl.Extensions~~</span>

### 目标

`Yuandl.DevTools` 只保留「WPF 窗口 / 桥接适配 / 应用启动」；  
可复用的平台能力（P/Invoke、文件、网络、清理、串口等）沉淀到 `Yuandl.Extensions`，  
让其它宿主或测试工程可以直接复用。

### 19.1 三条硬约束（先读，否则一定编译失败）

1. **依赖方向单向**：`Yuandl.DevTools` → `Yuandl.Extensions`。  
   `Yuandl.Extensions` **绝不能**引用 `Yuandl.DevTools`，否则循环依赖。
2. **目标框架**：两者都是 `net8.0-windows`。  
   ⚠️ 本节最初要求 `Yuandl.Extensions` 保持无 WPF；**19.11 收尾时按项目定案改为
   「Interop / Services 全部迁走」**，类库因此启用 `UseWPF`（见 19.11）。
   取舍：宿主彻底变薄、可复用面完整；代价是类库不再是「跨平台纯逻辑库」。
3. **桥接类型不下沉就不许迁**：`BridgeResult` / `BridgeJson` / `HostMessageException` /  
   `HostMessageNames` / `IBridgeEventPublisher` 现在都在 `Yuandl.Common.Bridge`（19.2 已完成）。

### 19.2 前置：下沉共享契约（必须先完成）

在 `Yuandl.Common` 新增 `Bridge/` 目录：

```
Yuandl.Common/
└─ Bridge/
   ├─ BridgeResult.cs          // 纯 JSON 信封，零依赖
   ├─ BridgeJson.cs            // 序列化选项
   ├─ HostMessageException.cs  // code + messageKey + params
   └─ IAppLog.cs               // 日志抽象（Info/Warn/Error/Exception）
```

迁移动作：

1. 把 `BridgeResult` / `BridgeJson` / `HostMessageException` 从 `Yuandl.DevTools.Bridge`  
   **整体移动**到 `Yuandl.Common.Bridge`（只改 namespace，不改实现）。
2. `StartupDiagnostics` **不要移动**：在 Common 定义 `IAppLog`，让 DevTools 的  
   `StartupDiagnostics` 实现它（NLog 版见第 17 条）。
3. 全局替换（仅限准备迁移的服务文件）：
   - `using Yuandl.DevTools.Bridge;` → `using Yuandl.Common.Bridge;`
   - `StartupDiagnostics.Write(...)` → `IAppLog.Info(...)` 或注入的 `_log.Info(...)`
4. 先跑 `dotnet build` 确认下沉本身无回归，再开始移文件。

> 为什么必须先做：`Services/Http`、`FrontEnvDev`、`FFConverter`、`Config`、`DataBrowse`、  
> `Interop/ColorPickerSession` 都在用 `HostMessageException` / `BridgeResult`。


### 19.3 迁移分级（按当前代码依赖扫描结果）

迁移前先跑一遍扫描，作为基线：

```powershell
# 仓库根目录执行
Select-String -Path (Get-ChildItem -Recurse -Include *.cs -Path Yuandl.DevTools/Interop,Yuandl.DevTools/Services).FullName `
  -Pattern 'using System\.Windows|using Yuandl\.DevTools\.(Bridge|Views|Web)|BridgeResult|AppDatabase|SqlSugar'
```

| 目录                                                                                                                                                                                                                                  | 文件数 | 依赖                                   | 处理                        |
| ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --- | ------------------------------------ | ------------------------- |
| `Services/Adb`                                                                                                                                                                                                                      | 2   | 纯逻辑                                  | 批 1 直接迁                   |
| `Services/Chat`                                                                                                                                                                                                                     | 4   | 纯逻辑                                  | 批 1                       |
| `Services/Cleanup`                                                                                                                                                                                                                  | 4   | 纯逻辑                                  | 批 1                       |
| `Services/FileSystem`                                                                                                                                                                                                               | 6   | 纯逻辑                                  | 批 1                       |
| `Services/Icons`                                                                                                                                                                                                                    | 1   | 纯逻辑                                  | 批 1                       |
| `Services/Optimize`                                                                                                                                                                                                                 | 2   | 纯逻辑                                  | 批 1                       |
| `Services/Registry`                                                                                                                                                                                                                 | 1   | 纯逻辑                                  | 批 1                       |
| `Services/Remote`                                                                                                                                                                                                                   | 1   | 纯逻辑（需 SSH.NET 包）                     | 批 1                       |
| `Services/Serial`                                                                                                                                                                                                                   | 2   | 纯逻辑（需 System.IO.Ports 包）             | 批 1                       |
| `Services/Shell`                                                                                                                                                                                                                    | 1   | 纯逻辑（POCO）                            | 批 1                       |
| `Services/Speech`                                                                                                                                                                                                                   | 1   | 纯逻辑                                  | 批 1                       |
| `Interop/ElevationHelper.cs`                                                                                                                                                                                                        | 1   | 纯逻辑                                  | 批 1                       |
| `Interop/NativeMethods.cs`                                                                                                                                                                                                          | 1   | 纯逻辑                                  | 批 1                       |
| `Interop/PortInterop.cs`                                                                                                                                                                                                            | 1   | 纯逻辑                                  | 批 1                       |
| `Services/Camera`                                                                                                                                                                                                                   | 3   | `CameraSession` 用 StartupDiagnostics | 批 2（下沉日志后）                |
| `Interop/ClipboardInterop.cs`                                                                                                                                                                                                       | 1   | StartupDiagnostics                   | 批 2                       |
| `Interop/GlobalKeyboardHook.cs`                                                                                                                                                                                                     | 1   | StartupDiagnostics                   | 批 2                       |
| `Interop/GlobalMouseHook.cs`                                                                                                                                                                                                        | 1   | StartupDiagnostics                   | 批 2                       |
| `Interop/InputSynthesizer.cs`                                                                                                                                                                                                       | 1   | StartupDiagnostics                   | 批 2                       |
| `Interop/SystemCursors.cs`                                                                                                                                                                                                          | 1   | StartupDiagnostics                   | 批 2                       |
| `Interop/PickerPerf.cs`                                                                                                                                                                                                             | 1   | StartupDiagnostics                   | 批 2                       |
| `Services/Config`                                                                                                                                                                                                                   | 2   | `AppSettingsStore` 依赖 Data           | 批 3（先迁 `AppSettingsFile`） |
| `Services/DataBrowse`                                                                                                                                                                                                               | 1   | Bridge + AppDatabase                 | 批 3                       |
| `Services/FFConverter`                                                                                                                                                                                                              | 2   | HostMessageException                 | 批 3                       |
| `Services/FrontEnvDev`                                                                                                                                                                                                              | 1   | HostMessageException                 | 批 3                       |
| `Services/Http`                                                                                                                                                                                                                     | 3   | HostMessageException                 | 批 3                       |
| `Services/Network`                                                                                                                                                                                                                  | 10  | 仅 `PortProxyStore` 依赖 AppDatabase    | 批 3（其余 9 个先迁）             |
| `Services/Barcode`                                                                                                                                                                                                                  | 3   | 1 个含 WPF                             | 批 3（不含 WPF 的 2 个先迁）       |
| `Services/Gif`                                                                                                                                                                                                                      | 16  | 2 个含 WPF                             | 批 3（不含 WPF 的 14 个编码器先迁）   |
| `Services/Data`                                                                                                                                                                                                                     | 3   | SqlSugar + Bridge                    | 可选批 4（见 19.6）             |
| `Services/DatabaseSync`                                                                                                                                                                                                             | 18  | SqlSugar                             | 可选批 4                     |
| `Services/Home`                                                                                                                                                                                                                     | 6   | WPF + Data                           | **留在 DevTools**           |
| `Services/MouseKey`                                                                                                                                                                                                                 | 3   | WPF + Data                           | **留在 DevTools**           |
| `Services/Music`                                                                                                                                                                                                                    | 6   | WPF + Views + Data                   | **留在 DevTools**           |
| `Services/Recorder`                                                                                                                                                                                                                 | 4   | WPF + Views                          | **留在 DevTools**           |
| `Services/ScreenCut`                                                                                                                                                                                                                | 3   | WPF + Views                          | **留在 DevTools**           |
| `Interop/ColorPickerSession`、`DesktopSampler`、`GdiCaptureInterop`、`GifRecorderSession`、`GlobalHotkeyService`、`MessageWindow`、`MonitorLayout`、`OverlayCaptureExclusion`、`TopLevelWindows`、`TrayIcon`、`WindowEffects`、`WindowHitTest` | 12  | WPF / Views                          | **留在 DevTools**           |

> 判断标准只有一条：**文件里出现 `System.Windows` / `Window` / `xaml.cs` / `Dispatcher` 就不迁**。  
> 其余按上表分批。

### 19.4 目标目录与命名空间

```
Yuandl.Extensions/
├─ AdbTool/                 （已有）
├─ Speech/                  （已有）
├─ Helpers/                 （已有）
├─ Interop/                 ← 批 1 / 批 2 迁入
│  ├─ ElevationHelper.cs
│  ├─ NativeMethods.cs
│  ├─ PortInterop.cs
│  ├─ ClipboardInterop.cs
│  ├─ GlobalKeyboardHook.cs
│  ├─ GlobalMouseHook.cs
│  ├─ InputSynthesizer.cs
│  ├─ SystemCursors.cs
│  └─ PickerPerf.cs
└─ Services/                ← 批 1 / 批 2 / 批 3 迁入
   ├─ Adb/
   ├─ Chat/
   ├─ Cleanup/
   ├─ FileSystem/
   ├─ Icons/
   ├─ Optimize/
   ├─ Registry/
   ├─ Remote/
   ├─ Serial/
   ├─ Shell/
   ├─ Speech/
   ├─ Camera/
   ├─ Config/
   ├─ DataBrowse/
   ├─ FFConverter/
   ├─ FrontEnvDev/
   ├─ Http/
   ├─ Network/
   ├─ Barcode/
   └─ Gif/
```

命名空间规则（与目录一致，便于查找）：

- `Yuandl.DevTools.Interop` → `Yuandl.Extensions.Interop`
- `Yuandl.DevTools.Services.Network` → `Yuandl.Extensions.Services.Network`
- 以此类推。

**DevTools 侧只改引用方**：`using Yuandl.DevTools.Services.Network;` → `using Yuandl.Extensions.Services.Network;`  
（迁移后的服务内部若互相引用，也一起改。）

### 19.5 项目文件调整

`Yuandl.Extensions/Yuandl.Extensions.csproj`：

1. **TFM 改为 `net8.0-windows`，但不要加 `UseWPF`**：

```xml
<PropertyGroup>
  
  <TargetFramework>net8.0-windows</TargetFramework>
  <ImplicitUsings>enable</ImplicitUsings>
  <Nullable>enable</Nullable>
</PropertyGroup>
```

1. 按批补包：

```xml

<PackageReference Include="System.IO.Ports" Version="8.0.0" />

<PackageReference Include="SSH.NET" Version="2024.2.0" />



```

1. 若迁移的服务仍是 `internal`，加可见性（推荐，改动最小）：

```xml
<ItemGroup>
  <InternalsVisibleTo Include="Yuandl.DevTools" />
</ItemGroup>
```

（更彻底的做法是改成 `public`，但会扩大类库 API 面，本期不做。）

1. 迁移完成后 `dotnet build`，按编译错误补包/补 using；不要提前一次性加一堆包。

### 19.6 迁移步骤（逐批，每批必须可编译）

**批 1：纯逻辑（28 个文件）**

1. `git mv` 文件到 19.4 的目标目录。
2. 改 namespace（文件内 `namespace` 行）。
3. 改 DevTools 引用方的 `using`（用 IDE 的「查找引用」逐个改，不要全局正则一把梭）。
4. `dotnet build` → 修编译错误（缺包/缺 using）。
5. 启动宿主，回归：ADB / 文件搜索 / 清理 / 优化 / 串口 / SSH / 图标。

**批 2：仅依赖日志（9 个文件：Camera 3 + Interop 6）**

1. 先完成 19.2 的 `IAppLog` 下沉。
2. `git mv` + 改 namespace + 把 `StartupDiagnostics.Write` 改为 `IAppLog`。
3. 回归：快捷键录制（键盘/鼠标钩子）、剪贴板、取色器性能统计、系统光标。

**批 3：仅依赖 BridgeResult / HostMessageException（约 33 个文件）**

1. 确认 19.2 已完成（`using Yuandl.Common.Bridge`）。
2. `git mv`：Config（只迁 `AppSettingsFile`）、DataBrowse、FFConverter、FrontEnvDev、Http、Network（除 `PortProxyStore`）、Barcode（除含 WPF 的 1 个）、Gif（除含 WPF 的 2 个）。
3. 回归：API 客户端、FFmpeg 转换、前端环境安装、端口转发/扫描/Socket、条码、GIF 编码。

**批 4（可选）：Data / DatabaseSync**

- 前置：`Yuandl.Extensions` 增加 `SqlSugarCore` 包；`AppDatabase` 的配置读取依赖 `AppSettingsFile`（已在批 3 迁入）。
- 收益：数据层完全脱离宿主；成本：类库背上 ORM 依赖，且 `AppDatabase` 是应用级单例（语义上更适合宿主）。
- **默认不做**；若要做，单独分支 + 单独评审。

### 19.7 最终形态（19.11 定案）

原计划「WPF 相关的一律留宿主」，19.11 按项目定案改为**全部迁走**：

- `Interop`（13 个）、`Services`（全部）、以及被它们直接依赖的 `Views`（10 个窗口）、
  `Models/HotkeyCode.cs` 已整体迁入 `Yuandl.Extensions`；
- `Yuandl.Extensions` 因此启用 `UseWPF` + `x64`，并补 SqlSugarCore / TagLibSharp /
  System.ServiceProcess / ScreenRecorderLib 等依赖；
- **`Yuandl.DevTools` 现在只剩**：`Bridge/`（宿主对象与消息通道）、`Web/`（WebView2 环境、
  启动诊断）、`App.xaml(.cs)`、`MainWindow.xaml(.cs)`、`WindowManager.cs`、`Resources`、`Assets`。

唯一红线不变：`Yuandl.Extensions` 仍不得反向引用 `Yuandl.DevTools`（门禁拦截）。

### 19.8 新增边界门禁 `tools/check-extension-boundary.cjs`

规则（19.11 调整后）：

1. 扫描 `Yuandl.Extensions/**/*.cs` 与 `**/*.xaml`。
2. 命中即失败：`using Yuandl.DevTools` / XAML 里出现 `Yuandl.DevTools` 命名空间
   （反向依赖 = 循环）。
3. 扫描 `Yuandl.Extensions.csproj`，若 ProjectReference 到 `Yuandl.DevTools` 失败。
4. 挂到 `npm run build` 前置（与第 17、18 条的门禁同处）。

> ⚠️ 原规则中的「不得 `using System.Windows`」「不得有 `xaml.cs`」「不得启用 `UseWPF`」
> 已随 19.11「全部迁走」的定案取消 —— 类库现在合法承接 WPF 窗口代码。

### 19.9 验收

- `dotnet build` 0 错误。
- `Yuandl.Extensions` 中搜不到 `using Yuandl.DevTools`。
- DevTools 下**不再有** `Interop/`、`Services/`、`Views/`、`Models/` 目录。
- 功能回归：ADB、串口、SSH、文件搜索/拆分、垃圾清理、端口转发/扫描/Socket、GIF 编码、
  API 客户端、FFmpeg、条码、取色/快捷键录制、录屏、截图、音乐播放、键鼠录制。
- `check-extension-boundary.cjs` 通过。
- 回滚方案：每一批单独 commit；出问题 `git revert` 该批即可，不牵连其它批。


### 19.10 完成情况

**已完成**

- 19.2 契约下沉：`BridgeResult` / `BridgeJson` / `HostMessageException` → `Yuandl.Common.Bridge`；
  日志门面 `AppLog` → `Yuandl.Common.Logging`（宿主与 Extensions 共用同一套 NLog 配置）。
- 批 1：`Services/Cleanup`、`FileSystem`、`Icons`、`Optimize`、`Registry`、`Remote`、`Serial`、
  `Shell`、`Speech` 共 22 个文件，以及 `Interop/ElevationHelper`、`NativeMethods`、`PortInterop`
  共 3 个文件迁入 `Yuandl.Extensions`；`Extensions` 增加 SSH.NET / System.IO.Ports 依赖与
  `InternalsVisibleTo(Yuandl.DevTools)`。
- 批 2（9 个文件）：`Services/Camera` 3 个 + 6 个依赖 `StartupDiagnostics` 的 Interop
  （`ClipboardInterop`、`GlobalKeyboardHook`、`GlobalMouseHook`、`InputSynthesizer`、`SystemCursors`、
  `PickerPerf`）；`Extensions` 补 OpenCvSharp 三个包。
- 批 3（36 个文件）：`Services/Config`（2）、`FFConverter/FFmpegLocator`（1）、`Http`（2）、
  `Network`（9）、`Barcode`（2）、`Gif`（14）、`Adb`（2）、`Chat`（4）；
  `Extensions` 补 ZXing / System.Text.Encoding.CodePages。
- **19.11 收尾（按项目定案「Interop、Services 全部迁走」）**：
  1. `HostMessageNames` 下沉到 `Yuandl.Common.Bridge`（改为 `public`）；
  2. 新增 `IBridgeEventPublisher`（`Yuandl.Common.Bridge`），`HostEventHub` 实现它 ——
     FFmpeg / 前端环境 / WebSocket / 键鼠 / 取色这些「长任务会话」不再依赖宿主事件通道；
  3. 剩余 **68 个** `Services` + `Interop` + `Models` 文件、**18 个** `Views`（10 个 WPF 窗口的
     xaml + 代码后置）整体迁入 `Yuandl.Extensions`，命名空间统一为 `Yuandl.Extensions.*`；
  4. `Yuandl.Extensions` 启用 `UseWPF` + `x64`，补 SqlSugarCore / TagLibSharp /
     System.ServiceProcess.ServiceController / ScreenRecorderLib；
  5. `Yuandl.DevTools` 现在只剩 `Bridge/`、`Web/`、`App.xaml(.cs)`、`MainWindow.xaml(.cs)`、
     `WindowManager.cs`、`Resources`、`Assets`。
- 19.8 门禁 `tools/check-extension-boundary.cjs` 按新定案更新：只拦「反向引用宿主」
  （C#/XAML/csproj 三处），不再拦截 WPF；`check-host-message-keys.cjs` 扫描范围
  从「只扫宿主」扩到「宿主 + Extensions」。

**未做**

- 无。`Interop`、`Services` 两个目录已从 `Yuandl.DevTools` 中消失（连带 `Views`、`Models`）。

**验收**

- `dotnet build` 0 编译错误（宿主进程运行时会剩 MSB3021/3027 文件占用，属环境问题，关掉 exe 后可复制）。
- `check-extension-boundary.cjs` / `check-host-message-keys.cjs` / `check-taxonomy.cjs` /
  `check-menu-consistency.cjs` / `check-route-titles.cjs` / `check-editor-height.cjs` 全部通过。

> ⚠️ 与 19.1/19.7 旧口径的差异已在上文就地标注：**迁不迁**不再按「是否含 WPF」判断，
> 而是「Interop / Services 全部归 Extensions」，仅保留「不得反向引用宿主」这条红线。

### 19.12 分层重构：`Yuandl.Extensions` 拆成三层（用户评审后追加）

19.11 把 179 个文件堆进一个程序集后，虽然宿主变薄了，但**类库本身成了"上帝库"**：
平台适配、业务服务、数据访问、WPF 窗口混在一层，依赖被一锅端（只想复用编解码也要背 OpenCV + SqlSugar + WPF）。

**最终分层（5 + 1 个项目）**

```
Yuandl.DevTools            可执行壳：Bridge / Web / App / MainWindow / WindowManager
      ↓
Yuandl.Services.Desktop    WPF 桌面服务：录制、截图/钉图、GIF 录制、音乐、键鼠、
      ↓                    导航卡片、取色会话、WPF 主题画笔、TTS 会话、Views/
Yuandl.Services            业务服务（无 WPF）：网络/HTTP/MQTT/SSH/串口、数据库与同步、
      ↓                    文件与清理、优化、注册表、ADB、摄像头、条码、GIF 编码、语音
Yuandl.Platform            操作系统 / WPF 能力：P/Invoke、剪贴板/键鼠钩子、窗口特效、
      ↓                    托盘、光标、全局热键常量、Win32Api
Yuandl.Common / Yuandl.Entity   契约与日志门面 / 数据模型
```

**关键判定规则**

1. 文件里出现 `System.Windows` / `Window` / `Dispatcher` → `Services.Desktop`（窗口类）或 `Platform`（系统能力）
2. 只有 IO / 网络 / 数据库 / 编解码 → `Services`
3. 只有 Win32 调用、无业务语义 → `Platform`

**同步调整**

- 命名空间随层改名：`Yuandl.Extensions.Interop` → `Yuandl.Platform.Interop`；
  `Yuandl.Extensions.Services.X` → `Yuandl.Services.X`（桌面专属为 `Yuandl.Services.Desktop.X`）
- 重复实现去重：`Helpers/ProcessCommandLine` 与 `Services/Network/ProcessCommandLine` 同源，保留后者
- `Yuandl.DevTools.csproj` 删除已无用的包（SSH.NET / NAudio / TagLibSharp / OpenCvSharp / ServiceProcess）
- 单测改为直接引用 `Yuandl.Platform`（不再引用可执行壳）
- 门禁 `check-extension-boundary.cjs` 升级为**分层方向校验**：
  `Platform` 不得引用 `Services*`，`Services` 不得引用 `Desktop`，三者均不得引用 `DevTools`
- `check-host-message-keys.cjs` 扫描范围扩到四个工程

**验收**

- 四个工程 `dotnet build` 全部 0 错误；`dotnet test` 10/10
- 分层门禁 + 宿主词条门禁通过

---

## <span style="color:#9ca3af">✅ ~~20. 高度自适应补漏：JSON 差异对比、加密工具箱及其它页面~~</span>

### 20.1 判定标准（只改「需要铺满」的页面）

| 类型        | 特征                                 | 要求                  |
| --------- | ---------------------------------- | ------------------- |
| A 编辑器类    | 页面内有 `CodeEditor` / 大 `textarea`   | 编辑器吃掉剩余高度，页面本身不滚    |
| B Tab 内容类 | `el-tabs` 的某个 tab 内是编辑器 / 长列表 / 双栏 | tab 内容区撑满，切 tab 不塌陷 |
| C 双栏对比类   | 左右两栏各自滚动                           | 两栏等高，内部滚动           |

**不需要改**：纯表单、卡片墙、日历、番茄钟等本来就该自然滚动的页面。  
不要给它们硬加 `height: 100%`，否则内容少时会出现大片空白。

### 20.2 已确认问题 1：JSON 差异对比（`src/views/JsonDiffView.vue`）

**现状**：

```html
<el-input v-model="oldText" type="textarea" :rows="12" class="mono" ... />
```

```scss
.editors {
  flex-shrink: 0; /* 卡片不参与高度分配 */
}
```

两个输入框固定 12 行 → 窗口变高时下方留白，窗口变矮时页面整体滚动。

**改法（推荐：统一换成 CodeEditor）**：

1. 引入编辑器：

```ts
import CodeEditor from "@/components/CodeEditor.vue";
```

1. 模板替换两处 `el-input`：

```html
<div class="editor-col">
  <div class="editor-header">…</div>
  <CodeEditor
    v-model="oldText"
    class="editor"
    language="json"
    :placeholder="t('pages.jsonDiff.pasteOldPlaceholder')"
  />
</div>
```

1. 样式改为：

```scss
.json-diff {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.editors {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.editor-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.editor-col {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.editor {
  flex: 1;
  min-height: 0;
}

.diff-card {
  flex: 1;
  min-height: 0;
  overflow: auto;
}
```

> 如果不想引入 CodeEditor，最小改法是 `:autosize="{ minRows: 8, maxRows: 24 }"`，  
> 但 textarea 仍然不会精确铺满，属于降级方案。

### 20.3 已确认问题 2：加密工具箱（`src/views/CryptoToolboxView.vue`）

**现状**：

```scss
.crypt-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
  /* 没有 height / min-height */
}

.crypt-page :deep(.el-tabs__content) {
  padding: 12px 4px 0; /* 只有内边距，没有高度 */
}
```

→ tab 内容按自然高度排布，输出 textarea 固定行数，窗口变高时下面大片空白。

**改法**：

```scss
.crypt-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
  height: 100%;
  min-height: 0;
  overflow: hidden;
  background-color: var(--el-fill-color-blank);
  border: 1px solid var(--el-border-color-lighter);
}

.crypt-page :deep(.el-tabs) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.crypt-page :deep(.el-tabs__content) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  padding: 12px 4px 0;
}

.crypt-page :deep(.el-tab-pane) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  padding-bottom: 4px;
}

.grid2 {
  flex: 1;
  min-height: 0;
}

.pane {
  min-height: 0;
}

/* 输出区：把固定 rows 换成撑满 */
.out-block,
.result {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.result :deep(textarea) {
  flex: 1;
  min-height: 0;
  height: 100%;
  resize: none;
}
```

同时把输出 `el-input` 的 `:rows="…"` 去掉（改用上面的 `height: 100%`）。

### 20.4 其它页面排查

**扫描脚本（临时，跑完删除）**：

```js
// 扫描 views：根节点缺高度、el-tabs 无高度链、CodeEditor 容器无高度
const fs = require("fs");
const path = require("path");
const root = "Yuandl.Web/src/views";
for (const file of fs.readdirSync(root).filter((f) => f.endsWith(".vue"))) {
  const text = fs.readFileSync(path.join(root, file), "utf8");
  const style = (text.match(/<style[^>]*>([\s\S]*?)<\/style>/) || [, ""])[1];
  const tpl = (text.match(/<template>([\s\S]*)<\/template>/) || [, ""])[1];
  const rootClass = (tpl.match(/<div[^>]*class="([^"]+)"/) || [, ""])[1].split(
    /\s+/,
  )[0];
  const flags = [];
  if (
    rootClass &&
    !new RegExp(`\\.${rootClass}[^{]*\\{[^}]*height:\\s*100%`, "s").test(style)
  )
    flags.push("根缺height");
  if (
    /<el-tabs/.test(tpl) &&
    !/el-tabs__content[^{]*\{[^}]*?(flex|height)/s.test(style)
  )
    flags.push("tabs无高度");
  if (
    /<CodeEditor/.test(tpl) &&
    !/\.editor[^{]*\{[^}]*?(flex|height:\s*100%)/s.test(style)
  )
    flags.push("editor无高度");
  if (flags.length) console.log(file, flags.join(","));
}
```

**必改清单（A 类：编辑器要铺满）**：

| 页面                       | 现状                 |
| ------------------------ | ------------------ |
| `JsonDiffView.vue`       | 见 20.2             |
| `DbBrowseView.vue`       | `CodeEditor` 容器无高度 |
| `HttpHeadersView.vue`    | `CodeEditor` 容器无高度 |
| `HttpMessageView.vue`    | `CodeEditor` 容器无高度 |
| `JsonFormatView.vue`     | `CodeEditor` 容器无高度 |
| `OpenApiView.vue`        | `CodeEditor` 容器无高度 |
| `CertificateView.vue`    | 证书内容编辑区固定高度        |
| `MarkdownEditorView.vue` | Vditor 容器未撑满       |
| `CryptoToolboxView.vue`  | 见 20.3             |

**需人工确认（B 类：tab 内有编辑器 / 长列表才改）**：

`HashGeneratorView`、`WinServicesView`、`UnifiedDiffView`、`UnitConvertView`、  
`SvgToolView`、`ShortcutView`、`PingView`、`EnvVarsView`、`CronParserView`。

- 若 tab 内只是几个输入框 → **保持自然高度**，不要加高度链；
- 若 tab 内有编辑器 / 表格 / 双栏 → 按 20.5 模板加。

**明确不需要改**：`GitCheatView`、`LinuxCheatView`、`UuidGeneratorView`（纯表单/卡片），  
以及日历、番茄钟、首页等自然滚动页面。

### 20.5 通用高度链模板（与第 15 条一致）

```scss
/* 1. 页面根 */
.page {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  overflow: hidden;
}

/* 2. Tab（仅当 tab 内容需要铺满） */
.page :deep(.el-tabs) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}
.page :deep(.el-tabs__content),
.page :deep(.el-tab-pane) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

/* 3. 卡片 / 编辑器 */
.pane {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}
.pane :deep(.el-card__body) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}
.editor {
  flex: 1;
  min-height: 0;
}
```

### 20.6 验收

- JSON 差异页：窗口拉高时左右编辑器同步变高，diff 区占剩余高度；页面无纵向滚动条。
- 加密工具箱：AES / RSA / Hash 三个 tab 的输出区都撑满，来回切 tab 不塌陷。
- 20.4 必改清单逐页检查：页面本身不滚，滚动只发生在编辑器/表格内部。
- 1024×768、1280×800、1920×1080、最大化 四种尺寸下均正常。
- 四个主题下背景与边框无异常（高度链不应引入裸色值）。

---

## <span style="color:#9ca3af">✅ ~~21. 设置页新增「scrcpy 路径」，用于 ADB 投屏~~</span>

### 21.1 配置契约

`appsettings.json` 新增 `Scrcpy` 段，与 `Ffmpeg` / `Adb` 完全同构（两种写法都认）：

```json
{
  "Scrcpy": { "Path": "D:\\tools\\scrcpy\\scrcpy.exe" }
}
```

或简写：

```json
{
  "Scrcpy": "D:\\tools\\scrcpy\\scrcpy.exe"
}
```

宿主两处白名单必须同步加段名，否则会出现「填了保存不上 / 保存了读不到」：

- `Yuandl.DevTools/Services/Config/AppSettingsStore.cs` 的 `WritableRoots`
- `Yuandl.DevTools/Bridge/NativeBridge.Settings.cs` 的 `ReadableRoots`

### 21.2 宿主：`CheckToolPath` 支持 `scrcpy`

`NativeBridge.Settings.cs` 的 `CheckToolPath`：

```csharp
string expected = kind?.Trim().ToLowerInvariant() switch
{
    "ffmpeg" => "ffmpeg.exe",
    "adb" => "adb.exe",
    "scrcpy" => "scrcpy.exe",
    _ => string.Empty,
};
```

前端 `ToolPathCheckResult` 不需要改（只回 `exists / looksRight / messageKey / messageParams`）。

### 21.3 宿主：ADB 投屏优先使用配置路径

**位置**：`Yuandl.DevTools/Services/Adb/AdbSession.cs`  
（若已执行第 19 条，路径为 `Yuandl.Extensions/Services/Adb/AdbSession.cs`）

1. 新增字段：

```csharp
/// <summary>
/// scrcpy 可执行文件路径。
/// </summary>
/// <remarks>
/// 留空表示按 PATH 启动；设置页配置优先，其次找 adb 同目录。
/// </remarks>
public string ScrcpyPath { get; private set; } = "scrcpy.exe";
```

1. 在 `ScrcpyStartAsync` 里**每次调用时读取配置**（不要在构造函数里缓存，  
   否则用户改完设置必须重启宿主才生效）：

```csharp
/// <summary>
/// 解析本次投屏要用的 scrcpy 路径。
/// </summary>
/// <returns>
/// 配置值 → adb 同目录 → PATH 的 <c>scrcpy.exe</c>。
/// </returns>
private string ResolveScrcpyPath()
{
    string? configured = Services.Config.AppSettingsFile.ReadPathValue("Scrcpy");
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return configured.Trim();
    }

    string? adbDir = Path.GetDirectoryName(AdbPath);
    if (!string.IsNullOrWhiteSpace(adbDir))
    {
        string sibling = Path.Combine(adbDir, "scrcpy.exe");
        if (File.Exists(sibling))
        {
            return sibling;
        }
    }

    return "scrcpy.exe";
}
```

1. `ScrcpyStartAsync` 改造：

```csharp
public async Task<string?> ScrcpyStartAsync(string deviceId)
{
    var device = FindDevice(deviceId);
    if (device == null) return AdbWarnings.DeviceAndFileRequired;
    if (device.Id.IsNullOrEmpty()) return AdbWarnings.DeviceAndFileRequired;

    if (!File.Exists(AdbPath)) return AdbWarnings.ScrcpyAdbMissing;

    string scrcpy = ResolveScrcpyPath();
    ScrcpyPath = scrcpy;

    // 配置了完整路径但文件不存在 → 明确报错，不要落到 PATH 上碰运气
    bool hasDirectory = scrcpy.Contains(Path.DirectorySeparatorChar)
        || scrcpy.Contains(Path.AltDirectorySeparatorChar);
    if (hasDirectory && !File.Exists(scrcpy))
    {
        return AdbWarnings.ScrcpyMissing;
    }

    _ = Task.Run(async () =>
    {
        try
        {
            string result = await ProcessHelper.StartExE(
                scrcpy,
                $"-s {device.Id}",
                Path.GetDirectoryName(scrcpy));
            AppendLog(result);
        }
        catch (Exception ex)
        {
            // 兜底：按 PATH 再试一次（fire-and-forget，不宣称成功）
            ProcessHelper.ShellRun("scrcpy.exe", $"-s {device.Id}", Environment.CurrentDirectory);
            AppendLog("pages.adb.log.scrcpyFallback", LogParams(("detail", ex.Message)));
        }
    });

    return null;
}
```

1. `AdbWarnings.cs` 新增：

```csharp
/// <summary>配置的 scrcpy.exe 不存在。</summary>
public const string ScrcpyMissing = "scrcpyMissing";
```

### 21.4 前端：设置页增加第三个工具路径

**位置**：`Yuandl.Web/src/views/SettingsView.vue`

|   |   |
| - | - |

|   |   |
| - | - |

1. 类型收敛为一个联合类型（避免到处写 `"ffmpeg" | "adb"`）：

```ts
type ToolKind = "ffmpeg" | "adb" | "scrcpy";
```

1. 状态：

```ts
const toolPaths = ref<Record<ToolKind, string>>({
  ffmpeg: "",
  adb: "",
  scrcpy: "",
});

const toolChecks = ref<Record<ToolKind, ToolPathCheckResult | null>>({
  ffmpeg: null,
  adb: null,
  scrcpy: null,
});

const TOOL_SECTIONS = {
  ffmpeg: "Ffmpeg",
  adb: "Adb",
  scrcpy: "Scrcpy",
} as const;

const toolShapes = ref<Record<ToolKind, ToolPathShape>>({
  ffmpeg: "object",
  adb: "object",
  scrcpy: "object",
});
```

1. `buildToolPathPatch` / `browseTool` / `checkTool` 的形参类型改为 `ToolKind`。
2. 配置回读（`load()` 里）：

```ts
const scrcpy = readToolPath(result.sections.Scrcpy);
toolPaths.value.scrcpy = scrcpy.value;
toolShapes.value.scrcpy = scrcpy.shape;
```

1. 保存（`save()` 的 patch）：

```ts
patch.Scrcpy = buildToolPathPatch("scrcpy", toolPaths.value.scrcpy);
```

1. `browseTool` 的对话框标题改为映射表（现在写的是三元表达式）：

```ts
const TOOL_DIALOG_KEYS: Record<ToolKind, string> = {
  ffmpeg: "pages.settings.dialog.pickFfmpeg",
  adb: "pages.settings.dialog.pickAdb",
  scrcpy: "pages.settings.dialog.pickScrcpy",
};
```

`filter` 里的 `${kind}.exe` 对 scrcpy 正好是 `scrcpy.exe`，无需改。

1. 卡片头 tag：`Ffmpeg / Adb` → `Ffmpeg / Adb / Scrcpy`。
2. 模板：在 ADB 路径块之后**复制一份**，替换为：

```html
<div class="settings__field-block">
  <div class="settings__field-head">
    <span class="settings__row-label"
      >{{ t('pages.settings.tools.scrcpyPath') }}</span
    >
    <el-tag
      v-if="toolChecks.scrcpy"
      size="small"
      :type="toolChecks.scrcpy.exists && toolChecks.scrcpy.looksRight !== false ? 'success' : 'danger'"
      effect="plain"
    >
      {{ resultText(toolChecks.scrcpy) }}
    </el-tag>
    <span v-else class="settings__row-desc"
      >{{ t('pages.settings.tools.scrcpyHint') }}</span
    >
  </div>
  <div class="settings__inline">
    <el-input
      v-model="toolPaths.scrcpy"
      :placeholder="t('pages.settings.tools.scrcpyPlaceholder')"
      clearable
      @blur="toolPaths.scrcpy.trim() && checkTool('scrcpy')"
    />
    <el-button :disabled="!fileBridgeAvailable" @click="browseTool('scrcpy')">
      {{ t('pages.settings.btn.browse') }}
    </el-button>
  </div>
</div>
```

### 21.5 词条（zh / en 成对）

`src/locales/pages/settings.ts` 的 `tools` 下新增：

```ts
scrcpyPath: 'scrcpy 路径',
scrcpyHint: '留空 = 先找 ADB 同目录，再走 PATH；投屏时使用',
scrcpyPlaceholder: '例如 D:\\Android\\scrcpy\\scrcpy.exe',
```

```ts
scrcpyPath: 'scrcpy path',
scrcpyHint: 'Leave empty to look next to ADB first, then PATH; used when casting',
scrcpyPlaceholder: 'e.g. D:\\Android\\scrcpy\\scrcpy.exe',
```

`dialog` 下新增：

```ts
pickScrcpy: '选择 scrcpy.exe',   // en: 'Choose scrcpy.exe'
```

`src/locales/pages/adb.ts` 的 `warn` 下新增：

```ts
scrcpyMissing: '找不到 scrcpy.exe：请在「设置 → 工具路径 → scrcpy 路径」里填写完整路径',
// en: 'scrcpy.exe was not found: set the full path under “Settings → Tool paths → scrcpy path”'
```

### 21.6 验收

- 设置页「工具路径」出现三项：FFmpeg / ADB / scrcpy，排版与现有两项一致。
- 填一个不存在的路径 → 失焦/检查后显示「文件不存在」；填 `xxx.exe` → 显示「不是 scrcpy.exe」。
- 填正确路径 → 显示「路径有效」；保存后刷新页面仍是该值（两种写法都能回读）。
- ADB 页点「投屏」→ 使用配置的 scrcpy 启动；把它改名后再点 → 提示 `scrcpyMissing`，不静默失败。
- 清空路径 → 自动回落到「ADB 同目录 → PATH」；两种情况下投屏都正常。
- 修改路径后**不需要重启宿主**，再次投屏即生效（因为每次调用都读配置）。
- 中英文词条齐全，`check-i18n-*` 门禁通过。

---

## 附录 A：建议执行顺序

1. **纯样式（低风险）**：7 → 14 → 16 → 1 → 6 → 20
2. **交互体验**：2 → 3 → 5 → 15
3. **功能增强**：4 → 9 → 10 → 11 → 13 → 21
4. **缺陷修复**：12
5. **基础设施**：17
6. **大重构**：18（必须最后做，且单独分支）
7. **宿主分层迁移**：19（单独分支；按批 1 → 批 2 → 批 3 分别提交，批 4 可选）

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

| 项  | 关键文件                                                                                                                                                                                                                                                                                       |
| -- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 1  | `src/views/JsonToCodeView.vue`、`src/components/entity/SqlToEntityPanel.vue`                                                                                                                                                                                                                |
| 2  | `src/App.vue`、`src/styles/_base.scss`                                                                                                                                                                                                                                                      |
| 3  | 新增 `src/components/PageSkeleton.vue`、`src/router/index.ts`、`src/App.vue`                                                                                                                                                                                                                   |
| 4  | `src/views/SoftManageView.vue`、`Yuandl.DevTools/Bridge/NativeBridge.PortManager.cs`                                                                                                                                                                                                        |
| 5  | `src/components/RowActionMenu.vue`、8 个列表页                                                                                                                                                                                                                                                  |
| 6  | `src/views/DirectoryDiffView.vue`                                                                                                                                                                                                                                                          |
| 7  | `src/views/MusicView.vue`                                                                                                                                                                                                                                                                  |
| 8  | 全仓 `.cs` / `.ts` 注释                                                                                                                                                                                                                                                                        |
| 9  | `src/views/RegexVizView.vue`、`src/utils/railroad.ts`                                                                                                                                                                                                                                       |
| 10 | `src/views/PomodoroView.vue`、`src/locales/pages/pomodoro.ts`                                                                                                                                                                                                                               |
| 11 | `src/views/WinServicesView.vue`、`Yuandl.DevTools/Bridge/NativeBridge.Services.cs`、`Yuandl.DevTools/Interop/ServiceInterop.cs`、`src/locales/pages/winServices.ts`、`src/api/host.ts`、`src/types/host.d.ts`                                                                                   |
| 12 | `Services/Cleanup/*`、`Services/DatabaseSync/*`、`Bridge/NativeBridge.DatabaseSync.cs`                                                                                                                                                                                                       |
| 13 | `Models/HotkeyCode.cs`、`Interop/GlobalKeyboardHook.cs`、`Interop/GlobalMouseHook.cs`、`Bridge/NativeBridge.Home.cs`、`src/views/MouseKeyView.vue`                                                                                                                                             |
| 14 | `src/views/CalendarView.vue`                                                                                                                                                                                                                                                               |
| 15 | `src/styles/code-editor.scss`、10 个含 CodeEditor 的页面                                                                                                                                                                                                                                         |
| 16 | `src/views/CryptoToolboxView.vue`                                                                                                                                                                                                                                                          |
| 17 | `Yuandl.DevTools.csproj`、新增 `nlog.config`、`Web/StartupDiagnostics.cs`、`Services/DatabaseSync/DbSyncLog.cs`、`App.xaml.cs`                                                                                                                                                                   |
| 18 | `src/router/index.ts`、`src/navigation/menu.ts`、`src/views/`、`src/locales/pages/`、`Yuandl.DevTools/Bridge/`、`tools/check-*.cjs`                                                                                                                                                             |
| 19 | `Yuandl.DevTools/Interop/`、`Yuandl.DevTools/Services/`、`Yuandl.Extensions/Yuandl.Extensions.csproj`、`Yuandl.Common/Bridge/`、`tools/check-extension-boundary.cjs`                                                                                                                           |
| 20 | `src/views/JsonDiffView.vue`、`src/views/CryptoToolboxView.vue`、`src/views/DbBrowseView.vue`、`src/views/HttpHeadersView.vue`、`src/views/HttpMessageView.vue`、`src/views/JsonFormatView.vue`、`src/views/OpenApiView.vue`、`src/views/CertificateView.vue`、`src/views/MarkdownEditorView.vue`  |
| 21 | `src/views/SettingsView.vue`、`src/locales/pages/settings.ts`、`src/locales/pages/adb.ts`、`Yuandl.DevTools/Bridge/NativeBridge.Settings.cs`、`Yuandl.DevTools/Services/Config/AppSettingsStore.cs`、`Yuandl.DevTools/Services/Adb/AdbSession.cs`、`Yuandl.DevTools/Services/Adb/AdbWarnings.cs` |
