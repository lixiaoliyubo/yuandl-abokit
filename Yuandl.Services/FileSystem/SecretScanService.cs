using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 敏感信息扫描（#54）：在提交前把混进代码/配置的 AK、密码、私钥找出来。
/// </summary>
/// <remarks>
/// <para>
/// <b>两条检测线互补</b>：
/// </para>
/// <list type="number">
/// <item>
///   <b>指纹规则</b>：各家云厂商的密钥有固定前缀（<c>AKIA</c> / <c>ghp_</c> / <c>LTAI</c> …），
///   命中即高置信，误报极低。这是主力。
/// </item>
/// <item>
///   <b>熵检测</b>：自研/内部密钥没有固定前缀，靠「长、随机、混合字符集」识别
///   （Shannon 熵 &gt; 阈值）。这条线**必然有误报**（base64 图片、哈希、UUID），
///   所以单列为 <c>medium</c> 并在界面里默认可以关掉。
/// </item>
/// </list>
/// <para>
/// 🔴 <b>输出永不包含明文</b>：结果里的 <c>Masked</c> 只保留首尾各 4 位，
/// <c>Preview</c> 是把明文替换成掩码后的整行。也就是说扫描结果可以安全地
/// 复制给别人看、贴到 issue 里 —— 一个「帮你找密钥」的工具如果自己把密钥
/// 吐到界面上再让人截图，等于多制造一次泄漏。
/// </para>
/// <para>
/// <b>为什么不用现成的 gitleaks/trufflehog</b>：它们要装二进制、要读仓库历史，
/// 而这页的用途是「提交前扫一遍工作区」。规则集自定义、零依赖、能出掩码报告，
/// 才是这个场景要的。规则表见 <see cref="Rules"/>。
/// </para>
/// </remarks>
public static class SecretScanService
{
    /// <summary>单文件扫描上限（默认 2 MB）；超过直接跳过，避免把整个 dist 拖进来。</summary>
    private const long DefaultMaxFileBytes = 2L * 1024 * 1024;

    /// <summary>文件数上限（默认 20000）。</summary>
    private const int DefaultMaxFiles = 20_000;

    /// <summary>命中条数上限（默认 500）。</summary>
    private const int DefaultMaxFindings = 500;

    /// <summary>单行长度上限：超长行（压缩产物）跳过规则匹配，只记警告。</summary>
    private const int MaxLineLength = 4000;

    /// <summary>二进制探测读多少字节。</summary>
    private const int BinaryProbeBytes = 8192;

    /// <summary>熵检测的候选 token 正则（只认较长的连续随机串）。</summary>
    private static readonly Regex EntropyCandidate = new(
        "[A-Za-z0-9+/=_\\-]{24,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>默认忽略的目录名（构建产物、依赖、缓存）。</summary>
    private static readonly HashSet<string> DefaultIgnoreDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".svn", ".hg", "dist", "build", "out", "bin", "obj",
        ".next", ".nuxt", ".output", ".turbo", ".cache", "coverage", "vendor",
        "target", "__pycache__", ".venv", "venv", ".idea", ".vs", "packages-lock",
        ".workbuddy", "TestResults", "Pods",
    };

    /// <summary>默认扫描的扩展名（空 = 全部文本文件）；这里偏向「会写配置和代码」的类型。</summary>
    private static readonly HashSet<string> DefaultExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".vue", ".svelte",
        ".json", ".json5", ".yaml", ".yml", ".xml", ".config", ".ini", ".env", ".properties",
        ".toml", ".md", ".sql", ".py", ".java", ".kt", ".go", ".rs", ".php", ".rb", ".swift",
        ".sh", ".bash", ".zsh", ".ps1", ".psm1", ".bat", ".cmd", ".txt", ".conf", ".cnf",
        ".tf", ".tfvars", ".gradle", ".pem", ".key", ".p12", ".pfx", ".dockerfile",
        ".htaccess", ".npmrc", ".yarnrc", ".editorconfig", ".gitignore", ".csv",
    };

    /// <summary>无扩展名但要看一眼的文件名。</summary>
    private static readonly HashSet<string> ExtensionlessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "dockerfile", ".env", ".npmrc", ".yarnrc", ".gitignore", ".editorconfig",
        "makefile", "gemfile", "procfile", "hosts", ".htaccess", "config",
    };

    /// <summary>熵检测跳过的文件（锁文件里的 integrity 哈希会刷屏）。</summary>
    private static readonly HashSet<string> EntropySkipNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "package-lock.json", "pnpm-lock.yaml", "yarn.lock", "npm-shrinkwrap.json",
        "composer.lock", "packages.lock.json", "go.sum", "cargo.lock", "poetry.lock",
    };

    /* ---------------------------------------------------------------------- */
    /* 对外入口                                                                */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 扫描目录（或单个文件）。
    /// </summary>
    /// <param name="request">扫描参数。</param>
    /// <param name="cancellationToken">
    /// 取消令牌（页面「停止」按钮）。取消时**不抛给前端**：返回
    /// <see cref="SecretScanResult.Canceled"/> 为 <c>true</c> 的部分结果。
    /// </param>
    /// <returns>扫描结果（明文一律掩码）。</returns>
    /// <exception cref="HostMessageException">路径为空或不存在时抛出。</exception>
    public static SecretScanResult Scan(SecretScanRequest request, CancellationToken cancellationToken = default)
    {
        Stopwatch watch = Stopwatch.StartNew();

        if (string.IsNullOrWhiteSpace(request.Path))
        {
            throw new HostMessageException("pages.secretScan.errors.pathRequired");
        }

        string root = Path.GetFullPath(request.Path.Trim());
        bool singleFile = File.Exists(root);
        if (!singleFile && !Directory.Exists(root))
        {
            throw HostMessageException.With("pages.secretScan.errors.pathMissing", "path", root);
        }

        long maxFileBytes = request.MaxFileBytes > 0 ? request.MaxFileBytes : DefaultMaxFileBytes;
        int maxFiles = request.MaxFiles > 0 ? request.MaxFiles : DefaultMaxFiles;
        int maxFindings = request.MaxFindings > 0 ? request.MaxFindings : DefaultMaxFindings;

        HashSet<string> ignoreDirs = new(DefaultIgnoreDirs, StringComparer.OrdinalIgnoreCase);
        foreach (string extra in SplitList(request.IgnoreDirs))
        {
            ignoreDirs.Add(extra);
        }

        HashSet<string>? extensions = null;
        List<string> extensionList = SplitList(request.Extensions);
        if (extensionList.Count > 0)
        {
            extensions = new HashSet<string>(extensionList.Select(NormalizeExtension), StringComparer.OrdinalIgnoreCase);
        }

        List<string> warnings = new();
        List<SecretFinding> findings = new();
        Dictionary<string, int> byRule = new(StringComparer.Ordinal);
        int scannedFiles = 0;
        long scannedBytes = 0;
        int skippedFiles = 0;
        int binaryFiles = 0;
        int unreadable = 0;
        bool truncated = false;
        int longLines = 0;
        bool canceled = false;

        try
        {
        foreach (string file in EnumerateFiles(root, singleFile, request.Recursive, ignoreDirs))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (scannedFiles >= maxFiles)
            {
                truncated = true;
                warnings.Add("maxFiles:" + maxFiles.ToString(CultureInfo.InvariantCulture));
                break;
            }

            FileInfo info = new(file);
            if (info.Length > maxFileBytes)
            {
                skippedFiles++;
                continue;
            }

            string name = Path.GetFileName(file);
            if (!IsCandidateFile(file, name, extensions))
            {
                skippedFiles++;
                continue;
            }

            if (IsLikelyBinary(file))
            {
                binaryFiles++;
                continue;
            }

            scannedFiles++;

            try
            {
                scannedBytes += ScanFile(
                    file,
                    root,
                    request.EntropyDetect,
                    request.EntropyThreshold > 0 ? request.EntropyThreshold : 4.6,
                    EntropySkipNames.Contains(name),
                    findings,
                    byRule,
                    maxFindings,
                    ref longLines);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unreadable++;
                if (unreadable <= 10)
                {
                    warnings.Add("unreadable:" + Relative(root, file));
                }
            }

            if (findings.Count >= maxFindings)
            {
                truncated = true;
                warnings.Add("maxFindings:" + maxFindings.ToString(CultureInfo.InvariantCulture));
                break;
            }
        }
        }
        catch (OperationCanceledException)
        {
            // 取消不是错误：返回部分结果，前端提示「已停止，结果不完整」
            canceled = true;
        }

        if (longLines > 0)
        {
            warnings.Add("longLines:" + longLines.ToString(CultureInfo.InvariantCulture));
        }

        if (skippedFiles > 0)
        {
            warnings.Add("skipped:" + skippedFiles.ToString(CultureInfo.InvariantCulture));
        }

        if (binaryFiles > 0)
        {
            warnings.Add("binary:" + binaryFiles.ToString(CultureInfo.InvariantCulture));
        }

        List<SecretRuleStat> stats = Rules
            .Select(rule => new SecretRuleStat(rule.Id, byRule.TryGetValue(rule.Id, out int count) ? count : 0))
            .Where(stat => stat.Matches > 0)
            .OrderByDescending(stat => stat.Matches)
            .ToList();

        return new SecretScanResult(
            root,
            singleFile,
            scannedFiles,
            scannedBytes,
            skippedFiles,
            binaryFiles,
            unreadable,
            truncated,
            canceled,
            stats,
            findings.OrderBy(item => item.File, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Line)
                .ToList(),
            warnings,
            watch.ElapsedMilliseconds);
    }

    /// <summary>
    /// 返回规则清单（前端用来展示「扫了哪些规则」）。
    /// </summary>
    /// <returns>规则 id 与严重级。</returns>
    public static IReadOnlyList<SecretRuleMeta> RuleCatalog() =>
        Rules.Select(rule => new SecretRuleMeta(rule.Id, rule.Severity)).ToList();

    /* ---------------------------------------------------------------------- */
    /* 规则表                                                                  */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 一条检测规则。
    /// </summary>
    /// <param name="Id">规则 id（前端词条键后缀）。</param>
    /// <param name="Severity">high / medium / low。</param>
    /// <param name="Pattern">正则。</param>
    /// <param name="ValueGroup">取值分组（0 = 整个匹配）。</param>
    /// <param name="MinLength">取值最小长度（过滤「password= 「」 这类占位）。</param>
    private sealed record SecretRule(string Id, string Severity, string Pattern, int ValueGroup = 0, int MinLength = 0)
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(300);

        /// <summary>编译后的正则（构造时一次性编译）。</summary>
        public Regex Regex { get; } = new(Pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant, Timeout);
    }

    /// <summary>
    /// 规则表。🔴 新增规则时同步在前端 <c>utils/secretRules.ts</c> 里补显示信息。
    /// </summary>
    private static readonly SecretRule[] Rules =
    {
        // ---------- 云厂商指纹（高置信） ----------
        new("awsAccessKeyId", "high", @"\b(?:AKIA|ASIA|AGPA|AIDA|AROA|ANPA|ANVA|AIPA)[0-9A-Z]{16}\b", 0, 20),
        new("awsSecretKey", "high", @"(?i)aws[^\r\n]{0,30}?(?:secret|private)[^\r\n]{0,20}?[:=]\s*[""']?([A-Za-z0-9/+=]{40})[""']?", 1, 40),
        new("aliyunAccessKey", "high", @"\bLTAI[A-Za-z0-9]{12,20}\b", 0, 16),
        new("tencentSecretId", "high", @"\bAKID[A-Za-z0-9]{13,40}\b", 0, 17),
        new("githubToken", "high", @"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{36,}\b", 0, 40),
        new("githubFineGrained", "high", @"\bgithub_pat_[A-Za-z0-9_]{60,}\b", 0, 70),
        new("gitlabToken", "high", @"\bglpat-[A-Za-z0-9_\-]{20,}\b", 0, 26),
        new("slackToken", "high", @"\bxox[baprs]-[A-Za-z0-9\-]{10,}\b", 0, 15),
        new("googleApiKey", "high", @"\bAIza[0-9A-Za-z_\-]{35}\b", 0, 39),
        new("stripeKey", "high", @"\b(?:sk|rk)_(?:live|test)_[0-9A-Za-z]{16,}\b", 0, 20),
        new("openAiKey", "high", @"\bsk-(?:proj-|ant-)?[A-Za-z0-9_\-]{20,}\b", 0, 20),
        new("npmToken", "high", @"\bnpm_[A-Za-z0-9]{36}\b", 0, 40),
        new("sendGridKey", "high", @"\bSG\.[A-Za-z0-9_\-]{16,}\.[A-Za-z0-9_\-]{16,}\b", 0, 40),
        new("azureAccountKey", "high", @"(?i)AccountKey\s*=\s*([A-Za-z0-9+/=]{40,})", 1, 40),
        new("privateKeyBlock", "high", @"-----BEGIN (?:RSA |EC |DSA |OPENSSH |PGP |ENCRYPTED )?PRIVATE KEY(?: BLOCK)?-----", 0, 0),

        // ---------- 通用口令（中置信） ----------
        new("dbUrlPassword", "high", @"(?i)\b(?:mysql|postgres(?:ql)?|mongodb(?:\+srv)?|redis|amqp|amqps|sqlserver|clickhouse)://[^\s:/@]+:([^\s@/]{3,})@", 1, 3),
        new("connStringPassword", "high", @"(?i)\b(?:Password|Pwd)\s*=\s*([^;""'\s]{4,})", 1, 4),
        new("genericSecret", "medium", @"(?i)\b(?:password|passwd|pwd|secret|token|api[_-]?key|access[_-]?key|private[_-]?key|client[_-]?secret)\b[""']?\s*[:=]\s*[""']([^""'\s]{8,})[""']", 1, 8),
        new("wechatAppSecret", "high", @"(?i)\b(?:app_?secret|appsecret)\b[""']?\s*[:=]\s*[""']([0-9a-f]{32})[""']", 1, 32),
        new("bearerToken", "medium", @"(?i)\bauthorization\b[""']?\s*[:=]\s*[""']?bearer\s+([A-Za-z0-9\-._~+/]{24,})", 1, 24),
        new("jwtToken", "medium", @"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\b", 0, 30),
    };

    /* ---------------------------------------------------------------------- */
    /* 扫描单个文件                                                            */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 扫一个文件（规则 + 可选熵检测）。
    /// </summary>
    /// <param name="file">文件路径。</param>
    /// <param name="root">根目录（用于算相对路径）。</param>
    /// <param name="entropy">是否做熵检测。</param>
    /// <param name="threshold">熵阈值。</param>
    /// <param name="skipEntropy">该文件名是否跳过熵检测（锁文件）。</param>
    /// <param name="findings">命中集合。</param>
    /// <param name="byRule">按规则计数。</param>
    /// <param name="maxFindings">命中上限。</param>
    /// <param name="longLines">超长行累加器。</param>
    /// <returns>读取到的字节数（近似）。</returns>
    private static long ScanFile(
        string file,
        string root,
        bool entropy,
        double threshold,
        bool skipEntropy,
        List<SecretFinding> findings,
        Dictionary<string, int> byRule,
        int maxFindings,
        ref int longLines)
    {
        string relative = Relative(root, file);
        long bytes = 0;
        int lineNo = 0;

        using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        HashSet<string> seen = new(StringComparer.Ordinal);

        while (reader.ReadLine() is { } line)
        {
            lineNo++;
            bytes += line.Length + 2;

            if (line.Length > MaxLineLength)
            {
                longLines++;
                continue;
            }

            if (line.Trim().Length == 0)
            {
                continue;
            }

            foreach (SecretRule rule in Rules)
            {
                foreach (Match match in rule.Regex.Matches(line))
                {
                    Group group = rule.ValueGroup > 0 && match.Groups.Count > rule.ValueGroup
                        ? match.Groups[rule.ValueGroup]
                        : match;

                    string value = group.Value;
                    if (!group.Success || value.Length == 0 || value.Length < rule.MinLength)
                    {
                        continue;
                    }

                    if (IsPlaceholder(value))
                    {
                        continue;
                    }

                    string masked = Mask(value);
                    string key = $"{rule.Id}|{lineNo}|{masked}";
                    if (!seen.Add(key))
                    {
                        continue;
                    }

                    byRule[rule.Id] = byRule.TryGetValue(rule.Id, out int count) ? count + 1 : 1;
                    findings.Add(new SecretFinding(
                        relative,
                        lineNo,
                        group.Index + 1,
                        rule.Id,
                        rule.Severity,
                        masked,
                        value.Length,
                        BuildPreview(line, group)));

                    if (findings.Count >= maxFindings)
                    {
                        return bytes;
                    }
                }
            }

            if (entropy && !skipEntropy)
            {
                foreach (Match match in EntropyCandidate.Matches(line))
                {
                    string token = match.Value;
                    if (!LooksRandom(token, threshold))
                    {
                        continue;
                    }

                    string masked = Mask(token);
                    string key = $"entropy|{lineNo}|{masked}";
                    if (!seen.Add(key))
                    {
                        continue;
                    }

                    byRule["highEntropy"] = byRule.TryGetValue("highEntropy", out int count) ? count + 1 : 1;
                    findings.Add(new SecretFinding(
                        relative,
                        lineNo,
                        match.Index + 1,
                        "highEntropy",
                        "medium",
                        masked,
                        token.Length,
                        BuildPreview(line, match)));

                    if (findings.Count >= maxFindings)
                    {
                        return bytes;
                    }
                }
            }
        }

        return bytes;
    }

    /// <summary>
    /// 判断一个 token 是否「够随机」（Shannon 熵 + 字符集混合度）。
    /// </summary>
    /// <param name="token">候选串。</param>
    /// <param name="threshold">熵阈值。</param>
    /// <returns>是否判定为高熵串。</returns>
    private static bool LooksRandom(string token, double threshold)
    {
        // 纯小写单词 / 纯数字 / 全大写常量名都不算
        bool hasLower = false;
        bool hasUpper = false;
        bool hasDigit = false;
        foreach (char ch in token)
        {
            if (char.IsLower(ch))
            {
                hasLower = true;
            }
            else if (char.IsUpper(ch))
            {
                hasUpper = true;
            }
            else if (char.IsDigit(ch))
            {
                hasDigit = true;
            }
        }

        if (!hasDigit || !(hasUpper || hasLower))
        {
            return false;
        }

        // 全大写下划线常量（ENUM_VALUE_NAME）排除
        if (hasUpper && !hasLower && token.Contains('_', StringComparison.Ordinal))
        {
            return false;
        }

        return Entropy(token) >= threshold;
    }

    /// <summary>
    /// 计算 Shannon 熵（bit/字符）。
    /// </summary>
    /// <param name="text">文本。</param>
    /// <returns>熵值。</returns>
    private static double Entropy(string text)
    {
        Span<int> histogram = stackalloc int[128];
        int counted = 0;
        foreach (char ch in text)
        {
            if (ch < 128)
            {
                histogram[ch]++;
                counted++;
            }
            else
            {
                // 非 ASCII（中文等）不参与随机性判断
                return 0;
            }
        }

        if (counted == 0)
        {
            return 0;
        }

        double entropy = 0;
        for (int index = 0; index < histogram.Length; index++)
        {
            if (histogram[index] == 0)
            {
                continue;
            }

            double probability = (double)histogram[index] / counted;
            entropy -= probability * Math.Log2(probability);
        }

        return entropy;
    }

    /// <summary>
    /// 判断取值是否是占位符（<c>xxxx</c> / <c>changeme</c> / <c>your-key</c> …）。
    /// </summary>
    /// <param name="value">取值。</param>
    /// <returns>是占位符返回 <see langword="true"/>。</returns>
    private static bool IsPlaceholder(string value)
    {
        string text = value.Trim();
        if (text.Length == 0)
        {
            return true;
        }

        // 全是同一个字符 / 全星号 / 全 x
        if (text.Distinct().Count() <= 2)
        {
            return true;
        }

        string lower = text.ToLowerInvariant();
        string[] markers =
        {
            "your", "xxx", "changeme", "change_me", "placeholder", "example",
            "sample", "dummy", "fake", "test123", "redacted", "todo",
            "${", "{{", "<%", "%(", "process.env", "os.environ",
        };

        foreach (string marker in markers)
        {
            if (lower.Contains(marker, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 掩码：保留首尾各 4 位，中间固定 6 个星号。
    /// </summary>
    /// <param name="value">明文。</param>
    /// <returns>掩码串。</returns>
    private static string Mask(string value)
    {
        if (value.Length <= 8)
        {
            return new string('*', Math.Max(3, value.Length));
        }

        return string.Concat(value.AsSpan(0, 4), "******", value.AsSpan(value.Length - 4));
    }

    /// <summary>
    /// 生成「把明文替换成掩码」的行预览。
    /// </summary>
    /// <param name="line">原始行。</param>
    /// <param name="group">匹配到的分组。</param>
    /// <returns>预览（截断到 240 字符）。</returns>
    private static string BuildPreview(string line, Group group)
    {
        int start = Math.Clamp(group.Index, 0, line.Length);
        int end = Math.Clamp(group.Index + group.Length, start, line.Length);
        string replaced = string.Concat(
            line.AsSpan(0, start),
            Mask(group.Value),
            line.AsSpan(end));

        string trimmed = replaced.Trim();
        return trimmed.Length <= 240 ? trimmed : trimmed[..240] + "…";
    }

    /* ---------------------------------------------------------------------- */
    /* 文件遍历                                                                */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 遍历待扫文件（显式栈，便于按目录名剪枝）。
    /// </summary>
    /// <param name="root">根路径。</param>
    /// <param name="singleFile">是否只扫一个文件。</param>
    /// <param name="recursive">是否递归。</param>
    /// <param name="ignoreDirs">忽略目录集合。</param>
    /// <returns>文件路径序列。</returns>
    private static IEnumerable<string> EnumerateFiles(string root, bool singleFile, bool recursive, HashSet<string> ignoreDirs)
    {
        if (singleFile)
        {
            yield return root;
            yield break;
        }

        Stack<string> pending = new();
        pending.Push(root);

        while (pending.Count > 0)
        {
            string dir = pending.Pop();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string file in files)
            {
                yield return file;
            }

            if (!recursive)
            {
                continue;
            }

            IEnumerable<string> dirs;
            try
            {
                dirs = Directory.EnumerateDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string child in dirs)
            {
                string name = Path.GetFileName(child);
                if (ignoreDirs.Contains(name))
                {
                    continue;
                }

                pending.Push(child);
            }
        }
    }

    /// <summary>
    /// 判断文件是否在候选范围内（扩展名白名单 + 无扩展名的特例）。
    /// </summary>
    /// <param name="file">文件路径。</param>
    /// <param name="name">文件名。</param>
    /// <param name="extensions">用户指定扩展名集合（<see langword="null"/> = 用默认）。</param>
    /// <returns>是否候选。</returns>
    private static bool IsCandidateFile(string file, string name, HashSet<string>? extensions)
    {
        if (name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string extension = Path.GetExtension(file);
        if (extension.Length > 0)
        {
            return extensions is null ? DefaultExtensions.Contains(extension) : extensions.Contains(extension);
        }

        return extensions is null && ExtensionlessNames.Contains(name);
    }

    /// <summary>
    /// 二进制探测（前 8 KB 含 NUL 即认为是二进制）。
    /// </summary>
    /// <param name="file">文件路径。</param>
    /// <returns>是二进制返回 <see langword="true"/>。</returns>
    private static bool IsLikelyBinary(string file)
    {
        try
        {
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> buffer = stackalloc byte[BinaryProbeBytes];
            int read = stream.Read(buffer);
            for (int index = 0; index < read; index++)
            {
                if (buffer[index] == 0)
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// 相对路径（同一根下用 <c>/</c> 分隔）。
    /// </summary>
    /// <param name="root">根。</param>
    /// <param name="file">文件。</param>
    /// <returns>相对路径。</returns>
    private static string Relative(string root, string file)
    {
        if (File.Exists(root))
        {
            return Path.GetFileName(root);
        }

        string relative;
        try
        {
            relative = Path.GetRelativePath(root, file);
        }
        catch (ArgumentException)
        {
            relative = file;
        }

        return relative.Replace('\\', '/');
    }

    /// <summary>
    /// 拆逗号/分号/换行分隔的列表。
    /// </summary>
    /// <param name="text">原始文本。</param>
    /// <returns>去空项后的列表。</returns>
    private static List<string> SplitList(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new List<string>();
        }

        return text
            .Split(new[] { ',', ';', '\n', '\r', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    /// <summary>
    /// 规范化扩展名（补前导点、转小写）。
    /// </summary>
    /// <param name="value">原始值。</param>
    /// <returns>规范化结果。</returns>
    private static string NormalizeExtension(string value)
    {
        string text = value.Trim();
        return text.StartsWith('.') ? text : "." + text;
    }
}

/* -------------------------------------------------------------------------- */
/* DTO                                                                        */
/* -------------------------------------------------------------------------- */

/// <summary>
/// 敏感信息扫描请求。
/// </summary>
/// <param name="Path">目录或单个文件。</param>
/// <param name="Recursive">是否递归子目录。</param>
/// <param name="Extensions">逗号分隔的扩展名（空 = 内置白名单）。</param>
/// <param name="IgnoreDirs">附加忽略目录（逗号分隔）。</param>
/// <param name="MaxFileBytes">单文件上限（0 = 2 MB）。</param>
/// <param name="MaxFiles">文件数上限（0 = 20000）。</param>
/// <param name="MaxFindings">命中上限（0 = 500）。</param>
/// <param name="EntropyDetect">是否开启熵检测。</param>
/// <param name="EntropyThreshold">熵阈值（0 = 4.6）。</param>
public sealed record SecretScanRequest(
    string Path,
    bool Recursive,
    string Extensions,
    string IgnoreDirs,
    long MaxFileBytes,
    int MaxFiles,
    int MaxFindings,
    bool EntropyDetect,
    double EntropyThreshold);

/// <summary>
/// 扫描结果。
/// </summary>
/// <param name="Root">扫描根路径。</param>
/// <param name="SingleFile">是否只扫了单个文件。</param>
/// <param name="ScannedFiles">实际扫描的文件数。</param>
/// <param name="ScannedBytes">扫描字节数（近似）。</param>
/// <param name="SkippedFiles">按规则跳过的文件数（类型不符 / 过大）。</param>
/// <param name="BinaryFiles">跳过的二进制文件数。</param>
/// <param name="UnreadableFiles">读失败的文件数。</param>
/// <param name="Truncated">是否因上限提前结束。</param>
/// <param name="Canceled">是否被用户取消（true 时 Findings 是部分结果）。</param>
/// <param name="RuleStats">命中规则统计（只含非零项）。</param>
/// <param name="Findings">命中明细。</param>
/// <param name="Warnings">警告（<c>label:value</c> 形式）。</param>
/// <param name="ElapsedMs">耗时（毫秒）。</param>
public sealed record SecretScanResult(
    string Root,
    bool SingleFile,
    int ScannedFiles,
    long ScannedBytes,
    int SkippedFiles,
    int BinaryFiles,
    int UnreadableFiles,
    bool Truncated,
    bool Canceled,
    IReadOnlyList<SecretRuleStat> RuleStats,
    IReadOnlyList<SecretFinding> Findings,
    IReadOnlyList<string> Warnings,
    long ElapsedMs);

/// <summary>
/// 一条命中。
/// </summary>
/// <param name="File">相对路径（<c>/</c> 分隔）。</param>
/// <param name="Line">行号（1 起）。</param>
/// <param name="Column">列号（1 起）。</param>
/// <param name="RuleId">规则 id。</param>
/// <param name="Severity">high / medium / low。</param>
/// <param name="Masked">掩码后的取值（🔴 不含明文）。</param>
/// <param name="Length">明文长度（判长度是否异常用）。</param>
/// <param name="Preview">整行预览（明文已替换为掩码）。</param>
public sealed record SecretFinding(
    string File,
    int Line,
    int Column,
    string RuleId,
    string Severity,
    string Masked,
    int Length,
    string Preview);

/// <summary>
/// 规则命中统计。
/// </summary>
/// <param name="RuleId">规则 id。</param>
/// <param name="Matches">命中数。</param>
public sealed record SecretRuleStat(string RuleId, int Matches);

/// <summary>
/// 规则元信息（给前端展示「扫了哪些规则」）。
/// </summary>
/// <param name="Id">规则 id。</param>
/// <param name="Severity">严重级。</param>
public sealed record SecretRuleMeta(string Id, string Severity);
