<script setup lang="ts">

/**
 * Git 命令速查 —— 纯前端静态数据：按场景分组的常用命令，
 * 支持搜索（命令/说明）、危险命令标红提示、单击复制
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
defineOptions({ name: "utility-git-cheat" });

interface Cmd {
  cmd: string
  desc: string
  danger?: boolean
}
interface Group {
  name: string
  items: Cmd[]
}

const GROUPS: Group[] = [
  {
    name: '仓库初始化',
    items: [
      { cmd: 'git init', desc: '在当前目录初始化仓库' },
      { cmd: 'git clone <url>', desc: '克隆远程仓库' },
      { cmd: 'git clone <url> -b <branch> --depth 1', desc: '浅克隆指定分支（只取最新一次提交）' },
      { cmd: 'git remote add origin <url>', desc: '关联远程仓库' },
      { cmd: 'git remote -v', desc: '查看远程地址' },
      { cmd: 'git remote set-url origin <url>', desc: '修改远程地址' },
    ],
  },
  {
    name: '日常提交',
    items: [
      { cmd: 'git status', desc: '查看工作区状态' },
      { cmd: 'git status -s', desc: '精简状态（M/A/??）' },
      { cmd: 'git add <file>', desc: '暂存指定文件' },
      { cmd: 'git add -A', desc: '暂存全部改动（含新增/删除）' },
      { cmd: 'git add -p', desc: '交互式逐块暂存' },
      { cmd: 'git commit -m "msg"', desc: '提交暂存区' },
      { cmd: 'git commit -am "msg"', desc: '跳过 add 直接提交已跟踪文件' },
      { cmd: 'git commit --amend --no-edit', desc: '追加到上一次提交且不改消息' },
      { cmd: 'git commit --amend -m "msg"', desc: '修改上一次提交信息' },
      { cmd: 'git push', desc: '推送当前分支' },
      { cmd: 'git push -u origin <branch>', desc: '首次推送并建立跟踪' },
      { cmd: 'git pull --rebase', desc: '拉取并以 rebase 方式合并（历史更线性）' },
    ],
  },
  {
    name: '分支管理',
    items: [
      { cmd: 'git branch', desc: '列出本地分支' },
      { cmd: 'git branch -a', desc: '列出本地+远程分支' },
      { cmd: 'git switch <branch>', desc: '切换分支（新语法）' },
      { cmd: 'git switch -c <branch>', desc: '新建并切换分支' },
      { cmd: 'git checkout -b <branch> origin/<branch>', desc: '基于远程分支建本地跟踪分支' },
      { cmd: 'git merge <branch>', desc: '把指定分支合并进当前分支' },
      { cmd: 'git merge --no-ff <branch>', desc: '禁用快进，保留合并提交' },
      { cmd: 'git rebase <branch>', desc: '把当前分支变基到指定分支' },
      { cmd: 'git rebase -i HEAD~3', desc: '交互式整理最近 3 次提交（squash/fixup/edit）' },
      { cmd: 'git branch -d <branch>', desc: '删除已合并分支' },
      { cmd: 'git branch -D <branch>', desc: '强制删除分支（未合并也删）', danger: true },
      { cmd: 'git push origin --delete <branch>', desc: '删除远程分支', danger: true },
    ],
  },
  {
    name: '查看历史',
    items: [
      { cmd: 'git log --oneline --graph --decorate -20', desc: '图形化最近 20 次提交' },
      { cmd: 'git log -p <file>', desc: '查看文件逐次改动' },
      { cmd: 'git log --author="名字" --since="1 week ago"', desc: '按作者与时间过滤' },
      { cmd: 'git show <commit>', desc: '查看某次提交详情' },
      { cmd: 'git diff', desc: '工作区 vs 暂存区差异' },
      { cmd: 'git diff --staged', desc: '暂存区 vs 上次提交差异' },
      { cmd: 'git diff <a>..<b> --stat', desc: '两提交间改动文件统计' },
      { cmd: 'git blame <file>', desc: '逐行显示最后修改者' },
      { cmd: 'git log -S "关键词"', desc: '搜索代码内容变化（pickaxe）' },
    ],
  },
  {
    name: '撤销与回退',
    items: [
      { cmd: 'git restore <file>', desc: '丢弃工作区改动（未暂存）' },
      { cmd: 'git restore --staged <file>', desc: '取消暂存（保留改动）' },
      { cmd: 'git reset --soft HEAD~1', desc: '撤销上次提交，改动回到暂存区' },
      { cmd: 'git reset --mixed HEAD~1', desc: '撤销提交与暂存，改动留在工作区' },
      { cmd: 'git reset --hard HEAD~1', desc: '撤销提交并丢弃全部改动', danger: true },
      { cmd: 'git revert <commit>', desc: '用新提交反向抵消某次提交（安全，适合已推送）' },
      { cmd: 'git stash', desc: '暂存当前改动' },
      { cmd: 'git stash list', desc: '查看暂存列表' },
      { cmd: 'git stash pop', desc: '恢复并删除最近一条暂存' },
      { cmd: 'git stash drop', desc: '丢弃最近一条暂存', danger: true },
      { cmd: 'git clean -fd', desc: '删除未跟踪文件与目录', danger: true },
      { cmd: 'git clean -fdx', desc: '连 .gitignore 忽略的文件一起删', danger: true },
    ],
  },
  {
    name: '冲突与排查',
    items: [
      { cmd: 'git mergetool', desc: '用外部工具解决冲突' },
      { cmd: 'git merge --abort', desc: '放弃本次合并，回到合并前' },
      { cmd: 'git rebase --abort', desc: '放弃本次变基' },
      { cmd: 'git rebase --continue', desc: '解决冲突后继续变基' },
      { cmd: 'git fsck --lost-found', desc: '找回悬空提交/blob（误删分支后）' },
      { cmd: 'git reflog', desc: '查看 HEAD 移动历史（补救 reset 的救命命令）' },
      { cmd: 'git checkout <hash> -- <file>', desc: '从历史版本恢复单个文件' },
      { cmd: 'git bisect start', desc: '二分查找引入 bug 的提交' },
    ],
  },
  {
    name: '标签与发布',
    items: [
      { cmd: 'git tag', desc: '列出标签' },
      { cmd: 'git tag -a v1.0.0 -m "release"', desc: '创建附注标签' },
      { cmd: 'git push origin <tag>', desc: '推送单个标签' },
      { cmd: 'git push --tags', desc: '推送全部标签' },
      { cmd: 'git describe --tags', desc: '显示最近标签与距离' },
    ],
  },
  {
    name: '配置与技巧',
    items: [
      { cmd: 'git config --global user.name "名字"', desc: '设置全局用户名' },
      { cmd: 'git config --global user.email "mail"', desc: '设置全局邮箱' },
      { cmd: 'git config --global core.autocrlf true', desc: 'Windows 换行自动转换' },
      { cmd: 'git config --global alias.st status', desc: '设置命令别名' },
      { cmd: 'git cherry-pick <commit>', desc: '把某次提交摘到当前分支' },
      { cmd: 'git worktree add ../dir <branch>', desc: '在另一目录检出分支（并行开发）' },
      { cmd: 'git submodule update --init --recursive', desc: '初始化并更新子模块' },
      { cmd: 'git archive -o out.zip HEAD', desc: '导出指定提交为压缩包（不含 .git）' },
      { cmd: 'git gc --prune=now', desc: '压缩仓库、清理不可达对象' },
      { cmd: 'git count-objects -vH', desc: '查看仓库体积构成' },
    ],
  },
]

const tab = ref('日常提交')
const keyword = ref('')

const filtered = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  if (!k) return GROUPS.find((g) => g.name === tab.value)!.items
  // 搜索模式跨组
  return GROUPS.flatMap((g) => g.items.filter((i) => i.cmd.toLowerCase().includes(k) || i.desc.toLowerCase().includes(k)))
})

const searching = computed(() => keyword.value.trim().length > 0)

function copy(item: Cmd): void {
  void navigator.clipboard
    .writeText(item.cmd)
    .then(() => ElMessage.success('已复制命令'))
}
</script>

<template>
  <div class="git-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <el-tabs v-model="tab" :class="{ dim: searching }">
            <el-tab-pane v-for="g in GROUPS" :key="g.name" :label="g.name" :name="g.name" />
          </el-tabs>
          <el-input v-model="keyword" placeholder="搜索命令或说明（跨分组）…" clearable style="width: 260px" />
        </div>
      </template>

      <div class="list selectable">
        <div v-for="item in filtered" :key="item.cmd" class="row" @click="copy(item)">
          <span class="cmd mono" :class="{ danger: item.danger }">{{ item.cmd }}</span>
          <span class="desc">
            {{ item.desc }}
            <el-tag v-if="item.danger" type="danger" size="small" effect="plain">危险</el-tag>
          </span>
        </div>
        <el-empty v-if="filtered.length === 0" description="无匹配命令" :image-size="60" />
      </div>
      <div class="tip">
        共 {{ filtered.length }} 条{{ searching ? '（搜索结果）' : '' }}；单击任意行复制命令。标红为不可逆或会丢改动的操作。
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.git-page {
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

  :deep(.dim .el-tabs__item) {
    opacity: 0.5;
  }
}

.list {
  flex: 1;
  min-height: 0;
  overflow: auto;

  .row {
    display: flex;
    align-items: flex-start;
    gap: 16px;
    padding: 8px 10px;
    border-bottom: 1px dashed var(--el-border-color-lighter);
    border-radius: 6px;
    cursor: pointer;

    &:hover {
      background: var(--el-fill-color);
    }

    .cmd {
      width: 340px;
      flex-shrink: 0;
      font-size: 13px;
      font-weight: 600;
      word-break: break-all;

      &.danger {
        color: var(--el-color-danger);
      }
    }

    .desc {
      font-size: 13px;
      color: var(--el-text-color-secondary);
      display: flex;
      align-items: center;
      gap: 8px;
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
