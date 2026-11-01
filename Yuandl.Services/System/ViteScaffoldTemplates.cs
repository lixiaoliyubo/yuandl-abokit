// 【模块】Yuandl.Services/System/ViteScaffoldTemplates.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yuandl.Services.SystemInfo;

/// <summary>
/// Vite 项目骨架模板（#60）—— 只产出「相对路径 → 文件内容」，不碰磁盘。
/// </summary>
/// <remarks>
/// <para>
/// <b>与 create-vite 模板对齐</b>：目录结构、入口文件名、<c>index.html</c> 的挂载点
/// （Vue 用 <c>#app</c>、React 用 <c>#root</c>）都照官方模板来，用户后续拿官方文档
/// 对照时不会对不上。
/// </para>
/// <para>
/// 🔴 <b>模板里不出现中文</b>：宿主的中文文案有独立闸门
/// （<c>tools/host-cjk-baseline.json</c>），生成物里的示例文字一律用英文。
/// </para>
/// <para>
/// 🔴 所有模板串都是**非插值**原始字符串（不用 <c>$</c>）：模板里满是 <c>{{ }}</c>、
/// <c>{ }</c>（Vue 插值、JSX 表达式），一旦插值就得成对转义花括号，
/// 改一处错一处。需要填值的地方一律用 <c>__TOKEN__</c> 占位再 <c>Replace</c>。
/// </para>
/// </remarks>
public static class ViteScaffoldTemplates
{
    // 依赖版本：与本仓库前端同一档，避免生成出来就落后两个大版本
    private const string VueVersion = "^3.5.43";
    private const string ViteVersion = "^8.3.4";
    private const string VuePluginVersion = "^6.0.9";
    private const string TypeScriptVersion = "^5.9.3";
    private const string VueTscVersion = "^3.3.12";
    private const string SassVersion = "^1.105.1";
    private const string LessVersion = "^4.2.2";
    private const string ElementPlusVersion = "^2.14.7";
    private const string PiniaVersion = "^4.0.3";
    private const string RouterVersion = "^5.4.0";
    private const string AxiosVersion = "^1.7.9";
    private const string ReactVersion = "^19.2.0";
    private const string ReactPluginVersion = "^5.0.4";
    private const string TypesReactVersion = "^19.2.0";
    private const string TypesNodeVersion = "^24.9.0";
    private const string EslintVersion = "^9.39.0";
    private const string EslintJsVersion = "^9.39.0";
    private const string TsEslintVersion = "^8.46.0";
    private const string VueEslintVersion = "^10.6.0";
    private const string ReactHooksVersion = "^7.0.0";
    private const string ReactRefreshVersion = "^0.4.24";
    private const string GlobalsVersion = "^16.0.0";
    private const string PrettierVersion = "^3.9.10";
    private const string EslintConfigPrettierVersion = "^10.1.8";
    private const string VitestVersion = "^3.2.4";

    /// <summary>
    /// 生成本次搭建要落盘的全部文件。
    /// </summary>
    /// <param name="request">向导参数。</param>
    /// <returns>「相对路径 → 内容」列表（按写入顺序）。</returns>
    public static IReadOnlyList<KeyValuePair<string, string>> Build(ViteScaffoldRequest request)
    {
        var addons = new HashSet<string>(
            (request.Addons ?? Array.Empty<string>()).Select(item => item.Trim().ToLowerInvariant()),
            StringComparer.OrdinalIgnoreCase);

        bool isVue = !string.Equals(request.Template, "react", StringComparison.OrdinalIgnoreCase);
        bool ts = request.TypeScript;
        string css = string.IsNullOrWhiteSpace(request.CssLanguage) ? "css" : request.CssLanguage.Trim().ToLowerInvariant();
        string name = request.ProjectName.Trim();

        bool element = isVue && addons.Contains("element-plus");
        bool pinia = isVue && addons.Contains("pinia");
        bool router = isVue && addons.Contains("router");
        bool axios = addons.Contains("axios");
        bool eslint = addons.Contains("eslint");
        bool vitest = addons.Contains("vitest");
        bool scss = css == "scss";
        bool less = css == "less";

        string entry = isVue ? (ts ? "src/main.ts" : "src/main.js") : (ts ? "src/main.tsx" : "src/main.jsx");
        string appFile = isVue ? "src/App.vue" : ts ? "src/App.tsx" : "src/App.jsx";
        string styleFile = $"src/styles/main.{css}";
        string configFile = ts ? "vite.config.ts" : "vite.config.js";

        var files = new List<KeyValuePair<string, string>>
        {
            new("package.json", BuildPackageJson(request, isVue, ts, scss, less, element, pinia, router, axios, eslint, vitest)),
            new("index.html", BuildIndexHtml(name, entry, isVue)),
            new(configFile, BuildViteConfig(isVue, scss, less)),
            new(entry, BuildEntry(isVue, ts, element, pinia, router, css)),
            new(appFile, BuildApp(isVue, ts, element, pinia, router, name, request.ScriptSetup)),
            new(styleFile, BuildStyle(css, isVue)),
        };

        if (ts)
        {
            files.Add(new("tsconfig.json", BuildTsConfig(isVue)));
            if (isVue)
            {
                files.Add(new("src/env.d.ts", EnvTypes));
            }
        }

        if (router)
        {
            files.Add(new("src/router/index.ts", RouterModule));
            files.Add(new("src/views/HomeView.vue", BuildHomeView(element)));
            files.Add(new("src/views/AboutView.vue", AboutView));
        }

        if (pinia)
        {
            files.Add(new("src/stores/counter.ts", CounterStore));
        }

        if (axios)
        {
            files.Add(new(ts ? "src/api/http.ts" : "src/api/http.js", AxiosClient));
        }

        if (eslint)
        {
            files.Add(new("eslint.config.js", BuildEslintConfig(isVue, ts)));
            files.Add(new(".prettierrc.json", PrettierConfig));
            files.Add(new(".prettierignore", "dist\nnode_modules\n"));
        }

        if (vitest)
        {
            files.Add(new(ts ? "vitest.config.ts" : "vitest.config.js", BuildVitestConfig(ts)));
            files.Add(new(ts ? "src/utils/format.ts" : "src/utils/format.js", BuildFormatModule(ts)));
            files.Add(new(ts ? "src/utils/format.spec.ts" : "src/utils/format.spec.js", FormatSpec));
        }

        files.Add(new("README.md", BuildReadme(name, request, css)));

        if (request.GenerateEnvFiles)
        {
            files.Add(new(".env", $"VITE_APP_TITLE={name}\n"));
            files.Add(new(".env.development", "VITE_API_BASE_URL=http://localhost:3000/api\n"));
            files.Add(new(".env.production", "VITE_API_BASE_URL=/api\n"));
        }

        if (request.GenerateGitignore)
        {
            files.Add(new(".gitignore", GitIgnore));
        }

        if (request.GenerateEditorconfig)
        {
            files.Add(new(".editorconfig", EditorConfig));
        }

        if (string.Equals(request.PackageManager?.Trim(), "pnpm", StringComparison.OrdinalIgnoreCase))
        {
            files.Add(new("pnpm-workspace.yaml", PnpmWorkspaceSettings));
        }

        return files;
    }

    /// <summary>
    /// 生成 <c>package.json</c>。
    /// </summary>
    /// <param name="request">向导参数。</param>
    /// <param name="isVue">是否 Vue 模板。</param>
    /// <param name="ts">是否 TypeScript。</param>
    /// <param name="scss">是否 SCSS。</param>
    /// <param name="less">是否 Less。</param>
    /// <param name="element">是否引入 Element Plus。</param>
    /// <param name="pinia">是否引入 Pinia。</param>
    /// <param name="router">是否引入 Router。</param>
    /// <param name="axios">是否引入 Axios。</param>
    /// <param name="eslint">是否引入 ESLint + Prettier。</param>
    /// <param name="vitest">是否引入 Vitest。</param>
    /// <returns>格式化后的 JSON 文本。</returns>
    private static string BuildPackageJson(
        ViteScaffoldRequest request,
        bool isVue,
        bool ts,
        bool scss,
        bool less,
        bool element,
        bool pinia,
        bool router,
        bool axios,
        bool eslint,
        bool vitest)
    {
        var dependencies = new JsonObject();
        var devDependencies = new JsonObject();

        if (isVue)
        {
            dependencies["vue"] = VueVersion;
            devDependencies["vite"] = ViteVersion;
            devDependencies["@vitejs/plugin-vue"] = VuePluginVersion;
            if (ts)
            {
                devDependencies["typescript"] = TypeScriptVersion;
                devDependencies["vue-tsc"] = VueTscVersion;
                devDependencies["@types/node"] = TypesNodeVersion;
            }
        }
        else
        {
            dependencies["react"] = ReactVersion;
            dependencies["react-dom"] = ReactVersion;
            devDependencies["vite"] = ViteVersion;
            devDependencies["@vitejs/plugin-react"] = ReactPluginVersion;
            if (ts)
            {
                devDependencies["typescript"] = TypeScriptVersion;
                devDependencies["@types/react"] = TypesReactVersion;
                devDependencies["@types/react-dom"] = TypesReactVersion;
                devDependencies["@types/node"] = TypesNodeVersion;
            }
        }

        if (scss)
        {
            devDependencies["sass"] = SassVersion;
        }

        if (less)
        {
            devDependencies["less"] = LessVersion;
        }

        if (element)
        {
            dependencies["element-plus"] = ElementPlusVersion;
        }

        if (pinia)
        {
            dependencies["pinia"] = PiniaVersion;
        }

        if (router)
        {
            dependencies["vue-router"] = RouterVersion;
        }

        if (axios)
        {
            dependencies["axios"] = AxiosVersion;
        }

        var scripts = new JsonObject
        {
            ["dev"] = "vite",
            ["build"] = ts
                ? isVue ? "vue-tsc --noEmit && vite build" : "tsc --noEmit && vite build"
                : "vite build",
            ["preview"] = "vite preview",
        };

        if (eslint)
        {
            scripts["lint"] = "eslint .";
            scripts["format"] = "prettier --write .";
            devDependencies["eslint"] = EslintVersion;
            devDependencies["@eslint/js"] = EslintJsVersion;
            devDependencies["eslint-config-prettier"] = EslintConfigPrettierVersion;
            devDependencies["prettier"] = PrettierVersion;
            if (isVue)
            {
                devDependencies["eslint-plugin-vue"] = VueEslintVersion;
            }
            else
            {
                devDependencies["eslint-plugin-react-hooks"] = ReactHooksVersion;
                devDependencies["eslint-plugin-react-refresh"] = ReactRefreshVersion;
                devDependencies["globals"] = GlobalsVersion;
            }

            if (ts)
            {
                devDependencies["typescript-eslint"] = TsEslintVersion;
            }
        }

        if (vitest)
        {
            scripts["test"] = "vitest run";
            devDependencies["vitest"] = VitestVersion;
        }

        var root = new JsonObject
        {
            ["name"] = request.ProjectName.Trim(),
            ["private"] = true,
            ["version"] = "0.0.0",
            ["type"] = "module",
            ["scripts"] = scripts,
            ["dependencies"] = dependencies,
            ["devDependencies"] = devDependencies,
        };

        return root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }) + "\n";
    }

    /// <summary>
    /// 生成 <c>index.html</c>。
    /// </summary>
    /// <param name="name">项目名（页面标题）。</param>
    /// <param name="entry">入口脚本相对路径。</param>
    /// <param name="isVue">是否 Vue（决定挂载点 id）。</param>
    /// <returns>HTML 文本。</returns>
    private static string BuildIndexHtml(string name, string entry, bool isVue)
    {
        string mountId = isVue ? "app" : "root";
        return """
        <!doctype html>
        <html lang="en">
          <head>
            <meta charset="UTF-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1.0" />
            <title>__NAME__</title>
          </head>
          <body>
            <div id="__MOUNT__"></div>
            <script type="module" src="/__ENTRY__"></script>
          </body>
        </html>
        """
            .Replace("__NAME__", name)
            .Replace("__MOUNT__", mountId)
            .Replace("__ENTRY__", entry) + "\n";
    }

    /// <summary>
    /// 生成 <c>vite.config</c>。
    /// </summary>
    /// <param name="isVue">是否 Vue。</param>
    /// <param name="scss">是否 SCSS。</param>
    /// <param name="less">是否 Less。</param>
    /// <returns>配置文本。</returns>
    private static string BuildViteConfig(bool isVue, bool scss, bool less)
    {
        var lines = new List<string>
        {
            "import { fileURLToPath, URL } from 'node:url'",
            "import { defineConfig } from 'vite'",
            isVue ? "import vue from '@vitejs/plugin-vue'" : "import react from '@vitejs/plugin-react'",
            string.Empty,
            "export default defineConfig({",
            isVue ? "  plugins: [vue()]," : "  plugins: [react()],",
            "  resolve: {",
            "    alias: {",
            "      '@': fileURLToPath(new URL('./src', import.meta.url)),",
            "    },",
            "  },",
            "  server: {",
            "    host: '127.0.0.1',",
            "    port: 5173,",
            "  },",
        };

        if (less)
        {
            // Less 4 默认关闭 javascriptEnabled，按官方推荐显式打开；SCSS 侧 Vite 已默认用 modern API，无需再传
            lines.Add("  css: {");
            lines.Add("    preprocessorOptions: {");
            lines.Add("      less: { javascriptEnabled: true },");
            lines.Add("    },");
            lines.Add("  },");
        }

        lines.Add("})");
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>
    /// 生成入口文件。
    /// </summary>
    /// <param name="isVue">是否 Vue。</param>
    /// <param name="ts">是否 TypeScript。</param>
    /// <param name="element">是否 Element Plus。</param>
    /// <param name="pinia">是否 Pinia。</param>
    /// <param name="router">是否 Router。</param>
    /// <param name="css">样式语言（决定入口里 import 的扩展名）。</param>
    /// <returns>入口文件内容。</returns>
    private static string BuildEntry(bool isVue, bool ts, bool element, bool pinia, bool router, string css)
    {
        if (!isVue)
        {
            string nonNull = ts ? "!" : string.Empty;
            return """
            import { StrictMode } from 'react'
            import { createRoot } from 'react-dom/client'
            import App from './App'
            import './styles/main.__CSS__'

            createRoot(document.getElementById('root')__BANG__).render(
              <StrictMode>
                <App />
              </StrictMode>,
            )
            """
                .Replace("__CSS__", css)
                .Replace("__BANG__", nonNull) + "\n";
        }

        var lines = new List<string> { "import { createApp } from 'vue'" };
        if (element)
        {
            lines.Add("import ElementPlus from 'element-plus'");
            lines.Add("import 'element-plus/dist/index.css'");
        }

        if (pinia)
        {
            lines.Add("import { createPinia } from 'pinia'");
        }

        lines.Add("import App from './App.vue'");
        if (router)
        {
            lines.Add("import router from './router'");
        }

        lines.Add($"import './styles/main.{css}'");
        lines.Add(string.Empty);
        lines.Add("const app = createApp(App)");
        if (pinia)
        {
            lines.Add("app.use(createPinia())");
        }

        if (router)
        {
            lines.Add("app.use(router)");
        }

        if (element)
        {
            lines.Add("app.use(ElementPlus)");
        }

        lines.Add("app.mount('#app')");
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>
    /// 生成根组件。
    /// </summary>
    /// <param name="isVue">是否 Vue。</param>
    /// <param name="ts">是否 TypeScript。</param>
    /// <param name="element">是否 Element Plus。</param>
    /// <param name="pinia">是否 Pinia。</param>
    /// <param name="router">是否 Router。</param>
    /// <param name="name">项目名（示例标题）。</param>
    /// <param name="scriptSetup">Vue 是否使用 <c>&lt;script setup&gt;</c>。</param>
    /// <returns>根组件内容。</returns>
    private static string BuildApp(
        bool isVue,
        bool ts,
        bool element,
        bool pinia,
        bool router,
        string name,
        bool scriptSetup)
    {
        if (!isVue)
        {
            return """
            import { useState } from 'react'

            export default function App() {
              const [count, setCount] = useState(0)

              return (
                <main className="app">
                  <h1>__NAME__</h1>
                  <p>
                    Edit <code>src/App.__EXT__</code> and save to reload.
                  </p>
                  <button className="btn" onClick={() => setCount((value) => value + 1)}>
                    count is {count}
                  </button>
                </main>
              )
            }
            """
                .Replace("__NAME__", name)
                .Replace("__EXT__", ts ? "tsx" : "jsx") + "\n";
        }

        var output = new StringBuilder();

        if (router)
        {
            // 路由版只放导航与出口，页面内容交给 views
            output.AppendLine("""
            <template>
              <nav class="nav">
                <RouterLink to="/">Home</RouterLink>
                <RouterLink to="/about">About</RouterLink>
              </nav>
              <main class="app">
                <RouterView />
              </main>
            </template>
            """);
        }
        else
        {
            output.AppendLine(BuildVueScript(ts, pinia, scriptSetup));

            string button = element
                ? "<el-button type=\"primary\" @click=\"count += 1\">count is {{ count }}</el-button>"
                : "<button class=\"btn\" @click=\"count += 1\">count is {{ count }}</button>";

            var template = new StringBuilder();
            template.AppendLine("<template>");
            template.AppendLine("  <main class=\"app\">");
            template.AppendLine($"    <h1>{name}</h1>");
            template.AppendLine("    <p>");
            template.AppendLine("      Edit <code>src/App.vue</code> and save to reload.");
            template.AppendLine("    </p>");
            template.AppendLine($"    {button}");
            if (pinia)
            {
                template.AppendLine("    <p>Store counter: {{ counter.count }} (double {{ counter.double }})</p>");
                template.AppendLine("    <button class=\"btn\" @click=\"counter.increment()\">store +1</button>");
            }
            template.AppendLine("  </main>");
            template.AppendLine("</template>");
            output.AppendLine(template.ToString().TrimEnd());
        }

        output.AppendLine();
        output.Append(ComponentStyle);
        return output.ToString() + "\n";
    }

    /// <summary>
    /// 生成 Vue 根组件的 <c>&lt;script&gt;</c> 段。
    /// </summary>
    /// <param name="ts">是否 TypeScript。</param>
    /// <param name="pinia">是否使用 store 做示例。</param>
    /// <param name="scriptSetup">是否使用语法糖。</param>
    /// <returns>script 段文本。</returns>
    private static string BuildVueScript(bool ts, bool pinia, bool scriptSetup)
    {
        var lines = new List<string>();
        if (scriptSetup)
        {
            lines.Add(ts ? "<script setup lang=\"ts\">" : "<script setup>");
            lines.Add(pinia ? "import { useCounterStore } from './stores/counter'" : "import { ref } from 'vue'");
            lines.Add(string.Empty);
            lines.Add(pinia ? "const counter = useCounterStore()" : "const count = ref(0)");
            lines.Add("</script>");
            return string.Join("\n", lines);
        }

        lines.Add(ts ? "<script lang=\"ts\">" : "<script>");
        lines.Add("import { defineComponent, ref } from 'vue'");
        lines.Add(string.Empty);
        lines.Add("export default defineComponent({");
        lines.Add("  name: 'App',");
        lines.Add("  setup() {");
        lines.Add(pinia
            ? "    // 需要 store 时在 setup 里调用 useCounterStore()"
            : "    const count = ref(0)");
        lines.Add(pinia ? "    return {}" : "    return { count }");
        lines.Add("  },");
        lines.Add("})");
        lines.Add("</script>");
        return string.Join("\n", lines);
    }

    /// <summary>
    /// 生成全局样式。
    /// </summary>
    /// <param name="css">样式语言。</param>
    /// <param name="isVue">是否 Vue（仅用于注释区分产物来源）。</param>
    /// <returns>样式文件内容。</returns>
    private static string BuildStyle(string css, bool isVue)
    {
        string head = css switch
        {
            "scss" => "$radius: 6px;\n\n",
            "less" => "@radius: 6px;\n\n",
            _ => string.Empty,
        };

        string radius = css switch
        {
            "scss" => "$radius",
            "less" => "@radius",
            _ => "6px",
        };

        string body = """
        :root {
          font-family: 'Segoe UI', system-ui, -apple-system, sans-serif;
          line-height: 1.6;
          color: #1f2329;
          background-color: #f7f8fa;
        }

        body {
          margin: 0;
        }

        .app code {
          padding: 2px 6px;
          border-radius: __RADIUS__;
          background-color: #eef0f4;
          font-size: 13px;
        }

        .btn {
          padding: 8px 16px;
          border: 1px solid #d0d5dd;
          border-radius: __RADIUS__;
          background-color: #ffffff;
          color: inherit;
          font-size: 14px;
          cursor: pointer;
        }

        .btn:hover {
          border-color: #98a2b3;
        }
        """
            .Replace("__RADIUS__", radius);

        string origin = isVue ? "Vue" : "React";
        return head + $"/* {origin} starter styles: replace them with your own design tokens. */\n" + body + "\n";
    }

    /// <summary>
    /// 生成 <c>tsconfig.json</c>。
    /// </summary>
    /// <param name="isVue">是否 Vue（决定 jsx 模式）。</param>
    /// <returns>JSON 文本。</returns>
    private static string BuildTsConfig(bool isVue) =>
        """
        {
          "compilerOptions": {
            "target": "ES2022",
            "module": "ESNext",
            "moduleResolution": "bundler",
            "lib": ["ES2022", "DOM", "DOM.Iterable"],
            "jsx": "__JSX__",
            "strict": true,
            "noEmit": true,
            "isolatedModules": true,
            "esModuleInterop": true,
            "resolveJsonModule": true,
            "skipLibCheck": true,
            "useDefineForClassFields": true,
            "baseUrl": ".",
            "paths": {
              "@/*": ["src/*"]
            },
            "types": ["vite/client", "node"]
          },
          "include": ["src/**/*.ts", "src/**/*.tsx", "src/**/*.d.ts", "src/**/*.vue", "vite.config.ts"]
        }
        """.Replace("__JSX__", isVue ? "preserve" : "react-jsx") + "\n";

    /// <summary>
    /// 生成 ESLint 扁平配置。
    /// </summary>
    /// <param name="isVue">是否 Vue。</param>
    /// <param name="ts">是否 TypeScript。</param>
    /// <returns>配置文件文本。</returns>
    private static string BuildEslintConfig(bool isVue, bool ts)
    {
        var lines = new List<string> { "import js from '@eslint/js'" };
        if (isVue)
        {
            lines.Add("import pluginVue from 'eslint-plugin-vue'");
        }
        else
        {
            lines.Add("import globals from 'globals'");
            lines.Add("import reactHooks from 'eslint-plugin-react-hooks'");
            lines.Add("import reactRefresh from 'eslint-plugin-react-refresh'");
        }

        if (ts)
        {
            lines.Add("import tseslint from 'typescript-eslint'");
        }

        lines.Add("import eslintConfigPrettier from 'eslint-config-prettier'");
        lines.Add(string.Empty);
        lines.Add("export default [");
        lines.Add("  { ignores: ['dist', 'node_modules'] },");
        lines.Add("  js.configs.recommended,");

        if (ts)
        {
            lines.Add("  ...tseslint.configs.recommended,");
        }

        if (isVue)
        {
            lines.Add("  ...pluginVue.configs['flat/essential'],");
        }
        else
        {
            lines.Add("  {");
            lines.Add("    files: ['**/*.{js,jsx,ts,tsx}'],");
            lines.Add("    languageOptions: {");
            lines.Add("      globals: globals.browser,");
            lines.Add("    },");
            lines.Add("    plugins: {");
            lines.Add("      'react-hooks': reactHooks,");
            lines.Add("      'react-refresh': reactRefresh,");
            lines.Add("    },");
            lines.Add("    rules: {");
            lines.Add("      ...reactHooks.configs.recommended.rules,");
            lines.Add("      'react-refresh/only-export-components': ['warn', { allowConstantExport: true }],");
            lines.Add("    },");
            lines.Add("  },");
        }

        lines.Add("  eslintConfigPrettier,");
        lines.Add("]");
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>
    /// 生成 Vitest 配置。
    /// </summary>
    /// <param name="ts">是否 TypeScript（决定 include 的扩展名）。</param>
    /// <returns>配置文件文本。</returns>
    private static string BuildVitestConfig(bool ts) =>
        """
        import { defineConfig } from 'vitest/config'

        export default defineConfig({
          test: {
            environment: 'node',
            include: ['src/**/*.spec.__EXT__'],
          },
        })
        """.Replace("__EXT__", ts ? "ts" : "js") + "\n";

    /// <summary>
    /// 生成首页。
    /// </summary>
    /// <param name="element">是否 Element Plus（决定用 el-card 还是原生标签）。</param>
    /// <returns>SFC 文本。</returns>
    private static string BuildHomeView(bool element)
    {
        string inner = element
            ? "  <el-card>\n    <h2>Home</h2>\n    <p>Start editing <code>src/views/HomeView.vue</code>.</p>\n  </el-card>"
            : "  <h2>Home</h2>\n  <p>Start editing <code>src/views/HomeView.vue</code>.</p>";

        return $"<template>\n{inner}\n</template>\n";
    }

    /// <summary>
    /// 生成 README。
    /// </summary>
    /// <param name="name">项目名。</param>
    /// <param name="request">向导参数（用于脚本命令）。</param>
    /// <param name="css">样式语言。</param>
    /// <returns>Markdown 文本。</returns>
    private static string BuildReadme(string name, ViteScaffoldRequest request, string css)
    {
        string manager = string.IsNullOrWhiteSpace(request.PackageManager)
            ? "npm"
            : request.PackageManager.Trim().ToLowerInvariant();
        string run = manager == "npm" ? "npm run" : manager;
        string install = manager == "pnpm" ? "pnpm install" : manager == "yarn" ? "yarn" : "npm install";

        var lines = new List<string>
        {
            $"# {name}",
            string.Empty,
            $"Scaffolded by Yuandl DevTools: {request.Template} + {(request.TypeScript ? "TypeScript" : "JavaScript")} + {css.ToUpperInvariant()}.",
            string.Empty,
            "## Getting started",
            string.Empty,
            "```bash",
            install,
            $"{run} dev",
            "```",
            string.Empty,
            "## Scripts",
            string.Empty,
            $"- `{run} dev` start the dev server on http://127.0.0.1:5173",
            $"- `{run} build` type-check (if TypeScript) and build for production",
            $"- `{run} preview` preview the production build",
        };

        if (request.Addons?.Any(item => string.Equals(item, "eslint", StringComparison.OrdinalIgnoreCase)) == true)
        {
            lines.Add($"- `{run} lint` lint with ESLint");
            lines.Add($"- `{run} format` format with Prettier");
        }

        if (request.Addons?.Any(item => string.Equals(item, "vitest", StringComparison.OrdinalIgnoreCase)) == true)
        {
            lines.Add($"- `{run} test` run unit tests with Vitest");
        }

        return string.Join("\n", lines) + "\n";
    }

    /// <summary>
    /// Vue SFC 类型与 <c>ImportMetaEnv</c> 声明。
    /// </summary>
    private const string EnvTypes =
        """
        /// <reference types="vite/client" />

        interface ImportMetaEnv {
          readonly VITE_APP_TITLE: string;
          readonly VITE_API_BASE_URL: string;
        }

        interface ImportMeta {
          readonly env: ImportMetaEnv;
        }
        """;

    /// <summary>
    /// 路由表。
    /// </summary>
    private const string RouterModule =
        """
        import { createRouter, createWebHistory } from 'vue-router'
        import HomeView from '../views/HomeView.vue'

        const router = createRouter({
          history: createWebHistory(import.meta.env.BASE_URL),
          routes: [
            { path: '/', name: 'home', component: HomeView },
            {
              path: '/about',
              name: 'about',
              // Lazy-load non-home routes so the first paint stays small.
              component: () => import('../views/AboutView.vue'),
            },
          ],
        })

        export default router
        """;

    /// <summary>
    /// 关于页。
    /// </summary>
    private const string AboutView =
        """
        <template>
          <h2>About</h2>
          <p>This page is loaded lazily by the router.</p>
        </template>
        """;

    /// <summary>
    /// Pinia store 示例。
    /// </summary>
    private const string CounterStore =
        """
        import { computed, ref } from 'vue'
        import { defineStore } from 'pinia'

        export const useCounterStore = defineStore('counter', () => {
          const count = ref(0)
          const double = computed(() => count.value * 2)

          function increment() {
            count.value += 1
          }

          return { count, double, increment }
        })
        """;

    /// <summary>
    /// Axios 实例。
    /// </summary>
    private const string AxiosClient =
        """
        import axios from 'axios'

        export const http = axios.create({
          baseURL: import.meta.env.VITE_API_BASE_URL ?? '/api',
          timeout: 15000,
        })
        """;

    /// <summary>
    /// 生成 Vitest 演示用的纯函数（TS 版带参数类型，否则 <c>strict</c> 下构建直接失败）。
    /// </summary>
    /// <param name="ts">是否 TypeScript。</param>
    /// <returns>模块文本。</returns>
    private static string BuildFormatModule(bool ts) =>
        """
        /**
         * Format a number with at most the given decimals and no trailing zeros.
         * @param value Raw number
         * @param digits Maximum decimals
         * @returns Formatted string
         */
        export function formatNumber(value__VALUE_TYPE__, digits__DIGITS_TYPE__ = 2) {
          const fixed = value.toFixed(digits)
          return fixed.includes('.') ? fixed.replace(/0+$/, '').replace(/\.$/, '') : fixed
        }
        """
            .Replace("__VALUE_TYPE__", ts ? ": number" : string.Empty)
            .Replace("__DIGITS_TYPE__", ts ? ": number" : string.Empty);

    /// <summary>
    /// Vitest 演示测试。
    /// </summary>
    private const string FormatSpec =
        """
        import { describe, expect, it } from 'vitest'
        import { formatNumber } from './format'

        describe('formatNumber', () => {
          it('keeps at most two decimals', () => {
            expect(formatNumber(1.234)).toBe('1.23')
          })

          it('drops trailing zeros', () => {
            expect(formatNumber(1.5)).toBe('1.5')
            expect(formatNumber(2)).toBe('2')
          })
        })
        """;

    /// <summary>
    /// 根组件共享样式段。
    /// </summary>
    private const string ComponentStyle =
        """
        <style scoped>
        .nav {
          display: flex;
          gap: 16px;
          padding: 16px 24px;
          border-bottom: 1px solid #e5e7eb;
        }

        .app {
          max-width: 720px;
          margin: 0 auto;
          padding: 48px 24px;
        }
        </style>
        """;

    /// <summary>
    /// Prettier 配置（与项目内保持一致）。
    /// </summary>
    private const string PrettierConfig =
        """
        {
          "semi": false,
          "singleQuote": true,
          "printWidth": 100,
          "trailingComma": "all"
        }
        """;

    /// <summary>
    /// Git 忽略清单。
    /// </summary>
    private const string GitIgnore =
        """
        node_modules
        dist
        dist-ssr
        *.local
        .env.local
        .env.*.local
        .DS_Store
        """;

    /// <summary>
    /// pnpm 的构建脚本白名单（只在选了 pnpm 时落盘）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 从 pnpm 11 起 <c>strictDepBuilds</c> 默认开启：依赖里带 install/postinstall 脚本却没被
    /// 显式放行时，<c>pnpm install</c> 直接以 <c>ERR_PNPM_IGNORED_BUILDS</c> 退出 ——
    /// 此时依赖其实已经装好，向导却只能按失败回滚。
    /// </para>
    /// <para>
    /// <c>esbuild</c>（校验平台二进制）与 <c>@parcel/watcher</c>（sass 的 watch 实现）是
    /// Vue + Vite 依赖链上固定带脚本的两个包，必须放行。
    /// </para>
    /// <para>
    /// 🔴 配置只从项目根的 <c>pnpm-workspace.yaml</c> 读：v11 起 <c>package.json</c> 里的
    /// <c>pnpm.onlyBuiltDependencies</c> 已废弃且**不再生效**，写在那里等于没写。
    /// </para>
    /// <para>
    /// 另加 <c>strictDepBuilds: false</c>：以后升级依赖若引入新的带脚本包只告警，不会把安装卡死
    /// （pnpm 会把未决包自动写进 <c>allowBuilds</c> 占位，留给人决定）。
    /// </para>
    /// </remarks>
    private const string PnpmWorkspaceSettings =
        """
        # Generated by Yuandl DevTools.
        # pnpm 11+ refuses dependency build scripts by default; packages that are not
        # allowed here make "pnpm install" fail with ERR_PNPM_IGNORED_BUILDS.
        allowBuilds:
          esbuild: true
          '@parcel/watcher': true
        strictDepBuilds: false

        """;

    /// <summary>
    /// 编辑器统一配置。
    /// </summary>
    private const string EditorConfig =
        """
        root = true

        [*]
        charset = utf-8
        indent_style = space
        indent_size = 2
        end_of_line = lf
        insert_final_newline = true
        trim_trailing_whitespace = true

        [*.md]
        trim_trailing_whitespace = false
        """;
}
