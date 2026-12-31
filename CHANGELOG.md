# 变更日志

发版流水线会根据最近提交自动生成本文件，并作为 GitHub / Gitee Release 的说明。历史版本请查看 [GitHub Releases](https://github.com/lixiaoliyubo/yuandl-abokit/releases) 或 [Gitee Releases](https://gitee.com/lixiaoliyubo/yuandl-abokit/releases)。

## 未发布

- 修复升级覆盖用户配置：更新时清掉暂存包内的 `appsettings*.json` 并在 robocopy 中 `/XF` 排除，只更新程序文件，安装目录里的 `appsettings.json`（数据库连接串、密钥、主题）与数据文件原样保留；版本号升至 0.1.40
- 修复升级覆盖用户配置：更新时清掉暂存包内的 `appsettings*.json` 并在 robocopy 中 `/XF` 排除，只更新程序文件，安装目录里的 `appsettings.json`（数据库连接串、密钥、主题）与数据文件原样保留；版本号升至 0.1.40
- 修复在线升级安装到乱码目录：批处理改用纯 ASCII 脚本 + 环境变量（UTF-16）传安装路径，避免中文路径被 cmd 按 GBK 误解码（如「开发者工具箱」变成「寮€鍙戣€呭伐鍏风」）；版本号升至 0.1.39
- 功能精简：移除「AI 助手」分组的 6 个 AI 工具页（代码审查 / 正则生成 / 报错诊断 / SQL 优化 / 代码解释 / 提示词模板库）与「API 密钥保险箱」页面，连同宿主桥接、服务、实体、消息事件与词条一并清理；多引擎翻译移入「字符串与文本」分组
- 发版链路重构：GitHub Actions 构建后自动创建 GitHub Release；Gitee Go 免费版 2GiB 无法承载 Vite 8 构建，改为停自动触发、由 GitHub 同步脚本自动建 Gitee Release（构建 zip 因跨境链路需在国内网络下本地补传）
- 构建优化：Element Plus 改用单文件 alias，模块数 4518→3670，本地构建通过
- 界面预览：中英 README 新增「界面预览」章节，配首页、快捷搜索（Ctrl+F / Ctrl+K）、主题切换三张实拍截图（assets/screenshots/）
- 授权统一：自有代码统一为标准 MIT 许可，删除非商业附加条款；保留版权声明即可自由使用，包括商业用途
- 联系方式：改用微信公众号「阿波技术栈」与官网 yuandl.cn，移除邮箱
- 文档清理：docs 仅保留 HTML 原型，历史方案与 SQL 文档移除，名片移至 assets/
- 目录调整：C# 宿主解决方案与全部项目迁入 src/，测试与原生依赖一并迁移
- 注释清理：删除前端与宿主中的日期/变更轨迹注释及方案编号引用，保留功能性说明；清理编号删除后遗留的空壳文字与本机绝对路径
- 源码公开准备：补充第三方组件声明、贡献指南、安全策略与社区模板
- 文档：统一中英 README 的工具数量、Node 版本与说明
