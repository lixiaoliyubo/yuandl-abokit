<script setup lang="ts">

/**
 * Linux 命令速查 —— 纯前端静态数据：按用途分组的常用命令，
 * 支持跨组搜索（命令/说明）、危险命令标红提示、单击复制
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
defineOptions({ name: "utility-linux-cheat" });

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
    name: '文件与目录',
    items: [
      { cmd: 'ls -alh', desc: '列出全部文件（含隐藏），人类可读体积' },
      { cmd: 'ls -lt | head -20', desc: '按修改时间倒序看最近改动的 20 项' },
      { cmd: 'cd -', desc: '回到上一个工作目录' },
      { cmd: 'pwd', desc: '显示当前绝对路径' },
      { cmd: 'tree -L 2 -a', desc: '树形展示两层目录（含隐藏）' },
      { cmd: 'cp -r src/ dst/', desc: '递归复制目录' },
      { cmd: 'cp -a src/ dst/', desc: '保留权限/时间戳/链接的归档复制' },
      { cmd: 'mv old.txt new.txt', desc: '移动或重命名' },
      { cmd: 'mkdir -p a/b/c', desc: '递归创建多级目录' },
      { cmd: 'rm -i file', desc: '删除前逐个确认', },
      { cmd: 'rm -rf dir/', desc: '递归强制删除目录（不可恢复）', danger: true },
      { cmd: 'ln -s /path/to/target link', desc: '创建软链接' },
      { cmd: 'stat file', desc: '查看 inode、权限、三个时间戳' },
      { cmd: 'file xxx', desc: '按内容魔数判断真实文件类型' },
      { cmd: 'du -sh * | sort -h', desc: '按体积排序当前目录各项占用' },
      { cmd: 'df -hT', desc: '查看各分区使用率与文件系统类型' },
    ],
  },
  {
    name: '查找与搜索',
    items: [
      { cmd: 'find . -name "*.log" -mtime +7', desc: '查找 7 天前修改的日志' },
      { cmd: 'find . -type f -size +100M', desc: '找出大于 100MB 的文件' },
      { cmd: 'find . -name "*.tmp" -delete', desc: '查找并删除临时文件', danger: true },
      { cmd: 'find . -type f -exec chmod 644 {} \\;', desc: '批量改权限（\\; 为结束符）' },
      { cmd: 'grep -rn "keyword" --include=*.ts .', desc: '递归搜索并限定文件类型' },
      { cmd: 'grep -C 3 -i "error" app.log', desc: '忽略大小写并显示上下 3 行' },
      { cmd: 'grep -v "^#" conf', desc: '排除注释行' },
      { cmd: 'rg "pattern" -g "!node_modules"', desc: 'ripgrep 高速搜索（需安装 rg）' },
      { cmd: 'locate filename', desc: '从数据库秒查路径（先 updatedb）' },
      { cmd: 'which -a python3', desc: '查看命令的所有可执行路径' },
    ],
  },
  {
    name: '文本处理',
    items: [
      { cmd: 'cat -n file', desc: '带行号输出' },
      { cmd: 'tail -f app.log', desc: '实时跟踪日志末尾' },
      { cmd: 'tail -n 200 app.log | less', desc: '看最后 200 行并可分页搜索' },
      { cmd: 'head -n 20 file', desc: '查看前 20 行' },
      { cmd: 'sed -i "s/old/new/g" file', desc: '原地全局替换（先备份更稳妥）', danger: true },
      { cmd: 'sed -n "10,20p" file', desc: '打印第 10–20 行' },
      { cmd: 'awk -F, "{print $2}" data.csv', desc: '按逗号分列取第二列' },
      { cmd: 'awk "{sum+=$1} END {print sum}" num.txt', desc: '对第一列求和' },
      { cmd: 'sort -k2 -n file', desc: '按第二列数值排序' },
      { cmd: 'sort file | uniq -c | sort -rn', desc: '统计重复行并按次数倒序' },
      { cmd: 'cut -d: -f1 /etc/passwd', desc: '按冒号切分取第一列' },
      { cmd: 'wc -l file', desc: '统计行数' },
      { cmd: 'tr -d "\\r" < win.txt > unix.txt', desc: '去掉 Windows 换行符的 CR' },
      { cmd: 'column -t -s, file.csv', desc: '把 CSV 对齐成表格' },
    ],
  },
  {
    name: '权限与用户',
    items: [
      { cmd: 'chmod 755 script.sh', desc: '属主读写执行，其他读执行' },
      { cmd: 'chmod +x script.sh', desc: '增加可执行位' },
      { cmd: 'chown -R user:group dir/', desc: '递归改属主与属组' },
      { cmd: 'umask 022', desc: '设置新建文件默认权限掩码' },
      { cmd: 'id', desc: '查看当前用户 uid/gid 与所属组' },
      { cmd: 'whoami', desc: '显示当前用户名' },
      { cmd: 'groups user', desc: '查看用户所属组' },
      { cmd: 'useradd -m -s /bin/bash tom', desc: '新建用户并建家目录' },
      { cmd: 'passwd tom', desc: '修改用户密码' },
      { cmd: 'usermod -aG sudo tom', desc: '把用户追加到 sudo 组（需重新登录生效）' },
      { cmd: 'sudo -u www whoami', desc: '以指定用户身份执行命令' },
      { cmd: 'su - root', desc: '切换为 root 并加载其环境' },
    ],
  },
  {
    name: '进程与作业',
    items: [
      { cmd: 'ps aux --sort=-%cpu | head', desc: '按 CPU 占用倒序看前 10 进程' },
      { cmd: 'ps -ef | grep nginx', desc: '查找 nginx 相关进程' },
      { cmd: 'top -o %MEM', desc: '按内存占用排序的实时监控' },
      { cmd: 'htop', desc: '更友好的交互式进程管理器' },
      { cmd: 'kill -15 PID', desc: '发送 SIGTERM 优雅退出' },
      { cmd: 'kill -9 PID', desc: '强制杀死进程（不给清理机会）', danger: true },
      { cmd: 'pkill -f "python app.py"', desc: '按完整命令行匹配杀进程', danger: true },
      { cmd: 'pgrep -fl node', desc: '按名称列出进程 PID 与命令行' },
      { cmd: 'jobs -l', desc: '查看当前 shell 的后台作业' },
      { cmd: 'nohup ./run.sh > out.log 2>&1 &', desc: '脱离终端后台运行并合并日志' },
      { cmd: 'disown -h %1', desc: '让作业忽略 SIGHUP，退出终端不被杀' },
      { cmd: 'nice -n 10 cmd', desc: '以较低优先级启动' },
      { cmd: 'renice -n 5 -p PID', desc: '调整已运行进程的优先级' },
    ],
  },
  {
    name: '磁盘与系统',
    items: [
      { cmd: 'free -h', desc: '查看内存与 swap 用量' },
      { cmd: 'uptime', desc: '运行时长与 1/5/15 分钟负载' },
      { cmd: 'uname -a', desc: '内核版本与架构信息' },
      { cmd: 'lsblk -f', desc: '查看块设备、分区与文件系统' },
      { cmd: 'mount | column -t', desc: '查看已挂载文件系统' },
      { cmd: 'lsof -i :8080', desc: '查哪个进程占用了 8080 端口' },
      { cmd: 'ss -tlnp', desc: '查看监听中的 TCP 端口与进程（替代 netstat）' },
      { cmd: 'dmesg -T | tail -50', desc: '带时间戳看内核环形缓冲末 50 行' },
      { cmd: 'journalctl -u nginx -n 100', desc: '查看 systemd 服务最近 100 条日志' },
      { cmd: 'systemctl status nginx', desc: '查看服务状态' },
      { cmd: 'systemctl restart nginx', desc: '重启服务（会中断当前连接）', danger: true },
      { cmd: 'systemctl enable --now nginx', desc: '设为开机自启并立即启动' },
      { cmd: 'crontab -e', desc: '编辑当前用户的定时任务' },
      { cmd: 'shutdown -h +10', desc: '10 分钟后关机' },
    ],
  },
  {
    name: '网络',
    items: [
      { cmd: 'ip addr show', desc: '查看网卡与 IP（替代 ifconfig）' },
      { cmd: 'ip route', desc: '查看路由表' },
      { cmd: 'ping -c 4 8.8.8.8', desc: '发 4 个 ICMP 包测试连通' },
      { cmd: 'curl -I https://example.com', desc: '只看响应头' },
      { cmd: 'curl -X POST -H "Content-Type: application/json" -d "{}" url', desc: '发送 JSON POST 请求' },
      { cmd: 'curl -o file.zip -L url', desc: '下载并跟随重定向' },
      { cmd: 'wget -c url', desc: '断点续传下载' },
      { cmd: 'dig +short example.com A', desc: '查 A 记录（简洁输出）' },
      { cmd: 'nslookup example.com 1.1.1.1', desc: '指定 DNS 服务器查询' },
      { cmd: 'traceroute example.com', desc: '逐跳追踪路由' },
      { cmd: 'nc -zv host 22', desc: '探测目标端口是否开放' },
      { cmd: 'tcpdump -i eth0 port 80 -nn', desc: '抓 80 端口流量（需 root）' },
    ],
  },
  {
    name: '压缩与传输',
    items: [
      { cmd: 'tar -czf out.tar.gz dir/', desc: '打 gzip 压缩包' },
      { cmd: 'tar -xzf out.tar.gz -C /tmp', desc: '解压到指定目录' },
      { cmd: 'tar -tzf out.tar.gz | head', desc: '不解压先看包内清单' },
      { cmd: 'zip -r out.zip dir/', desc: '打包 zip（保留结构）' },
      { cmd: 'unzip -O gbk win.zip', desc: '解决 Windows zip 中文乱码' },
      { cmd: 'gzip -9 file', desc: '最高压缩比压缩单文件' },
      { cmd: 'xz -T0 -9 file', desc: '多线程最高压缩比（慢）' },
      { cmd: 'rsync -avz --progress src/ user@host:/dst/', desc: '增量同步到远程（末尾斜杠很关键）' },
      { cmd: 'rsync -avz --delete src/ dst/', desc: '镜像同步（删除目标多余文件）', danger: true },
      { cmd: 'scp -P 22 file user@host:/path', desc: '走 SSH 复制文件' },
      { cmd: 'ssh -L 8080:localhost:80 user@host', desc: '本地端口转发（8080→远端 80）' },
      { cmd: 'ssh-keygen -t ed25519 -C "mail"', desc: '生成 Ed25519 密钥对' },
      { cmd: 'ssh-copy-id user@host', desc: '把公钥装到远端实现免密登录' },
    ],
  },
  {
    name: 'Shell 技巧',
    items: [
      { cmd: 'cmd 2>&1 | tee out.log', desc: '合并 stdout/stderr 并同时写文件与屏幕' },
      { cmd: 'cmd > /dev/null 2>&1 &', desc: '静默后台执行' },
      { cmd: 'history | grep ssh', desc: '搜索命令历史' },
      { cmd: '!!', desc: '重复上一条命令' },
      { cmd: 'sudo !!', desc: '用 sudo 重跑上一条命令' },
      { cmd: 'Ctrl+R', desc: '反向增量搜索历史命令' },
      { cmd: 'Ctrl+Z / bg / fg', desc: '挂起作业 → 转后台 → 拉回前台' },
      { cmd: 'xargs -n1 -P4 cmd', desc: '每次传 1 个参数、4 路并行执行' },
      { cmd: 'alias ll="ls -alh"', desc: '定义别名（写入 ~/.bashrc 持久化）' },
      { cmd: 'export PATH="$PATH:/opt/bin"', desc: '临时追加 PATH' },
      { cmd: 'source ~/.bashrc', desc: '重新加载配置（当前 shell 生效）' },
      { cmd: 'watch -n2 "df -h"', desc: '每 2 秒刷新执行一次命令' },
      { cmd: 'time cmd', desc: '统计命令实际/用户/系统耗时' },
      { cmd: 'screen -S work', desc: '新建会话（断连后可 screen -r work 恢复）' },
      { cmd: 'tmux new -s work', desc: '新建 tmux 会话（更现代的分屏方案）' },
    ],
  },
]

const tab = ref('文件与目录')
const keyword = ref('')

const filtered = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  if (!k) return GROUPS.find((g) => g.name === tab.value)!.items
  // 搜索模式跨组
  return GROUPS.flatMap((g) =>
    g.items.filter((i) => i.cmd.toLowerCase().includes(k) || i.desc.toLowerCase().includes(k)),
  )
})

const searching = computed(() => keyword.value.trim().length > 0)

function copy(item: Cmd): void {
  void navigator.clipboard.writeText(item.cmd).then(() => ElMessage.success('已复制命令'))
}
</script>

<template>
  <div class="lnx-page">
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
        <div v-for="item in filtered" :key="item.cmd + item.desc" class="row" @click="copy(item)">
          <span class="cmd mono" :class="{ danger: item.danger }">{{ item.cmd }}</span>
          <span class="desc">
            {{ item.desc }}
            <el-tag v-if="item.danger" type="danger" size="small" effect="plain">危险</el-tag>
          </span>
        </div>
        <el-empty v-if="filtered.length === 0" description="无匹配命令" :image-size="60" />
      </div>
      <div class="tip">
        共 {{ filtered.length }} 条{{ searching ? '（搜索结果）' : '' }}；单击任意行复制命令。标红为不可逆或可能中断服务的操作。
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
      width: 360px;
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
