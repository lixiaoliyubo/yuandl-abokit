<div align="center">

# Yuandl.DevTools · 源动力开发者工具箱

**WPF 原生外壳 + WebView2 + Vue 3 混合架构的 Windows 桌面开发者工具集**

[官网 yuandl.cn](https://yuandl.cn) · [English](./README.en.md) · [![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](./LICENSE) · ![Platform](https://img.shields.io/badge/platform-Windows%2010%2B-blue) · ![.NET](https://img.shields.io/badge/.NET-8.0-purple) · ![Vue](https://img.shields.io/badge/Vue-3.x-brightgreen)

</div>

---

## 简介

Yuandl.DevTools（源动力开发者工具箱）是一款开源、**可商用**的 Windows 桌面开发者工具集，将日常开发中常用的 50+ 个工具聚合到一个轻量应用里：编解码、格式化、正则、网络调试、键鼠自动化、剪贴板历史、进程管理……无需再为每个小需求找一个在线工具。

- **官网**：<https://yuandl.cn>
- **问题反馈**：<https://gitee.com/lixiaoliyubo/yuandl-devtools/issues> 或邮件 127341626@qq.com

## 架构

```
┌────────────────────────────────────────────────────┐
│  WPF 宿主 (.NET 8)                                  │
│  ├─ 原生窗口 / 托盘 / 全局热键 / 低层钩子             │
│  ├─ C# 服务层（数据库 · 文件 · 剪贴板 · SendInput）  │
│  └─ 桥接层 Bridge（按域注册，BridgeResult 统一契约） │
│            │  WebView2                              │
│  ┌─────────▼──────────────────────────────┐         │
│  │  Vue 3 + TypeScript + Element Plus     │         │
│  │  56 个工具页面（Vite 构建）             │         │
│  └────────────────────────────────────────┘         │
└────────────────────────────────────────────────────┘
```

**分工原则**：纯逻辑在 Vue 前端实现；触达系统边界（剪贴板、窗口、钩子、SendInput）由 C# 服务实现；第三方 HTTP + 密钥在宿主侧保管，密钥永不进入渲染进程。

## 功能总览（56 页）

| 分组 | 工具 |
|------|------|
| 编码 | Base64 加密/解密、URL 编码/解码、HTML 编码/解码、GZip 压缩/解压、Cron 表达式解析、JWT 解密/加密、证书解析、JSON 格式化、JSON 转实体类、JSON/YAML 互转、CSS 格式化、SQL 格式化、字符串工具、正则表达式、文本批量替换、UUID/密码生成器、哈希生成器/MIME 查询 |
| 管理 | 进程管理、鼠标键盘录制（全局钩子录制 + SendInput 回放）、剪贴板历史、书签管理、启动项管理、注册表扫描、远程桌面、端口管理/转发、数据库同步、二维码/条形码、时间戳工具、Android 证书生成、系统工具、取色工具、屏幕截图、GIF 录制、录屏、音乐播放器、AI 助手 |
| 常用 | 概览、宿主桥接自检、设置（`appsettings.json` 唯一读写通道） |

更多能力：多开检测、系统托盘、全局热键、拖拽文件路径回填、自动更新、配置持久化（远程 TiDB / 本地 SQLite 可切换）。

## 快速开始

### 环境要求

- Windows 10 1809+ / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Node.js 18+（仅构建前端需要）

### 构建

```bash
# 1. 构建前端（产物复制进宿主）
cd Yuandl.Web
npm install
npm run build

# 2. 构建并运行宿主（仓库根目录）
dotnet build Yuandl.DevTools.sln -p:WebBuildEnabled=true
dotnet run --project Yuandl.DevTools
```

> 仅改动 C# 时可直接 `dotnet build Yuandl.DevTools/Yuandl.DevTools.csproj`（默认跳过前端以加速）。
> 前端热更新：`npm run dev` 后以 `-p:SpaDevServerUrl=http://localhost:5173` 启动宿主。

### 数据库配置

配置落点是 **`Yuandl.DevTools/appsettings.json`**（项目根目录，也是设置页读写的那一份）：设置页是它的唯一视图，数据库连接串、AI 密钥、工具路径、云音乐接口都在这里改。文件不存在时首次运行会从输出目录的种子自动补齐，也可以直接手写。

未配置数据库时应用回退为不可用态提示（不崩溃）。也可用环境变量 `YUANDL_DB_CONNECTION` / `YUANDL_DB_TYPE` 覆盖，避免密钥落盘；`YUANDL_CONFIG_DIR` 可整体接管配置落点（供 e2e 隔离实例使用）。

⚠️ **`appsettings.json` 已被 `.gitignore` 排除，请勿提交真实密钥。**

## 目录结构

```
Yuandl.ToolsApp.Vue/
├── Yuandl.DevTools/      # WPF 宿主（窗口/托盘/桥接/服务层）
│   ├── Bridge/           # 桥接域：shell / file / native / data / settings
│   ├── Services/         # 数据库、配置、键鼠会话、取色等服务
│   └── appsettings.json  # 配置（设置页的唯一视图，git-ignored）
├── Yuandl.Web/           # Vue 3 前端（56 个工具页面）
│   └── src/views/        # *View.vue 页面组件
├── Yuandl.Entity/        # 实体模型（SqlSugar）
├── Yuandl.Extensions/    # 扩展库（热键、合成输入、钩子）
├── Yuandl.Common/        # 公共基础库
├── tools/                # e2e 验证脚本（node --experimental-strip-types）
└── docs/                 # 架构设计文档
```

## 技术栈

| 层 | 技术 |
|----|------|
| 宿主 | .NET 8 (WPF, x64) · WebView2 · SqlSugar ORM · NLog · Serilog |
| 前端 | Vue 3 · TypeScript · Vite · Element Plus |
| 桌面能力 | Win32 低层钩子 · SendInput · PaddleOCR · FFmpeg.NET · NAudio · OpenCvSharp |

## 参与贡献

1. Fork 本仓库并新建分支
2. 提交前运行 `vue-tsc --noEmit` 与 `check-hardcoded-colors.mjs`
3. 新增页面请同步更新 `NavItems.cs`、`router/index.ts` 与对应 e2e 脚本
4. 发起 Pull Request

## 赞助支持

如果这个工具箱对你有帮助，欢迎请作者喝杯咖啡 ☕（开发持续进行中）

| 微信 | 支付宝 |
|------|--------|
| ![微信赞助](docs/sponsor/wechat.jpg) | ![支付宝赞助](docs/sponsor/alipay.jpg) |

## 许可证

[MIT License](./LICENSE) —— 可自由用于个人与商业项目，请保留版权声明。
