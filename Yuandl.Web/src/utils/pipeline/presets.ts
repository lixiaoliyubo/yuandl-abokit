/**
 * 技术栈预设 —— 只提供**默认值**，不限制用户修改。
 * ---------------------------------------------------------------------------
 * 每个预设回答四个问题：
 * 1. 运行时怎么装（版本号含义 + 各平台的安装方式，见各 emitter）；
 * 2. 默认执行哪些任务、每步命令是什么；
 * 3. 产物落在哪、依赖缓存在哪；
 * 4. 依赖清单文件叫什么（缓存 key 依赖它）。
 *
 * 🔴 命令都按 **POSIX shell** 写（三个平台的默认 runner 都是 Linux）。Windows
 *    runner 需要在表单里自行改写命令，生成器不会替你猜 PowerShell 语法。
 */

import type { StackId, StackPreset } from './types'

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
    lockFile: '**/packages.lock.json',
    cacheKind: '',
    tasks: ['install', 'build', 'test'],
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
  },
  {
    id: 'python',
    label: 'Python',
    runtime: '3.12',
    install: 'pip install -r requirements.txt',
    lint: 'ruff check .',
    build: '',
    test: 'pytest -q',
    artifact: 'dist',
    cachePath: '~/.cache/pip',
    lockFile: 'requirements.txt',
    cacheKind: 'pip',
    tasks: ['install', 'lint', 'test', 'package'],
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
  },
]

/** 按 id 取预设（未知 id 回落 custom，保证生成器永不抛错） */
export function stackPreset(id: StackId): StackPreset {
  return STACK_PRESETS.find((item) => item.id === id) ?? STACK_PRESETS[STACK_PRESETS.length - 1]
}
