<div align="center">

# Yuandl.DevTools · Developer Toolbox

**A Windows desktop developer toolkit with a hybrid architecture: native WPF shell + WebView2 + Vue 3**

[Official site yuandl.cn](https://yuandl.cn) · [简体中文](./README.md) · [![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](./LICENSE) · ![Platform](https://img.shields.io/badge/platform-Windows%2010%2B-blue) · ![.NET](https://img.shields.io/badge/.NET-8.0-purple) · ![Vue](https://img.shields.io/badge/Vue-3.x-brightgreen)

</div>

---

## Introduction

Yuandl.DevTools is an open-source, **commercial-use-friendly** Windows desktop toolkit that bundles 50+ everyday developer utilities into one lightweight app: codecs, formatters, regex, network debugging, mouse/keyboard automation, clipboard history, process management, and much more — no more hunting for an online tool for every small task.

- **Official site**: <https://yuandl.cn>
- **Issues**: <https://gitee.com/lixiaoliyubo/yuandl-devtools/issues> or 127341626@qq.com

## Architecture

```
┌────────────────────────────────────────────────────┐
│  WPF Host (.NET 8)                                  │
│  ├─ Native window / tray / global hotkeys / hooks   │
│  ├─ C# service layer (DB · files · clipboard ·      │
│  │   SendInput)                                     │
│  └─ Bridge layer (per-domain, BridgeResult contract)│
│            │  WebView2                              │
│  ┌─────────▼──────────────────────────────┐         │
│  │  Vue 3 + TypeScript + Element Plus     │         │
│  │  69 tool pages (Vite build)            │         │
│  └────────────────────────────────────────┘         │
└────────────────────────────────────────────────────┘
```

**Division of labor**: pure logic lives in the Vue front-end; anything touching a system boundary (clipboard, windows, hooks, SendInput) is implemented as a C# service; third-party HTTP calls with secrets stay on the host side — secrets never reach the renderer.

## Features (69 pages)

| Group | Tools |
|-------|-------|
| Codecs | Char-code reference (per-char code point/\\u escape/HTML entity/URL/UTF-8 bytes/GBK length, whole-string escape & unescape, code-point reverse lookup, searchable full ASCII table), encoding detection & mojibake repair (auto diagnosis of UTF-8/GBK mis-read text with ranked fix candidates, transcoding, BOM detect/add/remove, hex byte view & encoding guessing), Base64, URL encode/decode, HTML encode/decode, GZip, Cron parser (11 common presets), JWT, certificate parsing, JSON formatter, JSONPath query (jsonpath-plus, live query with hit list & detail), JSON-to-entity, JSON/YAML, XML/JSON conversion (fast-xml-parser: attribute prefix/text key/type preservation/tag-name sanitize), CSV/JSON conversion (hand-written RFC 4180 state machine: quoted delimiters/newlines, CRLF/LF/CR, type inference, multi-delimiter), text diff (line-level + char-level LCS: side-by-side/unified views, changes-only, ignore trailing whitespace, stats bar), CSS formatter, SQL formatter, JS formatter (Prettier: JS/TS/JSON, adjustable indent/quotes/semicolons/print width/trailing commas, syntax errors with line/column and code frame, drag-and-drop auto language detection), string utilities, regex, batch text replace, UUID/password generator, developer cheat sheet (40+ HTTP status codes / 12 User-Agents / 24 Content-Types, shared search, click-to-copy rows), scaffold generator (.gitignore by tech stack with dedup; .env / .env.example by service group), hash & MIME query, Markdown editor (WYSIWYG / instant-render / split-preview modes, One Dark code-block cards with copy in preview mode, highlight.js, drag-in .md/.txt, export to .md/.html/PNG). Text tool pages in this group support drag-and-drop file loading (`v-drop-load` global directive). The JS/CSS/SQL/XML/JSON formatter pages, plus JSON/YAML conversion, JSON-to-entity (7 target languages) and the JWT header/payload boxes, use a CodeMirror 6 editor (`CodeEditor` component: 12 per-language lazily-loaded highlighters (JS/TS/JSON/YAML/CSS/XML/SQL/C#/Java/C++/Go/PHP), line numbers, bracket matching, code folding, Ctrl+F search, One Dark / GitHub palettes following the app theme) |
| Management | Process manager, mouse/keyboard recorder (low-level hooks + SendInput playback), clipboard history, bookmarks, startup items, registry scan, remote desktop, port manager/forwarding, database sync, QR/barcode, timestamp tools, Android certificate generation, system tools, color picker, screen capture, GIF recorder, screen recording, music player, AI assistant |
| General | Overview, host bridge self-check, Settings (single read/write channel for `appsettings.json`) |

Extras: multi-instance detection, system tray, global hotkeys, drag-and-drop file path backfill, auto-update, pluggable persistence (remote TiDB / local SQLite)

**Desktop-like interaction**: the app behaves like a desktop program, not a web page — WebView2 zoom (Ctrl+wheel / pinch / Ctrl±), the browser context menu and touchpad swipe-back are disabled; a "chrome unselectable, content selectable" policy is enforced (inputs / code / outputs / table cells stay selectable, the sidebar, header and buttons cannot be text-selected, Ctrl+A only works inside content areas), dropping a file on any page never navigates away, and right-click shows a desktop-style menu (cut / copy / paste / select-all; page-specific context menus take precedence). List data uses alternating subtle row stripes: globally for `el-table`, and for hand-drawn lists via a `.yd-zebra` container class; row hover uses `--el-fill-color`, one step stronger than the stripe in all four themes..

## Getting Started

### Requirements

- Windows 10 1809+ / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Node.js 18+ (only needed to build the front-end)

### Build

```bash
# 1. Build the front-end (output is copied into the host)
cd Yuandl.Web
npm install
npm run build

# 2. Build and run the host (repo root)
dotnet build Yuandl.DevTools.sln -p:WebBuildEnabled=true
dotnet run --project Yuandl.DevTools
```

> C#-only changes: `dotnet build Yuandl.DevTools/Yuandl.DevTools.csproj` (skips the front-end by default for speed).
> Front-end HMR: run `npm run dev`, then start the host with `-p:SpaDevServerUrl=http://localhost:8868`.

### Database configuration

Configuration lives in **`Yuandl.DevTools/appsettings.json`** (project root — the same file the Settings page reads and writes): DB connection string, AI keys, tool paths and the cloud-music endpoint are all edited there. If the file is missing, the first run seeds it automatically from the copy shipped in the output directory.

When no database is configured, the app degrades gracefully (no crash). You can also override via the `YUANDL_DB_CONNECTION` / `YUANDL_DB_TYPE` environment variables to keep secrets off disk; `YUANDL_CONFIG_DIR` takes over the whole config location (used by isolated e2e instances).

⚠️ **`appsettings.json` is git-ignored. Never commit real credentials.**

## Project Layout

```
Yuandl.ToolsApp.Vue/
├── Yuandl.DevTools/      # WPF host (window/tray/bridge/services)
│   ├── Bridge/           # Bridge domains: shell / file / native / data / settings
│   ├── Services/         # Database, config, mouse-key session, color picker…
│   └── appsettings.json  # Config (single source of truth for Settings; git-ignored)
├── Yuandl.Web/           # Vue 3 front-end (69 tool pages)
│   └── src/views/        # *View.vue page components
├── Yuandl.Entity/        # Entities (SqlSugar)
├── Yuandl.Extensions/    # Extensions (hotkeys, input synthesis, hooks)
├── Yuandl.Common/        # Common library
├── tools/                # e2e verification scripts (node --experimental-strip-types)
└── docs/                 # Architecture design documents (Chinese)
```

## Tech Stack

| Layer | Technologies |
|-------|--------------|
| Host | .NET 8 (WPF, x64) · WebView2 · SqlSugar ORM · NLog |
| Front-end | Vue 3 · TypeScript · Vite · Element Plus · Prettier (JS formatter) · CodeMirror 6 (code editor) |
| Desktop | Win32 low-level hooks · SendInput · PaddleOCR · FFmpeg.NET · NAudio · OpenCvSharp |

## Automated Releases

Every push to `master` (including merged PRs) builds and publishes a release automatically. The pipeline lives in `.workflow/master-pipeline.yml`.

| Item | Rule | Example |
|------|------|---------|
| Tag / Release | `v0.1.<build number>` | `v0.1.37` |
| Asset | `yuandl-devtools-v0.1.<build number>-win-x64.zip` | Ready-to-run publish folder |
| Release notes | Auto-generated `CHANGELOG.md` | — |

**Enable it**

1. Activate Gitee Go: repository page → Pipelines → Activate (a bound phone number is required). Free quota: 200 minutes per repository (permanent) plus 500 minutes per month for individuals/organizations.
2. Register a **Windows** build machine and install the .NET 8 SDK and Node.js 20+.
3. In the Gitee Go pipeline editor, attach a **code source** (branch `master`) to the build stage.
4. Push to `master` — the pipeline builds, creates the tag, and publishes the release with the zip attached.

**Why a Windows runner is mandatory**

The host application is WPF (`net8.0-windows`), a Windows-only target framework, while Gitee Go's bundled build environment is Linux-only. Either register a self-hosted Windows machine, or publish locally as described below.

**Fallback (no Windows runner available)**

Run the same command chain on your own Windows machine after pushing:

```bash
git push origin master
dotnet publish Yuandl.DevTools/Yuandl.DevTools.csproj -c Release -r win-x64 ^
  --self-contained false -p:WebBuildEnabled=true -p:Version=0.1.<build> -o publish/win-x64
# then create the release: POST https://gitee.com/api/v5/repos/{owner}/{repo}/releases
```

> Note: releases of a private repository cannot be read via the anonymous API (Gitee returns 404), so in-app update checks require a public repository or manual downloads.

**Workaround: `dotnet restore` fails with `Value cannot be null. (Parameter 'path1')`**

In some environments restore aborts inside the `_GetRestoreSettings` target of `NuGet.targets` (reproduced from both Git Bash and cmd, with SDK 8.0.403 and 10.0.401 alike; overriding `TMP`/`TEMP`/`HOME`/`APPDATA`/`DOTNET_CLI_HOME`/`RestorePackagesPath`/`RestoreRootConfigDirectory` makes no difference), while `--no-restore` builds fine. A `-r win-x64` publish then fails with `NETSDK1047` (the assets file has no win-x64 target). Produce an equivalent package as follows:

1. `dotnet publish Yuandl.DevTools\Yuandl.DevTools.csproj -c Release --no-restore --self-contained false -p:WebBuildEnabled=false -o <temp-dir>` (**without `-r`**)
2. Use the existing `publish/win-x64` as the base and overwrite its `Yuandl.*.dll` / `.pdb` files (all business code lives there)
3. Copy any managed DLL present in the temp dir but missing from the base, and inject their `libraries` / `targets` entries from the temp `deps.json` into the base `deps.json`
4. **Keep the native DLLs** in the base (`WebView2Loader.dll`, `e_sqlite3.dll`, `OpenCvSharpExtern.dll`, `opencv_videoio_ffmpeg4100_64.dll`, `Microsoft.Data.SqlClient.SNI.dll`) and the apphost `exe` — they only ship with RID-specific output
5. Verify: every file referenced by `deps.json` exists, and `Yuandl.DevTools.exe --selftest` ends with the line stating the run did not crash

> Entries in `deps.json` must match the actual files; otherwise the app fails at runtime with missing assemblies. Always use this flow after adding a NuGet reference.

## Contributing

1. Fork and create a branch
2. Before committing, run `vue-tsc --noEmit` and `npm run gate:menu`
3. New pages must update `router/index.ts`, `src/navigation/menu.ts`, and `src/locales/pages/routeTitles.ts` (the gate script cross-checks their route / titleKey / groupKey)
4. Open a Pull Request

## Support / Sponsor

If this toolbox helps you, consider buying the author a coffee ☕ (development is ongoing)

| WeChat Pay | Alipay |
|------------|--------|
| ![WeChat](docs/sponsor/wechat.jpg) | ![Alipay](docs/sponsor/alipay.jpg) |

## License

[MIT License](./LICENSE) — free for personal and commercial use. Please retain the copyright notice.
