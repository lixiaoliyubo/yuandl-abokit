# Yuandl.AboKit · Developer Toolbox

**Tired of opening six browser tabs just to find a tool? 212 developer utilities in one offline Windows app — your data never leaves your machine.**

[Official site](https://yuandl.cn) · [简体中文](./README.md) · [GitHub](https://github.com/lixiaoliyubo/yuandl-abokit) · [Issues](https://github.com/lixiaoliyubo/yuandl-abokit/issues) · [Releases](https://github.com/lixiaoliyubo/yuandl-abokit/releases)

![License](https://img.shields.io/badge/License-MIT-blue.svg)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2B-blue)
![.NET](https://img.shields.io/badge/.NET-8.0-purple)
![Vue](https://img.shields.io/badge/Vue-3.x-brightgreen)

---

## Overview

A Windows desktop app that brings everyday developer utilities into one window: **212 tool pages in 12 groups**, from encoding and formatting to process management, port forwarding, GIF recording and image compression. Most work runs locally in the browser layer — sensitive data does not need to be pasted into third-party websites.

The project began as a WPF desktop developer toolbox and has since been rebuilt around a native WPF shell with WebView2 and Vue 3: the UI and almost all tool logic live in Vue 3, while the C# host bridges the system capabilities.

## Screenshots

|                                             |                                              |
| :-----------------------------------------: | :------------------------------------------: |
| **Home · 212 tools browsable by group**     | **Quick search · `Ctrl+F` / `Ctrl+K`**       |
| ![Home](assets/screenshots/home-window.png) | ![Quick search](assets/screenshots/quick-search.png) |

**Theme switcher · four themes, instant**

![Theme switcher](assets/screenshots/theme-popup.png)

## Why use it

- **Your database, your call**: it starts with zero setup on local SQLite (a single `abokit.db` you can copy anywhere); to share across machines, point it at your own cloud database (MySQL protocol, e.g. TiDB or self-hosted MySQL). Providers include MySQL, SQL Server, PostgreSQL, Oracle and SQLite. Set the connection string in `appsettings.json`, or override it temporarily with `YUANDL_DB_CONNECTION` / `YUANDL_DB_TYPE` without touching the file on disk. The Database Sync tool can move schema and data across six database types (the five above plus Access). Remote production databases are read-only — the app never runs DDL on them.
- **Data stays local**: encoding, formatting, regex, image processing and most other tools run entirely in the renderer; sensitive data never has to be pasted into third-party sites. The C# host only steps in for genuine system access.
- **Works offline**: all runtime assets (editor resources, barcode/QR wasm) ship with the release — no blank screen on first launch.
- **Desktop and browser, one codebase**: the same Vue front end bridges to the host for process, service, registry and screen-capture capabilities on Windows; opened directly in a browser, the 104 desktop-only pages show a clear guide instead of failing silently, and everything else works as usual.
- **Keys never leave the host**: third-party AI and cloud API keys are held by the C# host and never enter the renderer process.
- **Four themes, two languages**: Light / Dark / Cyan-grey Night / Golden Autumn, with instant zh-en switching.
- **Open source (MIT)**: the project's own code is under the standard MIT license (see [LICENSE](./LICENSE)); third-party components keep their own licenses (see [THIRD_PARTY_NOTICES.md](./THIRD_PARTY_NOTICES.md)).

## Features at a glance

The sidebar is ordered by frequency of use. The table lists representative tools; the in-app menu is authoritative.

> **Find a tool fast**: press `Ctrl+F` anywhere to open the global menu search palette (matches menu items in the current language), or `Ctrl+K` on the home page to focus its search box. Both support `↑`/`↓` to navigate, `Enter` to open and `Esc` to close.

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

Releases are not built locally. Pushing a `v*` tag makes GitHub Actions build once and publish the same zip to both GitHub and Gitee Releases.

### Manual build

```bash
cd Yuandl.Web
npm install
npm run build          # gates + vue-tsc + vite build

cd ..
dotnet build src/Yuandl.AboKit.sln
dotnet run --project src/Yuandl.AboKit
```

For C#-only changes, `dotnet build src/Yuandl.AboKit/Yuandl.AboKit.csproj` skips the front-end build by default.

If the dev server returns `504 (Outdated Optimize Dep)` after changing dependencies, restart it with `npm run dev -- --force`; `一键启动前端.bat` already does this automatically by tracking the `package-lock.json` fingerprint.

## Configuration

Settings are split in two layers. `src/Yuandl.AboKit/appsettings.json` is committed and holds default values only (theme, toggles, local SQLite fallback) — no credentials. `src/Yuandl.AboKit/appsettings.Development.json` is git-ignored and holds your real connection string, AI keys, local tool paths and screen parameters; in Debug builds it overrides the defaults key by key, and the Settings page writes **only** to it, so secrets never show up in `git status`. Release builds skip the override layer entirely and behave exactly like before. Environment overrides: `YUANDL_DB_CONNECTION`, `YUANDL_DB_TYPE`, `YUANDL_CONFIG_DIR`; pick an environment with `DOTNET_ENVIRONMENT`. **Never commit real credentials.**

## Documentation

| File | Content |
| :-- | :-- |
| `README.md` | Chinese README (more detailed) |
| `THIRD_PARTY_NOTICES.md` | Third-party components and licenses |
| `CONTRIBUTING.md` | Contribution workflow and gates |
| `SECURITY.md` | Private vulnerability reporting |
| `docs/DYNAMIC_ISLAND_PROTOTYPE.html` | Static prototype of the dynamic island interaction |
| [`docs/CONFIGURATION.md`](./docs/CONFIGURATION.md) | Configuration and optional external tools |
| [`docs/MUSIC_API.md`](./docs/MUSIC_API.md) | Music API reference |

## Contributing

**Contributors are welcome — you do not need to know the author beforehand.**

- Found a bug or want a feature? Open an [issue](https://github.com/lixiaoliyubo/yuandl-abokit/issues).
- Want to write code? Pick a [`good first issue`](https://github.com/lixiaoliyubo/yuandl-abokit/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22), fork, and open a PR.
- Want to maintain long term? Open a [maintainer application](https://github.com/lixiaoliyubo/yuandl-abokit/issues/new?template=join_request.yml).
- Docs, translations, and issue triage are just as welcome.

Permissions grow with contribution: after your first merged PR you can triage issues, after 3 solid PRs you can push branches, and after a month of consistent involvement you can merge and help with releases. See the [contributor ladder](./CONTRIBUTING.md#贡献者成长路径).

In short: fork, branch, run `npm run gate:all` and `npm run type-check` before committing, keep the four-piece page registration (view / locale / route / menu) in sync, then open a PR. Details in [CONTRIBUTING.md](./CONTRIBUTING.md).

The .NET solution does not currently include a host unit-test project, so there is no host unit-test command to run.

## Sponsor

If the toolbox saves you time, you can buy the author a coffee ☕

| WeChat | Alipay |
| :--: | :--: |
| ![WeChat Pay](./Yuandl.Web/src/assets/sponsor-wechat.jpg) | ![Alipay](./Yuandl.Web/src/assets/sponsor-alipay.jpg) |

## Contact

- WeChat Official Account **阿波技术栈**: scan the card below or search for it in WeChat, then send a private message

  ![WeChat Official Account: 阿波技术栈](./assets/wechat-official-account.png)

- Website: [https://yuandl.cn](https://yuandl.cn)

Use either channel for collaboration and general questions. For security reports, also include the reproduction details described in [SECURITY.md](./SECURITY.md).

## License

The project's own source code is licensed under the [standard MIT license](./LICENSE): anyone may use, copy, modify, merge, publish, distribute, sublicense and sell copies of the Software, **including for commercial purposes**, provided the copyright and permission notices are retained.

Third-party components are distributed under their own licenses; see [THIRD_PARTY_NOTICES.md](./THIRD_PARTY_NOTICES.md).

> On-premise deployment, custom features and long-term support are services rather than license terms — contact the author directly.
