/**
 * 文件搜索默认过滤目录 —— 转录自旧工程 `FileSearchPageViewModel.InitializeData` 的 FilterDir 数组。
 * 递归搜索时，目录路径包含任一过滤项（OrdinalIgnoreCase）即跳过。
 */

export const DEFAULT_FILTER_DIRS: string[] = [
  // Windows 系统目录
  'C:\\Windows',
  'C:\\System Volume Information',
  'C:\\$Recycle.Bin',
  'C:\\ProgramData',
  'C:\\Program Files\\WindowsApps',
  'C:\\Windows.old',
  'C:\\hiberfil.sys',
  'C:\\pagefile.sys',
  'C:\\swapfile.sys',
  '$WINDOWS.~BT',
  '$WINDOWS.~WS',
  'Windows\\WinSxS',
  'Windows\\ServiceProfiles',
  'Windows\\SystemApps',
  'All Users\\Microsoft',

  // 应用程序数据和缓存
  'AppData\\Local\\Temp',
  'AppData\\Local\\Microsoft\\Windows\\INetCache',
  'AppData\\Local\\Microsoft\\Windows\\Temporary Internet Files',
  'AppData\\Local\\Microsoft\\Windows\\History',
  'AppData\\Local\\Microsoft\\Windows\\WebCache',
  'AppData\\Local\\Google\\Chrome\\User Data\\Default\\Cache',
  'AppData\\Local\\Mozilla\\Firefox\\Profiles',
  'AppData\\Local\\Microsoft\\Edge\\User Data\\Default\\Cache',
  'AppData\\Roaming\\Microsoft\\Windows\\Recent',

  // 开发相关目录
  'node_modules',
  '.git',
  '.github',
  '.vscode',
  '.vs',
  'bin',
  'obj',
  'Debug',
  'Release',
  'packages',
  '.nuget',
  '.npm',
  '.yarn',
  '.pnpm',
  'bower_components',
  '.next',
  '.cache',
  '.parcel-cache',

  // IDE 和编辑器
  '.idea',
  '.eclipse',
  '.settings',
  '.metadata',
  '.project',
  '.classpath',
  '.suo',
  '.user',
  '.sln.docstates',

  // 构建和部署
  'dist',
  'build',
  'out',
  'target',
  'deploy',
  'coverage',
  '.gradle',
  'vendor',
  'composer',

  // Python 相关
  'venv',
  '.env',
  '__pycache__',
  '.pytest_cache',
  '.ipynb_checkpoints',
  '.tox',
  '.eggs',
  '*.pyc',
  '*.pyo',
  '*.pyd',

  // Java 相关
  'target',
  '.settings',
  '.mvn',
  '*.class',
  '*.jar',
  '*.war',

  // 容器和虚拟化
  '.docker',
  '.vagrant',
  '.virtualbox',

  // 日志和临时文件
  'logs',
  'log',
  'temp',
  'tmp',
  '*.log',
  '*.tmp',
  '*.temp',
  '*.bak',
  '*.swp',
  '*.dump',

  // 版本控制
  '.svn',
  '.hg',
  '.bzr',
  'CVS',

  // 包管理器
  '.pub-cache',
  '.gem',
  '.bundle',
  '.cargo',

  // 文档和元数据
  '.DS_Store',
  'Thumbs.db',
  'desktop.ini',
  '.directory',

  // 安全和加密
  '.gnupg',
  '.ssh',
  '.gpg',

  // 数据库
  '.mysql',
  '.postgresql',
  '.mongodb',
  '.redis',
  '*.sqlite',
  '*.db',

  // 媒体缓存
  '.thumbnails',
  '.preview-cache',

  // 浏览器扩展
  'AppData\\Local\\Google\\Chrome\\User Data\\Default\\Extensions',
  'AppData\\Local\\Microsoft\\Edge\\User Data\\Default\\Extensions',
  'AppData\\Roaming\\Mozilla\\Firefox\\Profiles\\*.default\\extensions',

  // 其他应用程序
  'AppData\\Local\\Microsoft\\Teams',
  'AppData\\Local\\Microsoft\\Office\\*Cache*',
  'AppData\\Local\\Packages',
  'AppData\\Local\\Publishers',
  'AppData\\Local\\Programs\\Microsoft VS Code\\Cache',

  // 系统更新
  'Windows\\SoftwareDistribution\\Download',
  'Windows\\Installer',
  '$Windows.~BT',

  // 备份文件
  '*.bak',
  '*.backup',
  '*backup*',
  '*.old',
  '*.prev',

  // 压缩文件临时目录
  '_rels',
  'docProps',
  '[Content_Types].xml',
]
