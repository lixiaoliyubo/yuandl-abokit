# 工具箱配置说明

本文说明阿波工具箱桌面版的配置文件位置、全部配置项、环境变量覆盖与常见配置场景。绝大多数配置都可以在应用内「设置」页面完成，手动编辑配置文件适用于高级场景。

> 首次使用：`src/Yuandl.AboKit/appsettings.json` 已随仓库提供默认值，**直接能跑**。需要接自己的数据库或填 AI 密钥时，把 `appsettings.example.json` 复制为 `appsettings.Development.json` 再改——那份不会被提交。示例文件**不含任何真实密钥**。

---

## 一、配置文件在哪里

### 1.1 文件名与可写落点

配置分为**两层**，默认值与本机私有值物理隔离：

| 文件 | 是否入库 | 内容 | 是否可写 |
| :-- | :-- | :-- | :-- |
| `appsettings.json` | ✅ 入库 | 通用默认值：主题、开关、本地 SQLite 兜底 | 发布态可写；开发态只读 |
| `appsettings.Development.json` | ❌ 不入库 | 数据库连接串、AI 密钥、本机工具路径、屏幕参数 | 开发态可写 |

**目录**（两层同级，均按以下优先级确定）：

| 优先级 | 落点 | 说明 |
| :-- | :-- | :-- |
| 1 | 环境变量 `YUANDL_CONFIG_DIR` 指定的目录 | 完全接管，不探测项目根;用于隔离测试 |
| 2 | `Yuandl.AboKit` 项目根目录（开发态） | 从 exe 目录向上找带 `Yuandl.AboKit.csproj` 的目录，使 `bin/Debug/…` 与 `bin/x64/Debug/…` 共用一份 |
| 3 | exe 所在目录（发布态） | 找不到项目根时使用 |

- **开发态（Debug 构建）**：读取时先查 `appsettings.Development.json`，缺的键回落到 `appsettings.json`；对象段按**递归键合并**。设置页保存只写覆盖层——所以密钥不会出现在 `git status` 里。`Clean` / 重新生成不会改写这两个文件。
- **发布态（Release 构建）**：环境名为 `Production`，不启用覆盖层，只读写 exe 同目录的 `appsettings.json`，与旧版行为一致。
- 读取时还会按「可写落点 → exe 目录 → 当前工作目录」依次兜底查找（去重），但**写入永远只写可写落点**。
- `%APPDATA%` 不在候选目录内。
- 覆盖层**不会**被复制到 `bin` 或发布包（`csproj` 显式声明 `CopyToOutputDirectory="Never"`，发版脚本另有断言）。开发时它待在项目根即可被读到。

### 1.2 配置何时生效

- 配置在**进程启动时**读取。手动修改文件后需**重启应用**才生效（设置页保存会写回文件，部分值当次会话即生效，但不要依赖这一点——改完配置后重启最稳妥）。
- 设置页保存时按「按键合并」写回，不会抹掉你手动添加、但界面没有的键。

---

## 二、完整配置示例

以下为结构示例，**不含真实值**。键名区分大小写。

```json
{
  "App": {
    "Theme": "Light",
    "restoreLastRoute": true,
    "minimizeToTrayOnClose": true,
    "enableDiagnostics": true,
    "SettingsCollapsed": {
      "widget": true
    }
  },
  "Database": {
    "Provider": "Sqlite",
    "ConnectionString": "Data Source=abokit.db"
  },
  "Music": {
    "CloudApiBaseUrl": "http://localhost:5050"
  },
  "AiApiKeys": {
    "DeepSeek": "",
    "GiteeAI": "",
    "AliyunAI": "",
    "Siliconflow": ""
  },
  "Ffmpeg": "",
  "Adb": "",
  "Translator": {
    "Api": {
      "Url": "",
      "Token": ""
    }
  },
  "ScreenAdjust": {
    "Brightness": 89,
    "RestoreOnStart": false
  }
}
```

---

## 三、配置项逐段说明

### 3.1 `App` —— 应用行为

| 键 | 类型 | 说明 |
| :-- | :-- | :-- |
| `Theme` | string | 主题，如 `Light` |
| `restoreLastRoute` | bool | 启动时恢复上次所在页面 |
| `minimizeToTrayOnClose` | bool | 关闭窗口时最小化到托盘 |
| `enableDiagnostics` | bool | 启用诊断信息 |
| `SettingsCollapsed` | object | 设置页各卡片的折叠状态（由界面自行维护，无需手动改） |

### 3.2 `Database` —— 数据库

| 键 | 类型 | 说明 |
| :-- | :-- | :-- |
| `Provider` | string | 数据库类型：`Sqlite` / `MySql` / `SqlServer` / `PostgreSQL` |
| `ConnectionString` | string | 连接串。SQLite 示例：`Data Source=abokit.db` |

**默认值**：未配置时使用本地 SQLite，`Data Source=abokit.db`（单文件，拷走即用）。

环境变量可覆盖这两个值（见第四节）。两者都没有时不抛异常，应用照常启动，只有用到数据的页面才提示「未配置数据库」。

> 注意：应用运行时**不会**自动建表 / 改表 / 删表。远程生产库按只读语义使用，不会执行 DDL。

### 3.3 `Music` —— 云音乐

| 键 | 类型 | 说明 |
| :-- | :-- | :-- |
| `CloudApiBaseUrl` | string | 云音乐搜索服务的**根地址**（不含路径），如 `http://localhost:5050`。留空 = 未配置 |

- 可省略 `http://` 前缀（自动补），可带尾部斜杠（自动去）。
- 若误贴整条搜索地址（含 `/api/search?...`），会截掉路径只留根地址。
- 只接受 http / https。
- 设置页「云音乐」卡片可修改并「测试连接」。接口契约见 [在线音乐播放器接口说明](./MUSIC_API.md)。

> ⚠️ 键名是 `Music:CloudApiBaseUrl`。请勿写成 `CloudMusic:BaseUrl`——后者不会被读取。

### 3.4 `AiApiKeys` —— AI 平台密钥

各键为平台枚举名，**大小写敏感**：

| 键 | 平台 |
| :-- | :-- |
| `DeepSeek` | 深度求索 |
| `GiteeAI` | Gitee AI（默认选中） |
| `AliyunAI` | 阿里云百炼 / 通义（DashScope 兼容模式） |
| `Siliconflow` | 硅基流动 |

- 这里的键是**枚举成员原名**（如 `GiteeAI`）；环境变量后缀则用**大写**（如 `YUANDL_AI_KEY_GITEEAI`），两者不可混用。
- 各平台的 API 基地址是代码常量，不在此配置（可用环境变量临时覆盖指向本地桩服务）。
- 密钥由宿主保管，不进入渲染进程。

### 3.5 `Ffmpeg` / `LibreOffice` / `Adb` —— 外部工具路径

| 键 | 说明 |
| :-- | :-- |
| `Ffmpeg` | `ffmpeg.exe` 路径。留空 = 自动探测（exe 同级 → 工作目录 → PATH） |
| `LibreOffice` | `soffice.com` 路径，或安装目录。留空 = 自动探测（exe 同级 `libreoffice\program` → `%ProgramFiles%\LibreOffice` → PATH） |
| `Adb` | `adb.exe` 路径。留空 = 按 `ANDROID_HOME` / 常见安装目录自动探测 |

这三个都是**可选外部依赖，不随包分发、也不放进仓库**，需要时自行安装：

- **ffmpeg**：<https://www.gyan.dev/ffmpeg/builds/>（选 `essentials`）或 <https://github.com/BtbN/FFmpeg-Builds/releases>。把 `ffmpeg.exe`、`ffprobe.exe` 放到 `AboKit.exe` 同级目录最省事
- **LibreOffice**：<https://zh-cn.libreoffice.org/download/libreoffice/>。默认路径安装即可自动识别（Word→PDF 靠它渲染版面）

设置页可点选文件填写，路径含反斜杠时需写成 JSON 转义（`D:\\tools\\ffmpeg.exe`）。

### 3.6 `Translator` —— 翻译服务

| 键 | 说明 |
| :-- | :-- |
| `Translator:Api:Url` | 自定义翻译 API 地址 |
| `Translator:Api:Token` | 自定义翻译 API 令牌 |

翻译还支持 Bing（免密钥）、微软、百度、有道、DeepL 等引擎，具体配置在应用内「翻译」相关设置中完成。

### 3.7 `ScreenAdjust` —— 屏幕调节

亮度、对比度、Gamma、色温、饱和度、RGB 通道值，以及 `RestoreOnStart`（启动时恢复上次的调节值）。由对应工具写入，无需手动编辑。

---

## 四、环境变量覆盖

环境变量优先级**高于**配置文件，用于 CI、排障或临时指向测试服务，**不改动盘上文件**。

| 环境变量 | 覆盖对象 | 说明 |
| :-- | :-- | :-- |
| `YUANDL_CONFIG_DIR` | 配置目录 | 完全接管配置文件落点，不探测项目根 |
| `YUANDL_DB_CONNECTION` | `Database:ConnectionString` | 临时指向测试库 |
| `YUANDL_DB_TYPE` | `Database:Provider` | 配合上者指定类型：`MySql` / `Sqlite` / `SqlServer` / `PostgreSQL` / `Oracle` |
| `YUANDL_AI_KEY_<平台名大写>` | `AiApiKeys:<平台名>` | 如 `YUANDL_AI_KEY_GITEEAI` |
| `YUANDL_AI_BASE_<平台名大写>` | AI 平台基地址 | 如 `YUANDL_AI_BASE_DEEPSEEK`，指向本地桩服务 |

其它工具相关的环境变量（用于探测外部程序 / 调试开关）：`YUANDL_FFMPEG`、`YUANDL_ADB`、`YUANDL_CHROME`、`YUANDL_WEBVIEW`、`YUANDL_LIBREOFFICE`、`YUANDL_NAVCARD_DB`、`YUANDL_FAVORITE_DB`、`YUANDL_PORTPROXY_DB`、`YUANDL_DBSYNC_DB`、`YUANDL_PICKER_PERF`、`YUANDL_FORCE_REGION_CORNERS`。

> 环境变量在当前进程启动时读取。设置后再启动应用才生效。

---

## 五、常见配置场景

### 5.1 首次运行（本地 SQLite）

无需任何配置。第一次启动即以 `Data Source=abokit.db` 使用本地数据库，文件位于数据目录。

### 5.2 指向云数据库

在「设置 → 数据库配置」选择 `MySQL / TiDB` 等 Provider，填写连接串并「测试连接」后保存；或直接编辑 `Database` 段。远程库按只读语义使用。

### 5.3 启用云音乐

1. 自建一个符合 [接口契约](./MUSIC_API.md) 的搜索服务（如 `http://localhost:5050`）；
2. 在「设置 → 云音乐」填入根地址，点「测试连接」确认连通；
3. 保存后到音乐播放器页面搜索并点播。

### 5.4 临时用测试库排障（不改文件）

```bash
set YUANDL_DB_TYPE=Sqlite
set YUANDL_DB_CONNECTION=Data Source=C:\temp\test.db
```

然后启动应用。配置来源会显示为 `YUANDL_DB_CONNECTION`。

### 5.5 隔离测试配置

设置 `YUANDL_CONFIG_DIR` 指向一个临时目录，应用会在那里读写 `appsettings.json`，完全不碰你的真实配置。适合端到端测试。

### 5.6 配置 AI 密钥

在「设置 → AI」填写密钥（写入 `AiApiKeys`，文件路径见 3.4 节）。若只需临时覆盖，用 `YUANDL_AI_KEY_<大写平台名>` 环境变量，避免把密钥写进文件。

---

## 六、安全提示

- 连接串与 API Key 在前述配置文件中是**明文**保存的。开发态的私有值请写在 `appsettings.Development.json`（已被 git 忽略），不要写进入库的 `appsettings.json`。
- 仓库中的 `appsettings.json` 只含默认值，`appsettings.example.json` 是不含密钥的模板；发布包内的 `appsettings.json` 由示例文件替换，不含任何真实密钥。
- 需要临时覆盖密钥时优先用环境变量，减少明文落盘。
- 漏洞报告方式见 [SECURITY.md](../SECURITY.md)。

---

## 七、相关链接

- [在线音乐播放器接口说明](./MUSIC_API.md)
- [README](../README.md)
