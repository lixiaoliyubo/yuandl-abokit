<script setup lang="ts">
/**
 * 快捷键速查 —— 纯前端静态数据：Windows / VS Code / 浏览器 / 终端 / Office 高频快捷键
 * 共用搜索 + 分组 Tab，单击行复制
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'

interface Combo {
  keys: string
  desc: string
}
interface Group {
  name: string
  items: Combo[]
}

const GROUPS: Group[] = [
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

const tab = ref('Windows 系统')
const keyword = ref('')

const filtered = computed(() => {
  const g = GROUPS.find((x) => x.name === tab.value)!
  const k = keyword.value.trim().toLowerCase()
  if (!k) return g.items
  return g.items.filter((i) => i.keys.toLowerCase().includes(k) || i.desc.toLowerCase().includes(k))
})

function copy(item: Combo): void {
  void navigator.clipboard
    .writeText(`${item.keys} — ${item.desc}`)
    .then(() => ElMessage.success('已复制'))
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
          <el-input v-model="keyword" placeholder="搜索按键或功能…" clearable style="width: 220px" />
        </div>
      </template>

      <div class="list selectable">
        <div v-for="item in filtered" :key="item.keys" class="row" @click="copy(item)">
          <span class="keys mono">{{ item.keys }}</span>
          <span class="desc">{{ item.desc }}</span>
        </div>
        <el-empty v-if="filtered.length === 0" description="无匹配项" :image-size="60" />
      </div>
      <div class="tip">共 {{ filtered.length }} 条；单击任意行复制「按键 — 功能」</div>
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
  overflow: auto;

  .row {
    display: flex;
    align-items: center;
    gap: 16px;
    padding: 7px 10px;
    border-bottom: 1px dashed var(--el-border-color-lighter);
    cursor: pointer;
    border-radius: 6px;

    &:hover {
      background: var(--el-fill-color);
    }

    .keys {
      width: 230px;
      flex-shrink: 0;
      font-weight: 700;
      font-size: 13px;
    }

    .desc {
      font-size: 13px;
      color: var(--el-text-color-secondary);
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
