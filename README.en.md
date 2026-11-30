<div align="center">

# Yuandl.DevTools · Developer Toolbox

**A Windows desktop developer toolkit: native WPF shell + WebView2 + Vue 3**

[Official site](https://yuandl.cn) · [简体中文](./README.md) · [GitHub](https://github.com/lixiaoliyubo/yuandl-devtools) · [Issues](https://gitee.com/lixiaoliyubo/yuandl-devtools/issues) · [Releases](https://gitee.com/lixiaoliyubo/yuandl-devtools/releases)

![License](https://img.shields.io/badge/License-MIT%2BNC-orange.svg)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2B-blue)
![.NET](https://img.shields.io/badge/.NET-8.0-purple)
![Vue](https://img.shields.io/badge/Vue-3.x-brightgreen)

</div>

---

## What it is

A Windows desktop app that brings everyday developer utilities into one window: **212 tool pages in 12 groups**, from encoding and formatting to process management, port forwarding, GIF recording and image compression. Most work runs locally in the browser layer — sensitive data does not need to be pasted into third-party websites.

- **Local-first**: algorithms, conversion and rendering run in the renderer; the C# host only handles system boundaries
- **Offline-ready**: all runtime assets (Vditor resources, barcode/QR wasm) ship with the release
- **Four themes and two languages**: Light / Dark / Cyan-grey Night / Golden Autumn, with instant zh-en switching
- **Source-available, non-commercial**: the project's own code is under MIT with a non-commercial restriction (see [LICENSE](./LICENSE)); third-party components keep their own licenses (see [THIRD_PARTY_NOTICES.md](./THIRD_PARTY_NOTICES.md))

## Features at a glance

The sidebar is ordered by frequency of use. The table lists representative tools; the in-app menu is authoritative.

| Group | Count | Examples |
| :-- | --: | :-- |
| **AI assistants** | 7 | Code review, regex generation, error diagnosis, SQL optimization, code explanation, prompt templates |
| **Encoding & crypto** | 22 | Character code reference, encoding detection/mojibake repair, Base64, JWT, certificates, QR/barcode, UUID/password, hashing |
| **Strings & text** | 13 | Regex, regex visualizer, regex codegen, text diff, patch tool, stylized text, pinyin, text statistics |
| **Data formats** | 35 | JSON / JSONPath / diff / Schema, XML, YAML, TOML, Markdown, SQL formatting, CSS tools, OpenAPI, PDF, HTML→Markdown |
| **Converters** | 12 | Radix & IEEE-754, unit/CSS conversion, JSON→code, SQL→entity, Excel, ICO, Base64 image, image format conversion |
| **Time & schedule** | 6 | Cron parse/build, timestamps, date calculation, world clock, Pomodoro, calendar |
| **File tools** | 15 | File search, batch rename, directory compare, disk usage treemap, duplicate scan, hex viewer, file unlock, Git checkup |
| **Network & debug** | 24 | HTTP/cURL, API client, port scan/forward/manage, Socket, WebSocket, MQTT, DNS, IP, subnet, load test, Mock, SSH, Hosts, RDP |
| **Database** | 6 | Connection string builder, DB sync, schema browser, IN list, DDL↔ER, Redis |
| **Multimedia** | 22 | Screenshot, GIF/screen recording, code screenshot, image compression, ID photo, redaction, collage, EXIF, SVG, favicon, srcset, FFmpeg, music player |
| **System management** | 22 | Processes, services, startup items, scheduled tasks, environment variables, registry scan, event log, macro recorder, handles, dependency tree, firewall, IIS, log timeline |
| **Other tools** | 28 | URL parser, cheat sheets, clipboard history, bookmarks, password vault, Git command builder, Docker Compose, K8s, GitHub Actions, config generators, color picker, accessibility, font preview |

> **104 pages require native host capabilities** (processes, registry, services, screen recording, etc.). When opened directly in a browser they are folded into a "Desktop only" group with a guide, instead of failing silently.

## Architecture

```
WPF host · .NET 8 (x64)
├─ Window / tray / hotkeys / hooks / auto-update
├─ Yuandl.Services.Desktop  system services (process, service, recording, color picker)
├─ Yuandl.Services          data services (SqlSugar, configuration)
├─ Yuandl.Platform          Win32 interop
└─ Bridge                   per-domain registration, BridgeResult contract
                         │  WebView2 (app.yuandl)
Vue 3 + TypeScript + Element Plus (Vite)
└─ 212 tool pages · 12 groups · zh/en · four themes
```

Pure logic stays in the front-end. Anything touching a system boundary (clipboard, windows, hooks, SendInput, file system, registry, services, screen capture) is implemented in C#. API keys and third-party HTTP calls stay on the host side.

## Quick start

### Requirements

- Windows 10 1809+ / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Node.js 20.19+ or 22.12+ (front-end build only)

### One-click scripts

| Script | Purpose |
| :-- | :-- |
| `一键启动.bat` | Start Vite dev server (http://localhost:8868) and then the WPF host |
| `一键启动前端.bat` | Front-end dev server only |
| `一键启动宿主.bat` | `dotnet run` (Debug) against the dev server |
| `一键发布.bat` | The only release entry: front-end build + `dotnet publish -c Release -r win-x64` |

### Manual build

```bash
cd Yuandl.Web
npm install
npm run build          # gates + vue-tsc + vite build

cd ..
dotnet build src/Yuandl.DevTools.sln
dotnet run --project src/Yuandl.DevTools
```

For C#-only changes, `dotnet build src/Yuandl.DevTools/Yuandl.DevTools.csproj` skips the front-end build by default.

If the dev server returns `504 (Outdated Optimize Dep)` after changing dependencies, restart it with `npm run dev -- --force`; `一键启动前端.bat` already does this automatically by tracking the `package-lock.json` fingerprint.

## Configuration

Settings live in `src/Yuandl.DevTools/appsettings.json` and are also the only read/write channel of the Settings page. The file is git-ignored; only `appsettings.example.json` is committed. Environment overrides: `YUANDL_DB_CONNECTION`, `YUANDL_DB_TYPE`, `YUANDL_CONFIG_DIR`. **Never commit real credentials.**

## Automated releases

Releases are no longer triggered by ordinary pushes.

- **GitHub**: push a tag such as `v0.1.42`, or run the "自动发版" workflow manually (optional version input; defaults to `0.1.<build number>`). See `.github/workflows/release.yml`.
- **Gitee**: run `.workflow/master-pipeline.yml` manually from Gitee Go.

Both build a `win-x64` portable zip named `yuandl-devtools-v<version>-win-x64.zip`, create a Release, and generate notes from `CHANGELOG.md`. The pipeline removes the real `appsettings.json` and replaces it with the example before packaging.

GitHub uses `windows-latest`. Gitee Go currently builds on a Linux image with `EnableWindowsTargeting`; the 2 GiB container occasionally runs out of memory — rerun the job or use the local release flow below.

```bash
dotnet publish src/Yuandl.DevTools/Yuandl.DevTools.csproj -c Release -r win-x64 \
  --self-contained false -p:WebBuildEnabled=true -p:Version=0.1.<build> -o publish/win-x64
# Verify appsettings.json is the example before packaging and uploading.
```

## Documentation

| File | Content |
| :-- | :-- |
| `README.md` | Chinese README (more detailed) |
| `THIRD_PARTY_NOTICES.md` | Third-party components and licenses |
| `CONTRIBUTING.md` | Contribution workflow and gates |
| `SECURITY.md` | Private vulnerability reporting |
| `docs/DYNAMIC_ISLAND_PROTOTYPE.html` | Static prototype of the dynamic island interaction |

## Contributing

See [CONTRIBUTING.md](./CONTRIBUTING.md). In short: fork, branch, run `npm run gate:all` and `npm run type-check` before committing, keep the four-piece page registration (view / locale / route / menu) in sync, then open a PR.

## Sponsor

If the toolbox saves you time, you can buy the author a coffee ☕

| WeChat | Alipay |
| :--: | :--: |
| <img src="./Yuandl.Web/src/assets/sponsor-wechat.jpg" width="200" alt="WeChat Pay" /> | <img src="./Yuandl.Web/src/assets/sponsor-alipay.jpg" width="200" alt="Alipay" /> |

## Contact

- WeChat Official Account **阿波技术栈**: scan the card below or search for it in WeChat, then send a private message

  <img src="./assets/wechat-official-account.png" width="360" alt="WeChat Official Account: 阿波技术栈" />

- Website: [https://yuandl.cn](https://yuandl.cn)

Use either channel for collaboration and general questions. For security reports, also include the reproduction details described in [SECURITY.md](./SECURITY.md).

## License

The project's own source code is licensed under [MIT with a Non-Commercial Restriction](./LICENSE): the MIT terms plus a prevailing additional clause. **Individual developers may use and modify the Software free of charge, including creating and sharing derivative works for non-commercial purposes with the copyright notice retained. All commercial use is prohibited**, including deployment in a company or other commercial environment, integration into paid products or services, SaaS, commercial deliverables, training and demos, or resale. Commercial use requires prior written permission from the copyright holder.

This is not a standard MIT license and is not an OSI-approved open source license. Retaining the copyright notice is mandatory. Third-party components are distributed under their own licenses; see [THIRD_PARTY_NOTICES.md](./THIRD_PARTY_NOTICES.md).
