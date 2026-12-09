# 参与贡献

感谢参与 Yuandl.AboKit 的开发。本项目自有代码采用 **标准 MIT 许可**（见 [LICENSE](./LICENSE)），保留版权声明即可自由使用，包括商业用途。你提交的内容视为同意以同一许可发布，且不得包含任何真实凭据或私有配置。

## 环境要求

- Windows 10 1809+ / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Node.js 20.19+ 或 22.12+（与 `Yuandl.Web/package.json` 的 `engines` 一致）

## 开发流程

1. Fork 仓库，从 `master` 新建分支（建议 `feat/xxx`、`fix/xxx`、`docs/xxx`）。
2. 双击根目录 `一键启动.bat`：先启 Vite dev server（http://localhost:8868），确认端口监听后启 WPF 宿主（Debug）。
3. 修改代码，按下方门禁自检。
4. 提交信息建议使用 Conventional Commits：`feat: 新增 xxx`、`fix: 修复 xxx`、`docs: 更新 xxx`。
5. 发起 Pull Request，说明改动范围、验证方式和截图（UI 变更必须附截图）。

## 贡献者成长路径

权限按实际贡献逐步开放，参与前不需要认识维护者：

| 阶段 | 达标条件 | 获得权限 |
| :-- | :-- | :-- |
| 路人 | 无门槛 | 提 Issue、Fork 后提 PR |
| 贡献者 | 首个 PR 被合并 | Triage：整理 Issue、打标签、关闭重复 |
| 协作者 | 累计 3 个有效 PR 且代码质量稳定 | Write：可直接推分支，但仍经 PR 合并 |
| 维护者 | 连续参与 1 个月以上，熟悉门禁与发版流程 | Maintain：合并 PR、参与版本发布 |
| 退出 | 连续 3 个月无参与，或违反行为准则 | 权限降级或收回 |

适合第一次参与的任务会打上 `good first issue` 标签，按难度从低到高排列。

## 申请加入维护团队

- **GitHub**：开一条「[申请加入维护团队](https://github.com/lixiaoliyubo/yuandl-abokit/issues/new?template=join_request.yml)」Issue，填写技术栈、可投入时间与参与计划。
- **Gitee**：在 [Gitee 仓库 Issue](https://gitee.com/lixiaoliyubo/yuandl-abokit/issues) 新建，标题写「[申请] 加入维护团队 - 你的用户名」，按同样字段填写并 @lixiaoliyubo。适合新手的任务标签为 `good-first-issue`（Gitee 标签名不支持空格）。
- 收到申请后 3 个工作日内回复；通过后先授予表中对应权限，后续按实际贡献升级。

## 提交前门禁

```bash
cd Yuandl.Web
npm run gate:all      # 分类法、菜单、i18n、颜色、编辑器高度链等门禁
npm run type-check    # vue-tsc
npm run build         # 已包含门禁与类型检查，最后一步构建前端
```

从仓库根目录检查 C# 公开方法的文档注释：

```bash
npm --prefix Yuandl.Web run gate:all
```

宿主侧单元测试：`dotnet test src/Yuandl.AboKit.sln`。

## 新增工具页四件套

每个新页面必须同时登记：

1. `Yuandl.Web/src/views/<分组>/XxxView.vue` —— 页面组件
2. `Yuandl.Web/src/locales/pages/<分组>/xxx.ts` —— 导出 `{ zh, en }` 词条
3. `Yuandl.Web/src/router/index.ts` —— 路由
4. `Yuandl.Web/src/navigation/menu.ts` —— 菜单项，按真实依赖判断是否标 `hostOnly`

门禁会交叉校验路由、菜单和词条，漏一项会被拦下。只改前端逻辑即可：`npm run gate:menu` 可单独跑菜单相关检查。

## 编码约定

- 界面文案全部放 `src/locales/pages/`，源码里不写死中文或英文。
- 颜色只用 `_themes.scss` 的主题 token，禁止硬编码色值；`npm run lint:colors` 会拦。
- 页面不写标题，标题由侧栏与页签统一呈现。
- 纯算法、转换、格式化放前端；剪贴板、窗口、钩子、SendInput、文件系统、注册表、服务、屏幕捕获放宿主。
- API Key 等敏感值由宿主保管，不进入渲染进程；真实 `appsettings.json` 不入库。
- C# 公开方法写 `/** 说明。 */` 文档注释。
- 新增或升级依赖时同步更新 [THIRD_PARTY_NOTICES.md](./THIRD_PARTY_NOTICES.md)。

## 提交前检查清单

- [ ] 门禁与类型检查通过
- [ ] 未提交 `appsettings.json`、证书、令牌或本机绝对路径
- [ ] 新增页面已完成四件套登记
- [ ] UI 变更附截图，行为变更附验证步骤
- [ ] 依赖变更已更新第三方声明
- [ ] 不改动发版流水线中的配置脱敏断言
