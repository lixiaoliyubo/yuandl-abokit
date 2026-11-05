/**
 * translate 词条 —— 多引擎翻译页（移植自「开发工具集」翻译工具）。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: '翻译',
  autoDetect: '自动检测',
  swap: '交换语种',
  sourceTitle: '原文',
  sourcePlaceholder: '输入或粘贴要翻译的文本 —— 停止输入后自动翻译',
  resultTitle: '译文',
  resultPlaceholder: '译文将显示在这里',
  translating: '翻译中…',
  clear: '清空',
  copy: '复制',
  copied: '已复制',
  translateBtn: '重新翻译',
  autoHint: '停止输入后自动翻译（Ctrl + Enter 立即翻译）',
  detected: '检测语种',
  elapsed: '{ms} ms',
  unknownError: '翻译失败',
  needKeyHint: '当前引擎需要密钥，请先在「引擎配置」中填写',
  apiMissingHint: '自定义 API 还没有配置接口地址，请到「设置 → 翻译服务」里填写',
  apiInSettings: '接口地址与令牌在「设置 → 翻译服务」中配置，那里有请求/响应格式说明。',
  goSettings: '去设置',
  configTitle: '引擎配置',
  configHint: '密钥保存在 appsettings.json 的 Translator 段（本机文件），保存后立即生效',
  configSaved: '配置已保存',
  save: '保存',
  cancel: '取消',
  engine: {
    bing: 'Bing（免密钥）',
    microsoft: '微软翻译',
    baidu: '百度翻译',
    youdao: '有道翻译',
    deepl: 'DeepL',
    api: '自定义 API',
  },
  field: {
    Microsoft: {
      Key: '订阅 Key（Ocp-Apim-Subscription-Key）',
      Region: '区域（如 chinacloudapi / global）',
    },
    Baidu: {
      AppId: 'APP ID',
      Key: '密钥',
    },
    Youdao: {
      AppId: '应用 ID',
      Key: '应用密钥',
    },
    DeepL: {
      Key: 'DeepL API Key（留空走网页版免密钥）',
    },
  },
}

const en: PageMessages<typeof zh> = {
  title: 'Translate',
  autoDetect: 'Auto detect',
  swap: 'Swap languages',
  sourceTitle: 'Source',
  sourcePlaceholder: 'Type or paste text — it translates automatically once you stop typing',
  resultTitle: 'Result',
  resultPlaceholder: 'Translation will appear here',
  translating: 'Translating…',
  clear: 'Clear',
  copy: 'Copy',
  copied: 'Copied',
  translateBtn: 'Translate again',
  autoHint: 'Translates automatically after you stop typing (Ctrl + Enter to translate now)',
  detected: 'Detected',
  elapsed: '{ms} ms',
  unknownError: 'Translation failed',
  needKeyHint: 'This engine requires an API key — set it in "Engine Config" first',
  apiMissingHint: 'The custom API has no endpoint yet — configure it in Settings → Translation service',
  apiInSettings: 'Endpoint and token are configured in Settings → Translation service, which also documents the request/response format.',
  goSettings: 'Open settings',
  configTitle: 'Engine Config',
  configHint: 'Keys are stored in the Translator section of appsettings.json (local file) and take effect immediately',
  configSaved: 'Config saved',
  save: 'Save',
  cancel: 'Cancel',
  engine: {
    bing: 'Bing (keyless)',
    microsoft: 'Microsoft Translator',
    baidu: 'Baidu Translate',
    youdao: 'Youdao Translate',
    deepl: 'DeepL',
    api: 'Custom API',
  },
  field: {
    Microsoft: {
      Key: 'Subscription key (Ocp-Apim-Subscription-Key)',
      Region: 'Region (e.g. global)',
    },
    Baidu: {
      AppId: 'APP ID',
      Key: 'Secret key',
    },
    Youdao: {
      AppId: 'Application ID',
      Key: 'Application secret',
    },
    DeepL: {
      Key: 'DeepL API key (leave empty to use the keyless web endpoint)',
    },
  },
}

export default { zh, en }
