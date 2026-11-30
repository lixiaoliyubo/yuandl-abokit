# 参与贡献

感谢参与 Yuandl.DevTools 的开发。本项目自有代码采用 **MIT + 非商业使用限制**（见 [LICENSE](./LICENSE)）：个人开发者可免费、无偿地使用与二次开发，但禁止一切商业场景使用。你提交的内容须同样遵守该授权，且不得包含任何真实凭据或私有配置。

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

## 提交前门禁

```bash
cd Yuandl.Web
npm run gate:all      # 分类法、菜单、i18n、颜色、编辑器高度链等门禁
npm run type-check    # vue-tsc
npm run build         # 已包含门禁与类型检查，最后一步构建前端
```

从仓库根目录检查 C# 公开方法的文档注释：

```bash
node Yuandl.Web/tools/check-fn-comments.cjs
```

宿主侧单元测试：`dotnet test src/Yuandl.DevTools.sln`。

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
