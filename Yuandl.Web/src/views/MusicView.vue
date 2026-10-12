<template>
  <div class="music-page">
    <!-- 顶部：当前播放 -->
    <el-card shadow="never" class="now-playing">
      <div class="now-playing-row">
        <div class="now-info">
          <div class="now-title">
            <el-icon class="note-icon"><Headset /></el-icon>
            <span class="name">{{ state.active ? state.songName : '未在播放' }}</span>
            <span v-if="state.active && state.author" class="author">— {{ state.author }}</span>
          </div>
          <div class="now-lyric">{{ state.hasLyric ? state.lyricLine : (state.active ? '暂无歌词' : '从下方列表选一首开始播放') }}</div>
        </div>
        <div class="now-actions">
          <el-tooltip content="桌面歌词"><el-button :type="state.lyricVisible ? 'primary' : 'default'" circle @click="onToggleLyric"><el-icon><ChatLineSquare /></el-icon></el-button></el-tooltip>
          <el-tooltip content="小窗口播放"><el-button :type="state.miniVisible ? 'primary' : 'default'" circle @click="onToggleMini"><el-icon><Monitor /></el-icon></el-button></el-tooltip>
          <el-tooltip content="导入本地音乐"><el-button circle @click="onImport"><el-icon><FolderOpened /></el-icon></el-button></el-tooltip>
          <el-tooltip content="添加歌曲地址"><el-button circle @click="cloudVisible = true"><el-icon><Link /></el-icon></el-button></el-tooltip>
        </div>
      </div>
    </el-card>

    <div class="main-area">
      <!-- 左：菜单 -->
      <el-card shadow="never" class="menu-card">
        <el-menu :default-active="String(activeMenu)" @select="onMenuSelect">
          <el-menu-item v-for="m in menus" :key="m.id" :index="String(m.id)">
            <el-icon><component :is="m.icon" /></el-icon>
            <span>{{ m.name }}</span>
            <span class="menu-count">{{ menuCount(m.panel) }}</span>
          </el-menu-item>
        </el-menu>
      </el-card>

      <!-- 右：本地歌单（全部 / 我喜欢 / 本地音乐 / 下载列表 四种筛选视图） -->
      <el-card v-if="!isCloudPanel" shadow="never" class="list-card">
        <template #header>
          <div class="list-header">
            <span>{{ activeMenuName }}<span class="list-sub">{{ items.length }} 首</span></span>
            <el-button type="primary" size="small" :icon="VideoPlay" :disabled="items.length === 0" @click="onPlayAll">播放全部</el-button>
          </div>
        </template>
        <el-table
          :data="items"
          height="100%"
          highlight-current-row
          empty-text="列表为空（右上角可导入本地音乐 / 添加歌曲地址）"
          @row-dblclick="onRowDblClick"
        >
          <el-table-column label="#" width="52" align="center">
            <template #default="{ $index }">
              <el-icon v-if="isCurrent(items[$index].id)" class="playing-icon"><VideoPlay /></el-icon>
              <span v-else class="row-index">{{ $index + 1 }}</span>
            </template>
          </el-table-column>
          <el-table-column prop="songName" label="歌曲" min-width="180" show-overflow-tooltip>
            <template #default="{ row }">
              <span :class="{ 'current-song': isCurrent(row.id) }">{{ row.songName }}</span>
            </template>
          </el-table-column>
          <el-table-column prop="author" label="歌手" min-width="120" show-overflow-tooltip />
          <el-table-column prop="formatSongTime" label="时长" width="80" align="center" />
          <el-table-column label="操作" width="110" align="center" fixed="right">
            <template #default="{ row }">
              <RowActionMenu
                :items="[
                  { command: 'play', label: isCurrent(row.id) && state.playing ? '停止' : '播放', icon: isCurrent(row.id) && state.playing ? VideoPause : VideoPlay },
                  { command: 'enqueue', label: '加入待播', icon: Plus },
                  { command: 'like', label: row.isLike ? '取消喜欢' : '喜欢', icon: Star, danger: row.isLike },
                  { command: 'lyric', label: row.lyric ? '编辑歌词' : '添加歌词', icon: Document },
                  { command: 'folder', label: '打开所在文件夹', icon: Folder, disabled: !row.localSongUrl },
                  { command: 'delete', label: '删除', icon: Delete, danger: true, divided: true },
                ]"
                @command="(c: string) => onRowCommand(c, row)"
              />
            </template>
          </el-table-column>
        </el-table>
      </el-card>

      <!--
        右：云音乐（在线搜索面板）
        与左边四项不是同一类：那是本地歌库的筛选视图，这里是**在线搜索入口**。
        播放链路 换直链 → 下载 → 落库 全在宿主，本页只发平台歌曲 Id。
      -->
      <el-card v-else shadow="never" class="cloud-card">
        <template #header>
          <div class="cloud-header">
            <span>
              云音乐
              <span class="list-sub">{{ cloudSubtitle }}</span>
            </span>
            <el-button v-if="cloudConfigured" size="small" text @click="goCloudSettings">接口设置</el-button>
          </div>
        </template>

        <!-- 未配置：整块换成引导（不给输入框，免得让人以为能搜） -->
        <el-empty v-if="!cloudConfigured" class="cloud-guide" :image-size="100" description="还没有配置云音乐 API 接口地址">
          <div class="cloud-guide-tip">
            云音乐需要一个提供 <code>/api/search?keyword=&amp;page=</code> 的搜索服务，接口地址在「设置 → 云音乐」里填写。
          </div>
          <el-button type="primary" @click="goCloudSettings">前往设置</el-button>
        </el-empty>

        <template v-else>
          <div class="cloud-toolbar">
            <div class="cloud-search">
              <el-input
                v-model="cloudKeyword"
                placeholder="搜索歌曲 / 歌手 / 专辑，回车开始"
                clearable
                :prefix-icon="Search"
                :disabled="cloudLoading"
                @keyup.enter="onCloudSearch(1)"
              />
              <el-button type="primary" :icon="Search" :loading="cloudLoading" @click="onCloudSearch(1)">搜索</el-button>
            </div>

            <!-- 分页：服务端固定每页 10 条，翻页只能靠 page；范围以 totalPages 为准 -->
            <div v-if="cloudSearchedKeyword" class="cloud-pager">
              <el-button size="small" :disabled="cloudLoading || cloudPage <= 1" @click="onCloudSearch(cloudPage - 1)">
                上一页
              </el-button>
              <span class="cloud-pager__text">{{ cloudPage }} / {{ cloudTotalPages }}</span>
              <el-button
                size="small"
                :disabled="cloudLoading || cloudPage >= cloudTotalPages"
                @click="onCloudSearch(cloudPage + 1)"
              >
                下一页
              </el-button>
            </div>

            <span class="cloud-spacer" />
            <span v-if="cloudSearchedKeyword" class="cloud-hint">
              本页 {{ cloudSongs.length }} 首<template v-if="cloudPlayableCount < cloudSongs.length">
                （{{ cloudSongs.length - cloudPlayableCount }} 首无直链）</template
              >
            </span>
          </div>

          <el-alert v-if="cloudSearchError" class="cloud-notice" type="error" :closable="false" show-icon>
            <template #title>{{ cloudSearchError }}</template>
            <template #default>检查「设置 → 云音乐」里的接口地址是否可用，或稍后重试。</template>
          </el-alert>

          <el-table
            v-loading="cloudLoading"
            :data="cloudSongs"
            height="100%"
            highlight-current-row
            :empty-text="cloudEmptyText"
            @row-dblclick="onCloudRowDblClick"
          >
            <el-table-column label="#" width="52" align="center">
              <template #default="{ $index }">
                <el-icon v-if="isCloudCurrent(cloudSongs[$index])" class="playing-icon"><VideoPlay /></el-icon>
                <span v-else class="row-index">{{ $index + 1 }}</span>
              </template>
            </el-table-column>
            <el-table-column label="歌曲" min-width="200" show-overflow-tooltip>
              <template #default="{ row }">
                <div class="cloud-song">
                  <el-image class="cloud-song__cover" :src="row.coverUrl || undefined" fit="cover" lazy>
                    <template #error>
                      <div class="cloud-song__cover-fallback"><el-icon><Headset /></el-icon></div>
                    </template>
                  </el-image>
                  <span class="cloud-song__name" :class="{ 'current-song': isCloudCurrent(row) }">{{ row.title }}</span>
                  <el-tag v-if="!row.playable" size="small" type="warning" effect="plain">无直链</el-tag>
                </div>
              </template>
            </el-table-column>
            <el-table-column prop="artist" label="歌手" min-width="120" show-overflow-tooltip />
            <el-table-column prop="album" label="专辑" min-width="130" show-overflow-tooltip />
            <!--
              行内恰好两个动作 → 按钮组（项目操作列规范）。
              🔴 宽度 184 是算出来的不是拍的：EP 的 el-button-group 在表格里是 inline-block
              （不是 inline-flex），cell 又是 white-space:normal —— 列宽 170 时内容区只剩 146px，
              而两个按钮（播放 64 + 加入待播 88 - 1px 共享边框 = 151px）放不下就**竖着摞**了。
              151 + 24(单元格左右 padding) = 175，取 184 留出缩放的余量。
            -->
            <el-table-column label="操作" width="184" align="center" fixed="right">
              <template #default="{ row, $index }">
                <el-button-group class="cloud-actions">
                  <el-button
                    size="small"
                    :type="cloudRowPlaying(row) ? 'danger' : 'primary'"
                    :icon="cloudRowPlaying(row) ? VideoPause : VideoPlay"
                    :loading="cloudBusyIndex === $index && cloudBusyAction === 'play'"
                    :disabled="!row.playable || (cloudBusyIndex !== -1 && cloudBusyIndex !== $index)"
                    @click="onCloudPlay(row, false, $index)"
                  >
                    {{ cloudRowPlaying(row) ? '停止' : '播放' }}
                  </el-button>
                  <el-button
                    size="small"
                    :icon="Plus"
                    :loading="cloudBusyIndex === $index && cloudBusyAction === 'enqueue'"
                    :disabled="!row.playable || (cloudBusyIndex !== -1 && cloudBusyIndex !== $index)"
                    @click="onCloudPlay(row, true, $index)"
                  >
                    加入待播
                  </el-button>
                </el-button-group>
              </template>
            </el-table-column>
          </el-table>
        </template>
      </el-card>
    </div>

    <!-- 底部控制条 -->
    <el-card shadow="never" class="control-bar">
      <!-- 正在播放：歌曲信息 + 当前歌词行（用户 2026-10-11 需求：主窗进度条区域也显示；无歌词显示占位文案） -->
      <div v-if="state.active" class="now-playing-row">
        <span class="np-title">{{ state.songName }}<template v-if="state.author"> — {{ state.author }}</template></span>
        <span class="np-lyric" :class="{ 'np-lyric-none': !state.hasLyric }">{{ state.hasLyric ? state.lyricLine : '暂无歌词' }}</span>
      </div>
      <div class="control-row">
        <div class="control-buttons">
          <el-button circle text @click="hostApi.music.previous()"><el-icon><ArrowLeft /></el-icon></el-button>
          <el-button circle type="primary" @click="hostApi.music.togglePlay()">
            <el-icon><VideoPause v-if="state.playing" /><VideoPlay v-else /></el-icon>
          </el-button>
          <el-button circle text @click="hostApi.music.next()"><el-icon><ArrowRight /></el-icon></el-button>
          <el-tooltip :content="modeText">
            <el-button circle text @click="hostApi.music.cycleMode()"><el-icon><component :is="modeIcon" /></el-icon></el-button>
          </el-tooltip>
        </div>
        <div class="control-progress">
          <span class="time-text">{{ formatTime(state.positionSeconds) }}</span>
          <el-slider
            v-model="sliderValue"
            :max="sliderMax"
            :format-tooltip="(v: number) => formatTime(v)"
            :disabled="!state.active"
            class="progress-slider"
            @change="onSeek"
          />
          <span class="time-text">{{ formatTime(state.totalSeconds) }}</span>
        </div>
        <div class="control-right">
          <el-button circle text @click="onToggleMute">
            <el-icon><Mute v-if="state.volume === 0" /><Microphone v-else /></el-icon>
          </el-button>
          <el-slider
            v-model="volumeSlider"
            :max="1"
            :step="0.05"
            class="volume-slider"
            @change="hostApi.music.setVolume($event as number)"
          />
          <el-badge :value="state.queueCount" :hidden="state.queueCount === 0" type="info">
            <el-button circle text @click="onOpenQueue"><el-icon><List /></el-icon></el-button>
          </el-badge>
        </div>
      </div>
    </el-card>

    <!-- 待播列表抽屉 -->
    <el-drawer v-model="queueVisible" title="待播放列表" size="360px">
      <el-empty v-if="queue.length === 0" description="队列是空的：在列表里点 + 加入歌曲，或直接「播放全部」" />
      <div v-for="(song, i) in queue" :key="song.id" class="queue-row">
        <span class="queue-index">{{ i + 1 }}</span>
        <span class="queue-name" :class="{ 'current-song': song.id === state.songId }">
          {{ song.songName }}<span v-if="song.author" class="queue-author"> — {{ song.author }}</span>
        </span>
        <el-button link type="danger" @click="hostApi.music.removeFromQueue(song.id)"><el-icon><Close /></el-icon></el-button>
      </div>
    </el-drawer>

    <!-- 添加歌曲地址（云音乐）对话框 -->
    <el-dialog v-model="cloudVisible" title="添加歌曲地址" width="520px">
      <div class="cloud-row">
        <el-input
          v-model="cloudUrl"
          placeholder="音频直链，如 http://www.example.com/song.mp3"
          clearable
          @keyup.enter="onAddByUrl"
        >
          <template #prepend>地址</template>
        </el-input>
      </div>
      <div class="cloud-row">
        <el-input v-model="cloudName" placeholder="歌名（可选，缺省取地址中的文件名）" clearable />
      </div>
      <div class="cloud-row">
        <el-input v-model="cloudAuthor" placeholder="歌手（可选）" clearable />
      </div>
      <div class="cloud-row">
        <el-input v-model="cloudLyricUrl" placeholder="歌词地址（可选，添加时自动下载，如 http://…/song.lrc）" clearable />
      </div>
      <el-alert v-if="cloudError" type="error" :title="cloudError" :closable="false" show-icon class="cloud-alert" />
      <template #footer>
        <el-button @click="cloudVisible = false">取消</el-button>
        <el-button type="primary" :loading="cloudAdding" @click="onAddByUrl">添加</el-button>
      </template>
    </el-dialog>
    <!-- 歌词编辑对话框 -->
    <el-dialog v-model="lyricVisible" :title="`歌词 — ${lyricSong?.songName ?? ''}`" width="640px">
      <el-alert
        type="info"
        :closable="false"
        show-icon
        class="cloud-alert"
        title="支持带时间戳的 LRC（[01:23.45]歌词），保存后桌面歌词立即生效；本地歌也可在音频同目录放同名 .lrc 自动关联"
      />
      <el-input
        v-model="lyricText"
        type="textarea"
        :rows="14"
        placeholder="粘贴 LRC 歌词…"
        class="lyric-textarea"
      />
      <template #footer>
        <el-button @click="lyricVisible = false">取消</el-button>
        <el-button type="primary" :loading="lyricSaving" @click="onSaveLyric">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<script setup lang="ts">
/**
 * 音乐播放器 —— 迁移自旧工程 Views/Pages/Mediaing/MusicPage + MusicWindow（§6.56）。
 *
 * 分工：播放引擎 / 队列 / 播放模式 / 持久化全在宿主（MusicPlayerSession），
 * 本页只是它的第四个"视图"（前三个：页面自身 + 小窗口 + 桌面歌词窗）。
 * 切页不断播放：引擎与会话独立于页面存活；小窗口的显隐只由用户控制
 * （页面卸载且播放中且小窗未被显式收起时宿主才自动弹出，保证离开页面后仍可控）。
 */
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import {
  ArrowLeft,
  ArrowRight,
  ChatLineSquare,
  Close,
  Cloudy,
  Delete,
  Document,
  Folder,
  FolderOpened,
  Headset,
  Link,
  List,
  Microphone,
  Monitor,
  Mute,
  Plus,
  Refresh,
  RefreshRight,
  Search,
  Star,
  Switch,
  UploadFilled,
  VideoPause,
  VideoPlay,
} from '@element-plus/icons-vue'
import { hostApi } from '@/api/host'
import { HostCallError, onHostEvent } from '@/api/bridge'
import { HostMessageNames, type MusicCloudSongPayload, type MusicSongPayload, type MusicStatePayload } from '@/api/messages'
import RowActionMenu from '@/components/RowActionMenu.vue'

const router = useRouter()

/**
 * 左侧菜单（对齐旧 MusicMenuInfo：全部歌曲 / 我喜欢 / 本地音乐 / 下载列表，另加云音乐）。
 *
 * 🔴 「云音乐」与其余四项不是同一类：前四项是**本地歌库的筛选视图**，
 * 云音乐是一个**在线搜索入口**（右侧换成搜索面板，不进 el-table 的歌库数据源）。
 */
interface MusicMenu {
  id: number
  name: string
  panel: 'All' | 'Like' | 'Local' | 'Down' | 'Cloud'
  icon: typeof Headset
}

/** 云音乐菜单项 Id（模板里要按它切换右侧面板，抽常量避免魔法数字）。 */
const CLOUD_MENU_ID = 5

const menus: MusicMenu[] = [
  { id: 1, name: '全部歌曲', panel: 'All', icon: Headset },
  { id: 2, name: '我喜欢', panel: 'Like', icon: Star },
  { id: 3, name: '本地音乐', panel: 'Local', icon: FolderOpened },
  { id: 4, name: '下载列表', panel: 'Down', icon: UploadFilled },
  { id: CLOUD_MENU_ID, name: '云音乐', panel: 'Cloud', icon: Cloudy },
]

/* ---- 状态 ---- */
const state = ref<MusicStatePayload>({
  active: false,
  playing: false,
  positionSeconds: 0,
  totalSeconds: 0,
  songId: 0,
  songName: '',
  author: '',
  volume: 1,
  mode: 'ListLoop',
  queueCount: 0,
  lyricLine: '',
  hasLyric: false,
  lyricVisible: false,
  miniVisible: false,
})
const library = ref<MusicSongPayload[]>([])
const activeMenu = ref(1)
const queueVisible = ref(false)

/* ---- 派生 ---- */
const activePanel = computed(() => menus[activeMenu.value - 1].panel)

/**
 * 是否停在「云音乐」：右侧换成在线搜索面板，而不是本地歌单表格。
 * 模板里用它二选一渲染两块卡片（不是同一个表格换数据源）。
 */
const isCloudPanel = computed(() => activePanel.value === 'Cloud')

const items = computed(() => {
  switch (activePanel.value) {
    case 'Like':
      return library.value.filter((a) => a.isLike)
    case 'Local':
      return library.value.filter((a) => (a.localSongUrl ?? '').length > 0)
    case 'Down':
      return library.value.filter((a) => (a.songUrl ?? '').length > 0 && (a.localSongUrl ?? '').length > 0)
    case 'Cloud':
      // 云音乐不消费本地库数据源（搜索结果在 cloudSongs 里），空数组兜住误用
      return []
    default:
      return library.value
  }
})
const activeMenuName = computed(() => menus[activeMenu.value - 1].name)

/** 待播列表（打开抽屉 / 状态变化时向宿主拉取，顺序以宿主队列为准） */
const queue = ref<MusicSongPayload[]>([])

async function refreshQueue() {
  try {
    const { songs } = await hostApi.music.queue()
    queue.value = songs
  } catch {
    // 桥接不可用就算了
  }
}

function menuCount(panel: MusicMenu['panel']): number {
  switch (panel) {
    case 'Like':
      return library.value.filter((a) => a.isLike).length
    case 'Local':
      return library.value.filter((a) => (a.localSongUrl ?? '').length > 0).length
    case 'Down':
      return library.value.filter((a) => (a.songUrl ?? '').length > 0 && (a.localSongUrl ?? '').length > 0).length
    case 'Cloud':
      // 云音乐显示的是本次搜索结果数（不是库容量）
      return cloudSongs.value.length
    default:
      return library.value.length
  }
}

function isCurrent(id: number): boolean {
  return state.value.active && state.value.songId === id
}

/* ---- 进度滑块（宿主每秒推位置；用户拖动期间暂停跟随） ---- */
const sliderValue = ref(0)
const dragging = ref(false)
const sliderMax = computed(() => Math.max(1, Math.round(state.value.totalSeconds)))
const volumeSlider = ref(1)

function syncFromState(s: MusicStatePayload) {
  const prevQueueCount = state.value.queueCount
  state.value = s
  if (!dragging.value) {
    sliderValue.value = s.positionSeconds
  }
  volumeSlider.value = s.volume
  if (queueVisible.value && s.queueCount !== prevQueueCount) {
    void refreshQueue()
  }
}

/* ---- 播放模式 ---- */
/** 播放模式图标（旧 SetPlayModelStat 的四态映射） */
const modeIcon = computed(() =>
  state.value.mode === 'SimpleLoop' ? RefreshRight : state.value.mode === 'RandomPlay' ? Switch : state.value.mode === 'OrderPlay' ? List : Refresh,
)
const modeText = computed(
  () =>
    ({ ListLoop: '列表循环', SimpleLoop: '单曲循环', RandomPlay: '随机循环', OrderPlay: '顺序循环' })[state.value.mode] ??
    state.value.mode,
)

/* ---- 行为 ---- */
function onMenuSelect(index: string) {
  activeMenu.value = Number(index)
  // 切到云音乐就重问一次配置状态：用户可能刚从设置页改完地址回来
  if (isCloudPanel.value) {
    void refreshCloudStatus()
  }
}

function onRowDblClick(row: MusicSongPayload) {
  void hostApi.music.playOrStop(row.id)
}

async function onToggleLike(row: MusicSongPayload) {
  const { isLike } = await hostApi.music.toggleLike(row.id)
  row.isLike = isLike
}

/** 操作列下拉：6 个图标按钮收进「操作」菜单（删除走编程式确认） */
async function onRowCommand(command: string, row: MusicSongPayload) {
  switch (command) {
    case 'play':
      void hostApi.music.playOrStop(row.id)
      break
    case 'enqueue':
      void hostApi.music.enqueue(row.id)
      break
    case 'like':
      await onToggleLike(row)
      break
    case 'lyric':
      onEditLyric(row)
      break
    case 'folder':
      await onOpenFolder(row)
      break
    case 'delete': {
      try {
        await ElMessageBox.confirm('确定从歌库删除这首歌曲？', '删除', {
          confirmButtonText: '删除',
          cancelButtonText: '取消',
          type: 'warning',
        })
      } catch {
        return
      }
      void hostApi.music.deleteSong(row.id)
      break
    }
  }
}

async function onPlayAll() {
  await hostApi.music.playAll(items.value.map((a) => a.id))
}

function onSeek(value: number) {
  dragging.value = false
  void hostApi.music.seek(value)
}

function onToggleMute() {
  void hostApi.music.toggleMute()
}

function onOpenQueue() {
  queueVisible.value = true
  void refreshQueue()
}

async function onToggleMini() {
  await hostApi.music.toggleMini()
}

async function onToggleLyric() {
  await hostApi.music.toggleLyric()
}

/** 打开所在文件夹（旧 PlayButtonTypeEnum.OpenFolder：explorer /select 定位文件） */
async function onOpenFolder(row: MusicSongPayload) {
  if (!row.localSongUrl) {
    return
  }

  try {
    await hostApi.native.revealInExplorer(row.localSongUrl)
  } catch {
    ElMessage.error('打开文件夹失败')
  }
}

/** 导入本地音乐（多选，wav/mp3/flac 等交给宿主 AudioFileReader 探测） */
async function onImport() {
  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择音频文件',
      filter: '音频文件 (*.mp3;*.wav;*.flac;*.m4a;*.aiff;*.wma)|*.mp3;*.wav;*.flac;*.m4a;*.aiff;*.wma|所有文件 (*.*)|*.*',
      multiselect: true,
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const { added, errors } = await hostApi.music.importLocal(picked.paths)
    if (added.length > 0) {
      ElMessage.success(`已导入 ${added.length} 首`)
    }

    for (const err of errors) {
      ElMessage.warning(err)
    }
  } catch {
    // 用户取消选择不提示
  }
}

/* ---- 添加歌曲地址（云音乐） ---- */
const cloudVisible = ref(false)
const cloudUrl = ref('')
const cloudName = ref('')
const cloudAuthor = ref('')
const cloudLyricUrl = ref('')
const cloudAdding = ref(false)
const cloudError = ref('')

async function onAddByUrl() {
  const url = cloudUrl.value.trim()
  if (!url) {
    cloudError.value = '请填写音频地址'
    return
  }

  cloudError.value = ''
  cloudAdding.value = true
  try {
    const { song, lyricWarning } = await hostApi.music.addByUrl({
      url,
      name: cloudName.value.trim() || undefined,
      author: cloudAuthor.value.trim() || undefined,
      lyricUrl: cloudLyricUrl.value.trim() || undefined,
    })
    ElMessage.success(`已添加：${song.songName}`)
    if (lyricWarning) {
      ElMessage.warning({ message: lyricWarning, duration: 6000 })
    }
    cloudVisible.value = false
    cloudUrl.value = ''
    cloudName.value = ''
    cloudAuthor.value = ''
    cloudLyricUrl.value = ''
  } catch (err) {
    cloudError.value = describeError(err)
  } finally {
    cloudAdding.value = false
  }
}

/* ------------------------------------------------------------------ */
/* 云音乐：关键字搜索 → 下载直链入库 → 播放                               */
/* ------------------------------------------------------------------ */
/**
 * 与「添加歌曲地址」的区别：那条路是用户自己拿一条直链；
 * 这里是在线搜索 → 一键下载入库 → 播放。
 *
 * 🔴 接口**不给歌曲 Id、也不给时长**，直链（`mp3Url`）与歌词（`lyric`）随搜索结果
 * 一次给全 —— 所以点播时是把直链交给宿主，而不是回传 Id 让宿主再换一次地址。
 * 行身份只能用「歌名 + 歌手」（列表序号仅用于行内按钮的忙碌态）。
 *
 * 🔴 引擎只吃本地文件（NAudio AudioFileReader），所以「播放」必然先整首下载，
 * 首次点播有几秒等待（按钮转圈），二次点播命中库里已下载的文件则零网络秒开。
 * 接口地址在「设置 → 云音乐」写入 `appsettings.json` 的 `Music:CloudApiBaseUrl`。
 */

/** 是否已配置接口地址（未配置时右侧整块换成引导态）。 */
const cloudConfigured = ref(false)
/** 已生效的接口地址（仅用于副标题展示）。 */
const cloudBaseUrl = ref('')
const cloudKeyword = ref('')
const cloudSongs = ref<MusicCloudSongPayload[]>([])
const cloudLoading = ref(false)
/** 已搜过的关键字：空串 = 还没搜过（用来区分"没搜"与"搜了没结果"）。 */
const cloudSearchedKeyword = ref('')
/** 搜索失败原因（只在搜索失败时渲染成告警条；注意别与「添加歌曲地址」的 cloudError 重名）。 */
const cloudSearchError = ref('')
/** 当前页码 / 总页数（服务端固定每页 10 条，翻页只能靠 page）。 */
const cloudPage = ref(1)
const cloudTotalPages = ref(1)
/** 正在下载的行序号（-1 = 空闲）；接口不给歌曲 Id，行身份只能用序号。 */
const cloudBusyIndex = ref(-1)
const cloudBusyAction = ref<'play' | 'enqueue' | ''>('')

const cloudSubtitle = computed(() => {
  if (!cloudConfigured.value) return '未配置接口地址'
  if (cloudSearchedKeyword.value.length === 0) return '按关键字搜索在线歌曲'
  return `「${cloudSearchedKeyword.value}」共 ${cloudTotalPages.value} 页`
})

const cloudEmptyText = computed(() => {
  if (cloudLoading.value) return '搜索中…'
  if (cloudSearchedKeyword.value.length > 0) {
    return `没有找到与「${cloudSearchedKeyword.value}」匹配的歌曲，换个关键字或翻页试试`
  }
  return '输入歌名 / 歌手 / 专辑关键字后回车，或点右侧「搜索」'
})

/** 本页里有多少条带直链（不带直链的行无法播放，界面上禁用按钮并标出来）。 */
const cloudPlayableCount = computed(() => cloudSongs.value.filter((a) => a.playable).length)

function goCloudSettings(): void {
  void router.push('/settings')
}

/** 问一次宿主配置状态（挂载时、切回本菜单时各问一次——用户可能刚去设置页改过地址）。 */
async function refreshCloudStatus(): Promise<void> {
  try {
    const status = await hostApi.music.cloudStatus()
    cloudConfigured.value = status.configured
    cloudBaseUrl.value = status.baseUrl
  } catch {
    // 桥接不可用（纯浏览器开发态）就当没配置
    cloudConfigured.value = false
    cloudBaseUrl.value = ''
  }
}

/**
 * 当前播放的是不是这一行搜索结果。
 *
 * 云歌曲没有可用的稳定 Id（接口不给），入库后主键更是对不上，所以按**歌名 + 歌手**判：
 * 播放时正是把这两个字段原样交给宿主入库的，能精确对上。
 */
function isCloudCurrent(row: MusicCloudSongPayload): boolean {
  if (!state.value.active) return false
  if (state.value.songName !== row.title) return false
  const playingArtist = (state.value.author ?? '').trim().toLowerCase()
  const rowArtist = (row.artist ?? '').trim().toLowerCase()
  return playingArtist === rowArtist || playingArtist.length === 0 || rowArtist.length === 0
}

function cloudRowPlaying(row: MusicCloudSongPayload): boolean {
  return isCloudCurrent(row) && state.value.playing
}

/**
 * 搜索（翻页也走这里）。
 * 🔴 模板里必须写成 `@click="onCloudSearch(1)"` 而不是 `@click="onCloudSearch"` ——
 * 直接挂函数会把 MouseEvent 当 page 传进来。
 */
async function onCloudSearch(page = 1): Promise<void> {
  const keywords = cloudKeyword.value.trim()
  if (keywords.length === 0) {
    ElMessage.warning('请先填写搜索关键字')
    return
  }
  if (cloudLoading.value) return

  // 🔴 页码先夹到 [1, 已知总页数]。越界页服务端**不报 4xx**：totalPages 压成 1、perPage/count
  // 归零、songs 回空数组（实测 page 361 / 400 / 5000 全是这样）。所以越界请求一旦发出去，
  // 状态就被写坏成「第 361 / 1 页」，「上一页」只能一路减下去 —— 翻页器等于废掉。
  // 界面上末页的「下一页」本来就是禁用的，这里再兜一道：只发合法页，不给服务端"压扁"的机会。
  const lastPage = Math.max(1, cloudTotalPages.value)
  const target = Math.min(Math.max(1, page), lastPage)
  if (target !== page) {
    ElMessage.info('已经是最后一页了')
    return
  }

  cloudLoading.value = true
  cloudSearchError.value = ''
  try {
    const result = await hostApi.music.cloudSearch({ keywords, page: target })
    cloudSongs.value = result.songs
    cloudSearchedKeyword.value = result.keywords
    cloudPage.value = result.page
    // 本页一条都没有时别采信 totalPages（越界响应里它恒为 1），保住已知页数
    cloudTotalPages.value = result.songs.length > 0 ? Math.max(1, result.totalPages) : lastPage
  } catch (err) {
    cloudSongs.value = []
    cloudSearchedKeyword.value = ''
    cloudPage.value = 1
    cloudTotalPages.value = 1
    cloudSearchError.value = describeError(err)
    // 地址被清空/写错时退回引导态：按错误码判定，不做文案匹配
    if (err instanceof HostCallError && err.code === 'CloudNotConfigured') {
      cloudConfigured.value = false
    }
  } finally {
    cloudLoading.value = false
  }
}

function onCloudRowDblClick(row: MusicCloudSongPayload): void {
  void onCloudPlay(row, false, cloudSongs.value.indexOf(row))
}

/**
 * 播放 / 加入待播一首云歌曲。
 *
 * 已在播的那首再点「播放」就是「停止」：直接走本地播放/停止，不绕一圈网络。
 */
async function onCloudPlay(row: MusicCloudSongPayload, enqueue: boolean, index: number): Promise<void> {
  if (cloudBusyIndex.value !== -1) return

  if (!row.playable) {
    ElMessage.warning('这条结果没有可用的播放地址')
    return
  }

  if (!enqueue && cloudRowPlaying(row)) {
    try {
      syncFromState(await hostApi.music.playOrStop(state.value.songId))
    } catch (err) {
      ElMessage.error(describeError(err))
    }
    return
  }

  cloudBusyIndex.value = index
  cloudBusyAction.value = enqueue ? 'enqueue' : 'play'
  try {
    const result = await hostApi.music.cloudPlay({
      url: row.mp3Url,
      name: row.title,
      artist: row.artist,
      lyric: row.lyric,
      enqueue,
    })
    syncFromState(result.state)
    upsertLibrarySong(result.song)
    if (queueVisible.value) void refreshQueue()

    if (enqueue) {
      ElMessage.success(`已加入待播：${result.song.songName}`)
    } else {
      ElMessage.success(`${result.downloaded ? '已下载并开始播放' : '正在播放'}：${result.song.songName}`)
    }

    // 歌词取不到不挡播放（个别结果没有 lrcText），只轻提示一声
    if (!enqueue && !result.lyricLoaded) {
      ElMessage.info({ message: '这首歌没取到歌词，可到歌单里手动粘贴', duration: 4000 })
    }
  } catch (err) {
    ElMessage.error(describeError(err))
  } finally {
    cloudBusyIndex.value = -1
    cloudBusyAction.value = ''
  }
}

/** 云歌落库后把入库行并进本地库：宿主随后广播 `music.library` 再校正一次。 */
function upsertLibrarySong(song: MusicSongPayload): void {
  const index = library.value.findIndex((a) => a.id === song.id)
  if (index >= 0) {
    library.value.splice(index, 1, song)
  } else {
    library.value.push(song)
  }
}

/* ---- 歌词（B 手动粘贴；A 同名 .lrc 关联与 C 内嵌标签在宿主导入/添加时完成） ---- */
const lyricVisible = ref(false)
const lyricSong = ref<MusicSongPayload | null>(null)
const lyricText = ref('')
const lyricSaving = ref(false)

function onEditLyric(row: MusicSongPayload) {
  lyricSong.value = row
  lyricText.value = row.lyric ?? ''
  lyricVisible.value = true
}

async function onSaveLyric() {
  if (!lyricSong.value) {
    return
  }

  lyricSaving.value = true
  try {
    await hostApi.music.setLyric({ songId: lyricSong.value.id, lyric: lyricText.value })
    lyricVisible.value = false
    ElMessage.success('歌词已保存')
  } catch (err) {
    ElMessage.error(describeError(err))
  } finally {
    lyricSaving.value = false
  }
}

/* ---- 工具 ---- */
function formatTime(seconds: number): string {
  const total = Math.max(0, Math.round(seconds))
  const mm = String(Math.floor(total / 60)).padStart(2, '0')
  const ss = String(total % 60).padStart(2, '0')
  return `${mm}:${ss}`
}

function describeError(err: unknown): string {
  return err instanceof Error ? err.message : String(err)
}

/* ---- 生命周期 ---- */
const disposers: Array<() => void> = []

onMounted(async () => {
  disposers.push(onHostEvent<MusicStatePayload>(HostMessageNames.MusicState, syncFromState))
  disposers.push(
    onHostEvent<{ changed: boolean }>(HostMessageNames.MusicLibrary, () => {
      void hostApi.music.library().then((r) => (library.value = r.songs))
    }),
  )

  try {
    const [snapshot, lib] = await Promise.all([hostApi.music.state(), hostApi.music.library()])
    syncFromState(snapshot)
    library.value = lib.songs
    await hostApi.music.pageMounted()
  } catch (err) {
    ElMessage.error(describeError(err))
  }

  void refreshCloudStatus()
})

onUnmounted(async () => {
  for (const dispose of disposers) {
    dispose()
  }

  // 页面卸载：小窗口弹出 + 保存播放状态（旧 MusicPage_Unloaded + Destroy）
  try {
    await hostApi.music.pageUnmounted()
  } catch {
    // 桥接不可用（开发态浏览器）就算了
  }
})
</script>

<style scoped lang="scss">
.music-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.now-playing {
  flex-shrink: 0;

  .now-playing-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
  }

  .now-title {
    display: flex;
    align-items: center;
    gap: 8px;
    font-size: 18px;
    font-weight: 600;

    .author {
      font-size: 13px;
      font-weight: 400;
      color: var(--el-text-color-secondary);
    }
  }

  .note-icon {
    color: var(--el-color-primary);
  }

  .now-lyric {
    margin-top: 4px;
    font-size: 13px;
    color: var(--el-text-color-secondary);
  }

  .now-actions {
    display: flex;
    gap: 8px;
  }
}

.main-area {
  display: flex;
  flex: 1;
  gap: 12px;
  min-height: 0;

  .menu-card {
    width: 180px;
    flex-shrink: 0;

    :deep(.el-card__body) {
      padding: 8px;
    }

    .menu-count {
      margin-left: auto;
      font-size: 12px;
      color: var(--el-text-color-secondary);
    }
  }

  .list-card {
    flex: 1;
    display: flex;
    flex-direction: column;
    min-width: 0;

    :deep(.el-card__body) {
      flex: 1;
      min-height: 0;
      padding: 0;
    }

    .list-header {
      display: flex;
      align-items: center;
      justify-content: space-between;

      .list-sub {
        margin-left: 8px;
        font-size: 12px;
        color: var(--el-text-color-secondary);
      }
    }
  }

  /* 两块右侧卡片共用的表格内元素（本地歌单 / 云音乐搜索结果） */
  .row-index {
    color: var(--el-text-color-secondary);
  }

  .playing-icon {
    color: var(--el-color-primary);
  }

  .current-song {
    color: var(--el-color-primary);
    font-weight: 600;
  }

  /* ---------- 云音乐（在线搜索面板） ---------- */
  .cloud-card {
    flex: 1;
    display: flex;
    flex-direction: column;
    min-width: 0;

    :deep(.el-card__body) {
      flex: 1;
      min-height: 0;
      padding: 12px;
    }

    /* 表格占满剩余高度：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
    :deep(.el-table) {
      flex: 1;
      min-height: 0;
    }

    .cloud-header {
      display: flex;
      align-items: center;
      justify-content: space-between;

      .list-sub {
        margin-left: 8px;
        font-size: 12px;
        color: var(--el-text-color-secondary);
      }
    }

    .cloud-toolbar {
      display: flex;
      flex-shrink: 0;
      align-items: center;
      gap: 12px;
      flex-wrap: wrap;
    }

    .cloud-search {
      display: flex;
      gap: 8px;
      flex-shrink: 0;
      width: 420px;
      max-width: 100%;
    }

    .cloud-pager {
      display: flex;
      flex-shrink: 0;
      align-items: center;
      gap: 6px;

      &__text {
        min-width: 58px;
        font-size: 12px;
        color: var(--el-text-color-secondary);
        text-align: center;
        font-variant-numeric: tabular-nums;
      }
    }

    .cloud-spacer {
      flex: 1;
    }

    .cloud-hint {
      flex-shrink: 0;
      font-size: 12px;
      color: var(--el-text-color-secondary);
    }

    .cloud-notice {
      flex-shrink: 0;
      margin: 0;
    }

    /* 未配置引导：撑满卡片并居中 */
    .cloud-guide {
      flex: 1;
      min-height: 0;
    }

    .cloud-guide-tip {
      max-width: 460px;
      margin-bottom: 14px;
      font-size: 12px;
      line-height: 1.7;
      color: var(--el-text-color-secondary);
      text-align: center;

      /* 路径提示给个浅底，跟正文区分开（用 token，不硬编码色） */
      code {
        padding: 1px 4px;
        border-radius: 4px;
        background: var(--el-fill-color-light);
        color: var(--el-text-color-regular);
        word-break: break-all;
      }
    }

    /* 封面小图（拿不到图时退回一个耳机占位，不留空白） */
    .cloud-song {
      display: flex;
      align-items: center;
      gap: 8px;
      min-width: 0;

      .cloud-song__cover {
        flex-shrink: 0;
        width: 28px;
        height: 28px;
        overflow: hidden;
        border-radius: 4px;
        background: var(--el-fill-color-light);
      }

      .cloud-song__cover-fallback {
        display: flex;
        align-items: center;
        justify-content: center;
        width: 100%;
        height: 100%;
        color: var(--el-text-color-placeholder);
      }

      /* flex 子项默认 min-width:auto，不显式收窄的话长歌名会把标签挤出单元格 */
      .cloud-song__name {
        min-width: 0;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }

      .el-tag {
        flex-shrink: 0;
      }
    }
  }
}

.control-bar {
  flex-shrink: 0;

  .control-row {
    display: flex;
    align-items: center;
    gap: 16px;
  }

  /* 正在播放行：左歌名右歌词，单行省略（随 music.state 每帧刷新） */
  .now-playing-row {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 24px;
    margin-bottom: 8px;
    font-size: 12px;
    line-height: 1.5;
  }

  .np-title {
    flex-shrink: 0;
    max-width: 40%;
    overflow: hidden;
    color: var(--el-text-color-primary);
    font-weight: 600;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .np-lyric {
    min-width: 0;
    overflow: hidden;
    color: var(--el-text-color-secondary);
    text-overflow: ellipsis;
    white-space: nowrap;

    &.np-lyric-none {
      color: var(--el-text-color-placeholder);
    }
  }

  .control-buttons {
    display: flex;
    align-items: center;
    gap: 4px;
    flex-shrink: 0;
  }

  .control-progress {
    display: flex;
    flex: 1;
    align-items: center;
    gap: 10px;

    .progress-slider {
      flex: 1;
    }
  }

  .time-text {
    width: 42px;
    font-size: 12px;
    color: var(--el-text-color-secondary);
    text-align: center;
    font-variant-numeric: tabular-nums;
  }

  .control-right {
    display: flex;
    flex-shrink: 0;
    align-items: center;
    gap: 8px;

    .volume-slider {
      width: 100px;
    }
  }
}

.queue-row {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 4px;
  border-bottom: 1px solid var(--el-border-color-lighter);

  .queue-index {
    width: 24px;
    font-size: 12px;
    color: var(--el-text-color-secondary);
    text-align: center;
  }

  .queue-name {
    flex: 1;
    overflow: hidden;
    font-size: 13px;
    text-overflow: ellipsis;
    white-space: nowrap;

    .queue-author {
      color: var(--el-text-color-secondary);
    }
  }
}

.cloud-row {
  display: flex;
  gap: 8px;
  margin-bottom: 10px;
}

.cloud-alert {
  margin-bottom: 10px;
}

.lyric-textarea {
  :deep(textarea) {
    font-family: Consolas, 'Courier New', monospace;
    font-size: 12px;
    line-height: 1.7;
  }
}
</style>
