<!--
  工具：cURL ↔ 代码互转（菜单：网络与调试）
  路由：/debugging/curl-convert
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * cURL ↔ 多语言代码互转 —— 纯前端：解析 cURL，按请求模型生成 7 种调用代码。
 *
 * 为什么解析用 `utils/curlParser.ts` 而不是再写一套：
 * 那是清单 ⑧.64 为「API 客户端导入 cURL」建的同源解析器，两处共用一份语义
 * （续行、引号、`-d/-F/--json`、布尔合并……），避免「同一个命令两个页面的理解不一样」。
 *
 * 三件事在这里刻意做对：
 *   1. **请求可先改再生成** —— 解析只是起点，方法/URL/请求头/请求体在页面上可改，
 *      生成结果跟着变（方案对 #15 的「可编辑请求」要求）。
 *   2. **代码里的注释一律英文** —— 生成物是给开发者抄进项目的，不能随界面语言变；
 *      界面文案全部走词条。
 *   3. **生成的代码不臆造能力** —— multipart 文件字段、代理、跳过证书校验这些
 *      各语言支持程度差异很大，能表达就表达，不能表达就在代码里留一行注释说明。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { parseCurl, type CurlHeader, type CurlParseResult } from '@/utils/curlParser'
import type { CodeLanguage } from '@/utils/codeLanguages'
import { CopyDocument, Delete, Document, DocumentCopy, Plus } from '@element-plus/icons-vue'

defineOptions({ name: 'debugging-curl-convert' })

const { t } = useI18n()

/** 生成目标语言标识 */
type LangKey = 'fetch' | 'axios' | 'python' | 'csharp' | 'go' | 'java' | 'php'

/** 语言页签（文案键 + 编辑器高亮语言；Python 暂无语言包，传 null 走纯文本） */
const LANGS: ReadonlyArray<{ key: LangKey; labelKey: string; language: CodeLanguage | null }> = [
  { key: 'fetch', labelKey: 'pages.curlConvert.langFetch', language: 'javascript' },
  { key: 'axios', labelKey: 'pages.curlConvert.langAxios', language: 'javascript' },
  { key: 'python', labelKey: 'pages.curlConvert.langPython', language: null },
  { key: 'csharp', labelKey: 'pages.curlConvert.langCsharp', language: 'csharp' },
  { key: 'go', labelKey: 'pages.curlConvert.langGo', language: 'go' },
  { key: 'java', labelKey: 'pages.curlConvert.langJava', language: 'java' },
  { key: 'php', labelKey: 'pages.curlConvert.langPhp', language: 'php' },
]

/** 示例命令（数据，不进词条：`{}` 与 `|` 是 vue-i18n 保留字符） */
const SAMPLE = `curl 'https://api.example.com/v1/users?page=1&size=20' \\
  -X POST \\
  -H 'accept: application/json' \\
  -H 'content-type: application/json' \\
  -H 'authorization: Bearer eyJhbGciOi...' \\
  -d '{"name":"Ada","tags":["math","code"]}'`

/** cURL 原文 */
const input = ref(SAMPLE)
/** 当前生成目标 */
const lang = ref<LangKey>('fetch')

/** 解析结果（随输入实时更新；`ok === false` 时只关心 error） */
const parsed = computed<CurlParseResult>(() => parseCurl(input.value))

/** 可编辑的请求模型 —— 解析出结果时重置，用户改动不回写 cURL */
interface EditableRequest {
  /** HTTP 方法，大写（如 `POST`），可直接修改 */
  method: string
  /** 目标 URL 原文，保留 `{{变量}}` 与 query 原样 */
  url: string
  /** 请求头列表（已剔除 curl 选项消费掉的头） */
  headers: CurlHeader[]
  /** 请求体类型：none / raw / urlencoded / formdata / binary */
  bodyKind: CurlParseResult['bodyKind']
  /** `bodyKind === 'raw'` 时的请求体原文 */
  raw: string
  /** `bodyKind === 'urlencoded'` 时的键值行 */
  urlencoded: Array<{ key: string; value: string }>
  /** `bodyKind === 'formdata'` 时的表单行，`isFile` 表示值应作为文件上传 */
  formFields: Array<{ key: string; value: string; isFile: boolean }>
  /** `bodyKind === 'binary'` 时的文件路径 */
  binaryFile: string
}

/** 可编辑请求（无有效解析时为 null） */
const draft = ref<EditableRequest | null>(null)

watch(
  parsed,
  (result) => {
    if (!result.ok) {
      draft.value = null
      return
    }
    draft.value = {
      method: result.method,
      url: result.url,
      headers: result.headers.map((item) => ({ ...item })),
      bodyKind: result.bodyKind,
      raw: result.raw,
      urlencoded: result.urlencoded.map((item) => ({ key: item.key, value: item.value })),
      formFields: result.formFields.map((item) => ({ ...item })),
      binaryFile: result.binaryFile,
    }
  },
  { immediate: true },
)

/** 请求体在页面上的说明标签 */
const bodyKindLabel = computed(() => {
  const kind = draft.value?.bodyKind
  if (kind === 'raw') return t('pages.curlConvert.bodyKindRaw')
  if (kind === 'urlencoded') return t('pages.curlConvert.bodyKindUrlencoded')
  if (kind === 'formdata') return t('pages.curlConvert.bodyKindFormdata')
  if (kind === 'binary') return t('pages.curlConvert.bodyKindBinary')
  return ''
})

/** 编辑器高亮语言（Python 暂无语言包，用纯文本） */
const outputLanguage = computed(() => {
  const found = LANGS.find((item) => item.key === lang.value)
  return found?.language ?? null
})

/** 实际会发出的请求头（剔除空键；Basic 认证不进这里，由各语言 auth 参数表达） */
function headerPairs(headers: CurlHeader[]): Array<[string, string]> {
  return headers.filter((item) => item.key.trim()).map((item) => [item.key.trim(), item.value])
}

/** 请求体的可生成形态 */
type BodyPayload =
  | { kind: 'none' }
  | { kind: 'text'; text: string }
  | { kind: 'form'; rows: Array<[string, string]> }
  | { kind: 'file'; path: string }

/** 由可编辑模型算出请求体 */
function bodyPayload(request: EditableRequest): BodyPayload {
  if (request.bodyKind === 'none') return { kind: 'none' }
  if (request.bodyKind === 'binary') return { kind: 'file', path: request.binaryFile }
  if (request.bodyKind === 'urlencoded') {
    const rows = request.urlencoded
      .filter((item) => item.key.trim())
      .map((item): [string, string] => [item.key, item.value])
    return { kind: 'form', rows }
  }
  if (request.bodyKind === 'formdata') {
    const rows = request.formFields
      .filter((item) => item.key.trim())
      .map((item): [string, string] => [item.key, item.isFile ? '<file>' : item.value])
    return { kind: 'form', rows }
  }
  return { kind: 'text', text: request.raw }
}

/** JS / Python 共用的字符串字面量（JSON 转义对两者都成立） */
function quote(text: string): string {
  return JSON.stringify(text)
}

/** C# 逐字字符串：内部 `"` 双写 */
function csString(text: string): string {
  return `@"${text.replace(/"/g, '""')}"`
}

/** Go 原始字符串：反引号包裹（内部无反引号时最干净，否则退回双引号转义） */
function goString(text: string): string {
  return text.includes('`') ? quote(text) : `\`${text}\``
}

/** PHP 单引号字符串 */
function phpString(text: string): string {
  return `'${text.replace(/\\/g, '\\\\').replace(/'/g, "\\'")}'`
}

/** JavaScript · fetch */
function genFetch(request: EditableRequest, result: CurlParseResult): string {
  const body = bodyPayload(request)
  const lines: string[] = []
  lines.push(`const headers = {`)
  for (const [key, value] of headerPairs(request.headers)) {
    lines.push(`  ${quote(key)}: ${quote(value)},`)
  }
  lines.push(`};`)

  if (body.kind === 'text') {
    lines.push(`const body = ${quote(body.text)};`)
  } else if (body.kind === 'file') {
    lines.push(`// Binary body: read the file yourself (Node) or use a File object (browser)`)
    lines.push(`const body = await fetch(${quote(`file://${body.path}`)}).then((r) => r.blob());`)
  } else if (body.kind === 'form') {
    lines.push(`const body = new FormData();`)
    for (const [key, value] of body.rows) {
      lines.push(
        value === '<file>'
          ? `body.append(${quote(key)}, fileInput.files[0]); // add your <input type="file"> ref`
          : `body.append(${quote(key)}, ${quote(value)});`,
      )
    }
  }

  lines.push(``)
  lines.push(`const response = await fetch(${quote(request.url)}, {`)
  lines.push(`  method: ${quote(request.method)},`)
  lines.push(`  headers,`)
  if (body.kind !== 'none') lines.push(`  body,`)
  if (result.options.followRedirects) lines.push(`  redirect: "follow",`)
  if (result.options.proxyUrl) {
    lines.push(`  // Proxy is not supported by fetch in browsers; configure it in your dev server`)
  }
  lines.push(`});`)
  lines.push(``)
  lines.push(`if (!response.ok) throw new Error(\`HTTP \${response.status}\`);`)
  lines.push(`console.log(await response.text());`)
  return lines.join('\n')
}

/** JavaScript · axios */
function genAxios(request: EditableRequest, result: CurlParseResult): string {
  const body = bodyPayload(request)
  const lines: string[] = []
  lines.push(`import axios from "axios";`)
  lines.push(``)
  lines.push(`const response = await axios.request({`)
  lines.push(`  url: ${quote(request.url)},`)
  lines.push(`  method: ${quote(request.method.toLowerCase())},`)
  lines.push(`  headers: {`)
  for (const [key, value] of headerPairs(request.headers)) {
    lines.push(`    ${quote(key)}: ${quote(value)},`)
  }
  lines.push(`  },`)
  if (body.kind === 'text') lines.push(`  data: ${quote(body.text)},`)
  if (body.kind === 'file') {
    lines.push(`  // Binary body: pass a stream, Buffer or Blob`)
    lines.push(`  data: fileStream,`)
  }
  if (body.kind === 'form') {
    lines.push(`  // multipart/form-data — let axios set the boundary, drop the header above if present`)
    lines.push(`  data: formData,`)
  }
  if (result.options.timeoutMs > 0) lines.push(`  timeout: ${result.options.timeoutMs},`)
  lines.push(`  maxRedirects: ${result.options.followRedirects ? Math.max(result.options.maxRedirects, 0) : 0},`)
  if (result.basicAuth) {
    lines.push(`  auth: {`)
    lines.push(`    username: ${quote(result.basicAuth.username)},`)
    lines.push(`    password: ${quote(result.basicAuth.password)},`)
    lines.push(`  },`)
  }
  if (result.options.proxyUrl) {
    lines.push(`  // Proxy needs an agent (http(s)-proxy-agent) in Node: ${result.options.proxyUrl}`)
  }
  lines.push(`});`)
  lines.push(``)
  lines.push(`console.log(response.data);`)
  return lines.join('\n')
}

/** Python · requests */
function genPython(request: EditableRequest, result: CurlParseResult): string {
  const body = bodyPayload(request)
  const lines: string[] = []
  lines.push(`import requests`)
  lines.push(``)
  lines.push(`url = ${quote(request.url)}`)
  lines.push(`headers = {`)
  for (const [key, value] of headerPairs(request.headers)) {
    lines.push(`    ${quote(key)}: ${quote(value)},`)
  }
  lines.push(`}`)
  if (body.kind === 'text') lines.push(`data = ${quote(body.text)}`)
  if (body.kind === 'file') lines.push(`# Binary body — point the path at the real file`)
  if (body.kind === 'file') lines.push(`data = open(${quote(body.path)}, "rb")`)
  if (body.kind === 'form') {
    lines.push(`files = {`)
    for (const [key, value] of body.rows) {
      lines.push(
        value === '<file>'
          ? `    ${quote(key)}: open("path/to/file", "rb"),`
          : `    ${quote(key)}: (None, ${quote(value)}),`,
      )
    }
    lines.push(`}`)
  }

  /** 调用参数 */
  const args: string[] = []
  if (body.kind === 'text' || body.kind === 'file') args.push('data=data')
  if (body.kind === 'form') args.push('files=files')
  if (result.options.timeoutMs > 0) args.push(`timeout=${(result.options.timeoutMs / 1000).toFixed(1)}`)
  if (result.options.followRedirects) args.push('allow_redirects=True')
  if (result.basicAuth) args.push(`auth=(${quote(result.basicAuth.username)}, ${quote(result.basicAuth.password)})`)
  if (result.options.ignoreSslErrors) {
    lines.push(`# TLS verification disabled to match the original command`)
    lines.push(`requests.packages.urllib3.disable_warnings()`)
    args.push('verify=False')
  }
  if (result.options.proxyUrl) {
    args.push(`proxies={"http": ${quote(result.options.proxyUrl)}, "https": ${quote(result.options.proxyUrl)}}`)
  }

  lines.push(``)
  const call = `requests.${request.method.toLowerCase()}(url, headers=headers`
  lines.push(`response = ${args.length ? `${call}, ${args.join(', ')})` : `${call})`}`)
  lines.push(`response.raise_for_status()`)
  lines.push(`print(response.text)`)
  return lines.join('\n')
}

/** C# · HttpClient */
function genCsharp(request: EditableRequest, result: CurlParseResult): string {
  const body = bodyPayload(request)
  const lines: string[] = []
  lines.push(`using System.Net.Http;`)
  lines.push(`using System.Net.Http.Headers;`)
  lines.push(`using System.Text;`)
  lines.push(``)
  const timeout = result.options.timeoutMs > 0 ? `{ Timeout = TimeSpan.FromMilliseconds(${result.options.timeoutMs}) }` : ``
  lines.push(`using var client = new HttpClient${timeout};`)
  if (result.basicAuth) {
    lines.push(
      `client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(${csString(
        `${result.basicAuth.username}:${result.basicAuth.password}`,
      )})));`,
    )
  }
  lines.push(``)
  lines.push(`using var request = new HttpRequestMessage(new HttpMethod(${csString(request.method)}), ${csString(request.url)});`)
  for (const [key, value] of headerPairs(request.headers)) {
    lines.push(`request.Headers.TryAddWithoutValidation(${csString(key)}, ${csString(value)});`)
  }
  if (body.kind === 'text') {
    lines.push(`request.Content = new StringContent(${csString(body.text)}, Encoding.UTF8, "application/json");`)
  }
  if (body.kind === 'file') {
    lines.push(`// Binary body: swap File.OpenRead for the real path / stream`)
    lines.push(`request.Content = new StreamContent(File.OpenRead(${csString(body.path)}));`)
  }
  if (body.kind === 'form') {
    lines.push(`request.Content = new FormUrlEncodedContent(new Dictionary<string, string>`)
    lines.push(`{`)
    for (const [key, value] of body.rows) {
      lines.push(
        value === '<file>'
          ? `    // ${key}: file — use MultipartFormDataContent with StreamContent`
          : `    [${csString(key)}] = ${csString(value)},`,
      )
    }
    lines.push(`});`)
  }
  lines.push(``)
  lines.push(`using var response = await client.SendAsync(request);`)
  lines.push(`response.EnsureSuccessStatusCode();`)
  lines.push(`Console.WriteLine(await response.Content.ReadAsStringAsync());`)
  return lines.join('\n')
}

/** Go · net/http */
function genGo(request: EditableRequest, result: CurlParseResult): string {
  const body = bodyPayload(request)
  /** 按请求体形态决定要 import 的包（多导一个未使用的包在 Go 里是编译错误） */
  const imports = new Set<string>(['"fmt"', '"io"', '"net/http"'])
  if (body.kind === 'text' || body.kind === 'form') imports.add('"strings"')
  if (body.kind === 'file') imports.add('"os"')
  if (body.kind === 'form') imports.add('"net/url"')
  if (result.options.timeoutMs > 0) imports.add('"time"')

  const lines: string[] = []
  lines.push(`package main`)
  lines.push(``)
  lines.push(`import (`)
  for (const item of Array.from(imports).sort()) lines.push(`\t${item}`)
  lines.push(`)`)
  lines.push(``)
  lines.push(`func main() {`)

  if (body.kind === 'text') {
    lines.push(`\tbody := strings.NewReader(${goString(body.text)})`)
    lines.push(`\treq, err := http.NewRequest(${quote(request.method)}, ${goString(request.url)}, body)`)
  } else if (body.kind === 'file') {
    lines.push(`\tfile, err := os.Open(${goString(body.path)})`)
    lines.push(`\tif err != nil {`)
    lines.push(`\t\tpanic(err)`)
    lines.push(`\t}`)
    lines.push(`\tdefer file.Close()`)
    lines.push(`\treq, err := http.NewRequest(${quote(request.method)}, ${goString(request.url)}, file)`)
  } else if (body.kind === 'form') {
    lines.push(`\tform := url.Values{}`)
    for (const [key, value] of body.rows) {
      lines.push(`\tform.Set(${quote(key)}, ${quote(value === '<file>' ? 'REPLACE_ME' : value)})`)
    }
    lines.push(
      `\treq, err := http.NewRequest(${quote(request.method)}, ${goString(request.url)}, strings.NewReader(form.Encode()))`,
    )
  } else {
    lines.push(`\treq, err := http.NewRequest(${quote(request.method)}, ${goString(request.url)}, nil)`)
  }
  lines.push(`\tif err != nil {`)
  lines.push(`\t\tpanic(err)`)
  lines.push(`\t}`)
  for (const [key, value] of headerPairs(request.headers)) {
    lines.push(`\treq.Header.Set(${quote(key)}, ${quote(value)})`)
  }
  if (result.basicAuth) {
    lines.push(`\treq.SetBasicAuth(${quote(result.basicAuth.username)}, ${quote(result.basicAuth.password)})`)
  }

  lines.push(``)
  lines.push(`\tclient := &http.Client{}`)
  if (result.options.timeoutMs > 0) {
    lines.push(`\tclient.Timeout = ${result.options.timeoutMs} * time.Millisecond`)
  }
  if (!result.options.followRedirects) {
    lines.push(`\tclient.CheckRedirect = func(r *http.Request, via []*http.Request) error {`)
    lines.push(`\t\treturn http.ErrUseLastResponse // do not follow redirects, like the original command`)
    lines.push(`\t}`)
  }
  lines.push(``)
  lines.push(`\tresp, err := client.Do(req)`)
  lines.push(`\tif err != nil {`)
  lines.push(`\t\tpanic(err)`)
  lines.push(`\t}`)
  lines.push(`\tdefer resp.Body.Close()`)
  lines.push(``)
  lines.push(`\tdata, _ := io.ReadAll(resp.Body)`)
  lines.push(`\tfmt.Println(resp.Status)`)
  lines.push(`\tfmt.Println(string(data))`)
  lines.push(`}`)
  return lines.join('\n')
}

/** Java · java.net.http（JDK 11+） */
function genJava(request: EditableRequest, result: CurlParseResult): string {
  const body = bodyPayload(request)
  const lines: string[] = []
  lines.push(`import java.net.URI;`)
  lines.push(`import java.net.http.HttpClient;`)
  lines.push(`import java.net.http.HttpRequest;`)
  lines.push(`import java.net.http.HttpResponse;`)
  lines.push(`import java.time.Duration;`)
  lines.push(``)
  lines.push(`HttpClient client = HttpClient.newBuilder()`)
  lines.push(`    .connectTimeout(Duration.ofSeconds(30))`)
  lines.push(`    .followRedirects(HttpClient.Redirect.${result.options.followRedirects ? 'NORMAL' : 'NEVER'})`)
  lines.push(`    .build();`)
  lines.push(``)
  lines.push(`HttpRequest.Builder builder = HttpRequest.newBuilder()`)
  lines.push(`    .uri(URI.create(${quote(request.url)}))`)
  for (const [key, value] of headerPairs(request.headers)) {
    lines.push(`    .header(${quote(key)}, ${quote(value)})`)
  }
  if (result.options.timeoutMs > 0) {
    lines.push(`    .timeout(Duration.ofMillis(${result.options.timeoutMs}))`)
  }
  if (result.basicAuth) {
    const raw = `${result.basicAuth.username}:${result.basicAuth.password}`
    lines.push(
      `    .header("Authorization", "Basic " + java.util.Base64.getEncoder().encodeToString(${quote(raw)}.getBytes()))`,
    )
  }
  if (body.kind === 'text') {
    lines.push(`    .method(${quote(request.method)}, HttpRequest.BodyPublishers.ofString(${quote(body.text)}));`)
  } else if (body.kind === 'file') {
    lines.push(`    // Binary body: point the path at the real file`)
    lines.push(`    .method(${quote(request.method)}, HttpRequest.BodyPublishers.ofFile(java.nio.file.Path.of(${quote(body.path)})));`)
  } else if (body.kind === 'form') {
    const parts = body.rows
      .map(([key, value]) => `${encodeURIComponent(key)}=${encodeURIComponent(value === '<file>' ? 'REPLACE_ME' : value)}`)
      .join('&')
    lines.push(`    .header("Content-Type", "application/x-www-form-urlencoded")`)
    lines.push(`    .method(${quote(request.method)}, HttpRequest.BodyPublishers.ofString(${quote(parts)}));`)
  } else {
    lines.push(`    .method(${quote(request.method)}, HttpRequest.BodyPublishers.noBody());`)
  }
  lines.push(``)
  lines.push(`HttpResponse<String> response = client.send(builder.build(), HttpResponse.BodyHandlers.ofString());`)
  lines.push(`System.out.println(response.statusCode());`)
  lines.push(`System.out.println(response.body());`)
  return lines.join('\n')
}

/** PHP · curl 扩展 */
function genPhp(request: EditableRequest, result: CurlParseResult): string {
  const body = bodyPayload(request)
  const lines: string[] = []
  lines.push(`<?php`)
  lines.push(``)
  lines.push(`$ch = curl_init();`)
  lines.push(``)
  lines.push(`curl_setopt_array($ch, [`)
  lines.push(`    CURLOPT_URL => ${phpString(request.url)},`)
  lines.push(`    CURLOPT_CUSTOMREQUEST => ${phpString(request.method)},`)
  lines.push(`    CURLOPT_RETURNTRANSFER => true,`)
  if (result.options.followRedirects) {
    lines.push(`    CURLOPT_FOLLOWLOCATION => true,`)
    if (result.options.maxRedirects > 0) lines.push(`    CURLOPT_MAXREDIRS => ${result.options.maxRedirects},`)
  }
  if (result.options.ignoreSslErrors) {
    lines.push(`    CURLOPT_SSL_VERIFYPEER => false,`)
    lines.push(`    CURLOPT_SSL_VERIFYHOST => false,`)
  }
  if (result.options.timeoutMs > 0) {
    lines.push(`    CURLOPT_TIMEOUT_MS => ${result.options.timeoutMs},`)
  }
  if (result.options.proxyUrl) {
    lines.push(`    CURLOPT_PROXY => ${phpString(result.options.proxyUrl)},`)
  }
  if (result.basicAuth) {
    lines.push(`    CURLOPT_USERPWD => ${phpString(`${result.basicAuth.username}:${result.basicAuth.password}`)},`)
  }
  const headers = headerPairs(request.headers).map(([key, value]) => `${key}: ${value}`)
  if (headers.length) {
    lines.push(`    CURLOPT_HTTPHEADER => [`)
    for (const item of headers) lines.push(`        ${phpString(item)},`)
    lines.push(`    ],`)
  }
  if (body.kind === 'text') {
    lines.push(`    CURLOPT_POSTFIELDS => ${phpString(body.text)},`)
  } else if (body.kind === 'file') {
    lines.push(`    CURLOPT_POSTFIELDS => file_get_contents(${phpString(body.path)}),`)
  } else if (body.kind === 'form') {
    lines.push(`    CURLOPT_POSTFIELDS => [`)
    for (const [key, value] of body.rows) {
      lines.push(
        value === '<file>'
          ? `        ${phpString(key)} => new CURLFile('/path/to/file'),`
          : `        ${phpString(key)} => ${phpString(value)},`,
      )
    }
    lines.push(`    ],`)
  }
  lines.push(`]);`)
  lines.push(``)
  lines.push(`$response = curl_exec($ch);`)
  lines.push(`if ($response === false) {`)
  lines.push(`    throw new RuntimeException(curl_error($ch));`)
  lines.push(`}`)
  lines.push(`curl_close($ch);`)
  lines.push(``)
  lines.push(`echo $response;`)
  return lines.join('\n')
}

/** 按当前目标语言生成代码 */
function generate(): string {
  const request = draft.value
  const result = parsed.value
  if (!request || !result.ok) return ''
  switch (lang.value) {
    case 'fetch':
      return genFetch(request, result)
    case 'axios':
      return genAxios(request, result)
    case 'python':
      return genPython(request, result)
    case 'csharp':
      return genCsharp(request, result)
    case 'go':
      return genGo(request, result)
    case 'java':
      return genJava(request, result)
    case 'php':
      return genPhp(request, result)
    default:
      return ''
  }
}

/** 生成结果 */
const code = computed(() => generate())

/** 解析失败时的错误文案（稳定码 → 词条） */
const errorText = computed(() => {
  const result = parsed.value
  if (result.ok || !result.error) return ''
  return t(`pages.apiClientCurl.err.${result.error}`)
})

/** 引擎选项的文字摘要 */
const optionText = computed(() => {
  const result = parsed.value
  if (!result.ok) return ''
  const parts: string[] = []
  if (result.options.followRedirects) parts.push(t('pages.curlConvert.optFollow'))
  if (result.options.ignoreSslErrors) parts.push(t('pages.curlConvert.optInsecure'))
  if (result.options.timeoutMs > 0) parts.push(t('pages.curlConvert.optTimeout', { ms: result.options.timeoutMs }))
  if (result.options.proxyUrl) parts.push(t('pages.curlConvert.optProxy', { url: result.options.proxyUrl }))
  return parts.join(' · ')
})

/** 请求头增删 */
function addHeader(): void {
  draft.value?.headers.push({ key: '', value: '' })
}

/** 删除一行请求头 */
function removeHeader(index: number): void {
  draft.value?.headers.splice(index, 1)
}

/** 从剪贴板粘贴 */
async function pasteFromClipboard(): Promise<void> {
  try {
    input.value = await navigator.clipboard.readText()
  } catch (error) {
    ElMessage.error(t('pages.curlConvert.copyFailed', { msg: String(error) }))
  }
}

/** 填入示例 */
function fillSample(): void {
  input.value = SAMPLE
}

/** 清空 */
function clearAll(): void {
  input.value = ''
}

/** 复制生成结果 */
async function copyCode(): Promise<void> {
  try {
    await navigator.clipboard.writeText(code.value)
    ElMessage.success(t('pages.curlConvert.copyOk'))
  } catch (error) {
    ElMessage.error(t('pages.curlConvert.copyFailed', { msg: String(error) }))
  }
}
</script>

<template>
  <div class="curl-convert">
    <div class="panes">
      <!-- 左：cURL 输入 + 请求预览（可改） -->
      <div class="column">
        <el-card shadow="never" class="pane input-pane">
          <template #header>
            <div class="pane-header">
              <span class="pane-title">{{ t('pages.curlConvert.inputTitle') }}</span>
              <div class="pane-actions">
                <el-button size="small" text :icon="DocumentCopy" @click="pasteFromClipboard">
                  {{ t('pages.curlConvert.paste') }}
                </el-button>
                <el-button size="small" text :icon="Document" @click="fillSample">
                  {{ t('pages.curlConvert.sample') }}
                </el-button>
                <el-button size="small" text :disabled="!input" :icon="Delete" @click="clearAll">
                  {{ t('pages.curlConvert.clear') }}
                </el-button>
              </div>
            </div>
          </template>
          <div class="editor-wrap">
            <CodeEditor
              v-model="input"
              :language="null"
              :placeholder="t('pages.curlConvert.inputPlaceholder')"
            />
          </div>
        </el-card>

        <el-card shadow="never" class="pane request-pane">
          <template #header>
            <div class="pane-header">
              <span class="pane-title">{{ t('pages.curlConvert.requestTitle') }}</span>
              <span class="pane-hint">{{ t('pages.curlConvert.requestHint') }}</span>
            </div>
          </template>

          <div v-if="!draft" class="empty">
            <el-empty :description="parsed.ok ? t('pages.curlConvert.parseEmpty') : errorText" :image-size="64" />
          </div>

          <div v-else class="request-body">
            <div class="field-row">
              <el-select v-model="draft.method" class="method-select">
                <el-option
                  v-for="item in ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS']"
                  :key="item"
                  :label="item"
                  :value="item"
                />
              </el-select>
              <el-input v-model="draft.url" class="url-input" spellcheck="false" />
            </div>

            <div class="section-head">
              <span class="section-title">{{ t('pages.curlConvert.labelHeaders') }}</span>
              <el-button size="small" text :icon="Plus" @click="addHeader">
                {{ t('pages.curlConvert.addHeader') }}
              </el-button>
            </div>
            <div class="header-rows">
              <div v-for="(row, index) in draft.headers" :key="index" class="header-row">
                <el-input v-model="row.key" :placeholder="t('pages.curlConvert.keyPlaceholder')" />
                <el-input v-model="row.value" :placeholder="t('pages.curlConvert.valuePlaceholder')" />
                <el-button size="small" text type="danger" :icon="Delete" @click="removeHeader(index)">
                  {{ t('pages.curlConvert.removeRow') }}
                </el-button>
              </div>
              <p v-if="!draft.headers.length" class="muted">{{ t('pages.curlConvert.noHeaders') }}</p>
            </div>

            <div v-if="draft.bodyKind !== 'none'" class="section-head">
              <span class="section-title">{{ t('pages.curlConvert.labelBody') }}</span>
              <el-tag size="small" effect="plain">{{ bodyKindLabel }}</el-tag>
            </div>
            <el-input
              v-if="draft.bodyKind === 'raw'"
              v-model="draft.raw"
              type="textarea"
              :rows="4"
              resize="none"
              spellcheck="false"
            />
            <p v-else-if="draft.bodyKind === 'binary'" class="muted">{{ draft.binaryFile }}</p>
            <p v-else class="muted">{{ t('pages.curlConvert.fileNote') }}</p>

            <el-alert
              v-if="optionText"
              class="option-note"
              type="info"
              :closable="false"
              show-icon
              :title="t('pages.curlConvert.optionNote', { text: optionText })"
            />
            <el-alert
              v-if="parsed.basicAuth"
              class="option-note"
              type="info"
              :closable="false"
              show-icon
              :title="t('pages.curlConvert.authNote', { user: parsed.basicAuth.username })"
            />
          </div>
        </el-card>
      </div>

      <!-- 右：生成代码 -->
      <el-card shadow="never" class="pane output-pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.curlConvert.outputTitle') }}</span>
            <el-button size="small" text :disabled="!code" :icon="CopyDocument" @click="copyCode">
              {{ t('pages.curlConvert.copy') }}
            </el-button>
          </div>
        </template>

        <el-radio-group v-model="lang" class="lang-bar">
          <el-radio-button v-for="item in LANGS" :key="item.key" :value="item.key">
            {{ t(item.labelKey) }}
          </el-radio-button>
        </el-radio-group>

        <el-alert
          v-if="parsed.warnings.length"
          class="warn-box"
          type="warning"
          :closable="false"
          show-icon
          :title="t('pages.curlConvert.warnTitle')"
        >
          <ul class="warn-list">
            <li v-for="(item, index) in parsed.warnings" :key="index">
              {{ t(`pages.apiClientCurl.warn.${item.code}`, { detail: item.detail ?? '' }) }}
            </li>
          </ul>
        </el-alert>

        <div class="editor-wrap">
          <CodeEditor
            :model-value="code"
            :language="outputLanguage"
            readonly
            :placeholder="t('pages.curlConvert.parseEmpty')"
          />
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.curl-convert {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.panes {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.column {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-height: 0;
  min-width: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;
  min-width: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
    gap: 10px;
    padding: 12px 16px;
  }
}

.input-pane {
  flex: 0 0 42%;
}

.request-pane {
  flex: 1;
}

.output-pane {
  min-height: 0;
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.pane-title {
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.pane-hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 2px;
}

.editor-wrap {
  flex: 1;
  min-height: 0;
  min-width: 0;
  display: flex;
  overflow: hidden;
}

.empty {
  flex: 1;
  display: flex;
  align-items: center;
  justify-content: center;
}

.request-body {
  display: flex;
  flex-direction: column;
  gap: 10px;
  overflow: auto;
  min-height: 0;
}

.field-row {
  display: flex;
  gap: 8px;
}

.method-select {
  width: 104px;
  flex-shrink: 0;
}

.url-input {
  flex: 1;
  min-width: 0;
}

.section-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-top: 2px;
}

.section-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.header-rows {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.header-row {
  display: grid;
  grid-template-columns: minmax(0, 0.8fr) minmax(0, 1.4fr) auto;
  gap: 6px;
  align-items: center;
}

.muted {
  margin: 0;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.option-note {
  margin-top: 2px;
}

.lang-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.warn-box {
  :deep(.el-alert__content) {
    width: 100%;
  }
}

.warn-list {
  margin: 4px 0 0;
  padding-left: 18px;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
}

@media (max-width: 1100px) {
  .panes {
    grid-template-columns: minmax(0, 1fr);
    overflow: auto;
  }
}
</style>
