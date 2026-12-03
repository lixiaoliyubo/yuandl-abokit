# 变更日志

发版流水线会根据最近提交自动生成本文件，并作为 GitHub / Gitee Release 的说明。历史版本请查看 [GitHub Releases](https://github.com/lixiaoliyubo/yuandl-abokit/releases) 或 [Gitee Releases](https://gitee.com/lixiaoliyubo/yuandl-abokit/releases)。

## 未发布

- 发版链路重构：GitHub Actions 构建后自动创建 GitHub Release；Gitee Go 免费版 2GiB 无法承载 Vite 8 构建，改为停自动触发、由 GitHub 同步脚本自动建 Gitee Release（构建 zip 因跨境链路需在国内网络下本地补传）
- 构建优化：Element Plus 改用单文件 alias，模块数 4518→3670，本地构建通过
- 界面预览：中英 README 新增「界面预览」章节，配首页、快捷搜索（Ctrl+F / Ctrl+K）、主题切换三张实拍截图（assets/screenshots/）
- 授权调整：自有代码改为 MIT + 非商业使用限制；个人开发者可免费无偿使用与二次开发，禁止一切商业场景使用（含企业内部使用）
- 联系方式：改用微信公众号「阿波技术栈」与官网 yuandl.cn，移除邮箱
- 文档清理：docs 仅保留 HTML 原型，历史方案与 SQL 文档移除，名片移至 assets/
- 目录调整：C# 宿主解决方案与全部项目迁入 src/，测试与原生依赖一并迁移
- 注释清理：删除前端与宿主中的日期/变更轨迹注释及方案编号引用，保留功能性说明；清理编号删除后遗留的空壳文字与本机绝对路径
- 源码公开准备：补充第三方组件声明、贡献指南、安全策略与社区模板
- 文档：统一中英 README 的工具数量、Node 版本与说明
