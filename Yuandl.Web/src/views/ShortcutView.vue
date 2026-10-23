<script setup lang="ts">

/**
 * 快捷键速查 —— 纯前端静态数据
 * ----------------------------------------------------------------------------
 * 覆盖：Windows 系统 / 通用编辑 / VS Code / Visual Studio（含 2026）/ WPF DataGrid /
 * 浏览器 / 终端 / Office。可搜索、可切换分组 Tab，单击行复制「按键 — 功能」。
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
defineOptions({ name: "utility-shortcuts" });

interface Combo {
  keys: string
  desc: string
}
interface Group {
  name: string
  items: Combo[]
}

/**
 * 分组数据。
 *
 * 🔴 分两处来源维护：
 *   - `SYSTEM_GROUPS`：操作系统 / 编辑器 / 浏览器等「别人定义」的快捷键；
 *   - `STACK_GROUPS`：本项目技术栈相关（.NET / WPF / 数据库），随开发需求增补。
 * 合并顺序决定 Tab 顺序 —— 高频的放前面，DataGrid 这类需要查的放中段。
 */
const SYSTEM_GROUPS: Group[] = [
  {
    name: 'Windows 系统',
    items: [
      { keys: 'Win + D', desc: '显示桌面 / 还原窗口' },
      { keys: 'Win + E', desc: '打开资源管理器' },
      { keys: 'Win + L', desc: '锁定电脑' },
      { keys: 'Win + Tab', desc: '任务视图' },
      { keys: 'Win + V', desc: '剪贴板历史' },
      { keys: 'Win + Shift + S', desc: '截图（区域）' },
      { keys: 'Win + .', desc: 'Emoji / 符号面板' },
      { keys: 'Win + ↑ / ↓', desc: '窗口最大化 / 还原' },
      { keys: 'Win + ← / →', desc: '窗口贴靠左右半屏' },
      { keys: 'Alt + Tab', desc: '切换窗口' },
      { keys: 'Alt + F4', desc: '关闭当前程序' },
      { keys: 'Ctrl + Shift + Esc', desc: '直接打开任务管理器' },
      { keys: 'Ctrl + Alt + Del', desc: '安全选项界面' },
      { keys: 'Win + R', desc: '运行对话框' },
      { keys: 'F2', desc: '重命名选中文件' },
      { keys: 'F5', desc: '刷新' },
      { keys: 'Shift + Delete', desc: '永久删除（不进回收站）' },
      { keys: 'Win + P', desc: '投屏模式切换' },
    ],
  },
  {
    name: '通用编辑',
    items: [
      { keys: 'Ctrl + C / X / V', desc: '复制 / 剪切 / 粘贴' },
      { keys: 'Ctrl + Z / Y', desc: '撤销 / 重做' },
      { keys: 'Ctrl + A', desc: '全选' },
      { keys: 'Ctrl + F', desc: '查找' },
      { keys: 'Ctrl + H', desc: '替换' },
      { keys: 'Ctrl + S / Shift + S', desc: '保存 / 另存为' },
      { keys: 'Ctrl + N / T', desc: '新建（文档 / 标签页）' },
      { keys: 'Home / End', desc: '行首 / 行尾' },
      { keys: 'Ctrl + Home / End', desc: '文档开头 / 结尾' },
      { keys: 'Shift + 方向键', desc: '选择文本' },
      { keys: 'Ctrl + Shift + 方向键', desc: '按词选择' },
      { keys: 'Ctrl + Backspace', desc: '删除前一个词' },
    ],
  },
  {
    name: 'VS Code',
    items: [
      { keys: 'Ctrl + P', desc: '按文件名快速打开' },
      { keys: 'Ctrl + Shift + P', desc: '命令面板' },
      { keys: 'Ctrl + Shift + O', desc: '按符号跳转' },
      { keys: 'Ctrl + G', desc: '跳转到行' },
      { keys: 'Ctrl + Shift + F', desc: '全局搜索' },
      { keys: 'Ctrl + Shift + F → 右键', desc: '全局替换' },
      { keys: 'Ctrl + D', desc: '选中下一个相同词（多光标）' },
      { keys: 'Ctrl + Alt + ↑ / ↓', desc: '上/下添加光标' },
      { keys: 'Alt + ↑ / ↓', desc: '移动当前行' },
      { keys: 'Shift + Alt + ↑ / ↓', desc: '复制当前行' },
      { keys: 'Ctrl + /', desc: '注释/取消注释当前行' },
      { keys: 'Shift + Alt + F', desc: '格式化整个文档' },
      { keys: 'Ctrl + K, Ctrl + F', desc: '格式化选区' },
      { keys: 'F12', desc: '转到定义' },
      { keys: 'Alt + F12', desc: '速览定义（Peek）' },
      { keys: 'Shift + Alt + O', desc: '整理并删除未使用的 import' },
      { keys: 'Ctrl + B', desc: '收起/展开侧边栏' },
      { keys: 'Ctrl + `', desc: '切换集成终端' },
      { keys: 'F2', desc: '重命名符号（重构）' },
      { keys: 'Ctrl + K, Z', desc: '禅模式' },
    ],
  },
  {
    name: 'Visual Studio',
    items: [
      // 通用（VS 2019 / 2022 / 2026 一致）
      { keys: 'Ctrl + K, Ctrl + D', desc: '格式化整个文档' },
      { keys: 'Ctrl + K, Ctrl + F', desc: '格式化选中内容' },
      { keys: 'Ctrl + K, Ctrl + C', desc: '注释选中行' },
      { keys: 'Ctrl + K, Ctrl + U', desc: '取消注释选中行' },
      { keys: 'Ctrl + K, Ctrl + K', desc: '设置/取消书签' },
      { keys: 'Ctrl + K, Ctrl + N', desc: '跳转到下一个书签' },
      { keys: 'Ctrl + K, Ctrl + W', desc: '书签窗口（列出全部书签）' },
      { keys: 'Ctrl + M, Ctrl + O', desc: '折叠到定义（只看方法签名）' },
      { keys: 'Ctrl + M, Ctrl + M', desc: '展开/折叠当前区域' },
      { keys: 'Ctrl + M, Ctrl + L', desc: '全部展开/折叠' },
      { keys: 'Ctrl + R, Ctrl + R', desc: '重命名符号（重构）' },
      { keys: 'Ctrl + R, Ctrl + E', desc: '封装字段（生成属性）' },
      { keys: 'Ctrl + R, Ctrl + I', desc: '提取接口' },
      { keys: 'Ctrl + R, Ctrl + M', desc: '提取方法' },
      { keys: 'Ctrl + .', desc: '快速操作与重构（灯泡）' },
      { keys: 'Ctrl + Shift + Space', desc: '参数信息提示' },
      { keys: 'Ctrl + Space', desc: 'IntelliSense 补全' },
      { keys: 'Ctrl + Shift + V', desc: '剪贴板环（历史粘贴）' },
      { keys: 'Ctrl + ,', desc: '导航到（文件/类型/成员）' },
      { keys: 'Ctrl + T', desc: '转到全部（含行号、类型）' },
      { keys: 'Ctrl + ;', desc: '搜索解决方案资源管理器' },
      { keys: 'F12', desc: '转到定义' },
      { keys: 'Ctrl + F12', desc: '转到实现' },
      { keys: 'Shift + F12', desc: '查找所有引用' },
      { keys: 'Alt + F12', desc: '速览定义（不跳转）' },
      { keys: 'Ctrl + -', desc: '导航后退' },
      { keys: 'Ctrl + Shift + -', desc: '导航前进' },
      { keys: 'Ctrl + Alt + L', desc: '打开解决方案资源管理器' },
      { keys: 'Ctrl + Alt + A', desc: '命令窗口' },
      { keys: 'Ctrl + Alt + O', desc: '输出窗口' },
      { keys: 'Ctrl + \\, Ctrl + E', desc: '错误列表' },
      { keys: 'Ctrl + Alt + P', desc: '附加到进程（调试）' },
      { keys: 'F5', desc: '启动调试' },
      { keys: 'Ctrl + F5', desc: '不调试直接启动' },
      { keys: 'Shift + F5', desc: '停止调试' },
      { keys: 'Ctrl + Shift + B', desc: '生成解决方案' },
      { keys: 'F9', desc: '设置/取消断点' },
      { keys: 'Ctrl + Shift + F9', desc: '删除所有断点' },
      { keys: 'F10', desc: '逐过程调试' },
      { keys: 'F11', desc: '逐语句调试' },
      { keys: 'Shift + F11', desc: '跳出当前方法' },
      { keys: 'Ctrl + Alt + Q', desc: '切换到即时窗口' },
      { keys: 'Ctrl + Shift + A', desc: '添加新项' },
      { keys: 'Ctrl + Shift + N', desc: '新建项目' },
      { keys: 'Alt + Enter', desc: '属性窗口（选中项）' },
      { keys: 'Ctrl + Alt + X', desc: '工具箱' },
      { keys: 'Shift + Alt + A', desc: '添加现有项' },
      // VS 2022 / 2026 新增或强化的能力
      { keys: 'Ctrl + Q', desc: '全局搜索（VS 2022 起即特性搜索框）' },
      { keys: 'Ctrl + Alt + 单击', desc: '多处编辑（多光标，VS 2022 17.3+）' },
      { keys: 'Alt + 单击并拖动', desc: '框选式多光标编辑' },
      { keys: 'Ctrl + Shift + ,', desc: '查看调用层次（部分版本）' },
      { keys: 'F7 / Shift + F7', desc: '切换设计器与代码视图' },
    ],
  },
  {
    name: 'WPF DataGrid',
    items: [
      // 运行期交互（写代码时最常查：给用户做键盘导航要照着实现）
      { keys: 'Tab / Shift + Tab', desc: '单元格间左右移动（越过行尾进下一行）' },
      { keys: '↑ / ↓', desc: '上下移动当前单元格（保持列位置）' },
      { keys: '← / →', desc: '同一行内左右移动单元格' },
      { keys: 'Home / End', desc: '跳到行首 / 行尾单元格' },
      { keys: 'Ctrl + Home / End', desc: '跳到第一格 / 最后一格' },
      { keys: 'PageUp / PageDown', desc: '翻页（按可视行数）' },
      { keys: 'Enter', desc: '提交编辑并下移一行' },
      { keys: 'Esc', desc: '取消当前单元格编辑（回到编辑前的值）' },
      { keys: 'F2', desc: '进入单元格编辑态' },
      { keys: 'Space', desc: '切换 CheckBox / 选中行' },
      { keys: 'Ctrl + A', desc: '全选所有单元格（SelectionUnit=Cell 时）' },
      { keys: 'Shift + 单击', desc: '选中连续区域（扩展选择）' },
      { keys: 'Ctrl + 单击', desc: '多选不连续的单元格/行' },
      { keys: 'Shift + ↑ / ↓', desc: '按行扩展选择' },
      { keys: 'Ctrl + Shift + ↑ / ↓', desc: '扩展到首 / 末行' },
      { keys: 'Ctrl + C', desc: '复制选中单元格（TSV 文本，可直接粘 Excel）' },
      { keys: 'Ctrl + Shift + C', desc: '复制为 HTML 表格' },
      { keys: 'Alt + ↑ / ↓', desc: '行重排（需自行处理拖放的场景不生效）' },
      { keys: '-（连字符）', desc: '折叠当前分组（IsGrouping 时）' },
      { keys: '+（加号）', desc: '展开当前分组' },
    ],
  },
  {
    name: '浏览器',
    items: [
      { keys: 'Ctrl + T / W', desc: '新标签页 / 关闭标签页' },
      { keys: 'Ctrl + Shift + T', desc: '恢复刚关闭的标签页' },
      { keys: 'Ctrl + Tab', desc: '下一个标签页' },
      { keys: 'Ctrl + 1~8', desc: '跳到第 N 个标签页' },
      { keys: 'Ctrl + 9', desc: '最后一个标签页' },
      { keys: 'Ctrl + L / F6', desc: '聚焦地址栏' },
      { keys: 'Ctrl + Shift + N', desc: '无痕窗口' },
      { keys: 'F5 / Ctrl + F5', desc: '刷新 / 强制刷新（清缓存）' },
      { keys: 'F12', desc: '开发者工具' },
      { keys: 'Ctrl + Shift + C', desc: '元素检查（拾取器）' },
      { keys: 'Ctrl + + / - / 0', desc: '缩放 / 复位' },
      { keys: 'Alt + ← / →', desc: '后退 / 前进' },
      { keys: 'Ctrl + D', desc: '收藏当前页' },
      { keys: 'Ctrl + J', desc: '下载列表' },
    ],
  },
  {
    name: '终端 / Cmd',
    items: [
      { keys: 'Tab', desc: '路径/命令补全' },
      { keys: 'Ctrl + C / V', desc: '复制 / 粘贴（新终端）' },
      { keys: 'Ctrl + C', desc: '终止当前命令' },
      { keys: '↑ / ↓', desc: '历史命令翻页' },
      { keys: 'Ctrl + R', desc: '反向搜索历史（bash）' },
      { keys: 'Ctrl + A / E', desc: '行首 / 行尾（bash）' },
      { keys: 'Ctrl + U / K', desc: '删除光标前 / 后内容（bash）' },
      { keys: 'Ctrl + L', desc: '清屏（等同 clear）' },
      { keys: 'Ctrl + D', desc: '退出当前会话（EOF）' },
      { keys: 'Ctrl + W', desc: '删除前一个词（bash）' },
    ],
  },
  {
    name: 'Office / WPS',
    items: [
      { keys: 'Ctrl + B / I / U', desc: '加粗 / 斜体 / 下划线' },
      { keys: 'Ctrl + Enter', desc: 'Word：分页符' },
      { keys: 'Ctrl + Shift + V', desc: '只粘贴文本' },
      { keys: 'F4', desc: '重复上一步操作 / 锁定引用切换（Excel）' },
      { keys: 'Ctrl + ;', desc: 'Excel：插入当前日期' },
      { keys: 'Ctrl + Shift + ;', desc: 'Excel：插入当前时间' },
      { keys: 'Ctrl + 方向键', desc: 'Excel：跳到数据区边缘' },
      { keys: 'Ctrl + Shift + 方向键', desc: 'Excel：选到数据区边缘' },
      { keys: 'Alt + Enter', desc: 'Excel：单元格内换行' },
      { keys: 'Ctrl + 1', desc: 'Excel：设置单元格格式' },
      { keys: 'Shift + F3', desc: 'Excel：插入函数' },
      { keys: 'Ctrl + K', desc: '插入超链接' },
      { keys: 'Shift + F5', desc: '查找（Office 从光标处）' },
    ],
  },
]

/** 本项目技术栈相关的分组：.NET / WPF / 数据库，随开发需求持续增补 */
const STACK_GROUPS: Group[] = [
  {
    name: 'SqlSugar / SQL',
    items: [
      { keys: 'Ctrl + Shift + E', desc: 'SSMS：执行整个脚本' },
      { keys: 'F5', desc: 'SSMS / DataGrip：运行查询' },
      { keys: 'Ctrl + R', desc: 'SSMS：隐藏/显示结果窗格' },
      { keys: 'Alt + F1', desc: 'SSMS：查看对象定义（sp_help）' },
      { keys: 'Ctrl + K, Ctrl + Y', desc: 'SSMS：格式化 SQL（需插件）' },
    ],
  },
]

const GROUPS: Group[] = [...SYSTEM_GROUPS, ...STACK_GROUPS]

/** 全部分组名（供 Tab 渲染的稳定列表） */
const GROUP_NAMES = GROUPS.map((g) => g.name)

const tab = ref(GROUP_NAMES[0]!)
const keyword = ref('')

/** 搜索范围：有搜索词时跨全部分组搜，没有时只看当前 Tab */
const searchAll = computed(() => keyword.value.trim().length > 0)

interface Hit extends Combo {
  group: string
}

const filtered = computed<Hit[]>(() => {
  const k = keyword.value.trim().toLowerCase()
  const source = searchAll.value
    ? GROUPS.flatMap((g) => g.items.map((i) => ({ ...i, group: g.name })))
    : (GROUPS.find((x) => x.name === tab.value)?.items ?? []).map((i) => ({ ...i, group: tab.value }))
  if (!k) {
    return source
  }
  return source.filter((i) => i.keys.toLowerCase().includes(k) || i.desc.toLowerCase().includes(k))
})

const totalCount = computed(() => GROUPS.reduce((sum, g) => sum + g.items.length, 0))

function copy(item: Combo): void {
  void navigator.clipboard
    .writeText(`${item.keys} — ${item.desc}`)
    .then(() => ElMessage.success('已复制'))
    .catch(() => ElMessage.error('复制失败'))
}
</script>

<template>
  <div class="kbd-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <el-tabs v-model="tab">
            <el-tab-pane v-for="g in GROUPS" :key="g.name" :label="g.name" :name="g.name" />
          </el-tabs>
          <el-input v-model="keyword" placeholder="搜索按键或功能（跨全部分组）…" clearable style="width: 260px" />
        </div>
      </template>

      <div class="list selectable">
        <div class="rows">
          <div v-for="item in filtered" :key="`${item.group}-${item.keys}-${item.desc}`" class="row" @click="copy(item)">
            <span class="keys mono">{{ item.keys }}</span>
            <span class="desc">{{ item.desc }}</span>
            <span v-if="searchAll" class="from">{{ item.group }}</span>
          </div>
          <el-empty v-if="filtered.length === 0" description="无匹配项" :image-size="60" />
        </div>
      </div>
      <div class="tip">
        共 {{ totalCount }} 条，当前显示 {{ filtered.length }} 条；{{ searchAll ? '搜索中已跨全部分组' : '在左侧 Tab 切换分组' }}；单击任意行复制「按键 — 功能」
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.kbd-page {
  height: 100%;
  display: flex;

  .main-card {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;

    :deep(.el-card__body) {
      flex: 1;
      min-height: 0;
      display: flex;
      flex-direction: column;
    }
  }
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;

  :deep(.el-tabs) {
    flex: 1;

    .el-tabs__header {
      margin-bottom: 0;
    }
  }
}

.list {
  flex: 1;
  min-height: 0;
  /* 纵向滚动整页，横向滚动交给内层 .rows —— 让按键列 sticky 固定在左侧。 */
  display: flex;
  flex-direction: column;

  /*
   * 🔴 横向滚动容器（用户要求：「tab 宽度超出应该支持左右滚动」）。
   *
   * 触发场景：切到「Visual Studio」「WPF DataGrid」这类长条目分组时，
   * 窄窗口下 `.keys`(230px) + `.desc` 挤在一行，中文描述被压成竖排、
   * 按键串换行错位。
   *
   * 做法：`.rows` 给 `min-width`（保证最窄也有可读宽度）+ `overflow-x:auto`；
   * 按键列 `position: sticky; left: 0` 固定 —— 否则滑到右边就只剩功能描述，
   * 看不出对应哪个键。
   */
  .rows {
    flex: 1;
    min-height: 0;
    overflow: auto;
    min-width: 0;
  }

  .row {
    display: flex;
    align-items: center;
    gap: 16px;
    padding: 7px 10px;
    border-bottom: 1px dashed var(--el-border-color-lighter);
    cursor: pointer;
    border-radius: 6px;
    /* 内容最小宽度：低于这个值就出现横向滚动条，而不是把中文挤成竖排 */
    min-width: 620px;

    &:hover {
      background: var(--el-fill-color);
    }

    .keys {
      width: 230px;
      flex-shrink: 0;
      font-weight: 700;
      font-size: 13px;
      /* 横向滚动时按键列固定在左侧 */
      position: sticky;
      left: 0;
      z-index: 1;
      /* 必须有实底，否则横向滚动时会透出后面滑过来的描述文字 */
      background: var(--el-bg-color-overlay);
    }

    &:hover .keys {
      background: var(--el-fill-color);
    }

    .desc {
      flex: 1;
      min-width: 0;
      font-size: 13px;
      color: var(--el-text-color-secondary);
    }

    /* 跨分组搜索结果里标出「来自哪组」，否则同一按键的多条命中分不清场景 */
    .from {
      flex-shrink: 0;
      padding: 1px 7px;
      font-size: 11px;
      color: var(--el-text-color-placeholder);
      background: var(--el-fill-color-light);
      border-radius: 9px;
    }
  }
}

.mono {
  font-family: Consolas, monospace;
}

.tip {
  padding-top: 8px;
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}
</style>
