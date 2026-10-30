<script setup lang="ts">
import { computed, ref } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage } from "element-plus";
import { isDomainAvailable } from "@/api/host";
import type { ApiHttpResponse, ApiHeaderPair } from "@/types/host";
import { statusTone } from "@/utils/apiClient/model";
import {
  charsetLabel,
  detectLanguage,
  formatBytes,
  formatDuration,
  prettyBody,
  statusLine,
  statusLineKind,
  type BodyLanguage,
} from "@/utils/apiClient/response";
import { CopyDocument } from '@element-plus/icons-vue';
import { copyText } from '@/api/web'

/**
 * 响应面板
 * ----------------------------------------------------------------------------
 * 四视图：正文 / 预览 / Cookie / 响应头。
 *
 * 附加能力：
 * - 「时间线」视图：TTFB / 总耗时 / 重定向链 / 实际发出的请求头
 * - 正文「格式化」开关。
 * - 正文关键词高亮 + 匹配计数。
 * - 二进制正文的图片预览。
 *
 * 🔴 判「文本 / 二进制」的权威在宿主（`ApiHttpEngine` 三层判据），
 * 前端只消费 `bodyIsBinary` + `bodyBase64`，不自己猜。
 *
 * 🔴 词条在 `pages.apiClientResponse.*`（本面板专属）。
 */
const { t, te } = useI18n();

/** 渲染宿主失败原因：优先词条键（含参数），缺词条时回落到错误码。 */
function apiErrorText(res: ApiHttpResponse | null | undefined): string {
  if (!res) return "";
  if (res.errorMessageKey) {
    return te(res.errorMessageKey)
      ? t(res.errorMessageKey, res.errorMessageParams ?? {})
      : (res.errorCode ?? "");
  }
  return res.errorMessage ?? "";
}

const props = defineProps<{
  response: ApiHttpResponse | null;
  /** 请求是否在飞（此期间保留上一次结果，只叠加加载态） */
  sending: boolean;
}>();

type ViewKey = "body" | "preview" | "headers" | "cookies" | "timeline";

const view = ref<ViewKey>("body");
/** 正文是否格式化（JSON / XML 才有效果） */
const pretty = ref(true);
/** 正文是否自动换行 */
const wrap = ref(true);
/** 正文搜索词 */
const search = ref("");
/** 是否只让搜索高亮而不滚动（无滚动容器时的简化实现） */
const clipboardAvailable = isDomainAvailable("native");

// ---------------------------------------------------------------------------
// 概览（状态 / 耗时 / 大小 + 若干补充）
// ---------------------------------------------------------------------------
const tone = computed(() => statusTone(props.response));
/**
 * 状态行文本。
 *
 * 🔴 「未发送 / 已取消」是界面文案 —— 工具层只给语义分类（`statusLineKind`），
 *    这里按分类取对应词条。
 */
const statusText = computed(() => {
  switch (statusLineKind(props.response)) {
    case "notSent":
      return t("pages.apiClientResponse.statusNotSent");
    case "canceled":
      return t("pages.apiClientResponse.statusCanceled");
    default:
      return statusLine(props.response);
  }
});
const hasResult = computed(() => !!props.response);
const failed = computed(() => !!props.response && !props.response.ok);

/**
 * 状态语义色。
 * 语义色：成功 `#2E7D32` / 失败 `#D32F2F`，另补 3xx 的告警色。
 * 现已全部 token 化（返回值是 CSS 变量引用，由 :style 绑定消费）。
 *
 * 🔴 注意用**低饱和底色 + 高饱和文字**的两段式，直接拿语义色当背景在暗色主题下
 * 会糊成一片（对比度不足）。
 */
const toneColor = computed(() => {
  switch (tone.value) {
    case "ok":
      return "var(--yd-status-ok)";
    case "warn":
      return "var(--yd-status-warn)";
    case "fail":
      return "var(--yd-status-error)";
    default:
      return "var(--yd-status-idle)";
  }
});

/** 正文语言 */
const language = computed<BodyLanguage>(() =>
  detectLanguage(props.response?.contentType, props.response?.bodyText ?? ""),
);

/** 正文原文（二进制时为空串） */
const rawBody = computed(() => props.response?.bodyText ?? "");

/** 美化结果（失败回原文 + 原因，不抛异常） */
const prettyResult = computed(() => prettyBody(rawBody.value, language.value));

/** 实际展示的正文 */
const displayBody = computed(() =>
  pretty.value ? prettyResult.value.text : rawBody.value,
);

const languageLabel = computed(() => {
  switch (language.value) {
    case "json":
      return "JSON";
    case "xml":
      return "XML";
    case "html":
      return "HTML";
    case "binary":
      return t("pages.apiClientResponse.langBinary");
    default:
      return t("pages.apiClientResponse.langText");
  }
});

/** 图片型二进制正文（可预览） */
const imagePreviewUrl = computed(() => {
  const res = props.response;
  if (!res?.bodyIsBinary || !res.bodyBase64) return "";
  const type = (res.contentType ?? "").toLowerCase();
  if (!type.startsWith("image/")) return "";
  return `data:${type.split(";")[0]};base64,${res.bodyBase64}`;
});

/** HTML 预览 */
const htmlPreview = computed(() => {
  const res = props.response;
  if (!res) return "";
  return res.bodyText ?? "";
});

// ---------------------------------------------------------------------------
// 搜索高亮
// ---------------------------------------------------------------------------
/** HTML 转义（高亮走 v-html，必须先转义正文里的尖括号） */
function escapeHtml(text: string): string {
  return text
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

/** 正则元字符转义（用户输入当字面量匹配，不当正则） */
function escapeRegExp(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

const matchCount = computed(() => {
  const needle = search.value.trim();
  if (!needle) return 0;
  return displayBody.value.split(needle).length - 1;
});

/** 带高亮的正文 HTML；无搜索词时不走 v-html（避免无谓的转义开销） */
const highlightedBody = computed(() => {
  const needle = search.value.trim();
  if (!needle) return "";
  const pattern = new RegExp(escapeRegExp(needle), "gi");
  return escapeHtml(displayBody.value).replace(
    pattern,
    (m) => `<mark>${m}</mark>`,
  );
});

// ---------------------------------------------------------------------------
// 代码视图（Bruno 的正文形态）：行号槽 + JSON 语法着色
// ---------------------------------------------------------------------------

/** 🔴 着色上限：正则逐字符扫描在大正文上是 O(n) 但会造一个同等大小的 HTML 串，
 * 超过这条线就退回纯文本 —— 2MB 的响应不至于把渲染线程卡死。 */
const HIGHLIGHT_MAX_CHARS = 512 * 1024;

/**
 * JSON 语法着色（浅色主题下的 One Light 色板）。
 *
 * 为什么不用 highlight.js：只为 JSON 一种语言引 100+ kB 不值当（本项目对第三方库的
 * 门槛一贯是"先问能不能自己写"），JSON 的词法足够简单 —— 字符串 / 数字 / 字面量 /
 * 标点四类，一条正则就能切开。
 *
 * 🔴 顺序敏感：必须**在原文上做 token 切分**，逐段 `escapeHtml` 后再拼 v-html。
 * 先 escape 再切分是错的 —— 引号已被换成 `&quot;`，字符串词法就再也匹配不上了。
 */
const jsonHighlighted = computed(() => {
  if (language.value !== "json") return "";
  const text = displayBody.value;
  if (!text || text.length > HIGHLIGHT_MAX_CHARS) return "";

  const pattern =
    /("(?:\\u[a-fA-F0-9]{4}|\\[^u]|[^\\"])*"(\s*:)?|\b(?:true|false|null)\b|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)/g;
  const parts: string[] = [];
  let last = 0;
  for (const match of text.matchAll(pattern)) {
    const start = match.index ?? 0;
    parts.push(escapeHtml(text.slice(last, start)));
    const token = match[0];
    let cls = "tok-num";
    if (token.startsWith('"'))
      cls = /:\s*$/.test(token) ? "tok-key" : "tok-str";
    else if (token === "true" || token === "false" || token === "null")
      cls = "tok-atom";
    parts.push(`<span class="${cls}">${escapeHtml(token)}</span>`);
    last = start + token.length;
  }
  parts.push(escapeHtml(text.slice(last)));
  return parts.join("");
});

/** 正文行数（状态栏 + 行号槽共用） */
const bodyLineCount = computed(() => {
  const text = displayBody.value;
  if (!text) return 0;
  let count = 1;
  for (let i = 0; i < text.length; i++) {
    if (text.charCodeAt(i) === 10) count += 1;
  }
  return count;
});

/** 行号槽文本（1..n 竖排） */
const gutterText = computed(() => {
  const lines: number[] = [];
  for (let i = 1; i <= bodyLineCount.value; i++) lines.push(i);
  return lines.join("\n");
});

/** 是否走"代码视图"（行号 + 着色）；纯文本 / 二进制 / 预览都不走 */
const showCodeView = computed(
  () => !props.response?.bodyIsBinary && bodyLineCount.value <= 20000,
);

/** 格式化是否真的生效（没生效时给一行小字提示，不弹错误） */
const prettyNote = computed(() => {
  if (!pretty.value || language.value === "binary" || !rawBody.value) return "";
  if (prettyResult.value.error) {
    return t("pages.apiClientResponse.prettyFailed", {
      msg: prettyResult.value.error,
    });
  }
  if (!prettyResult.value.applied) return "";
  return "";
});

// ---------------------------------------------------------------------------
// 头 / Cookie
// ---------------------------------------------------------------------------
/** 响应头文本（`Key: Value` 逐行拼接） */
const headerText = computed(() =>
  (props.response?.headers ?? [])
    .map((h: ApiHeaderPair) => `${h.key}: ${h.value}`)
    .join("\n"),
);

/** 实际发出的请求头（含传输层自动添加的） */
const requestHeaderText = computed(() =>
  (props.response?.requestHeaders ?? [])
    .map((h: ApiHeaderPair) => `${h.key}: ${h.value}`)
    .join("\n"),
);

/**
 * Cookie 视图的两种呈现：
 * ① 解析后的结构化清单（可读、能看 SameSite / HttpOnly）；
 * ② `Set-Cookie` 原始行（用 `"; "` 拼成一串）。
 * 两者都给 —— 原始行是**兜底**：解析漏字段时用户仍能看见服务端原话。
 */
const parsedCookies = computed(() => props.response?.cookies ?? []);
const setCookieRaw = computed(() => props.response?.setCookieRaw ?? []);

/** `Set-Cookie` 原始串（保持原样，便于对照） */
const legacyCookieString = computed(() => setCookieRaw.value.join("; "));

// ---------------------------------------------------------------------------
// 时间线
// ---------------------------------------------------------------------------
const redirects = computed(() => props.response?.redirects ?? []);

// ---------------------------------------------------------------------------
// 动作
// ---------------------------------------------------------------------------
/**
 * 复制一段文本。
 *
 * @param what 被复制对象的**词条 key**（如 `pages.apiClientResponse.targetHeaders`）
 */
async function copy(text: string, whatKey: string): Promise<void> {
  const what = t(whatKey);
  if (!text) {
    ElMessage.warning(t("pages.apiClientResponse.copyNothing", { what }));
    return;
  }

  try {
    if (clipboardAvailable) {
      await copyText(text);
    } else {
      await navigator.clipboard.writeText(text);
    }
    ElMessage.success(t("pages.apiClientResponse.copyDone", { what }));
  } catch (cause: unknown) {
    // 剪贴板是全局独占资源，被别的进程占用时会失败（CLIPBRD_E_CANT_OPEN）
    ElMessage.error(
      t("pages.apiClientResponse.copyFailed", {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    );
  }
}

/** 当前视图的纯文本（供「复制」按钮用） */
function currentText(): string {
  switch (view.value) {
    case "body":
      return displayBody.value;
    case "headers":
      return headerText.value;
    case "cookies":
      return legacyCookieString.value;
    case "timeline":
      return timelineText.value;
    default:
      return htmlPreview.value;
  }
}

const timelineText = computed(() => {
  const res = props.response;
  if (!res) return "";
  const lines = [
    t("pages.apiClientResponse.tlStatus", { v: statusText.value }),
    t("pages.apiClientResponse.tlHttpVersion", { v: res.httpVersion ?? "-" }),
    t("pages.apiClientResponse.tlMethod", { v: res.method ?? "-" }),
    t("pages.apiClientResponse.tlFinalUrl", { v: res.finalUrl ?? "-" }),
    t("pages.apiClientResponse.tlTtfb", { v: formatDuration(res.ttfbMs) }),
    t("pages.apiClientResponse.tlTotal", { v: formatDuration(res.totalMs) }),
    t("pages.apiClientResponse.tlSize", { v: formatBytes(res.sizeBytes) }),
    t("pages.apiClientResponse.tlContentLength", {
      v: res.contentLengthHeader ?? "-",
    }),
    t("pages.apiClientResponse.tlCharset", { v: charsetLabel(res) || "-" }),
    t("pages.apiClientResponse.tlRedirects", { n: redirects.value.length }),
  ];
  if (redirects.value.length > 0) {
    lines.push(
      "",
      t("pages.apiClientResponse.tlRedirectChain"),
      ...redirects.value.map((url, i) => `  ${i + 1}. ${url}`),
    );
  }
  if (res.errorCode) {
    lines.push(
      "",
      t("pages.apiClientResponse.tlErrorCode", { v: res.errorCode }),
      t("pages.apiClientResponse.tlErrorMessage", {
        v: res.errorMessage ?? "-",
      }),
    );
  }
  return lines.join("\n");
});
</script>

<template>
  <div class="resp">
    <!-- 概览条：状态 / 耗时 / 大小 + 版本与最终 URL -->
    <div class="resp__bar">
      <span class="resp__dot" :style="{ background: toneColor }" />
      <span class="resp__status" :style="{ color: toneColor }">{{
        statusText
      }}</span>

      <template v-if="response?.ok">
        <el-divider direction="vertical" />
        <span
          class="resp__metric"
          :title="t('pages.apiClientResponse.titleTtfb')"
        >
          TTFB <b>{{ formatDuration(response.ttfbMs) }}</b>
        </span>
        <span
          class="resp__metric"
          :title="t('pages.apiClientResponse.titleTotal')"
        >
          {{ t("pages.apiClientResponse.metricTotal") }}
          <b>{{ formatDuration(response.totalMs) }}</b>
        </span>
        <span class="resp__metric">
          {{ t("pages.apiClientResponse.metricSize") }}
          <b>{{ formatBytes(response.sizeBytes) }}</b>
        </span>
        <span
          v-if="bodyLineCount > 1"
          class="resp__metric"
          :title="t('pages.apiClientResponse.metricLines')"
        >
          {{ t("pages.apiClientResponse.metricLines") }}
          <b>{{ bodyLineCount }}</b>
        </span>
        <span v-if="response.httpVersion" class="resp__metric">{{
          response.httpVersion
        }}</span>
        <span v-if="charsetLabel(response)" class="resp__metric">{{
          charsetLabel(response)
        }}</span>
      </template>

      <span class="resp__spacer" />

      <el-button
        v-if="hasResult"
        link
        size="small"
        :disabled="!currentText()"
        :icon="CopyDocument"
        @click="copy(currentText(), 'pages.apiClientResponse.targetView')"
      >
        {{ t("pages.apiClientResponse.btnCopy") }}
      </el-button>
    </div>

    <!-- 失败态：宿主把网络层失败也包在同一个对象里，这里单独一张告警 -->
    <el-alert
      v-if="failed"
      class="resp__error"
      type="error"
      :closable="false"
      show-icon
      :title="`${response?.errorCode ?? 'Error'} —— ${statusText}`"
      :description="
        response?.errorMessage ?? t('pages.apiClientResponse.errNotCompleted')
      "
    />

    <!-- 未发送 -->
    <el-empty
      v-if="!hasResult && !sending"
      :description="t('pages.apiClientResponse.emptyNotSent')"
      :image-size="80"
    />
    <el-skeleton v-else-if="!hasResult && sending" :rows="6" animated />

    <template v-else-if="hasResult">
      <el-tabs v-model="view" class="resp__tabs">
        <!-- ── 正文 ────────────────────────────────────────────── -->
        <el-tab-pane name="body">
          <template #label>
            <span
              >{{ t("pages.apiClientResponse.tabBody")
              }}<i v-if="languageLabel" class="resp__lang">{{
                languageLabel
              }}</i></span
            >
          </template>

          <div class="resp__tools">
            <el-checkbox v-model="pretty" size="small">{{
              t("pages.apiClientResponse.chkPretty")
            }}</el-checkbox>
            <el-checkbox v-model="wrap" size="small">{{
              t("pages.apiClientResponse.chkWrap")
            }}</el-checkbox>
            <el-input
              v-model="search"
              size="small"
              :placeholder="t('pages.apiClientResponse.phSearch')"
              clearable
              class="resp__search"
            >
              <template #append>
                <span class="resp__count">{{
                  search.trim() ? matchCount : "—"
                }}</span>
              </template>
            </el-input>
          </div>

          <div v-if="prettyNote" class="resp__note">{{ prettyNote }}</div>

          <!-- 二进制：图片可预览，其余给字节提示 -->
          <div v-if="response?.bodyIsBinary" class="resp__binary">
            <img
              v-if="imagePreviewUrl"
              :src="imagePreviewUrl"
              class="resp__image"
              :alt="t('pages.apiClientResponse.altImage')"
            />
            <div v-else class="resp__binary-hint">
              <el-icon><Document /></el-icon>
              <span>
                {{
                  t("pages.apiClientResponse.binaryBody", {
                    type:
                      response.contentType ||
                      t("pages.apiClientResponse.unknownType"),
                    size: formatBytes(response.sizeBytes),
                  })
                }}
              </span>
            </div>
          </div>

          <!-- 代码视图：行号槽 + 语法着色（Bruno 的正文形态）。
               🔴 自动换行打开时**隐藏行号**：折行会让第 N 行的视觉位置与行号错位，
               与其给一个"对不上号"的行号，不如收起来。
               🔴 JSON 着色与搜索高亮**互斥**：两层 v-html 叠在一起会把 <mark> 标签
               一起着色/转义，先到先得 —— 搜索时优先高亮（那是用户此刻要找的）。 -->
          <div
            v-else-if="showCodeView"
            class="resp__code"
            :class="{ 'is-wrap': wrap }"
          >
            <div v-if="!wrap" class="resp__gutter mono">{{ gutterText }}</div>
            <pre
              v-if="search.trim()"
              class="resp__code-text mono"
              :class="{ 'is-wrap': wrap }"
              v-html="highlightedBody"
            />
            <pre
              v-else-if="jsonHighlighted"
              class="resp__code-text mono"
              :class="{ 'is-wrap': wrap }"
              v-html="jsonHighlighted"
            />
            <pre
              v-else
              class="resp__code-text mono"
              :class="{ 'is-wrap': wrap }"
              >{{ displayBody }}</pre>
          </div>

          <pre v-else class="resp__body mono" :class="{ 'is-wrap': wrap }">{{
            displayBody
          }}</pre>
        </el-tab-pane>

        <!-- ── 预览 ───────────────────────────────────────────── -->
        <el-tab-pane
          :label="t('pages.apiClientResponse.tabPreview')"
          name="preview"
        >
          <div class="resp__tools">
            <span class="resp__hint">
              {{ t("pages.apiClientResponse.previewHint") }}
            </span>
          </div>
          <!--
            🔴 sandbox 只给 allow-same-origin（让相对路径的资源能解析），
            **不给 allow-scripts** —— 响应正文是不可信输入，不能让它执行脚本。
          -->
          <iframe
            v-if="htmlPreview"
            class="resp__frame"
            sandbox="allow-same-origin"
            referrerpolicy="no-referrer"
            :srcdoc="htmlPreview"
          />
          <el-empty
            v-else
            :description="t('pages.apiClientResponse.emptyBody')"
            :image-size="60"
          />
        </el-tab-pane>

        <!-- ── 响应头 ─────────────────────────────────────────── -->
        <el-tab-pane name="headers">
          <template #label>
            <span
              >{{ t("pages.apiClientResponse.targetHeaders")
              }}<i class="resp__lang">{{
                response?.headers.length ?? 0
              }}</i></span
            >
          </template>

          <div class="resp__tools">
            <el-button
              link
              size="small"
              :icon="CopyDocument"
              @click="copy(headerText, 'pages.apiClientResponse.targetHeaders')"
            >
              {{ t("pages.apiClientResponse.btnCopyHeaders") }}
            </el-button>
            <el-button
              link
              size="small"
              :icon="CopyDocument"
              @click="
                copy(
                  requestHeaderText,
                  'pages.apiClientResponse.targetRequestHeaders',
                )
              "
            >
              {{ t("pages.apiClientResponse.btnCopyRequestHeaders") }}
            </el-button>
          </div>

          <el-table
            :data="response?.headers ?? []"
            size="small"
            class="resp__table"
            stripe
          >
            <el-table-column
              prop="key"
              :label="t('pages.apiClientResponse.colName')"
              width="220"
            />
            <el-table-column
              prop="value"
              :label="t('pages.apiClientResponse.colValue')"
              show-overflow-tooltip
            />
            <el-table-column label="" width="70" align="center">
              <template #default="{ row }">
                <el-tag
                  v-if="row.auto"
                  size="small"
                  type="info"
                  effect="plain"
                  >{{ t("pages.apiClientResponse.colAuto") }}</el-tag
                >
              </template>
            </el-table-column>
          </el-table>

          <div class="resp__subtitle">
            {{ t("pages.apiClientResponse.subRequestHeaders") }}
            <span class="resp__subhint">{{
              t("pages.apiClientResponse.subhintRequestHeaders")
            }}</span>
          </div>
          <el-table
            :data="response?.requestHeaders ?? []"
            size="small"
            class="resp__table"
            stripe
          >
            <el-table-column
              prop="key"
              :label="t('pages.apiClientResponse.colName')"
              width="220"
            />
            <el-table-column
              prop="value"
              :label="t('pages.apiClientResponse.colValue')"
              show-overflow-tooltip
            />
            <el-table-column label="" width="70" align="center">
              <template #default="{ row }">
                <el-tag
                  v-if="row.auto"
                  size="small"
                  type="info"
                  effect="plain"
                  >{{ t("pages.apiClientResponse.colAuto") }}</el-tag
                >
              </template>
            </el-table-column>
          </el-table>
        </el-tab-pane>

        <!-- ── Cookie ─────────────────────────────────────────── -->
        <el-tab-pane name="cookies">
          <template #label>
            <span
              >{{ t("pages.apiClientResponse.tabCookies")
              }}<i class="resp__lang">{{ parsedCookies.length }}</i></span
            >
          </template>

          <el-table
            v-if="parsedCookies.length"
            :data="parsedCookies"
            size="small"
            class="resp__table"
            stripe
          >
            <el-table-column
              prop="name"
              :label="t('pages.apiClientResponse.colName')"
              width="180"
            />
            <el-table-column
              prop="value"
              :label="t('pages.apiClientResponse.colValue')"
              show-overflow-tooltip
            />
            <el-table-column
              prop="domain"
              :label="t('pages.apiClientResponse.colDomain')"
              width="180"
              show-overflow-tooltip
            />
            <el-table-column
              prop="path"
              :label="t('pages.apiClientResponse.colPath')"
              width="90"
            />
            <el-table-column
              :label="t('pages.apiClientResponse.colProps')"
              width="130"
            >
              <template #default="{ row }">
                <el-tag v-if="row.secure" size="small" effect="plain"
                  >Secure</el-tag
                >
                <el-tag
                  v-if="row.httpOnly"
                  size="small"
                  effect="plain"
                  type="warning"
                  >HttpOnly</el-tag
                >
                <el-tag
                  v-if="row.sameSite"
                  size="small"
                  effect="plain"
                  type="info"
                >
                  {{ row.sameSite }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column
              :label="t('pages.apiClientResponse.colExpires')"
              width="170"
            >
              <template #default="{ row }">
                <span class="resp__cell-muted">{{
                  row.expires || t("pages.apiClientResponse.sessionCookie")
                }}</span>
              </template>
            </el-table-column>
          </el-table>
          <el-empty
            v-else
            :description="t('pages.apiClientResponse.emptyCookies')"
            :image-size="60"
          />

          <div class="resp__subtitle">
            {{ t("pages.apiClientResponse.subSetCookie") }}
            <span class="resp__subhint">{{
              t("pages.apiClientResponse.subhintSetCookie")
            }}</span>
            <el-button
              link
              size="small"
              :icon="CopyDocument"
              @click="
                copy(
                  setCookieRaw.join('\n'),
                  'pages.apiClientResponse.targetSetCookie',
                )
              "
            >
              {{ t("pages.apiClientResponse.btnCopy") }}
            </el-button>
          </div>
          <pre class="resp__body mono is-wrap resp__body--sm">{{
            setCookieRaw.join("\n") || t("pages.apiClientResponse.noneText")
          }}</pre>
        </el-tab-pane>

        <!-- ── 时间线（本版新增）──────────────────────────────── -->
        <el-tab-pane
          :label="t('pages.apiClientResponse.tabTimeline')"
          name="timeline"
        >
          <div class="resp__grid">
            <div class="resp__stat">
              <span class="resp__stat-label">{{
                t("pages.apiClientResponse.statTtfb")
              }}</span>
              <span class="resp__stat-value">{{
                formatDuration(response?.ttfbMs ?? 0)
              }}</span>
              <span class="resp__stat-hint">{{
                t("pages.apiClientResponse.hintTtfb")
              }}</span>
            </div>
            <div class="resp__stat">
              <span class="resp__stat-label">{{
                t("pages.apiClientResponse.statTotal")
              }}</span>
              <span class="resp__stat-value">{{
                formatDuration(response?.totalMs ?? 0)
              }}</span>
              <span class="resp__stat-hint">{{
                t("pages.apiClientResponse.hintTotal")
              }}</span>
            </div>
            <div class="resp__stat">
              <span class="resp__stat-label">{{
                t("pages.apiClientResponse.statSize")
              }}</span>
              <span class="resp__stat-value">{{
                formatBytes(response?.sizeBytes ?? 0)
              }}</span>
              <span class="resp__stat-hint">
                {{
                  t("pages.apiClientResponse.hintSize", {
                    v: response?.contentLengthHeader || "-",
                  })
                }}
              </span>
            </div>
            <div class="resp__stat">
              <span class="resp__stat-label">{{
                t("pages.apiClientResponse.statRedirects")
              }}</span>
              <span class="resp__stat-value">{{
                t("pages.apiClientResponse.statRedirectsValue", {
                  n: redirects.length,
                })
              }}</span>
              <span class="resp__stat-hint">{{
                t("pages.apiClientResponse.hintRedirects")
              }}</span>
            </div>
          </div>

          <div class="resp__kv">
            <div>
              <span>{{ t("pages.apiClientResponse.kvHttpVersion") }}</span
              ><b>{{ response?.httpVersion || "-" }}</b>
            </div>
            <div>
              <span>{{ t("pages.apiClientResponse.kvMethod") }}</span
              ><b>{{ response?.method || "-" }}</b>
            </div>
            <div class="resp__kv-wide">
              <span>{{ t("pages.apiClientResponse.kvFinalUrl") }}</span
              ><b class="mono">{{ response?.finalUrl || "-" }}</b>
            </div>
            <div>
              <span>{{ t("pages.apiClientResponse.kvCharset") }}</span
              ><b>{{ charsetLabel(response) || "-" }}</b>
            </div>
          </div>

          <div v-if="redirects.length" class="resp__subtitle">
            {{ t("pages.apiClientResponse.subChain") }}
          </div>
          <ol v-if="redirects.length" class="resp__chain">
            <li v-for="(url, index) in redirects" :key="index" class="mono">
              {{ url }}
            </li>
          </ol>

          <div v-if="response?.errorCode" class="resp__subtitle">
            {{ t("pages.apiClientResponse.subError") }}
          </div>
          <div v-if="response?.errorCode" class="resp__note resp__note--error">
            {{ response.errorCode }} —— {{ apiErrorText(response) }}
          </div>
        </el-tab-pane>
      </el-tabs>
    </template>
  </div>
</template>

<style scoped lang="scss">
.resp {
  display: flex;
  flex-direction: column;
  min-height: 0;
  height: 100%;

  &__bar {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 0 4px 6px;
    flex: none;
  }

  &__dot {
    width: 8px;
    height: 8px;
    border-radius: 50%;
    flex: none;
  }

  &__status {
    font-weight: 600;
    font-size: var(--yd-font-xs);
  }

  &__metric {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);

    b {
      color: var(--el-text-color-primary);
      font-weight: 600;
    }
  }

  &__spacer {
    flex: 1;
  }

  &__error {
    margin-bottom: 8px;
    flex: none;
  }

  &__tabs {
    display: flex;
    flex-direction: column;
    min-height: 0;
    flex: 1;
    overflow: hidden;

    // Element Plus 的 Tab 内容默认不滚动，这里要让它撑满剩余高度
    :deep(.el-tabs__content) {
      flex: 1;
      min-height: 0;
      overflow: auto;
    }

    :deep(.el-tabs__header) {
      margin-bottom: 8px;
      flex: none;
    }
  }

  &__lang {
    font-style: normal;
    font-size: var(--yd-font-xs);
    margin-left: 5px;
    padding: 0 5px;
    border-radius: 8px;
    background: var(--el-fill-color);
    color: var(--el-text-color-secondary);
    line-height: 16px;
    display: inline-block;
    vertical-align: 1px;
  }

  &__tools {
    display: flex;
    align-items: center;
    gap: 12px;
    margin-bottom: 8px;
    flex-wrap: wrap;

    .resp__search {
      max-width: 260px;
      margin-left: auto;
    }
  }

  &__count {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    min-width: 18px;
    display: inline-block;
    text-align: center;
  }

  &__hint {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);

    code {
      background: var(--el-fill-color);
      padding: 0 4px;
      border-radius: 3px;
    }
  }

  &__note {
    font-size: var(--yd-font-xs);
    color: var(--el-color-warning);
    margin-bottom: 6px;

    &--error {
      color: var(--el-color-danger);
    }
  }

  // 行号 + 正文**共用一个滚动容器**：行号要跟正文一起纵滚，正文横滚时行号
  // 用 sticky 钉在左边（若各自滚动，第 N 行永远对不上行号）
  &__code {
    display: flex;
    align-items: flex-start;
    overflow: auto;
    max-height: 100%;
    border-radius: 6px;
    background: var(--el-fill-color-light);
  }

  &__gutter {
    flex: none;
    position: sticky;
    left: 0;
    z-index: 1;
    padding: 10px 8px 10px 12px;
    font-size: var(--yd-font-xs);
    line-height: 1.55;
    color: var(--el-text-color-placeholder);
    text-align: right;
    white-space: pre;
    user-select: none;
    background: var(--el-fill-color-light);
    border-right: 1px solid var(--el-border-color-lighter);
  }

  &__code-text {
    margin: 0;
    padding: 10px 12px;
    font-size: var(--yd-font-xs);
    line-height: 1.55;
    white-space: pre;
    flex: 1;
    min-width: 0;

    &.is-wrap {
      white-space: pre-wrap;
      word-break: break-all;
    }

    // 代码高亮 token（三主题各给一组值，见 styles/_themes.scss）
    :deep(.tok-key) {
      color: var(--yd-code-keyword);
    }
    :deep(.tok-str) {
      color: var(--yd-code-string);
    }
    :deep(.tok-num) {
      color: var(--yd-code-key);
    }
    :deep(.tok-atom) {
      color: var(--yd-code-number);
    }
    :deep(mark) {
      background: var(--el-color-warning);
      color: var(--yd-code-plain);
      border-radius: 2px;
    }
  }

  &__body {
    margin: 0;
    padding: 10px 12px;
    border-radius: 6px;
    background: var(--el-fill-color-light);
    font-size: var(--yd-font-xs);
    line-height: 1.55;
    overflow: auto;
    max-height: 100%;
    white-space: pre;

    &.is-wrap {
      white-space: pre-wrap;
      word-break: break-all;
    }

    &--sm {
      max-height: 220px;
    }

    :deep(mark) {
      background: var(--el-color-warning);
      color: var(--yd-code-plain);
      border-radius: 2px;
    }
  }

  &__binary {
    display: flex;
    justify-content: center;
    padding: 12px;
  }

  &__image {
    max-width: 100%;
    max-height: 420px;
    border-radius: 6px;
    // 透明像素的棋盘格：用 token 保证三主题下都可辨
    background: repeating-conic-gradient(
        var(--yd-code-bg) 0% 25%,
        transparent 0% 50%
      )
      50% / 16px 16px;
  }

  &__binary-hint {
    display: flex;
    align-items: center;
    gap: 8px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  &__frame {
    width: 100%;
    height: 100%;
    min-height: 320px;
    border: 1px solid var(--el-border-color);
    border-radius: 6px;
    // 预览 iframe 渲染的是被预览页面自身，故三主题都保持白底（有意例外）
    background: var(--yd-bg-iframe);
  }

  &__table {
    margin-bottom: 4px;
  }

  &__subtitle {
    display: flex;
    align-items: center;
    gap: 8px;
    margin: 14px 0 8px;
    font-size: var(--yd-font-xs);
    font-weight: 600;
  }

  &__subhint {
    font-weight: 400;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  &__cell-muted {
    color: var(--el-text-color-secondary);
    font-size: var(--yd-font-xs);
  }

  &__grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(190px, 1fr));
    gap: 10px;
  }

  &__stat {
    display: flex;
    flex-direction: column;
    gap: 2px;
    padding: 10px 12px;
    border-radius: 6px;
    background: var(--el-fill-color-light);
  }

  &__stat-label {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  &__stat-value {
    font-size: var(--yd-font-md);
    font-weight: 600;
    line-height: 1.3;
  }

  &__stat-hint {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-placeholder);
  }

  &__kv {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
    gap: 6px 16px;
    margin-top: 12px;

    > div {
      display: flex;
      gap: 8px;
      align-items: baseline;
      font-size: var(--yd-font-xs);
      min-width: 0;

      span {
        color: var(--el-text-color-secondary);
        flex: none;
      }

      b {
        font-weight: 500;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }
    }
  }

  &__kv-wide {
    grid-column: 1 / -1;
  }

  &__chain {
    margin: 0;
    padding-left: 20px;
    font-size: var(--yd-font-xs);
    line-height: 1.8;

    li {
      color: var(--el-text-color-regular);
      word-break: break-all;
    }
  }
}
</style>
