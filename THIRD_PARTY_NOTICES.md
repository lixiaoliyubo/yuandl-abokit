# 第三方组件声明

本项目自身的源代码采用 [MIT + 非商业使用限制](./LICENSE)（MIT 条款 + 优先适用的附加条款，禁止一切商业场景使用）。下列第三方组件各自遵守其原许可证；本文件中的许可证信息不构成对项目自有代码的重新授权，也不改变第三方组件原有的许可条件。

清单依据：`Yuandl.Web/package-lock.json`（455 个锁定包）、各 `*.csproj` 的 `PackageReference`、NuGet 官方元数据，以及随仓库分发的二进制资源。版本以锁文件为准。

## 一、前端运行时直接依赖

| 组件 | 版本 | 许可证 |
|---|---|---|
| @codemirror/*（autocomplete / commands / lang-* / language / search / state / view） | 见锁文件 | MIT |
| @element-plus/icons-vue | 2.3.2 | MIT |
| @lezer/highlight | 1.2.5 | MIT |
| @xterm/addon-fit / @xterm/xterm | 0.11.0 / 6.0.0 | MIT |
| bwip-js | 4.11.4 | MIT |
| cron-parser | 5.10.2 | MIT |
| cronstrue | 3.31.0 | MIT |
| docx | 9.15.0 | MIT |
| element-plus | 2.14.7 | MIT |
| fast-xml-parser | 5.11.2 | MIT |
| html2canvas | 1.4.1 | MIT |
| ini | 7.0.0 | ISC |
| js-yaml | 4.3.2 | MIT |
| jsonpath-plus | 11.2.1 | MIT |
| jszip | 3.10.2 | MIT OR GPL-3.0-or-later（本项目按 MIT 使用） |
| lunar-typescript | 1.8.6 | MIT |
| mermaid | 11.17.2 | MIT |
| opencc-js | 1.4.2 | MIT AND Apache-2.0 |
| pdf-lib | 1.17.1 | MIT |
| pdfjs-dist | 4.10.38 | Apache-2.0 |
| pinia | 4.0.3 | MIT |
| pinyin-pro | 3.29.5 | MIT |
| prettier | 3.9.10 | MIT |
| smol-toml | 1.9.1 | BSD-3-Clause |
| sql-formatter | 15.9.0 | MIT |
| svgo | 4.1.0 | MIT |
| tiny-pinyin | 1.3.2 | MIT |
| turndown / turndown-plugin-gfm | 7.2.4 / 1.0.2 | MIT |
| vditor | 4.0.0 | MIT |
| vue | 3.5.43 | MIT |
| vue-i18n | 11.4.16 | MIT |
| vue-router | 5.4.0 | MIT |
| xlsx（SheetJS 社区版） | 0.18.5 | Apache-2.0；npm 社区版已停止更新，后续升级需重新核对来源与许可证 |
| zxing-wasm | 3.1.6 | MIT（内含 ZXing-C++，Apache-2.0） |

## 二、前端构建期依赖（不进入发布包）

| 组件 | 版本 | 许可证 |
|---|---|---|
| @types/*、@vitejs/plugin-vue、esbuild、sass、unplugin-*、vite、vue-tsc | 见锁文件 | MIT |
| typescript | 5.9.3 | Apache-2.0 |
| lightningcss（经由 Vite 引入） | 见锁文件 | MPL-2.0；仅构建期使用，未随发布包分发 |
| dompurify（经由 Vditor / mermaid 引入） | 见锁文件 | MPL-2.0 OR Apache-2.0（本项目按 Apache-2.0 使用） |
| khroma（传递依赖，`package.json` 未声明 license 字段） | 2.1.0 | MIT（见包内 `license` 文件） |
| pako / sax / argparse / mdn-data / railroad-diagrams 等传递依赖 | 见锁文件 | MIT AND Zlib / BlueOak-1.0.0 / Python-2.0 / CC0-1.0 |

锁文件中 455 个包的许可证分布：MIT 359、ISC 37、Apache-2.0 14、MPL-2.0 12、BSD-3-Clause 10、BSD-2-Clause 9、CC0-1.0 3，其余为上述复合许可证；根包自身的 `UNKNOWN` 是本项目（私有包），不属第三方。

## 三、.NET 依赖

| 组件 | 版本 | 许可证 |
|---|---|---|
| MQTTnet | 4.3.7.1207 | MIT |
| Microsoft.Extensions.Logging.Abstractions | 8.0.1 | MIT |
| Microsoft.NET.Test.Sdk | 17.11.1 | MIT |
| Microsoft.Web.WebView2 | 1.0.4258.31 | BSD-3-Clause |
| NAudio | 2.2.1 | MIT |
| NLog | 5.3.4 | BSD-3-Clause |
| NLog.Extensions.Logging | 5.3.4 | BSD-2-Clause |
| Newtonsoft.Json | 13.0.3 | MIT |
| SSH.NET | 2024.2.0 | MIT |
| SqlSugarCore | 5.1.4.217 | MIT（上游仓库 `DotNetNext/SqlSugar` 的 LICENSE；NuGet 页面未展示许可证字段） |
| StackExchange.Redis | 2.9.32 | MIT |
| System.Diagnostics.EventLog / System.Drawing.Common / System.IO.Ports / System.ServiceProcess.ServiceController / System.Text.Encoding.CodePages | 见 csproj | MIT |
| TagLibSharp | 2.3.0 | LGPL-2.1-only |
| Whisper.net / Whisper.net.Runtime | 1.9.1 | MIT |
| xunit / xunit.runner.visualstudio | 2.9.2 / 2.8.2 | Apache-2.0 |

其余 `Microsoft.*`、`SQLitePCLRaw.*`、`MySqlConnector`、`Npgsql`、`Oracle.ManagedDataAccess.Core` 等为传递依赖，许可证以各自 NuGet 页面为准。`TagLibSharp` 为 LGPL-2.1-only，以动态链接方式使用，修改该库时需另行遵守 LGPL 条款。

## 四、随仓库或发布包分发的二进制与资源

| 组件 | 位置 | 许可证 |
|---|---|---|
| ScreenRecorderLib | `src/lib/ScreenRecorderLib.dll` | MIT（Hondarer/ScreenRecorderLib，上游 sskodje/ScreenRecorderLib） |
| lunar-csharp | `src/lib/lunar.dll` | MIT（6tail/lunar-csharp） |
| WebView2 Core | `Yuandl.Services.Desktop/lib/webview2/` | BSD-3-Clause |
| Vditor 运行时资源 | `Yuandl.Web/public/vditor/dist/` | Vditor MIT；其中 highlight.js 的 LICENSE 已随目录保留 |
| 应用图标、赞助二维码 | `src/Yuandl.DevTools/Resources/`、`Yuandl.Web/src/assets/` | 项目自有素材 |

## 五、不随仓库/发布包分发的可选工具

FFmpeg / ffprobe、LibreOffice 解包目录由本机按 `.gitignore` 规则自行下载，不入库、不进入 Release 附件。使用者需遵守各自上游许可证（FFmpeg 取决于是 LGPL 还是 GPL 构建；LibreOffice 为 MPL-2.0）。

## 六、维护约定

新增或升级依赖时，同步更新本文件：npm 依赖以 `package-lock.json` 的 `license` 字段为准；NuGet 依赖以 NuGet 官方元数据为准；二进制资源需保留上游 LICENSE 或在此注明来源与许可证。
