<!--
  工具：Git 命令速查（菜单：其他工具）
  路由：/utility/git-cheat
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * Git 命令速查 —— 纯前端静态数据：按场景分组的常用命令，
 * 支持搜索（命令/说明）、危险命令标红提示、单击复制
 */

defineOptions({ name: "utility-git-cheat" });

const { t } = useI18n()

/** 一条 Git 命令 */
interface Cmd {
  /** 可直接复制执行的命令原文（可能含 `<url>` 这类占位符） */
  cmd: string
  /** i18n 词条 key（`pages.gitCheat.desc.<分组>.<条目>`） */
  descKey: string
  /** 危险命令（reset --hard / push -f 等），标红并提示 */
  danger?: boolean
}
/** 一组同场景的命令 */
interface Group {
  /** 稳定的分组 id，用于 tab 选中态（不用中文名，避免切语言后错位） */
  id: string
  /** i18n 词条 key（`pages.gitCheat.group.<id>`） */
  nameKey: string
  /** 该分组下的命令，按常用度排序 */
  items: Cmd[]
}

const GROUPS: Group[] = [
  {
    id: 'init',
    nameKey: 'pages.gitCheat.group.init',
    items: [
      { cmd: 'git init', descKey: 'pages.gitCheat.desc.init.init' },
      { cmd: 'git clone <url>', descKey: 'pages.gitCheat.desc.init.clone' },
      { cmd: 'git clone <url> -b <branch> --depth 1', descKey: 'pages.gitCheat.desc.init.cloneShallow' },
      { cmd: 'git remote add origin <url>', descKey: 'pages.gitCheat.desc.init.remoteAdd' },
      { cmd: 'git remote -v', descKey: 'pages.gitCheat.desc.init.remoteList' },
      { cmd: 'git remote set-url origin <url>', descKey: 'pages.gitCheat.desc.init.remoteSetUrl' },
    ],
  },
  {
    id: 'daily',
    nameKey: 'pages.gitCheat.group.daily',
    items: [
      { cmd: 'git status', descKey: 'pages.gitCheat.desc.daily.status' },
      { cmd: 'git status -s', descKey: 'pages.gitCheat.desc.daily.statusShort' },
      { cmd: 'git add <file>', descKey: 'pages.gitCheat.desc.daily.add' },
      { cmd: 'git add -A', descKey: 'pages.gitCheat.desc.daily.addAll' },
      { cmd: 'git add -p', descKey: 'pages.gitCheat.desc.daily.addPatch' },
      { cmd: 'git commit -m "msg"', descKey: 'pages.gitCheat.desc.daily.commit' },
      { cmd: 'git commit -am "msg"', descKey: 'pages.gitCheat.desc.daily.commitAm' },
      { cmd: 'git commit --amend --no-edit', descKey: 'pages.gitCheat.desc.daily.commitAmendKeep' },
      { cmd: 'git commit --amend -m "msg"', descKey: 'pages.gitCheat.desc.daily.commitAmend' },
      { cmd: 'git push', descKey: 'pages.gitCheat.desc.daily.push' },
      { cmd: 'git push -u origin <branch>', descKey: 'pages.gitCheat.desc.daily.pushSetUpstream' },
      { cmd: 'git pull --rebase', descKey: 'pages.gitCheat.desc.daily.pullRebase' },
    ],
  },
  {
    id: 'branch',
    nameKey: 'pages.gitCheat.group.branch',
    items: [
      { cmd: 'git branch', descKey: 'pages.gitCheat.desc.branch.list' },
      { cmd: 'git branch -a', descKey: 'pages.gitCheat.desc.branch.listAll' },
      { cmd: 'git switch <branch>', descKey: 'pages.gitCheat.desc.branch.switch' },
      { cmd: 'git switch -c <branch>', descKey: 'pages.gitCheat.desc.branch.switchCreate' },
      { cmd: 'git checkout -b <branch> origin/<branch>', descKey: 'pages.gitCheat.desc.branch.checkoutTrack' },
      { cmd: 'git merge <branch>', descKey: 'pages.gitCheat.desc.branch.merge' },
      { cmd: 'git merge --no-ff <branch>', descKey: 'pages.gitCheat.desc.branch.mergeNoFf' },
      { cmd: 'git rebase <branch>', descKey: 'pages.gitCheat.desc.branch.rebase' },
      { cmd: 'git rebase -i HEAD~3', descKey: 'pages.gitCheat.desc.branch.rebaseInteractive' },
      { cmd: 'git branch -d <branch>', descKey: 'pages.gitCheat.desc.branch.delete' },
      { cmd: 'git branch -D <branch>', descKey: 'pages.gitCheat.desc.branch.deleteForce', danger: true },
      { cmd: 'git push origin --delete <branch>', descKey: 'pages.gitCheat.desc.branch.deleteRemote', danger: true },
    ],
  },
  {
    id: 'history',
    nameKey: 'pages.gitCheat.group.history',
    items: [
      { cmd: 'git log --oneline --graph --decorate -20', descKey: 'pages.gitCheat.desc.history.logGraph' },
      { cmd: 'git log -p <file>', descKey: 'pages.gitCheat.desc.history.logPatch' },
      { cmd: 'git log --author="name" --since="1 week ago"', descKey: 'pages.gitCheat.desc.history.logAuthor' },
      { cmd: 'git show <commit>', descKey: 'pages.gitCheat.desc.history.show' },
      { cmd: 'git diff', descKey: 'pages.gitCheat.desc.history.diff' },
      { cmd: 'git diff --staged', descKey: 'pages.gitCheat.desc.history.diffStaged' },
      { cmd: 'git diff <a>..<b> --stat', descKey: 'pages.gitCheat.desc.history.diffStat' },
      { cmd: 'git blame <file>', descKey: 'pages.gitCheat.desc.history.blame' },
      { cmd: 'git log -S "keyword"', descKey: 'pages.gitCheat.desc.history.logSearch' },
    ],
  },
  {
    id: 'undo',
    nameKey: 'pages.gitCheat.group.undo',
    items: [
      { cmd: 'git restore <file>', descKey: 'pages.gitCheat.desc.undo.restore' },
      { cmd: 'git restore --staged <file>', descKey: 'pages.gitCheat.desc.undo.restoreStaged' },
      { cmd: 'git reset --soft HEAD~1', descKey: 'pages.gitCheat.desc.undo.resetSoft' },
      { cmd: 'git reset --mixed HEAD~1', descKey: 'pages.gitCheat.desc.undo.resetMixed' },
      { cmd: 'git reset --hard HEAD~1', descKey: 'pages.gitCheat.desc.undo.resetHard', danger: true },
      { cmd: 'git revert <commit>', descKey: 'pages.gitCheat.desc.undo.revert' },
      { cmd: 'git stash', descKey: 'pages.gitCheat.desc.undo.stash' },
      { cmd: 'git stash list', descKey: 'pages.gitCheat.desc.undo.stashList' },
      { cmd: 'git stash pop', descKey: 'pages.gitCheat.desc.undo.stashPop' },
      { cmd: 'git stash drop', descKey: 'pages.gitCheat.desc.undo.stashDrop', danger: true },
      { cmd: 'git clean -fd', descKey: 'pages.gitCheat.desc.undo.clean', danger: true },
      { cmd: 'git clean -fdx', descKey: 'pages.gitCheat.desc.undo.cleanAll', danger: true },
    ],
  },
  {
    id: 'conflict',
    nameKey: 'pages.gitCheat.group.conflict',
    items: [
      { cmd: 'git mergetool', descKey: 'pages.gitCheat.desc.conflict.mergetool' },
      { cmd: 'git merge --abort', descKey: 'pages.gitCheat.desc.conflict.mergeAbort' },
      { cmd: 'git rebase --abort', descKey: 'pages.gitCheat.desc.conflict.rebaseAbort' },
      { cmd: 'git rebase --continue', descKey: 'pages.gitCheat.desc.conflict.rebaseContinue' },
      { cmd: 'git fsck --lost-found', descKey: 'pages.gitCheat.desc.conflict.fsck' },
      { cmd: 'git reflog', descKey: 'pages.gitCheat.desc.conflict.reflog' },
      { cmd: 'git checkout <hash> -- <file>', descKey: 'pages.gitCheat.desc.conflict.checkoutFile' },
      { cmd: 'git bisect start', descKey: 'pages.gitCheat.desc.conflict.bisect' },
    ],
  },
  {
    id: 'tag',
    nameKey: 'pages.gitCheat.group.tag',
    items: [
      { cmd: 'git tag', descKey: 'pages.gitCheat.desc.tag.list' },
      { cmd: 'git tag -a v1.0.0 -m "release"', descKey: 'pages.gitCheat.desc.tag.annotated' },
      { cmd: 'git push origin <tag>', descKey: 'pages.gitCheat.desc.tag.pushOne' },
      { cmd: 'git push --tags', descKey: 'pages.gitCheat.desc.tag.pushAll' },
      { cmd: 'git describe --tags', descKey: 'pages.gitCheat.desc.tag.describe' },
    ],
  },
  {
    id: 'config',
    nameKey: 'pages.gitCheat.group.config',
    items: [
      { cmd: 'git config --global user.name "name"', descKey: 'pages.gitCheat.desc.config.userName' },
      { cmd: 'git config --global user.email "mail"', descKey: 'pages.gitCheat.desc.config.userEmail' },
      { cmd: 'git config --global core.autocrlf true', descKey: 'pages.gitCheat.desc.config.autocrlf' },
      { cmd: 'git config --global alias.st status', descKey: 'pages.gitCheat.desc.config.alias' },
      { cmd: 'git cherry-pick <commit>', descKey: 'pages.gitCheat.desc.config.cherryPick' },
      { cmd: 'git worktree add ../dir <branch>', descKey: 'pages.gitCheat.desc.config.worktree' },
      { cmd: 'git submodule update --init --recursive', descKey: 'pages.gitCheat.desc.config.submodule' },
      { cmd: 'git archive -o out.zip HEAD', descKey: 'pages.gitCheat.desc.config.archive' },
      { cmd: 'git gc --prune=now', descKey: 'pages.gitCheat.desc.config.gc' },
      { cmd: 'git count-objects -vH', descKey: 'pages.gitCheat.desc.config.countObjects' },
    ],
  },
]

const tab = ref('daily')
const keyword = ref('')

const filtered = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  if (!k) return GROUPS.find((g) => g.id === tab.value)!.items
  // 搜索模式跨组
  return GROUPS.flatMap((g) =>
    g.items.filter(
      (i) => i.cmd.toLowerCase().includes(k) || t(i.descKey).toLowerCase().includes(k),
    ),
  )
})

const searching = computed(() => keyword.value.trim().length > 0)

/** 复制内容。 */
function copy(item: Cmd): void {
  void navigator.clipboard
    .writeText(item.cmd)
    .then(() => ElMessage.success(t('pages.gitCheat.copied')))
}
</script>

<template>
  <div class="git-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <el-tabs v-model="tab" :class="{ dim: searching }">
            <el-tab-pane v-for="g in GROUPS" :key="g.id" :label="t(g.nameKey)" :name="g.id" />
          </el-tabs>
          <el-input v-model="keyword" :placeholder="t('pages.gitCheat.searchPlaceholder')" clearable style="width: 260px" />
        </div>
      </template>

      <div class="list selectable">
        <div v-for="item in filtered" :key="item.cmd" class="row" @click="copy(item)">
          <span class="cmd mono" :class="{ danger: item.danger }">{{ item.cmd }}</span>
          <span class="desc">
            {{ t(item.descKey) }}
            <el-tag v-if="item.danger" type="danger" size="small" effect="plain">{{ t('pages.gitCheat.dangerTag') }}</el-tag>
          </span>
        </div>
        <el-empty v-if="filtered.length === 0" :description="t('pages.gitCheat.noMatch')" :image-size="60" />
      </div>
      <div class="tip">
        {{ t('pages.gitCheat.tip', { count: filtered.length, suffix: searching ? t('pages.gitCheat.searchSuffix') : '' }) }}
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
    // 🔴 min-width: 0 —— 英文分组名比中文长得多，flex 项默认的
    //    `min-width: auto` 会让 tabs 撑破容器、把搜索框挤成 0 宽。
    //    归零后 tabs 自己收缩，element-plus 渲染左右滚动箭头。
    min-width: 0;

    .el-tabs__header {
      margin-bottom: 0;
    }
  }

  :deep(.el-input) {
    flex-shrink: 0;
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
      font-size: var(--ydl-font-xs);
      font-weight: 600;
      word-break: break-all;

      &.danger {
        color: var(--el-color-danger);
      }
    }

    .desc {
      font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
}
</style>
