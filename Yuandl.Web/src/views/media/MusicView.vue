<template>
  <div class="music-page">
    <!-- 🔴 首屏拉取播放状态与本地曲库期间显示骨架屏 -->
    <PageSkeleton v-if="firstLoad" variant="list" :rows="8" />

    <template v-else>
    <!-- 顶部：当前播放 -->
    <el-card shadow="never" class="now-playing">
      <div class="now-playing-row">
        <div class="now-info">
          <div class="now-title">
            <el-icon class="note-icon"><Headset /></el-icon>
            <span class="name">{{
              state.active ? state.songName : t("pages.music.nowNone")
            }}</span>
            <span v-if="state.active && state.author" class="author"
              >— {{ state.author }}</span
            >
          </div>
          <div class="now-lyric">
            {{
              state.hasLyric
                ? state.lyricLine || t("pages.music.nowNoLyric")
                : state.active
                  ? t("pages.music.nowNoLyric")
                  : t("pages.music.nowPickHint")
            }}
          </div>
        </div>
        <div class="now-actions">
          <el-tooltip :content="t('pages.music.tipDesktopLyric')"
            ><el-button
              :type="state.lyricVisible ? 'primary' : 'default'"
              circle
              @click="onToggleLyric"
              ><el-icon><ChatLineSquare /></el-icon></el-button
          ></el-tooltip>
          <el-tooltip :content="t('pages.music.tipMiniPlayer')"
            ><el-button
              :type="state.miniVisible ? 'primary' : 'default'"
              circle
              @click="onToggleMini"
              ><el-icon><Monitor /></el-icon></el-button
          ></el-tooltip>
          <el-tooltip :content="t('pages.music.tipImportLocal')"
            ><el-button circle @click="onImport"
              ><el-icon><FolderOpened /></el-icon></el-button
          ></el-tooltip>
          <el-tooltip :content="t('pages.music.dialogAddUrl')"
            ><el-button circle @click="cloudVisible = true"
              ><el-icon><Link /></el-icon></el-button
          ></el-tooltip>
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
            <span
              >{{ activeMenuName
              }}<span class="list-sub">{{
                t("pages.music.listCount", { count: items.length })
              }}</span></span
            >
            <el-button
              type="primary"
              size="small"
              :icon="CaretRight"
              :disabled="items.length === 0"
              @click="onPlayAll"
              >{{ t("pages.music.playAll") }}</el-button
            >
          </div>
        </template>
        <el-table
          :data="items"
          height="100%"
          highlight-current-row
          :empty-text="t('pages.music.listEmpty')"
          @row-dblclick="onRowDblClick"
        >
          <el-table-column label="#" width="52" align="center">
            <template #default="{ $index }">
              <el-icon v-if="isCurrent(items[$index].id)" class="playing-icon"
                ><CaretRight
              /></el-icon>
              <span v-else class="row-index">{{ $index + 1 }}</span>
            </template>
          </el-table-column>
          <el-table-column
            prop="songName"
            :label="t('pages.music.colSong')"
            min-width="180"
            show-overflow-tooltip
          >
            <template #default="{ row }">
              <span :class="{ 'current-song': isCurrent(row.id) }">{{
                row.songName
              }}</span>
            </template>
          </el-table-column>
          <el-table-column
            prop="author"
            :label="t('pages.music.colAuthor')"
            min-width="120"
            show-overflow-tooltip
          />
          <el-table-column
            prop="formatSongTime"
            :label="t('pages.music.colDuration')"
            width="80"
            align="center"
          />
          <el-table-column
            :label="t('pages.music.colActions')"
            width="110"
            align="center"
            fixed="right"
          >
            <template #default="{ row }">
              <RowActionMenu
                :label="t('pages.music.colActions')"
                :items="[
                  {
                    command: 'play',
                    label:
                      isCurrent(row.id) && state.playing
                        ? t('pages.music.menuStop')
                        : t('pages.music.menuPlay'),
                    icon:
                      isCurrent(row.id) && state.playing
                        ? VideoPause
                        : CaretRight,
                  },
                  {
                    command: 'enqueue',
                    label: t('pages.music.menuEnqueue'),
                    icon: Plus,
                  },
                  {
                    command: 'like',
                    label: row.isLike
                      ? t('pages.music.menuUnlike')
                      : t('pages.music.rowLike'),
                    icon: Star,
                    danger: row.isLike,
                  },
                  {
                    command: 'lyric',
                    label: row.lyric
                      ? t('pages.music.menuEditLyric')
                      : t('pages.music.menuAddLyric'),
                    icon: Document,
                  },
                  {
                    command: 'folder',
                    label: t('pages.music.menuOpenFolder'),
                    icon: Folder,
                    disabled: !row.localSongUrl,
                  },
                  {
                    command: 'delete',
                    label: t('pages.music.confirmDeleteOk'),
                    icon: Delete,
                    danger: true,
                    divided: true,
                  },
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
        🔴 播放/下载两条链路的区别是本页的核心语义（用户 2026-10-12 要求）：
          · 播放 → 直链缓存到 cache/songs → 直接播，**不写歌库**，本地音乐里看不到；
          · 下载 → 复用手上的缓存文件（没有才下载）→ 插 Music_Info，从此进本地音乐。
        全在宿主（本页只发直链 + 歌名歌手），本页负责用「歌名 + 歌手」判断某行是否已下载过。
      -->
      <el-card v-else shadow="never" class="cloud-card">
        <template #header>
          <div class="cloud-header">
            <span>
              {{ t("pages.music.cloudTitle") }}
              <span class="list-sub">{{ cloudSubtitle }}</span>
            </span>
            <div class="cloud-header__actions">
              <!--
                「播放全部」只对**当前页**生效（用户 2026-10-12 要求：把当前页加入播放列表）。
                没搜到歌曲时不可点 —— 对应用户明确说的"只有用户搜索到歌曲列表才可以点击"。
              -->
              <el-button
                v-if="cloudConfigured"
                class="cloud-play-all"
                type="primary"
                size="small"
                :icon="CaretRight"
                :loading="cloudAllBusy"
                :disabled="cloudAllDisabled"
                @click="onCloudPlayAll"
              >
                {{ t("pages.music.playAll") }}
              </el-button>
              <el-button
                v-if="cloudConfigured"
                size="small"
                text
                @click="goCloudSettings"
                >{{ t("pages.music.cloudSettings") }}</el-button
              >
            </div>
          </div>
        </template>

        <!-- 未配置：整块换成引导（不给输入框，免得让人以为能搜） -->
        <el-empty
          v-if="!cloudConfigured"
          class="cloud-guide"
          :image-size="100"
          :description="t('pages.music.cloudNotConfigured')"
        >
          <div class="cloud-guide-tip">
            {{ t("pages.music.cloudGuideTip1") }}
            <code>{{ t("pages.music.cloudGuideTipCode") }}</code>
            {{ t("pages.music.cloudGuideTip2") }}
          </div>
          <el-button type="primary" @click="goCloudSettings">{{
            t("pages.music.cloudGoSettings")
          }}</el-button>
        </el-empty>

        <template v-else>
          <div class="cloud-toolbar">
            <div class="cloud-search">
              <el-input
                v-model="cloudKeyword"
                :placeholder="t('pages.music.cloudSearchPlaceholder')"
                clearable
                :prefix-icon="Search"
                :disabled="cloudLoading"
                @keyup.enter="onCloudSearch(1)"
              />
              <el-button
                type="primary"
                :icon="Search"
                :loading="cloudLoading"
                @click="onCloudSearch(1)"
                >{{ t("pages.music.cloudSearch") }}</el-button
              >
            </div>

            <!-- 分页：服务端固定每页 10 条，翻页只能靠 page；范围以 totalPages 为准 -->
            <div v-if="cloudSearchedKeyword" class="cloud-pager">
              <el-button
                size="small"
                :disabled="cloudLoading || cloudPage <= 1"
                @click="onCloudSearch(cloudPage - 1)"
              >
                {{ t("pages.music.cloudPrev") }}
              </el-button>
              <span class="cloud-pager__text"
                >{{ cloudPage }} / {{ cloudTotalPages }}</span
              >
              <el-button
                size="small"
                :disabled="cloudLoading || cloudPage >= cloudTotalPages"
                @click="onCloudSearch(cloudPage + 1)"
              >
                {{ t("pages.music.cloudNext") }}
              </el-button>
            </div>

            <span class="cloud-spacer" />
            <span v-if="cloudSearchedKeyword" class="cloud-hint">
              {{ t("pages.music.cloudPageCount", { count: cloudSongs.length })
              }}<template v-if="cloudPlayableCount < cloudSongs.length">
                {{
                  t("pages.music.cloudNoDirect", {
                    count: cloudSongs.length - cloudPlayableCount,
                  })
                }}</template
              >
            </span>
          </div>

          <el-alert
            v-if="cloudSearchError"
            class="cloud-notice"
            type="error"
            :closable="false"
            show-icon
          >
            <template #title>{{ cloudSearchError }}</template>
            <template #default>{{ t("pages.music.cloudErrorHint") }}</template>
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
                <el-icon
                  v-if="isCloudCurrent(cloudSongs[$index])"
                  class="playing-icon"
                  ><CaretRight
                /></el-icon>
                <span v-else class="row-index">{{ $index + 1 }}</span>
              </template>
            </el-table-column>
            <el-table-column
              :label="t('pages.music.colSong')"
              min-width="200"
              show-overflow-tooltip
            >
              <template #default="{ row, $index }">
                <div class="cloud-song">
                  <el-image
                    class="cloud-song__cover"
                    :src="row.coverUrl || undefined"
                    fit="cover"
                    lazy
                  >
                    <template #error>
                      <div class="cloud-song__cover-fallback">
                        <el-icon><Headset /></el-icon>
                      </div>
                    </template>
                  </el-image>
                  <span
                    class="cloud-song__name"
                    :class="{ 'current-song': isCloudCurrent(row) }"
                    >{{ row.title }}</span
                  >
                  <el-tag
                    v-if="!row.playable"
                    size="small"
                    type="warning"
                    effect="plain"
                    >{{ t("pages.music.tagNoDirect") }}</el-tag
                  >
                  <el-tag
                    v-if="cloudInLibrary(row)"
                    size="small"
                    type="success"
                    effect="plain"
                    >{{ t("pages.music.tagDownloaded") }}</el-tag
                  >
                  <!-- 缓存/下载一首要几十秒，期间给出可见的进度（操作列收进下拉后没有按钮 loading 了） -->
                  <el-icon
                    v-if="cloudBusyIndex === $index"
                    class="is-loading cloud-song__busy"
                    ><Loading
                  /></el-icon>
                </div>
              </template>
            </el-table-column>
            <el-table-column
              prop="artist"
              :label="t('pages.music.colAuthor')"
              min-width="120"
              show-overflow-tooltip
            >
              <!-- 云搜索结果缺歌手时宿主回空串，界面用词条补「未知歌手」 -->
              <template #default="{ row }">{{
                row.artist || t("pages.music.unknownArtist")
              }}</template>
            </el-table-column>
            <el-table-column
              prop="album"
              :label="t('pages.music.colAlbum')"
              min-width="130"
              show-overflow-tooltip
            />
            <!--
              行内 3 个动作（播放/停止 · 加入待播 · 下载）→ 按项目操作列规范收进 RowActionMenu
              （与左侧「本地音乐」的操作列同款）。这里原来是 el-button-group，只放得下两个动作。
              列宽 110 与本地音乐一致：单个「操作」按钮足够。
            -->
            <el-table-column
              :label="t('pages.music.colActions')"
              width="110"
              align="center"
              fixed="right"
            >
              <template #default="{ row, $index }">
                <RowActionMenu
                  :items="cloudRowActions(row, $index)"
                  @command="(c: string) => onCloudRowCommand(c, row, $index)"
                />
              </template>
            </el-table-column>
          </el-table>
        </template>
      </el-card>
    </div>

    <!--
      底部控制条：只放播放控制。
      🔴 这里原来还有一行「正在播放」歌名+歌词 —— 顶部那张卡（.now-playing）已经有同一份信息，
      重复显示既占高度又让人盯两处（用户 2026-10-12 要求移除）。
    -->
    <el-card shadow="never" class="control-bar">
      <div class="control-row">
        <div class="control-buttons">
          <el-button circle text @click="onPrevious"
            ><el-icon><ArrowLeft /></el-icon
          ></el-button>
          <el-button circle type="primary" @click="onTogglePlay">
            <el-icon
              ><VideoPause v-if="state.playing" /><CaretRight v-else
            /></el-icon>
          </el-button>
          <el-button circle text @click="onNext"
            ><el-icon><ArrowRight /></el-icon
          ></el-button>
          <el-tooltip :content="modeText">
            <el-button circle text @click="onCycleMode"
              ><el-icon><component :is="modeIcon" /></el-icon
            ></el-button>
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
            <el-icon
              ><Mute v-if="state.volume === 0" /><Microphone v-else
            /></el-icon>
          </el-button>
          <el-slider
            v-model="volumeSlider"
            :max="1"
            :step="0.05"
            class="volume-slider"
            @change="onVolumeChange"
          />
          <el-badge
            :value="state.queueCount"
            :hidden="state.queueCount === 0"
            type="info"
          >
            <el-button circle text @click="onOpenQueue"
              ><el-icon><List /></el-icon
            ></el-button>
          </el-badge>
        </div>
      </div>
    </el-card>

    <!-- 待播列表抽屉 -->
    <el-drawer
      v-model="queueVisible"
      :title="t('pages.music.queueTitle')"
      size="360px"
    >
      <el-empty
        v-if="queue.length === 0"
        :description="t('pages.music.queueEmpty')"
      />
      <div v-for="(song, i) in queue" :key="song.id" class="queue-row">
        <span class="queue-index">{{ i + 1 }}</span>
        <span
          class="queue-name"
          :class="{ 'current-song': song.id === state.songId }"
        >
          {{ song.songName
          }}<span v-if="song.author" class="queue-author">
            — {{ song.author }}</span
          >
        </span>
        <el-button
          link
          type="danger"
          @click="onRemoveFromQueue(song.id)"
          ><el-icon><Close /></el-icon
        ></el-button>
      </div>
    </el-drawer>

    <!-- 添加歌曲地址（云音乐）对话框 -->
    <el-dialog
      v-model="cloudVisible"
      :title="t('pages.music.dialogAddUrl')"
      width="520px"
    >
      <div class="cloud-row">
        <el-input
          v-model="cloudUrl"
          :placeholder="t('pages.music.placeholderUrl')"
          clearable
          @keyup.enter="onAddByUrl"
        >
          <template #prepend>{{ t("pages.music.labelUrl") }}</template>
        </el-input>
      </div>
      <div class="cloud-row">
        <el-input
          v-model="cloudName"
          :placeholder="t('pages.music.placeholderName')"
          clearable
        />
      </div>
      <div class="cloud-row">
        <el-input
          v-model="cloudAuthor"
          :placeholder="t('pages.music.placeholderAuthor')"
          clearable
        />
      </div>
      <div class="cloud-row">
        <el-input
          v-model="cloudLyricUrl"
          :placeholder="t('pages.music.placeholderLyricUrl')"
          clearable
        />
      </div>
      <el-alert
        v-if="cloudError"
        type="error"
        :title="cloudError"
        :closable="false"
        show-icon
        class="cloud-alert"
      />
      <template #footer>
        <el-button @click="cloudVisible = false">{{
          t("pages.music.btnCancel")
        }}</el-button>
        <el-button type="primary" :loading="cloudAdding" :icon="Plus" @click="onAddByUrl">{{
          t("pages.music.btnAdd")
        }}</el-button>
      </template>
    </el-dialog>
    <!-- 歌词编辑对话框 -->
    <el-dialog
      v-model="lyricVisible"
      :title="t('pages.music.dialogLyric', { name: lyricSong?.songName ?? '' })"
      width="640px"
    >
      <el-alert
        type="info"
        :closable="false"
        show-icon
        class="cloud-alert"
        :title="t('pages.music.lyricAlert')"
      />
      <el-input
        v-model="lyricText"
        type="textarea"
        :rows="14"
        :placeholder="t('pages.music.placeholderLyric')"
        class="lyric-textarea"
      />
      <template #footer>
        <el-button @click="lyricVisible = false">{{
          t("pages.music.btnCancel")
        }}</el-button>
        <el-button type="primary" :loading="lyricSaving" :icon="DocumentChecked" @click="onSaveLyric">{{
          t("pages.music.btnSave")
        }}</el-button>
      </template>
    </el-dialog>
    </template>
  </div>
</template>

<script setup lang="ts">
/**
 * 音乐播放器。
 *
 * 分工：播放引擎 / 队列 / 播放模式 / 持久化全在宿主（MusicPlayerSession），
 * 本页只是它的第四个"视图"（前三个：页面自身 + 小窗口 + 桌面歌词窗）。
 * 切页不断播放：引擎与会话独立于页面存活；小窗口的显隐只由用户控制
 * （页面卸载且播放中且小窗未被显式收起时宿主才自动弹出，保证离开页面后仍可控）。
 */
import { computed, onMounted, onUnmounted, ref } from "vue";
import { useRouter } from "vue-router";
import { storeToRefs } from "pinia";
import { ElMessage, ElMessageBox } from "element-plus";
import { useI18n } from "vue-i18n";
import { ArrowLeft, ArrowRight, ChatLineSquare, Close, Cloudy, Delete, Document, DocumentChecked, Download, Folder, FolderOpened, Headset, Link, List, Loading, Microphone, Monitor, Mute, Plus, Refresh, RefreshRight, Search, Star, Switch, UploadFilled, VideoPause, CaretRight } from "@element-plus/icons-vue";
import { hostApi } from "@/api/host";
import { HostCallError, onHostEvent, formatHostError } from "@/api/bridge";
import PageSkeleton from "@/components/PageSkeleton.vue";
import { useFirstLoad } from "@/composables/useFirstLoad";
import {
  HostMessageNames,
  type MusicCloudSongPayload,
  type MusicSongPayload,
  type MusicStatePayload,
} from "@/api/messages";
import RowActionMenu, {
  type RowActionItem,
} from "@/components/RowActionMenu.vue";
import { useMusicStore } from "@/stores/music";
defineOptions({ name: "mediaing-music" });

const router = useRouter();
const { t, te } = useI18n();

/**
 * 跨路由存活的**页面级视图状态**（左侧选中项 + 云搜索面板）。
 *
 * 🔴 用户 2026-10-12 反馈："搜索了云音乐，再切到其它页面又切回播放器后被初始化了" ——
 * 本页没挂 `keep-alive`（也不能挂：宿主靠 `pageUnmounted` 决定离开页面时是否弹小窗），
 * 组件一卸载局部 `ref` 就没了。所以这些"用户看得见的数据"必须放到 store 里。
 * 播放态 / 队列依旧在宿主（`MusicPlayerSession`），它们本来就跨页存活。
 */
const musicStore = useMusicStore();
const {
  activeMenu,
  cloudConfigured,
  cloudBaseUrl,
  cloudKeyword,
  cloudSongs,
  cloudSearchedKeyword,
  cloudSearchError,
  cloudPage,
  cloudTotalPages,
} = storeToRefs(musicStore);

/**
 * 左侧菜单（对齐旧 MusicMenuInfo：全部歌曲 / 我喜欢 / 本地音乐 / 下载列表，另加云音乐）。
 *
 * 🔴 「云音乐」与其余四项不是同一类：前四项是**本地歌库的筛选视图**，
 * 云音乐是一个**在线搜索入口**（右侧换成搜索面板，不进 el-table 的歌库数据源）。
 */
interface MusicMenu {
  id: number;
  name: string;
  panel: "All" | "Like" | "Local" | "Down" | "Cloud";
  icon: typeof Headset;
}

/** 云音乐菜单项 Id（模板里要按它切换右侧面板，抽常量避免魔法数字）。 */
const CLOUD_MENU_ID = 5;

/** 🔴 菜单名要走词条 → 用 `computed`，切语言时刷新 */
const menus = computed<MusicMenu[]>(() => [
  { id: 1, name: t("pages.music.menuAll"), panel: "All", icon: Headset },
  { id: 2, name: t("pages.music.menuLike"), panel: "Like", icon: Star },
  {
    id: 3,
    name: t("pages.music.menuLocal"),
    panel: "Local",
    icon: FolderOpened,
  },
  { id: 4, name: t("pages.music.menuDown"), panel: "Down", icon: UploadFilled },
  {
    id: CLOUD_MENU_ID,
    name: t("pages.music.cloudTitle"),
    panel: "Cloud",
    icon: Cloudy,
  },
]);

/* ---- 状态 ---- */
const state = ref<MusicStatePayload>({
  active: false,
  playing: false,
  positionSeconds: 0,
  totalSeconds: 0,
  songId: 0,
  songName: "",
  author: "",
  volume: 1,
  mode: "ListLoop",
  queueCount: 0,
  lyricLine: "",
  hasLyric: false,
  lyricVisible: false,
  miniVisible: false,
});
const library = ref<MusicSongPayload[]>([]);

/** 首屏加载态：初次拉取播放状态与曲库期间显示骨架屏。 */
const { firstLoad, markLoaded } = useFirstLoad();
const queueVisible = ref(false);

/* ---- 派生 ---- */
const activePanel = computed(() => menus.value[activeMenu.value - 1].panel);

/**
 * 是否停在「云音乐」：右侧换成在线搜索面板，而不是本地歌单表格。
 * 模板里用它二选一渲染两块卡片（不是同一个表格换数据源）。
 */
const isCloudPanel = computed(() => activePanel.value === "Cloud");

const items = computed(() => {
  switch (activePanel.value) {
    case "Like":
      return library.value.filter((a) => a.isLike);
    case "Local":
      return library.value.filter((a) => (a.localSongUrl ?? "").length > 0);
    case "Down":
      return library.value.filter(
        (a) =>
          (a.songUrl ?? "").length > 0 && (a.localSongUrl ?? "").length > 0,
      );
    case "Cloud":
      // 云音乐不消费本地库数据源（搜索结果在 cloudSongs 里），空数组兜住误用
      return [];
    default:
      return library.value;
  }
});
const activeMenuName = computed(() => menus.value[activeMenu.value - 1].name);

/** 待播列表（打开抽屉 / 状态变化时向宿主拉取，顺序以宿主队列为准） */
const queue = ref<MusicSongPayload[]>([]);

/** 刷新队列。 */
async function refreshQueue() {
  try {
    const { songs } = await hostApi.music.queue();
    queue.value = songs;
  } catch {
    // 桥接不可用就算了
  }
}

/** 返回菜单数量。 */
function menuCount(panel: MusicMenu["panel"]): number {
  switch (panel) {
    case "Like":
      return library.value.filter((a) => a.isLike).length;
    case "Local":
      return library.value.filter((a) => (a.localSongUrl ?? "").length > 0)
        .length;
    case "Down":
      return library.value.filter(
        (a) =>
          (a.songUrl ?? "").length > 0 && (a.localSongUrl ?? "").length > 0,
      ).length;
    case "Cloud":
      // 云音乐显示的是本次搜索结果数（不是库容量）
      return cloudSongs.value.length;
    default:
      return library.value.length;
  }
}

/** 判断是否当前。 */
function isCurrent(id: number): boolean {
  return state.value.active && state.value.songId === id;
}

/* ---- 进度滑块（宿主每秒推位置；用户拖动期间暂停跟随） ---- */
const sliderValue = ref(0);
const dragging = ref(false);
const sliderMax = computed(() =>
  Math.max(1, Math.round(state.value.totalSeconds)),
);
const volumeSlider = ref(1);

/** 由状态得到同步。 */
function syncFromState(s: MusicStatePayload) {
  const prevQueueCount = state.value.queueCount;
  state.value = s;
  if (!dragging.value) {
    sliderValue.value = s.positionSeconds;
  }
  volumeSlider.value = s.volume;
  if (queueVisible.value && s.queueCount !== prevQueueCount) {
    void refreshQueue();
  }
}

/* ---- 播放模式 ---- */
/** 播放模式图标（旧 SetPlayModelStat 的四态映射） */
const modeIcon = computed(() =>
  state.value.mode === "SimpleLoop"
    ? RefreshRight
    : state.value.mode === "RandomPlay"
      ? Switch
      : state.value.mode === "OrderPlay"
        ? List
        : Refresh,
);
const modeText = computed(
  () =>
    ({
      ListLoop: t("pages.music.modeListLoop"),
      SimpleLoop: t("pages.music.modeSingleLoop"),
      RandomPlay: t("pages.music.modeRandom"),
      OrderPlay: t("pages.music.modeOrder"),
    })[state.value.mode] ?? state.value.mode,
);

/* ---- 行为 ---- */
function onMenuSelect(index: string) {
  activeMenu.value = Number(index);
  // 切到云音乐就重问一次配置状态：用户可能刚从设置页改完地址回来
  if (isCloudPanel.value) {
    void refreshCloudStatus();
  }
}

/** 响应行 Dbl 点击事件。 */
async function onRowDblClick(row: MusicSongPayload) {
  // 🔴 文件缺失（本地文件被移动/删除、缓存被清）时宿主会抛错，必须提示而不是静默失败
  try {
    await hostApi.music.playOrStop(row.id);
  } catch (err) {
    ElMessage.error(
      t("pages.music.errPlay", {
        msg: err instanceof Error ? err.message : String(err),
      }),
    );
  }
}

/** 响应切换 Like 事件。 */
async function onToggleLike(row: MusicSongPayload) {
  try {
    const { isLike } = await hostApi.music.toggleLike(row.id);
    row.isLike = isLike;
  } catch (err) {
    ElMessage.error(t("pages.music.errControl", { msg: describeError(err) }));
  }
}

/** 操作列下拉：6 个图标按钮收进「操作」菜单（删除走编程式确认） */
async function onRowCommand(command: string, row: MusicSongPayload) {
  switch (command) {
    case "play":
      try {
        await hostApi.music.playOrStop(row.id);
      } catch (err) {
        ElMessage.error(
          t("pages.music.errPlay", {
            msg: err instanceof Error ? err.message : String(err),
          }),
        );
      }
      break;
    case "enqueue":
      void safePlayerCall(() => hostApi.music.enqueue(row.id));
      break;
    case "like":
      await onToggleLike(row);
      break;
    case "lyric":
      onEditLyric(row);
      break;
    case "folder":
      await onOpenFolder(row);
      break;
    case "delete": {
      try {
        await ElMessageBox.confirm(
          t("pages.music.confirmDeleteBody"),
          t("pages.music.confirmDeleteOk"),
          {
            confirmButtonText: t("pages.music.confirmDeleteOk"),
            cancelButtonText: t("pages.music.btnCancel"),
            type: "warning",
          },
        );
      } catch {
        return;
      }
      void safePlayerCall(() => hostApi.music.deleteSong(row.id));
      break;
    }
  }
}

/** 响应播放全部事件。 */
async function onPlayAll() {
  await safePlayerCall(() => hostApi.music.playAll(items.value.map((a) => a.id)));
}

/**
 * 播放控制类调用的统一兜底：失败弹提示，绝不让 Promise 裸奔成未处理拒绝。
 *
 * 🔴 之前底栏/队列的按钮是模板内联 `hostApi.music.xxx()`、部分函数没有 catch ——
 *    宿主一旦返回失败就成一条 unhandledrejection：控制台只有裸错误、界面毫无反馈。
 *    全部收口到这里（与 `onRowDblClick` 的 catch 同一口径）。
 */
async function safePlayerCall(call: () => Promise<unknown>): Promise<void> {
  try {
    await call();
  } catch (err) {
    ElMessage.error(t("pages.music.errControl", { msg: describeError(err) }));
  }
}

/** 响应上一首。 */
function onPrevious(): void {
  void safePlayerCall(() => hostApi.music.previous());
}

/** 响应播放/暂停。 */
function onTogglePlay(): void {
  void safePlayerCall(() => hostApi.music.togglePlay());
}

/** 响应下一首。 */
function onNext(): void {
  void safePlayerCall(() => hostApi.music.next());
}

/** 响应切换播放模式。 */
function onCycleMode(): void {
  void safePlayerCall(() => hostApi.music.cycleMode());
}

/** 响应音量变化。 */
function onVolumeChange(value: number): void {
  void safePlayerCall(() => hostApi.music.setVolume(value));
}

/** 响应从待播列表移除。 */
function onRemoveFromQueue(songId: number): void {
  void safePlayerCall(() => hostApi.music.removeFromQueue(songId));
}

/** 响应定位事件。 */
function onSeek(value: number) {
  dragging.value = false;
  void safePlayerCall(() => hostApi.music.seek(value));
}

/** 响应切换静音事件。 */
function onToggleMute() {
  void safePlayerCall(() => hostApi.music.toggleMute());
}

/** 响应打开队列事件。 */
function onOpenQueue() {
  queueVisible.value = true;
  void refreshQueue();
}

/** 响应切换小程序事件。 */
async function onToggleMini() {
  await safePlayerCall(() => hostApi.music.toggleMini());
}

/** 响应切换 Lyric 事件。 */
async function onToggleLyric() {
  await safePlayerCall(() => hostApi.music.toggleLyric());
}

/** 打开所在文件夹（旧 PlayButtonTypeEnum.OpenFolder：explorer /select 定位文件） */
async function onOpenFolder(row: MusicSongPayload) {
  if (!row.localSongUrl) {
    return;
  }

  try {
    await hostApi.native.revealInExplorer(row.localSongUrl);
  } catch {
    ElMessage.error(t("pages.music.errOpenFolder"));
  }
}

/** 导入本地音乐（多选，wav/mp3/flac 等交给宿主 AudioFileReader 探测） */
async function onImport() {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.music.pickAudioTitle"),
      filter: [
        t("pages.music.filterAudioDesc"),
        t("pages.music.filterAudioPattern"),
        t("pages.music.filterAllDesc"),
        t("pages.music.filterAllPattern"),
      ].join("|"),
      multiselect: true,
    });
    if (picked.canceled || picked.paths.length === 0) {
      return;
    }

    const { added, errors } = await hostApi.music.importLocal(picked.paths);
    if (added.length > 0) {
      ElMessage.success(t("pages.music.msgImported", { count: added.length }));
    }

    for (const err of errors) {
      ElMessage.warning(err);
    }
  } catch {
    // 用户取消选择不提示
  }
}

/* ---- 添加歌曲地址（云音乐） ---- */
const cloudVisible = ref(false);
const cloudUrl = ref("");
const cloudName = ref("");
const cloudAuthor = ref("");
const cloudLyricUrl = ref("");
const cloudAdding = ref(false);
const cloudError = ref("");

/** 响应添加按照地址事件。 */
async function onAddByUrl() {
  const url = cloudUrl.value.trim();
  if (!url) {
    cloudError.value = t("pages.music.errUrlRequired");
    return;
  }

  cloudError.value = "";
  cloudAdding.value = true;
  try {
    const { song, lyricWarning, lyricWarningKey, lyricWarningParams } =
      await hostApi.music.addByUrl({
        url,
        name: cloudName.value.trim() || undefined,
        author: cloudAuthor.value.trim() || undefined,
        lyricUrl: cloudLyricUrl.value.trim() || undefined,
      });
    ElMessage.success(t("pages.music.msgAdded", { name: song.songName }));
    // 歌词拉取失败只是警告：优先用宿主给的词条键渲染当前语言，缺词条时退回原文
    if (lyricWarningKey && te(lyricWarningKey)) {
      ElMessage.warning({
        message: t(lyricWarningKey, lyricWarningParams ?? {}),
        duration: 6000,
      });
    } else if (lyricWarning) {
      ElMessage.warning({ message: lyricWarning, duration: 6000 });
    }
    cloudVisible.value = false;
    cloudUrl.value = "";
    cloudName.value = "";
    cloudAuthor.value = "";
    cloudLyricUrl.value = "";
  } catch (err) {
    cloudError.value = describeError(err);
  } finally {
    cloudAdding.value = false;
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
 *
 * 🔴 **数据在 store、忙碌态在组件**：`cloudConfigured` / `cloudBaseUrl` / `cloudKeyword` /
 * `cloudSongs` / `cloudSearchedKeyword` / `cloudSearchError` / `cloudPage` / `cloudTotalPages`
 * 来自 `stores/music.ts`（切页回来不丢）；下面这几个 busy 标志留在组件里 ——
 * 卸载即归零，不会把下次进入的界面锁死。
 */

/** 搜索请求在跑（转圈 / 禁用一切入口）。 */
const cloudLoading = ref(false);
/** 正在下载的行序号（-1 = 空闲）；接口不给歌曲 Id，行身份只能用序号。 */
const cloudBusyIndex = ref(-1);
const cloudBusyAction = ref<"play" | "enqueue" | "download" | "">("");
/** 「播放全部」是否在跑（整页 10 首都要先下到缓存，期间所有行内动作都该让路）。 */
const cloudAllBusy = ref(false);

/** 云面板里是否有任何一首歌正在忙 —— 所有入口共用这一处判断（DRY，别各处散着写）。 */
const cloudBusy = computed(
  () => cloudAllBusy.value || cloudBusyIndex.value !== -1,
);

/**
 * 「播放全部」的可用性：**只有搜到歌曲列表才可以点**（用户明确要求）。
 * 没有直链的条目播不了，一页全无直链时也禁用 —— 点了必然空转。
 */
const cloudAllDisabled = computed(
  () =>
    cloudLoading.value ||
    cloudSearchedKeyword.value.length === 0 ||
    cloudPlayableCount.value === 0,
);

const cloudSubtitle = computed(() => {
  if (!cloudConfigured.value)
    return t("pages.music.cloudSubtitleNotConfigured");
  // 常驻说明"播放只缓存"这条规则：不然用户播完在本地音乐里找不到这首歌会以为坏了
  if (cloudSearchedKeyword.value.length === 0)
    return t("pages.music.cloudSubtitleIdle");
  return t("pages.music.cloudSubtitleSearched", {
    keyword: cloudSearchedKeyword.value,
    pages: cloudTotalPages.value,
  });
});

const cloudEmptyText = computed(() => {
  if (cloudLoading.value) return t("pages.music.cloudEmptySearching");
  if (cloudSearchedKeyword.value.length > 0) {
    return t("pages.music.cloudEmptyNoMatch", {
      keyword: cloudSearchedKeyword.value,
    });
  }
  return t("pages.music.cloudEmptyNoKeyword");
});

/** 本页里有多少条带直链（不带直链的行无法播放，界面上禁用按钮并标出来）。 */
const cloudPlayableCount = computed(
  () => cloudSongs.value.filter((a) => a.playable).length,
);

/** 处理云端设置。 */
function goCloudSettings(): void {
  void router.push("/settings");
}

/** 刷新云端状态。 */
async function refreshCloudStatus(): Promise<void> {
  try {
    const status = await hostApi.music.cloudStatus();
    cloudConfigured.value = status.configured;
    cloudBaseUrl.value = status.baseUrl;
  } catch {
    // 桥接不可用（纯浏览器开发态）就当没配置
    cloudConfigured.value = false;
    cloudBaseUrl.value = "";
  }
}

/**
 * 当前播放的是不是这一行搜索结果。
 *
 * 云歌曲没有可用的稳定 Id（接口不给），所以按**歌名 + 歌手**判：
 * 点播时正是把这两个字段原样交给宿主，能精确对上。
 * （宿主给「仅缓存」的歌合成负数 Id，但那个 Id 只活在宿主内部与响应里，
 *  翻页后搜索结果重新拉过一遍就没了，所以匹配键仍用歌名 + 歌手。）
 */
function isCloudCurrent(row: MusicCloudSongPayload): boolean {
  if (!state.value.active) return false;
  if (state.value.songName !== row.title) return false;
  const playingArtist = (state.value.author ?? "").trim().toLowerCase();
  const rowArtist = (row.artist ?? "").trim().toLowerCase();
  return (
    playingArtist === rowArtist ||
    playingArtist.length === 0 ||
    rowArtist.length === 0
  );
}

/** 返回云端行 Playing。 */
function cloudRowPlaying(row: MusicCloudSongPayload): boolean {
  return isCloudCurrent(row) && state.value.playing;
}

/**
 * 这一行是不是**已经在本地音乐里**（即之前下载过）。
 *
 * `library` 是整库（侧边四个菜单是它的客户端筛选视图），所以按「歌名 + 歌手」直接查是准的；
 * 歌手只比一边为空的情况（与 {@link isCloudCurrent} 同口径，容忍接口偶尔缺歌手）。
 */
function cloudInLibrary(row: MusicCloudSongPayload): boolean {
  const title = row.title.trim();
  const artist = (row.artist ?? "").trim().toLowerCase();
  return library.value.some((song) => {
    if ((song.songName ?? "").trim() !== title) return false;
    const local = (song.author ?? "").trim().toLowerCase();
    return local === artist || local.length === 0 || artist.length === 0;
  });
}

/**
 * 某一行是否正在忙（下载/缓存一首可能要几十秒，期间整列都别再动）。
 * 「播放全部」在跑时**整列**都忙 —— 那时宿主正在按页串行下缓存，插进来的行内动作只会打架。
 */
function cloudRowBusy(index: number): boolean {
  if (cloudAllBusy.value) return true;
  return cloudBusyIndex.value !== -1 && cloudBusyIndex.value !== index;
}

/**
 * 云搜索结果行的操作项（3 个 → 按项目规范走 RowActionMenu）。
 *
 * 🔴 「下载」是**唯一**能把云歌曲放进「本地音乐」的入口（用户 2026-10-12 要求）：
 * 播放只缓存，所以已下载过的行把这一项显示成「已在本地」并禁用。
 * 有任意一行在忙时全部禁用 —— 与改造前按钮组的 `cloudBusyIndex` 守卫同口径。
 */
function cloudRowActions(
  row: MusicCloudSongPayload,
  index: number,
): RowActionItem[] {
  const playing = cloudRowPlaying(row);
  const inLibrary = cloudInLibrary(row);
  const blocked = !row.playable || cloudRowBusy(index);
  return [
    {
      command: "play",
      label: playing ? t("pages.music.menuStop") : t("pages.music.menuPlay"),
      icon: playing ? VideoPause : CaretRight,
      disabled: blocked,
    },
    {
      command: "enqueue",
      label: t("pages.music.menuEnqueue"),
      icon: Plus,
      disabled: blocked,
    },
    {
      command: "download",
      label: inLibrary
        ? t("pages.music.menuInLibrary")
        : t("pages.music.menuDownload"),
      icon: Download,
      disabled: blocked || inLibrary,
      divided: true,
    },
  ];
}

/** 响应云端行命令事件。 */
function onCloudRowCommand(
  command: string,
  row: MusicCloudSongPayload,
  index: number,
): void {
  if (cloudBusy.value) return;
  if (command === "play") {
    void onCloudPlay(row, false, index);
  } else if (command === "enqueue") {
    void onCloudPlay(row, true, index);
  } else if (command === "download") {
    void onCloudDownload(row, index);
  }
}

/**
 * 搜索（翻页也走这里）。
 * 🔴 模板里必须写成 `@click="onCloudSearch(1)"` 而不是 `@click="onCloudSearch"` ——
 * 直接挂函数会把 MouseEvent 当 page 传进来。
 */
async function onCloudSearch(page = 1): Promise<void> {
  const keywords = cloudKeyword.value.trim();
  if (keywords.length === 0) {
    ElMessage.warning(t("pages.music.warnKeywordRequired"));
    return;
  }
  if (cloudLoading.value) return;

  // 🔴 页码先夹到 [1, 已知总页数]。越界页服务端**不报 4xx**：totalPages 压成 1、perPage/count
  // 归零、songs 回空数组（实测 page 361 / 400 / 5000 全是这样）。所以越界请求一旦发出去，
  // 状态就被写坏成「第 361 / 1 页」，「上一页」只能一路减下去 —— 翻页器等于废掉。
  // 界面上末页的「下一页」本来就是禁用的，这里再兜一道：只发合法页，不给服务端"压扁"的机会。
  const lastPage = Math.max(1, cloudTotalPages.value);
  const target = Math.min(Math.max(1, page), lastPage);
  if (target !== page) {
    ElMessage.info(t("pages.music.infoLastPage"));
    return;
  }

  cloudLoading.value = true;
  cloudSearchError.value = "";
  try {
    const result = await hostApi.music.cloudSearch({ keywords, page: target });
    cloudSongs.value = result.songs;
    cloudSearchedKeyword.value = result.keywords;
    cloudPage.value = result.page;
    // 本页一条都没有时别采信 totalPages（越界响应里它恒为 1），保住已知页数
    cloudTotalPages.value =
      result.songs.length > 0 ? Math.max(1, result.totalPages) : lastPage;
  } catch (err) {
    cloudSongs.value = [];
    cloudSearchedKeyword.value = "";
    cloudPage.value = 1;
    cloudTotalPages.value = 1;
    cloudSearchError.value = describeError(err);
    // 地址被清空/写错时退回引导态：按错误码判定，不做文案匹配
    if (err instanceof HostCallError && err.code === "CloudNotConfigured") {
      cloudConfigured.value = false;
    }
  } finally {
    cloudLoading.value = false;
  }
}

/** 响应云端行 Dbl 点击事件。 */
function onCloudRowDblClick(row: MusicCloudSongPayload): void {
  void onCloudPlay(row, false, cloudSongs.value.indexOf(row));
}

/**
 * 播放 / 加入待播一首云歌曲 —— **只缓存到本地，不加入「本地音乐」**。
 *
 * 🔴 用户 2026-10-12 要求：点播不该顺带把歌塞进本地音乐列表，只有「下载」才入库。
 * 所以这里**故意不调 `upsertLibrarySong`**（那会让搜索结果占用一个本地主键、凭空出现在左侧歌单里，
 * 而宿主那边根本没有对应的库行）。
 *
 * 已在播的那首再点「播放」就是「停止」：直接走本地播放/停止，不绕一圈网络。
 */
async function onCloudPlay(
  row: MusicCloudSongPayload,
  enqueue: boolean,
  index: number,
): Promise<void> {
  if (cloudBusy.value) return;

  if (!row.playable) {
    ElMessage.warning(t("pages.music.warnNoPlayableUrl"));
    return;
  }

  if (!enqueue && cloudRowPlaying(row)) {
    try {
      syncFromState(await hostApi.music.playOrStop(state.value.songId));
    } catch (err) {
      ElMessage.error(describeError(err));
    }
    return;
  }

  cloudBusyIndex.value = index;
  cloudBusyAction.value = enqueue ? "enqueue" : "play";
  try {
    const result = await hostApi.music.cloudPlay({
      url: row.mp3Url,
      name: row.title,
      artist: row.artist,
      lyric: row.lyric,
      enqueue,
    });
    syncFromState(result.state);
    if (queueVisible.value) void refreshQueue();

    if (enqueue) {
      ElMessage.success(
        t("pages.music.msgEnqueued", { name: result.song.songName }),
      );
    } else if (result.inLibrary) {
      // 之前下载过 → 播的是本地那行，不重复提示"仅缓存"
      ElMessage.success(
        t("pages.music.msgNowPlaying", { name: result.song.songName }),
      );
    } else {
      // 首次点播会先下到缓存：把"缓存 ≠ 入库"说清楚，否则用户会去本地音乐里找不到
      ElMessage.success({
        message: result.fetched
          ? t("pages.music.msgCachedPlaying", { name: result.song.songName })
          : t("pages.music.msgPlayingCacheOnly", {
              name: result.song.songName,
            }),
        duration: 5000,
      });
    }

    // 歌词取不到不挡播放（个别结果没有 lrcText），只轻提示一声
    if (!enqueue && !result.lyricLoaded) {
      ElMessage.info({ message: t("pages.music.infoNoLyric"), duration: 4000 });
    }
  } catch (err) {
    ElMessage.error(describeError(err));
  } finally {
    cloudBusyIndex.value = -1;
    cloudBusyAction.value = "";
  }
}

/**
 * 下载一首云歌曲入库 —— 此后它才出现在「本地音乐」里。
 *
 * 宿主会复用仅缓存播放时下过的文件（不重复下载），已在库的歌幂等返回。
 */
async function onCloudDownload(
  row: MusicCloudSongPayload,
  index: number,
): Promise<void> {
  if (cloudBusy.value) return;

  if (!row.playable) {
    ElMessage.warning(t("pages.music.warnNoPlayableUrl"));
    return;
  }

  if (cloudInLibrary(row)) {
    ElMessage.info(t("pages.music.infoAlreadyInLibrary", { title: row.title }));
    return;
  }

  cloudBusyIndex.value = index;
  cloudBusyAction.value = "download";
  try {
    const result = await hostApi.music.cloudDownload({
      url: row.mp3Url,
      name: row.title,
      artist: row.artist,
      lyric: row.lyric,
    });
    upsertLibrarySong(result.song);
    if (queueVisible.value) void refreshQueue();

    if (result.added) {
      ElMessage.success({
        message: result.downloaded
          ? t("pages.music.msgDownloaded", { name: result.song.songName })
          : t("pages.music.msgAddedReuse", { name: result.song.songName }),
        duration: 5000,
      });
    } else {
      ElMessage.info(
        t("pages.music.infoAlreadyInLibrary", { title: result.song.songName }),
      );
    }

    if (!result.lyricLoaded) {
      ElMessage.info({
        message: t("pages.music.infoNoLyricManual"),
        duration: 4000,
      });
    }
  } catch (err) {
    ElMessage.error(describeError(err));
  } finally {
    cloudBusyIndex.value = -1;
    cloudBusyAction.value = "";
  }
}

/**
 * 「播放全部」：把**当前页**的云歌曲加入待播列表，并从第一首开始播。
 *
 * 🔴 用户 2026-10-12 要求：「播放全部」只对当前页生效（不是"所有搜索结果"——
 * 那些还得先翻页翻出来），且**只有搜到歌曲列表时**才能点（见 {@link cloudAllDisabled}）。
 *
 * 🔴 整批交给宿主**一次**桥接调用：一页 10 首要下 10 个文件，在前端循环会让
 * 「下一首」和「上一首还没下完」互相打架；串行编排在宿主侧（`PlayCloudAllAsync`）。
 * 与单曲「播放」同一语义：**只缓存、不入库** —— 不会因为点了「播放全部」就往本地音乐塞 10 首。
 */
async function onCloudPlayAll(): Promise<void> {
  if (cloudBusy.value) return;

  const playable = cloudSongs.value.filter((a) => a.playable);
  if (playable.length === 0) {
    ElMessage.warning(t("pages.music.warnNoPlayableOnPage"));
    return;
  }

  cloudAllBusy.value = true;
  try {
    const result = await hostApi.music.cloudPlayAll(
      playable.map((a) => ({
        url: a.mp3Url,
        name: a.title,
        artist: a.artist,
        lyric: a.lyric,
      })),
    );
    syncFromState(result.state);
    if (queueVisible.value) void refreshQueue();

    // 如实报出被跳过的：无直链 + 下载失败，别让用户以为"整页都进队列了"
    const missed: string[] = [];
    if (result.skipped > 0)
      missed.push(t("pages.music.missedNoDirect", { count: result.skipped }));
    if (result.failed > 0)
      missed.push(t("pages.music.missedFailed", { count: result.failed }));
    ElMessage.success({
      message:
        t("pages.music.msgQueuedAll", { count: result.queuedCount }) +
        (missed.length > 0
          ? t("pages.music.msgQueuedAllSkipped", {
              items: missed.join(t("pages.music.listSeparator")),
            })
          : ""),
      duration: 5000,
    });
  } catch (err) {
    ElMessage.error(describeError(err));
  } finally {
    cloudAllBusy.value = false;
  }
}

/**
 * 把入库行并进本地库：宿主随后广播 `music.library` 再校正一次。
 *
 * 🔴 只给「下载」链路用（**播放不再调用**）—— 播放只缓存、不产生库行，
 * 混进 `library` 会让左侧歌单出现一个宿主库里并不存在的条目。
 */
function upsertLibrarySong(song: MusicSongPayload): void {
  const index = library.value.findIndex((a) => a.id === song.id);
  if (index >= 0) {
    library.value.splice(index, 1, song);
  } else {
    library.value.push(song);
  }
}

/* ---- 歌词（B 手动粘贴；A 同名 .lrc 关联与 C 内嵌标签在宿主导入/添加时完成） ---- */
const lyricVisible = ref(false);
const lyricSong = ref<MusicSongPayload | null>(null);
const lyricText = ref("");
const lyricSaving = ref(false);

/** 响应编辑 Lyric 事件。 */
function onEditLyric(row: MusicSongPayload) {
  lyricSong.value = row;
  lyricText.value = row.lyric ?? "";
  lyricVisible.value = true;
}

/** 响应保存 Lyric 事件。 */
async function onSaveLyric() {
  if (!lyricSong.value) {
    return;
  }

  lyricSaving.value = true;
  try {
    await hostApi.music.setLyric({
      songId: lyricSong.value.id,
      lyric: lyricText.value,
    });
    lyricVisible.value = false;
    ElMessage.success(t("pages.music.msgLyricSaved"));
  } catch (err) {
    ElMessage.error(describeError(err));
  } finally {
    lyricSaving.value = false;
  }
}

/* ---- 工具 ---- */
function formatTime(seconds: number): string {
  const total = Math.max(0, Math.round(seconds));
  const mm = String(Math.floor(total / 60)).padStart(2, "0");
  const ss = String(total % 60).padStart(2, "0");
  return `${mm}:${ss}`;
}

/** 描述错误。 */
function describeError(err: unknown): string {
  return formatHostError(err);
}

/* ---- 生命周期 ---- */
const disposers: Array<() => void> = [];

onMounted(async () => {
  disposers.push(
    onHostEvent<MusicStatePayload>(HostMessageNames.MusicState, syncFromState),
  );
  disposers.push(
    onHostEvent<{ changed: boolean }>(HostMessageNames.MusicLibrary, () => {
      void hostApi.music
        .library()
        .then((r) => (library.value = r.songs))
        .catch(() => {
          // 库事件触发的重拉失败：下次事件再试，不打断播放
        });
    }),
  );

  try {
    const [snapshot, lib] = await Promise.all([
      hostApi.music.state(),
      hostApi.music.library(),
    ]);
    syncFromState(snapshot);
    library.value = lib.songs;
    await hostApi.music.pageMounted();
  } catch (err) {
    ElMessage.error(describeError(err));
  } finally {
    // 🔴 失败也要结束首屏骨架，否则页面永远停在骨架屏
    markLoaded();
  }

  void refreshCloudStatus();
});

onUnmounted(async () => {
  for (const dispose of disposers) {
    dispose();
  }

  // 页面卸载：小窗口弹出 + 保存播放状态（旧 MusicPage_Unloaded + Destroy）
  try {
    await hostApi.music.pageUnmounted();
  } catch {
    // 桥接不可用（开发态浏览器）就算了
  }
});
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
    font-size: var(--yd-font-md);
    font-weight: 600;

    .author {
      font-size: var(--yd-font-xs);
      font-weight: 400;
      color: var(--el-text-color-secondary);
    }
  }

  .note-icon {
    color: var(--el-color-primary);
  }

  .now-lyric {
    margin-top: 4px;
    font-size: var(--yd-font-xs);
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
    /* 原 140px：中英文菜单项 + 计数标签挤在一行，英文下换行更明显。
       2026-10-27 按 UI/UX 优化方案放宽到 190px（此前是 2026-10-12 主动收窄的结果）。 */
    width: 190px;
    min-width: 190px;
    flex-shrink: 0;

    :deep(.el-card__body) {
      padding: 8px;
    }

    /* 🔴 用户 2026-10-12 晚：「左侧菜单没有向左对齐」—— 推翻白天那条"居中"：
       五个菜单项文字长短不一，居中后图标竖着错开、参差不齐。改回 EP 默认的
       左对齐（图标 + 文字统一贴左），计数用 margin-left:auto 靠右成一列，
       这才是常规侧栏的样子。 */
    :deep(.el-menu) {
      border-right: none;
    }

    /* 菜单项内部：图标 + 标题 + 计数三者一行，不换行不重叠 */
    :deep(.el-menu-item) {
      display: flex;
      align-items: center;
      gap: 8px;
      white-space: nowrap;
      padding: 0 8px !important;
    }

    .menu-count {
      margin-left: auto;
      flex-shrink: 0;
      font-size: var(--yd-font-xs);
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
        font-size: var(--yd-font-xs);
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
        font-size: var(--yd-font-xs);
        color: var(--el-text-color-secondary);
      }

      .cloud-header__actions {
        display: flex;
        align-items: center;
        gap: 4px;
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
        font-size: var(--yd-font-xs);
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
      font-size: var(--yd-font-xs);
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
      font-size: var(--yd-font-xs);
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

      .cloud-song__busy {
        flex-shrink: 0;
        color: var(--el-color-primary);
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

  .control-buttons {
    display: flex;
    align-items: center;
    gap: 4px;
    flex-shrink: 0;

    /* 🔴 主播放键的三角要明显大于其余控制图标（用户 2026-10-30：
       CaretRight 本身字形偏小，默认 14px 的 el-icon 在 32px 圆钮里空旷） */
    .el-button--primary .el-icon {
      font-size: 22px;
    }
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
    font-size: var(--yd-font-xs);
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
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    text-align: center;
  }

  .queue-name {
    flex: 1;
    overflow: hidden;
    font-size: var(--yd-font-xs);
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
    font-family: Consolas, "Courier New", monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.7;
  }
}
</style>

