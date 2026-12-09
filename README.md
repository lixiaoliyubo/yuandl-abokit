# Yuandl.AboKit · 阿波工具箱

**还在开五六个网页找工具？212 个开发者工具装进一个离线 exe，数据不出本机。**

[官网](https://yuandl.cn) · [English](./README.en.md) · [GitHub](https://github.com/lixiaoliyubo/yuandl-abokit) · [问题反馈](https://github.com/lixiaoliyubo/yuandl-abokit/issues) · [更新日志](https://github.com/lixiaoliyubo/yuandl-abokit/releases)

![License](https://img.shields.io/badge/License-MIT-blue.svg)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2B-blue)
![.NET](https://img.shields.io/badge/.NET-8.0-purple)
![Vue](https://img.shields.io/badge/Vue-3.x-brightgreen)
![PRs Welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)

---

## 概述

一个把日常开发要用的零碎小工具收进同一个窗口的 Windows 桌面应用——**212 个工具页，12 个分组**，从编解码、格式化、正则可视化，到进程管理、端口转发、GIF 录制、图片压缩。不用再为每件小事去搜一个在线工具，也不用把敏感数据贴进别人家的网页。

项目前身为一套 WPF 桌面版开发工具集；现已重构为 WPF 原生外壳 + WebView2 + Vue 3 的组合，界面与绝大多数工具逻辑由 Vue 3 承担，需要系统能力时由 C# 宿主桥接。

## 界面预览

|                                        |                                         |
| :------------------------------------: | :-------------------------------------: |
| **首页 · 212 个工具按分组浏览**         | **快捷搜索 · `Ctrl+F` / `Ctrl+K` 唤起** |
| ![首页](assets/screenshots/home-window.png) | ![快捷搜索](assets/screenshots/quick-search.png) |

**主题切换 · 四套主题即时切换**

![主题切换](assets/screenshots/theme-popup.png)

## 为什么用它

- **数据库你自己说了算**：开箱即用是本地 SQLite（单个 `abokit.db`，拷走就能用）；想多机共享就指向自己的云数据库（MySQL 协议，如 TiDB / 自建 MySQL）。Provider 支持 MySQL、SQL Server、PostgreSQL、Oracle、SQLite，连接串写在 `appsettings.json`，也可用 `YUANDL_DB_CONNECTION` / `YUANDL_DB_TYPE` 临时覆盖而不落盘。「数据库同步」工具还能在 MySQL、SQL Server、PostgreSQL、Oracle、SQLite、Access 这 6 种库之间同步表结构和数据。远程生产库只读不写 DDL，不会擅自改你的表结构。
- **数据留在本地**：编解码、格式化、正则、图片处理等绝大多数工具在前端本地运算，敏感数据不用贴到第三方网站；需要的系统能力才由 C# 宿主完成。
- **断网也能用**：编辑器资源、条码/二维码 wasm 等依赖全部随包发布，首次打开不白屏。
- **桌面与浏览器双形态**：同一套 Vue 前端，在桌面里通过宿主桥接拿到进程、服务、注册表、录屏等系统能力；浏览器直开时，104 项桌面专属页面给出明确引导而不是静默失败，其余页面照常可用。
- **密钥不出宿主**：第三方 AI / 云的 API Key 由 C# 宿主保管，不进入渲染进程。
- **四套主题、中英双语**：浅色 / 深色 / 青灰夜景 / 金秋龙狮，即时切换。
- **开源（MIT）**：自有代码采用标准 MIT 许可（详见 [LICENSE](./LICENSE)），保留版权声明即可自由使用；第三方组件见 [第三方声明](./THIRD_PARTY_NOTICES.md)。

## 功能总览

侧边栏按使用频率排序，共 12 组 212 项。下表只列各组代表工具，完整清单见应用内菜单。

> **快速找工具**：任意页面按 `Ctrl+F` 唤起全局菜单搜索面板（按当前语言匹配菜单项），在首页按 `Ctrl+K` 直接聚焦搜索框；两者都支持 `↑`/`↓` 选择、`Enter` 打开、`Esc` 关闭。

| 分组         | 数量 | 代表工具                                                                                                                                    |
| :--------- | -: | :-------------------------------------------------------------------------------------------------------------------------------------- |
| **AI 助手**  |  7 | 代码审查、正则生成、报错诊断、SQL 优化、代码解释、提示词模板                                                                                                        |
| **编码与加密**  | 22 | 字符编码对照、编码识别与修复、Base64、JWT 验签/签发、签名与证书、二维码、UUID/密码、哈希、加解密工具箱                                                                             |
| **字符串与文本** | 13 | 正则表达式、正则可视化（铁路图）、正则代码生成、文本对比、补丁生成与应用、花样字、拼音、文本统计                                                                                        |
| **数据格式**   | 35 | JSON / JSONPath / JSON 差异 / JSON Schema、XML、YAML、TOML、Markdown、SQL 格式化与方言互转、CSS 系列（渐变/动画/缓动/布局/阴影/裁剪/毛玻璃/调色板）、OpenAPI、PDF、HTML→Markdown |
| **转换器**    | 12 | 进制与浮点 754、单位与 CSS 单位换算、JSON→代码、SQL→实体、Excel、ICO、Base64 图片、图片格式转换                                                                        |
| **时间与日程**  |  6 | Cron 解析与构建、时间戳、日期计算、世界时钟、番茄钟、日历                                                                                                         |
| **文件工具**   | 15 | 文件搜索、批量改名、目录对比、磁盘占用（treemap）、重复文件扫描、垃圾清理、十六进制查看、文件占用解锁、Git 体检                                                                           |
| **网络与调试**  | 24 | HTTP 报文与 cURL、API 客户端、端口扫描/转发/管理、Socket、WebSocket、MQTT、DNS、IP 查询、子网计算、压测、Mock 服务、SSH、Hosts 编辑、远程桌面                                      |
| **数据库**    |  6 | 连接串构建、数据库同步、库表浏览、IN 列表、DDL↔ER 图、Redis                                                                                                   |
| **多媒体**    | 22 | 截图、GIF 录制、录屏、代码截图、图片压缩、证件照、打码、九宫格切图、EXIF、图片拼接、SVG 工具、favicon、srcset、FFmpeg 转码、音乐播放器                                                     |
| **系统管理**   | 22 | 进程、服务、启动项、计划任务、环境变量、注册表扫描、事件日志、键鼠录制、句柄、依赖树、程序集检查、窗口探测、防火墙、IIS、日志时间线                                                                     |
| **其他工具**   | 28 | URL 解析、开发者速查、剪贴板历史、书签、密码库、Git 命令构建、Docker Compose、K8s、GitHub Actions、配置生成器、取色/吸管、无障碍配色、字体预览                                             |

> 其中 **104 项依赖宿主原生能力**（进程、注册表、服务、录屏等）。这些页面在浏览器直开时会折叠进「桌面专属」分组并给出桌面版引导，不会静默失败。

## 架构

```
┌──────────────────────────────────────────────────────────┐
│  WPF 宿主 · .NET 8 (x64)                                  │
│  ├─ 窗口外壳 / 托盘 / 全局热键 / 低层钩子 / 自动更新        │
│  ├─ Yuandl.Services.Desktop  系统服务（进程·服务·录屏·取色）│
│  ├─ Yuandl.Services          数据服务（SqlSugar · 配置）    │
│  ├─ Yuandl.Platform          Win32 互操作（窗口·输入·钩子） │
│  └─ Bridge                   按域注册，BridgeResult 统一契约│
│                          │  WebView2 (app.yuandl)          │
│  ┌───────────────────────▼───────────────────────────────┐ │
│  │  Vue 3 + TypeScript + Element Plus（Vite 构建）        │ │
│  │  212 个工具页 · 12 分组 · 中英双语 · 四套主题           │ │
│  └───────────────────────────────────────────────────────┘ │
└──────────────────────────────────────────────────────────┘
```

**分工原则**

- **纯逻辑在前端**：算法、转换、渲染、格式化全部跑在渲染进程，改一行样式不用重启宿主
- **碰系统边界的在 C#**：剪贴板、窗口、钩子、SendInput、文件系统、注册表、服务、屏幕捕获
- **密钥不出宿主**：第三方 HTTP 调用与 API Key 由宿主保管，永远不会进入渲染进程

**能力层（`Yuandl.Web/src/api/web/`）**：同一套前端在桌面与浏览器都能跑。`pickOpen` / `readText` / `writeBase64` 这类能力**宿主优先**——桌面下走 `hostApi`，无宿主时降级到浏览器 File System Access / `<input type=file>`。

## 快速开始

### 环境要求

- Windows 10 1809+ / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Node.js 20.19+ 或 22.12+（仅构建前端时需要，与 `package.json` 的 `engines` 一致）

> 从 Release 下载绿色版直接使用的，装 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) 即可，不需要 SDK。
> 视频转码与 Word→PDF 还要额外装 ffmpeg / LibreOffice，见[可选外部依赖](#可选外部依赖)。

### 一键脚本

仓库根目录 3 个双击即用的批处理，全程中文提示、出错会停住说明原因：

| 脚本           | 作用                                                                                   |
| :----------- | :----------------------------------------------------------------------------------- |
| `一键启动.bat`   | 一次拉起前后端：先启 Vite dev server（<http://localhost:8868），确认端口监听后再启> WPF 宿主（Debug）          |
| `一键启动前端.bat` | 仅前端 dev server（按需 `npm install`，依赖变更自动 `--force` 重建预打包缓存），供单独调试                      |
| `一键启动宿主.bat` | 仅 `dotnet run`（Debug）直连 dev server，探测不到自动回退到 `web\` 产物                               |

> 日常开发双击 `一键启动.bat`（前端保存即热更新）。对外发版**不在本地构建**：推送 `v*` tag 后由 GitHub Actions 构建一次，同一份 zip 同时发布到 GitHub 与 Gitee Releases。

### 手动构建

```bash
# 1. 前端
cd Yuandl.Web
npm install
npm run build          # = 门禁 + vue-tsc + vite build

# 2. 宿主（仓库根目录）
dotnet build src/Yuandl.AboKit.sln
dotnet run --project src/Yuandl.AboKit
```

只改 C# 时直接 `dotnet build src/Yuandl.AboKit/Yuandl.AboKit.csproj`，默认跳过前端构建。

> 🔴 换过依赖后如果 dev server 一直回 `504 (Outdated Optimize Dep)`、宿主白屏，是 Vite 预打包缓存过期——`一键启动前端.bat` 已按 `package-lock.json` 指纹自动加 `--force`，手动跑时加 `--force` 即可。

## 目录结构

```
Yuandl.ToolsApp.Vue/
├── src/                     # C# 宿主解决方案与项目
│   ├── Yuandl.AboKit/     # WPF 宿主：窗口 / 托盘 / 桥接 / 自动更新
│   │   ├── Bridge/          # 桥接域（file / native / data / settings …）
│   │   └── appsettings.json # 默认配置（入库）；本机私有值写 appsettings.Development.json（git 忽略）
│   ├── Yuandl.Platform/     # Win32 互操作：窗口、输入合成、钩子、边缘缩放
│   ├── Yuandl.Services/     # 通用服务：数据库、配置、日志
│   ├── Yuandl.Services.Desktop/ # 桌面专有服务：进程、服务、录屏、取色、OCR
│   ├── Yuandl.Common/       # 公共基础库
│   ├── Yuandl.Entity/       # 实体模型（SqlSugar）
│   └── lib/                 # 随包原生依赖（ScreenRecorderLib / lunar）
├── Yuandl.Web/              # Vue 3 前端（212 个工具页）
│   ├── src/views/           # 页面组件
│   ├── src/api/web/         # 能力层：宿主优先、浏览器降级
│   ├── src/navigation/      # menu.ts —— 侧边菜单结构的唯一权威
│   ├── src/locales/         # 词条（中/英），按页面 glob 自动发现
│   ├── src/styles/          # 主题 token / 背景动效 / Fluent 覆盖层
│   └── tools/               # 门禁脚本（颜色、菜单、i18n、高度链…）
├── docs/                    # 静态原型、配置说明与音乐 API 文档
└── assets/                  # 文档图片资源（公众号名片）
```

## 技术栈

| 层     | 技术                                                                                                                    |
| :---- | :-------------------------------------------------------------------------------------------------------------------- |
| 宿主    | .NET 8 / WPF (x64) · WebView2 · SqlSugar · NLog                                                                       |
| 前端    | Vue 3 · TypeScript · Vite · Element Plus · Pinia · vue-i18n · CodeMirror 6 · Sass                                     |
| 系统能力  | Win32 P/Invoke（钩子 / SendInput / 服务 / 计划任务 COM） · ScreenRecorderLib · FFmpeg · NAudio · OpenCvSharp                    |
| 关键前端库 | Prettier · sql-formatter · fast-xml-parser · jsonpath-plus · xlsx · pdf-lib · mermaid · Vditor · bwip-js · zxing-wasm |

## 工程约定

这个项目对「界面一致性」和「桌面感」有比较硬的门禁，改前端前值得先知道：

- **词条分家**：界面文案全在 `src/locales/pages/<目录>/<ns>.ts`（导出 `{zh, en}`），源码里不写中文；语言切换即时生效，不重启
- **菜单单一权威**：`src/navigation/menu.ts` 只管结构（路由 / 图标 / `hostOnly`），文案走 `routeTitles` 词条，路由表与之交叉校验
- **颜色只用 token**：`_themes.scss` 四套主题各一组 CSS 变量，禁止硬编码色值——`npm run lint:colors` 会拦
- **页面不写标题**：标题已在侧栏和页签上，页面级描述统一登记在 `homeCardDesc.ts`，鼠标移入菜单时以 tooltip 出现
- **门禁全量**：`npm run gate:all` 覆盖分类法、i18n 键、菜单一致性、颜色、编辑器高度链等 8 项，`npm run build` 已内置
- **第三方二进制不入库、不入包**：ffmpeg / LibreOffice 这类可选引擎只在文档里给下载地址与放置方式（见[可选外部依赖](#可选外部依赖)），仓库与 Release 附件都不带它们；新增同类依赖按同一规则处理

## 配置

配置分两层，**默认值与本机私有值物理隔离**：

| 文件 | 是否入库 | 放什么 |
| :-- | :-- | :-- |
| `src/Yuandl.AboKit/appsettings.json` | ✅ 入库 | 通用默认值（主题、开关、本地 SQLite 兜底），**不含任何凭据** |
| `src/Yuandl.AboKit/appsettings.Development.json` | ❌ 不入库 | 本机真实值：数据库连接串、AI 密钥、本机工具路径、屏幕参数 |

开发时（Debug 构建）两份自动叠加读取：覆盖层有就用它，没有的键回落到默认值。设置页保存**只写覆盖层**，所以密钥不会出现在待提交的改动里。发布态（Release）没有覆盖层，单文件读写，与旧行为一致。

- 环境变量覆盖：`YUANDL_DB_CONNECTION` / `YUANDL_DB_TYPE`（避免密钥落盘）
- 配置目录整体接管：`YUANDL_CONFIG_DIR`（供 e2e 隔离实例使用）
- 指定环境：`DOTNET_ENVIRONMENT`（未设置时 Debug 构建默认 `Development`）
- 未配置数据库时应用进入不可用态提示，不会崩

> ⚠️ `appsettings.*.json` 已被 `.gitignore` 排除（`appsettings.example.json` 除外）。请勿提交真实密钥。

## 可选外部依赖

这两个引擎体积大（ffmpeg 解压后约 80 MB，LibreOffice 安装包约 350 MB），**不随包分发，也不放进仓库**——需要时自行安装，装完重启应用即自动识别，其余 200+ 工具不受影响。

| 依赖            | 影响的功能                                  | 下载地址                                                                                                              | 装在哪                                                          |
| :------------ | :------------------------------------- | :---------------------------------------------------------------------------------------------------------------- | :----------------------------------------------------------- |
| **ffmpeg**    | FFmpeg 转码、视频合成、HTML 转视频、字幕转语音           | [gyan.dev Windows 构建](https://www.gyan.dev/ffmpeg/builds/)（选 `essentials`）· [BtbN 构建](https://github.com/BtbN/FFmpeg-Builds/releases) | 解压后把 `ffmpeg.exe`、`ffprobe.exe` 放到 `AboKit.exe` 同级目录；或加进 `PATH`；或在设置页指定路径 |
| **LibreOffice** | Word → PDF / 图片（版面保真渲染）                | [官方下载](https://zh-cn.libreoffice.org/download/libreoffice/)                                                     | 默认路径安装即可（`%ProgramFiles%\LibreOffice`），自动识别；便携版放 `AboKit.exe` 同级 `libreoffice\program` |

也可以在 `appsettings.json` 的 `Ffmpeg` / `LibreOffice` 段写死路径，或用环境变量 `YUANDL_FFMPEG` / `YUANDL_LIBREOFFICE` 临时指定，详见 [docs/CONFIGURATION.md](./docs/CONFIGURATION.md)。

缺依赖时对应页面会直接提示「未检测到 …」，不会静默失败。

## 文档

| 文件                                   | 内容              |
| :----------------------------------- | :-------------- |
| `CONTRIBUTING.md`                    | 贡献流程、门禁与新增页面四件套 |
| `SECURITY.md`                        | 漏洞私下反馈渠道与处理流程   |
| `CODE_OF_CONDUCT.md`                 | 社区行为准则          |
| `THIRD_PARTY_NOTICES.md`             | 第三方组件与许可证声明     |
| `CHANGELOG.md`                       | 发版说明（流水线生成）     |
| `docs/DYNAMIC_ISLAND_PROTOTYPE.html` | 动态岛交互原型（静态页）    |
| `docs/CONFIGURATION.md`               | 配置项、可选外部依赖路径    |
| [`docs/MUSIC_API.md`](./docs/MUSIC_API.md) | 音乐 API 说明       |

## 参与贡献

**项目长期招募共建者，不需要提前认识作者。**

- 提 Bug、提需求：直接开 [Issue](https://github.com/lixiaoliyubo/yuandl-abokit/issues)
- 想写代码：从 [`good first issue`](https://github.com/lixiaoliyubo/yuandl-abokit/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22) 挑一个，Fork 后提 PR
- 想长期维护：开一条「[申请加入维护团队](https://github.com/lixiaoliyubo/yuandl-abokit/issues/new?template=join_request.yml)」Issue
- 写文档、做翻译、整理 Issue：同样欢迎

权限按贡献逐步开放：首个 PR 合并后可整理 Issue，累计 3 个有效 PR 可推代码，连续维护 1 个月可参与合并与发版，完整规则见 [贡献者成长路径](./CONTRIBUTING.md#贡献者成长路径)。

具体流程：

1. Fork 并新建分支
2. 提交前跑 `npm run gate:all` 与 `npm run type-check`（`npm run build` 已包含两者）
3. 新增页面要同步四件套：`views/` 页面组件、`locales/pages/` 词条、`router/index.ts` 路由、`navigation/menu.ts` 菜单项（门禁会交叉校验）
4. 发起 Pull Request

详见 [CONTRIBUTING.md](./CONTRIBUTING.md) 与 [行为准则](./CODE_OF_CONDUCT.md)；安全问题请按 [SECURITY.md](./SECURITY.md) 私下反馈。

C# 侧约定：所有公开方法写 `/** 说明。 */` 文档注释；与平台无关的纯逻辑一律留在前端，别往宿主堆。

## 赞助

如果这个工具箱帮你省下了翻网页找工具的时间，欢迎请作者喝杯咖啡 ☕

| 微信 | 支付宝 |
| :--: | :--: |
| ![微信赞赏](./Yuandl.Web/src/assets/sponsor-wechat.jpg) | ![支付宝赞赏](./Yuandl.Web/src/assets/sponsor-alipay.jpg) |

## 联系我

- 微信公众号「阿波技术栈」：扫码或微信搜一搜关注后后台私信

  ![微信公众号：阿波技术栈](./assets/wechat-official-account.png)
- 官网：<https://yuandl.cn>

合作、问题反馈都可以走以上渠道；漏洞报告请同时按 [SECURITY.md](./SECURITY.md) 提供复现信息。

## 许可证

本项目自有源代码采用 [标准 MIT 许可](./LICENSE)：保留版权声明与许可声明即可自由使用、修改、合并、发布、再授权与销售，**包括商业用途**，无需另行申请。

第三方组件按其各自许可证分发，详见 [THIRD\_PARTY\_NOTICES.md](./THIRD_PARTY\_NOTICES.md)。

> 需要内网离线部署、功能定制或长期支持，属于服务范畴，与许可无关，可直接联系作者。
