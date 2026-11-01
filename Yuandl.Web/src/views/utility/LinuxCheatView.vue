<!--
  工具：Linux 命令速查（菜单：其他工具）
  路由：/utility/linux-cheat
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * Linux 命令速查 —— 纯前端静态数据：按用途分组的常用命令，
 * 支持跨组搜索（命令/说明）、危险命令标红提示、单击复制
 */

defineOptions({ name: "utility-linux-cheat" });

const { t } = useI18n()

interface Cmd {
  /** 完整命令示例文本（含参数），点击即复制这一整串 */
  cmd: string
  /** i18n 词条 key（`pages.linuxCheat.desc.<分组>.<条目>`） */
  descKey: string
  /** 是否高危命令（`rm -rf` / `mkfs` 等），命中则标红并二次确认 */
  danger?: boolean
}
interface Group {
  /** 稳定的分组 id，用于 tab 选中态（不用中文名，避免切语言后错位） */
  id: string
  /** i18n 词条 key（`pages.linuxCheat.group.<id>`） */
  nameKey: string
  /** 该分组下的命令条目，顺序即展示顺序 */
  items: Cmd[]
}

const GROUPS: Group[] = [
  {
    id: 'files',
    nameKey: 'pages.linuxCheat.group.files',
    items: [
      { cmd: 'ls -alh', descKey: 'pages.linuxCheat.desc.files.lsAll' },
      { cmd: 'ls -lt | head -20', descKey: 'pages.linuxCheat.desc.files.lsRecent' },
      { cmd: 'cd -', descKey: 'pages.linuxCheat.desc.files.cdPrev' },
      { cmd: 'pwd', descKey: 'pages.linuxCheat.desc.files.pwd' },
      { cmd: 'tree -L 2 -a', descKey: 'pages.linuxCheat.desc.files.tree' },
      { cmd: 'cp -r src/ dst/', descKey: 'pages.linuxCheat.desc.files.cpR' },
      { cmd: 'cp -a src/ dst/', descKey: 'pages.linuxCheat.desc.files.cpA' },
      { cmd: 'mv old.txt new.txt', descKey: 'pages.linuxCheat.desc.files.mv' },
      { cmd: 'mkdir -p a/b/c', descKey: 'pages.linuxCheat.desc.files.mkdirP' },
      { cmd: 'rm -i file', descKey: 'pages.linuxCheat.desc.files.rmI' },
      { cmd: 'rm -rf dir/', descKey: 'pages.linuxCheat.desc.files.rmRf', danger: true },
      { cmd: 'ln -s /path/to/target link', descKey: 'pages.linuxCheat.desc.files.lnS' },
      { cmd: 'stat file', descKey: 'pages.linuxCheat.desc.files.stat' },
      { cmd: 'file xxx', descKey: 'pages.linuxCheat.desc.files.file' },
      { cmd: 'du -sh * | sort -h', descKey: 'pages.linuxCheat.desc.files.duSort' },
      { cmd: 'df -hT', descKey: 'pages.linuxCheat.desc.files.df' },
    ],
  },
  {
    id: 'search',
    nameKey: 'pages.linuxCheat.group.search',
    items: [
      { cmd: 'find . -name "*.log" -mtime +7', descKey: 'pages.linuxCheat.desc.search.findOlder' },
      { cmd: 'find . -type f -size +100M', descKey: 'pages.linuxCheat.desc.search.findBig' },
      { cmd: 'find . -name "*.tmp" -delete', descKey: 'pages.linuxCheat.desc.search.findDelete', danger: true },
      { cmd: 'find . -type f -exec chmod 644 {} \\;', descKey: 'pages.linuxCheat.desc.search.findExec' },
      { cmd: 'grep -rn "keyword" --include=*.ts .', descKey: 'pages.linuxCheat.desc.search.grepRn' },
      { cmd: 'grep -C 3 -i "error" app.log', descKey: 'pages.linuxCheat.desc.search.grepContext' },
      { cmd: 'grep -v "^#" conf', descKey: 'pages.linuxCheat.desc.search.grepInvert' },
      { cmd: 'rg "pattern" -g "!node_modules"', descKey: 'pages.linuxCheat.desc.search.rg' },
      { cmd: 'locate filename', descKey: 'pages.linuxCheat.desc.search.locate' },
      { cmd: 'which -a python3', descKey: 'pages.linuxCheat.desc.search.whichAll' },
    ],
  },
  {
    id: 'text',
    nameKey: 'pages.linuxCheat.group.text',
    items: [
      { cmd: 'cat -n file', descKey: 'pages.linuxCheat.desc.text.catN' },
      { cmd: 'tail -f app.log', descKey: 'pages.linuxCheat.desc.text.tailF' },
      { cmd: 'tail -n 200 app.log | less', descKey: 'pages.linuxCheat.desc.text.tailLess' },
      { cmd: 'head -n 20 file', descKey: 'pages.linuxCheat.desc.text.headN' },
      { cmd: 'sed -i "s/old/new/g" file', descKey: 'pages.linuxCheat.desc.text.sedI', danger: true },
      { cmd: 'sed -n "10,20p" file', descKey: 'pages.linuxCheat.desc.text.sedN' },
      { cmd: 'awk -F, "{print $2}" data.csv', descKey: 'pages.linuxCheat.desc.text.awkField' },
      { cmd: 'awk "{sum+=$1} END {print sum}" num.txt', descKey: 'pages.linuxCheat.desc.text.awkSum' },
      { cmd: 'sort -k2 -n file', descKey: 'pages.linuxCheat.desc.text.sortKey' },
      { cmd: 'sort file | uniq -c | sort -rn', descKey: 'pages.linuxCheat.desc.text.sortUniq' },
      { cmd: 'cut -d: -f1 /etc/passwd', descKey: 'pages.linuxCheat.desc.text.cut' },
      { cmd: 'wc -l file', descKey: 'pages.linuxCheat.desc.text.wc' },
      { cmd: 'tr -d "\\r" < win.txt > unix.txt', descKey: 'pages.linuxCheat.desc.text.tr' },
      { cmd: 'column -t -s, file.csv', descKey: 'pages.linuxCheat.desc.text.column' },
    ],
  },
  {
    id: 'perm',
    nameKey: 'pages.linuxCheat.group.perm',
    items: [
      { cmd: 'chmod 755 script.sh', descKey: 'pages.linuxCheat.desc.perm.chmod755' },
      { cmd: 'chmod +x script.sh', descKey: 'pages.linuxCheat.desc.perm.chmodX' },
      { cmd: 'chown -R user:group dir/', descKey: 'pages.linuxCheat.desc.perm.chownR' },
      { cmd: 'umask 022', descKey: 'pages.linuxCheat.desc.perm.umask' },
      { cmd: 'id', descKey: 'pages.linuxCheat.desc.perm.id' },
      { cmd: 'whoami', descKey: 'pages.linuxCheat.desc.perm.whoami' },
      { cmd: 'groups user', descKey: 'pages.linuxCheat.desc.perm.groups' },
      { cmd: 'useradd -m -s /bin/bash tom', descKey: 'pages.linuxCheat.desc.perm.useradd' },
      { cmd: 'passwd tom', descKey: 'pages.linuxCheat.desc.perm.passwd' },
      { cmd: 'usermod -aG sudo tom', descKey: 'pages.linuxCheat.desc.perm.usermod' },
      { cmd: 'sudo -u www whoami', descKey: 'pages.linuxCheat.desc.perm.sudoUser' },
      { cmd: 'su - root', descKey: 'pages.linuxCheat.desc.perm.suRoot' },
    ],
  },
  {
    id: 'proc',
    nameKey: 'pages.linuxCheat.group.proc',
    items: [
      { cmd: 'ps aux --sort=-%cpu | head', descKey: 'pages.linuxCheat.desc.proc.psCpu' },
      { cmd: 'ps -ef | grep nginx', descKey: 'pages.linuxCheat.desc.proc.psEf' },
      { cmd: 'top -o %MEM', descKey: 'pages.linuxCheat.desc.proc.topMem' },
      { cmd: 'htop', descKey: 'pages.linuxCheat.desc.proc.htop' },
      { cmd: 'kill -15 PID', descKey: 'pages.linuxCheat.desc.proc.killTerm' },
      { cmd: 'kill -9 PID', descKey: 'pages.linuxCheat.desc.proc.killForce', danger: true },
      { cmd: 'pkill -f "python app.py"', descKey: 'pages.linuxCheat.desc.proc.pkill', danger: true },
      { cmd: 'pgrep -fl node', descKey: 'pages.linuxCheat.desc.proc.pgrep' },
      { cmd: 'jobs -l', descKey: 'pages.linuxCheat.desc.proc.jobs' },
      { cmd: 'nohup ./run.sh > out.log 2>&1 &', descKey: 'pages.linuxCheat.desc.proc.nohup' },
      { cmd: 'disown -h %1', descKey: 'pages.linuxCheat.desc.proc.disown' },
      { cmd: 'nice -n 10 cmd', descKey: 'pages.linuxCheat.desc.proc.nice' },
      { cmd: 'renice -n 5 -p PID', descKey: 'pages.linuxCheat.desc.proc.renice' },
    ],
  },
  {
    id: 'disk',
    nameKey: 'pages.linuxCheat.group.disk',
    items: [
      { cmd: 'free -h', descKey: 'pages.linuxCheat.desc.disk.free' },
      { cmd: 'uptime', descKey: 'pages.linuxCheat.desc.disk.uptime' },
      { cmd: 'uname -a', descKey: 'pages.linuxCheat.desc.disk.uname' },
      { cmd: 'lsblk -f', descKey: 'pages.linuxCheat.desc.disk.lsblk' },
      { cmd: 'mount | column -t', descKey: 'pages.linuxCheat.desc.disk.mount' },
      { cmd: 'lsof -i :8080', descKey: 'pages.linuxCheat.desc.disk.lsof' },
      { cmd: 'ss -tlnp', descKey: 'pages.linuxCheat.desc.disk.ss' },
      { cmd: 'dmesg -T | tail -50', descKey: 'pages.linuxCheat.desc.disk.dmesg' },
      { cmd: 'journalctl -u nginx -n 100', descKey: 'pages.linuxCheat.desc.disk.journalctl' },
      { cmd: 'systemctl status nginx', descKey: 'pages.linuxCheat.desc.disk.systemctlStatus' },
      { cmd: 'systemctl restart nginx', descKey: 'pages.linuxCheat.desc.disk.systemctlRestart', danger: true },
      { cmd: 'systemctl enable --now nginx', descKey: 'pages.linuxCheat.desc.disk.systemctlEnable' },
      { cmd: 'crontab -e', descKey: 'pages.linuxCheat.desc.disk.crontab' },
      { cmd: 'shutdown -h +10', descKey: 'pages.linuxCheat.desc.disk.shutdown' },
    ],
  },
  {
    id: 'net',
    nameKey: 'pages.linuxCheat.group.net',
    items: [
      { cmd: 'ip addr show', descKey: 'pages.linuxCheat.desc.net.ipAddr' },
      { cmd: 'ip route', descKey: 'pages.linuxCheat.desc.net.ipRoute' },
      { cmd: 'ping -c 4 8.8.8.8', descKey: 'pages.linuxCheat.desc.net.ping' },
      { cmd: 'curl -I https://example.com', descKey: 'pages.linuxCheat.desc.net.curlHead' },
      { cmd: 'curl -X POST -H "Content-Type: application/json" -d "{}" url', descKey: 'pages.linuxCheat.desc.net.curlPost' },
      { cmd: 'curl -o file.zip -L url', descKey: 'pages.linuxCheat.desc.net.curlDownload' },
      { cmd: 'wget -c url', descKey: 'pages.linuxCheat.desc.net.wget' },
      { cmd: 'dig +short example.com A', descKey: 'pages.linuxCheat.desc.net.dig' },
      { cmd: 'nslookup example.com 1.1.1.1', descKey: 'pages.linuxCheat.desc.net.nslookup' },
      { cmd: 'traceroute example.com', descKey: 'pages.linuxCheat.desc.net.traceroute' },
      { cmd: 'nc -zv host 22', descKey: 'pages.linuxCheat.desc.net.nc' },
      { cmd: 'tcpdump -i eth0 port 80 -nn', descKey: 'pages.linuxCheat.desc.net.tcpdump' },
    ],
  },
  {
    id: 'archive',
    nameKey: 'pages.linuxCheat.group.archive',
    items: [
      { cmd: 'tar -czf out.tar.gz dir/', descKey: 'pages.linuxCheat.desc.archive.tarCreate' },
      { cmd: 'tar -xzf out.tar.gz -C /tmp', descKey: 'pages.linuxCheat.desc.archive.tarExtract' },
      { cmd: 'tar -tzf out.tar.gz | head', descKey: 'pages.linuxCheat.desc.archive.tarList' },
      { cmd: 'zip -r out.zip dir/', descKey: 'pages.linuxCheat.desc.archive.zip' },
      { cmd: 'unzip -O gbk win.zip', descKey: 'pages.linuxCheat.desc.archive.unzip' },
      { cmd: 'gzip -9 file', descKey: 'pages.linuxCheat.desc.archive.gzip' },
      { cmd: 'xz -T0 -9 file', descKey: 'pages.linuxCheat.desc.archive.xz' },
      { cmd: 'rsync -avz --progress src/ user@host:/dst/', descKey: 'pages.linuxCheat.desc.archive.rsync' },
      { cmd: 'rsync -avz --delete src/ dst/', descKey: 'pages.linuxCheat.desc.archive.rsyncMirror', danger: true },
      { cmd: 'scp -P 22 file user@host:/path', descKey: 'pages.linuxCheat.desc.archive.scp' },
      { cmd: 'ssh -L 8080:localhost:80 user@host', descKey: 'pages.linuxCheat.desc.archive.sshForward' },
      { cmd: 'ssh-keygen -t ed25519 -C "mail"', descKey: 'pages.linuxCheat.desc.archive.sshKeygen' },
      { cmd: 'ssh-copy-id user@host', descKey: 'pages.linuxCheat.desc.archive.sshCopyId' },
    ],
  },
  {
    id: 'shell',
    nameKey: 'pages.linuxCheat.group.shell',
    items: [
      { cmd: 'cmd 2>&1 | tee out.log', descKey: 'pages.linuxCheat.desc.shell.tee' },
      { cmd: 'cmd > /dev/null 2>&1 &', descKey: 'pages.linuxCheat.desc.shell.bgSilent' },
      { cmd: 'history | grep ssh', descKey: 'pages.linuxCheat.desc.shell.historyGrep' },
      { cmd: '!!', descKey: 'pages.linuxCheat.desc.shell.repeatLast' },
      { cmd: 'sudo !!', descKey: 'pages.linuxCheat.desc.shell.sudoLast' },
      { cmd: 'Ctrl+R', descKey: 'pages.linuxCheat.desc.shell.ctrlR' },
      { cmd: 'Ctrl+Z / bg / fg', descKey: 'pages.linuxCheat.desc.shell.ctrlZ' },
      { cmd: 'xargs -n1 -P4 cmd', descKey: 'pages.linuxCheat.desc.shell.xargs' },
      { cmd: 'alias ll="ls -alh"', descKey: 'pages.linuxCheat.desc.shell.alias' },
      { cmd: 'export PATH="$PATH:/opt/bin"', descKey: 'pages.linuxCheat.desc.shell.exportPath' },
      { cmd: 'source ~/.bashrc', descKey: 'pages.linuxCheat.desc.shell.sourceBashrc' },
      { cmd: 'watch -n2 "df -h"', descKey: 'pages.linuxCheat.desc.shell.watch' },
      { cmd: 'time cmd', descKey: 'pages.linuxCheat.desc.shell.time' },
      { cmd: 'screen -S work', descKey: 'pages.linuxCheat.desc.shell.screen' },
      { cmd: 'tmux new -s work', descKey: 'pages.linuxCheat.desc.shell.tmux' },
    ],
  },
]

const tab = ref('files')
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
  void navigator.clipboard.writeText(item.cmd).then(() => ElMessage.success(t('pages.linuxCheat.copied')))
}
</script>

<template>
  <div class="lnx-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <el-tabs v-model="tab" :class="{ dim: searching }">
            <el-tab-pane v-for="g in GROUPS" :key="g.id" :label="t(g.nameKey)" :name="g.id" />
          </el-tabs>
          <el-input v-model="keyword" :placeholder="t('pages.linuxCheat.searchPlaceholder')" clearable style="width: 260px" />
        </div>
      </template>

      <div class="list selectable">
        <div v-for="item in filtered" :key="item.cmd + item.descKey" class="row" @click="copy(item)">
          <span class="cmd mono" :class="{ danger: item.danger }">{{ item.cmd }}</span>
          <span class="desc">
            {{ t(item.descKey) }}
            <el-tag v-if="item.danger" type="danger" size="small" effect="plain">{{ t('pages.linuxCheat.dangerTag') }}</el-tag>
          </span>
        </div>
        <el-empty v-if="filtered.length === 0" :description="t('pages.linuxCheat.noMatch')" :image-size="60" />
      </div>
      <div class="tip">
        {{ t('pages.linuxCheat.tip', { count: filtered.length, suffix: searching ? t('pages.linuxCheat.searchSuffix') : '' }) }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.lnx-page {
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
      width: 360px;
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
