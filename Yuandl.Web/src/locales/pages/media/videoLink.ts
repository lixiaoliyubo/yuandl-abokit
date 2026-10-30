/**
 * videoLink 页的词条（中文 / English 成对）。
 * `PageMessages<typeof zh>` 保证 en 与 zh 同构。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: '视频直链解析',
  subtitle: '粘贴视频页链接 → 列出全部清晰度的原始直链，可一键复制（不提供下载）',
  urlLabel: '视频链接',
  urlPlaceholder: 'https://…（视频页面地址）',
  parse: '解析直链',
  stop: '停止',
  parsing: '解析中…',
  compliance:
    '本工具只解析并展示原始地址，不内置任何下载能力；请遵守各平台服务条款，勿用于商业分发。',
  expiryWarn: '直链有时效性（数小时到数天不等），失效后请重新解析。',
  needYtDlp: '未找到 yt-dlp：请通过依赖引导安装，或到「设置 → 工具路径」配置 yt-dlp 路径。',
  metaTitle: '标题',
  metaUploader: '上传者',
  metaDuration: '时长',
  metaSource: '来源',
  metaElapsed: '耗时',
  live: '直播',
  tabFormats: '直链列表',
  formatsCount: (n: number) => `共 ${n} 条直链`,
  colQuality: '清晰度',
  colResolution: '分辨率',
  colFps: '帧率',
  colExt: '容器',
  colProtocol: '协议',
  colSize: '大小',
  colCodec: '编码',
  colActions: '操作',
  copyLink: '复制直链',
  copied: '直链已复制',
  copyFailed: '复制失败',
  videoOnly: '仅视频',
  audioOnly: '仅音频',
  unknownSize: '未知',
  emptyState: '输入链接后点击「解析直链」，结果将显示在这里',
  errPrefix: '解析失败',
  msgCanceled: '已取消解析',
  msgStopped: '已停止',
}

const en: PageMessages<typeof zh> = {
  title: 'Video Link Parser',
  subtitle:
    'Paste a video page URL to list original links of every quality, one-click copy (no downloading)',
  urlLabel: 'Video URL',
  urlPlaceholder: 'https://… (video page URL)',
  parse: 'Parse Links',
  stop: 'Stop',
  parsing: 'Parsing…',
  compliance:
    'This tool only resolves and displays original URLs — no download capability is built in. Please follow each platform’s terms of service; do not use for commercial redistribution.',
  expiryWarn: 'Links expire after hours to days. Re-parse if a link no longer works.',
  needYtDlp:
    'yt-dlp not found: install it via the dependency guide, or configure the yt-dlp path in Settings → Tool Paths.',
  metaTitle: 'Title',
  metaUploader: 'Uploader',
  metaDuration: 'Duration',
  metaSource: 'Source',
  metaElapsed: 'Elapsed',
  live: 'Live',
  tabFormats: 'Links',
  formatsCount: (n: number) => `${n} link(s)`,
  colQuality: 'Quality',
  colResolution: 'Resolution',
  colFps: 'FPS',
  colExt: 'Container',
  colProtocol: 'Protocol',
  colSize: 'Size',
  colCodec: 'Codec',
  colActions: 'Actions',
  copyLink: 'Copy Link',
  copied: 'Link copied',
  copyFailed: 'Copy failed',
  videoOnly: 'Video only',
  audioOnly: 'Audio only',
  unknownSize: 'Unknown',
  emptyState: 'Enter a URL and click "Parse Links" — results will appear here',
  errPrefix: 'Parse failed',
  msgCanceled: 'Parsing canceled',
  msgStopped: 'Stopped',
}

export default { zh, en }
