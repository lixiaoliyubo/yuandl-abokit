/**
 * 技术栈预设 + 场景预设 —— 都只提供**默认值**，不限制用户修改。
 * ---------------------------------------------------------------------------
 * 技术栈回答四个问题：
 * 1. 运行时怎么装（版本号含义 + 各平台的安装方式，见各 emitter）；
 * 2. 默认执行哪些任务、每步命令是什么；
 * 3. 产物落在哪、依赖缓存在哪；
 * 4. 依赖清单文件叫什么（缓存 key 依赖它）、天然对应的发布渠道是哪个。
 *
 * 场景回答「这类项目一般怎么发」：桌面应用要多平台矩阵 + Release，Web 站点要
 * Pages/OSS，服务端要镜像 + SSH，类库要包管理器 —— 全部只是默认值，用户可改。
 *
 * 🔴 命令都按 **POSIX shell** 写（三个平台的默认 runner 都是 Linux）。矩阵里
 *    选了 Windows runner 时，.NET 的 publish 命令仍能在 pwsh 下工作（dotnet
 *    是跨平台的），但 `zip`/`tar` 这类工具命令只在发布阶段（固定 Linux）使用。
 */

import type { ScenarioId, ScenarioMeta, StackId, StackPreset } from './types'

/** 全部技术栈预设（顺序即下拉展示顺序） */
export const STACK_PRESETS: readonly StackPreset[] = [
  {
    id: 'node',
    label: 'Node.js',
    runtime: '20',
    install: 'npm ci',
    lint: 'npm run lint',
    build: 'npm run build',
    test: 'npm test',
    artifact: 'dist',
    cachePath: '~/.npm',
    lockFile: 'package-lock.json',
    cacheKind: 'npm',
    tasks: ['install', 'build', 'test', 'package'],
    publish: [],
  },
  {
    id: 'dotnet',
    label: '.NET',
    runtime: '8.0.x',
    install: 'dotnet restore',
    lint: '',
    build: 'dotnet build -c Release --no-restore',
    test: 'dotnet test -c Release --no-build',
    artifact: '',
    cachePath: '~/.nuget/packages',
    // 🔴 不能写 packages.lock.json：它是启用锁定模式才有的文件，默认项目里不存在，
    //    actions/setup-dotnet 的 cache-dependency-path 匹配为空会直接失败（不是警告）
    lockFile: '**/*.csproj',
    cacheKind: '',
    tasks: ['install', 'build', 'test', 'package'],
    publish: [],
  },
  {
    id: 'maven',
    label: 'Java · Maven',
    runtime: '17',
    install: 'mvn -B dependency:go-offline',
    lint: '',
    build: 'mvn -B clean package -DskipTests',
    test: 'mvn -B test',
    artifact: 'target',
    cachePath: '~/.m2/repository',
    lockFile: 'pom.xml',
    cacheKind: 'maven',
    tasks: ['install', 'build', 'test', 'package'],
    publish: [],
  },
  {
    id: 'gradle',
    label: 'Java · Gradle',
    runtime: '17',
    install: './gradlew dependencies',
    lint: '',
    build: './gradlew build -x test',
    test: './gradlew test',
    artifact: 'build/libs',
    cachePath: '~/.gradle/caches',
    lockFile: '**/build.gradle*',
    cacheKind: 'gradle',
    tasks: ['install', 'build', 'test', 'package'],
    publish: [],
  },
  {
    id: 'python',
    label: 'Python',
    runtime: '3.12',
    install: 'pip install -r requirements.txt',
    lint: 'ruff check .',
    build: 'python -m build',
    test: 'pytest -q',
    artifact: 'dist',
    cachePath: '~/.cache/pip',
    lockFile: 'requirements.txt',
    cacheKind: 'pip',
    tasks: ['install', 'lint', 'test', 'package'],
    publish: ['pypi'],
  },
  {
    id: 'go',
    label: 'Go',
    runtime: '1.22',
    install: 'go mod download',
    lint: 'go vet ./...',
    build: 'go build ./...',
    test: 'go test ./...',
    artifact: 'bin',
    cachePath: '~/go/pkg/mod',
    lockFile: 'go.sum',
    cacheKind: '',
    tasks: ['install', 'lint', 'build', 'test', 'package'],
    publish: [],
  },
  {
    id: 'rust',
    label: 'Rust',
    runtime: 'stable',
    install: 'cargo fetch',
    lint: 'cargo clippy -- -D warnings',
    build: 'cargo build --release',
    test: 'cargo test',
    artifact: 'target/release',
    cachePath: '~/.cargo/registry',
    lockFile: 'Cargo.lock',
    cacheKind: '',
    tasks: ['install', 'lint', 'build', 'test', 'package'],
    publish: [],
  },
  {
    id: 'static',
    label: 'Static / 纯静态',
    runtime: '',
    install: '',
    lint: '',
    build: '',
    test: '',
    artifact: 'dist',
    cachePath: '',
    lockFile: '',
    cacheKind: '',
    tasks: ['package'],
    publish: [],
  },
  {
    id: 'custom',
    label: 'Custom / 自定义',
    runtime: '',
    install: '',
    lint: '',
    build: '',
    test: '',
    artifact: '',
    cachePath: '',
    lockFile: '',
    cacheKind: '',
    tasks: ['install', 'build'],
    publish: [],
  },
]

/** 按 id 取预设（未知 id 回落 custom，保证生成器永不抛错） */
export function stackPreset(id: StackId): StackPreset {
  return STACK_PRESETS.find((item) => item.id === id) ?? STACK_PRESETS[STACK_PRESETS.length - 1]
}

/** 全部场景预设（顺序即表单展示顺序） */
export const SCENARIOS: readonly ScenarioMeta[] = [
  {
    id: 'desktop',
    labelKey: 'scenarioDesktop',
    hintKey: 'scenarioDesktopHint',
    stack: 'dotnet',
    // 桌面应用的核心价值就在这里：一次构建出 6 个平台的安装包
    oses: ['ubuntu', 'windows', 'macos'],
    arches: ['x64', 'arm64'],
    tasks: ['install', 'build', 'test', 'package'],
    artifact: '',
    packageFormat: 'zip',
    publish: ['release'],
    selfContained: true,
  },
  {
    id: 'web',
    labelKey: 'scenarioWeb',
    hintKey: 'scenarioWebHint',
    stack: 'node',
    oses: ['ubuntu'],
    arches: ['x64'],
    tasks: ['install', 'lint', 'build', 'test', 'package'],
    artifact: 'dist',
    packageFormat: 'zip',
    publish: ['pages'],
    selfContained: false,
  },
  {
    id: 'service',
    labelKey: 'scenarioService',
    hintKey: 'scenarioServiceHint',
    stack: 'dotnet',
    // 🔴 默认只 1 个目标：Docker 渠道一次 docker build 只出一个架构的镜像，
    //    矩阵里多勾一个架构只是把构建跑两遍、产物没人用。真要 arm64 镜像就把
    //    arches 加上——docker 块会自动切到 buildx 多平台构建（见 publish.ts）。
    oses: ['ubuntu'],
    arches: ['x64'],
    tasks: ['install', 'build', 'test'],
    artifact: '',
    packageFormat: 'none',
    publish: ['docker'],
    selfContained: false,
  },
  {
    id: 'library',
    labelKey: 'scenarioLibrary',
    hintKey: 'scenarioLibraryHint',
    stack: 'node',
    oses: ['ubuntu'],
    arches: ['x64'],
    tasks: ['install', 'lint', 'build', 'test'],
    artifact: '',
    packageFormat: 'none',
    publish: ['npm'],
    selfContained: false,
  },
  {
    id: 'ci',
    labelKey: 'scenarioCi',
    hintKey: 'scenarioCiHint',
    stack: 'node',
    oses: ['ubuntu'],
    arches: ['x64'],
    tasks: ['install', 'lint', 'build', 'test'],
    artifact: '',
    packageFormat: 'none',
    publish: [],
    selfContained: false,
  },
]

/** 按 id 取场景（未知 id 回落 CI） */
export function scenarioMeta(id: ScenarioId): ScenarioMeta {
  return SCENARIOS.find((item) => item.id === id) ?? SCENARIOS[SCENARIOS.length - 1]
}
