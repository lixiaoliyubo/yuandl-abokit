using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 依赖树与锁文件审计（#52）：回答「这个包是谁引入的、为什么装了两个版本」。
/// </summary>
/// <remarks>
/// <para>
/// 三种锁文件各自一套结构，这里统一抽象成一张图：
/// <c>节点 = 一个已安装条目（name@version + 路径）</c>，
/// <c>边 = 「谁依赖了谁」（含声明的版本范围）</c>。
/// 审计与引入链反查都跑在这张图上，所以每种锁文件只需要写一个「读成图」的适配器。
/// </para>
/// <list type="table">
/// <item>
///   <term><c>package-lock.json</c> v2/v3</term>
///   <description><c>packages["node_modules/..."]</c> 本身自带路径，
///   解析依赖要按 Node 的向上查找规则走（先看自己的 <c>node_modules</c>，再逐层往上）。</description>
/// </item>
/// <item>
///   <term><c>package-lock.json</c> v1</term>
///   <description>嵌套的 <c>dependencies</c> 对象，路径靠递归时拼。</description>
/// </item>
/// <item>
///   <term><c>pnpm-lock.yaml</c></term>
///   <description>键是 <c>/name@version</c>，依赖值直接写版本號，
///   所以解析是「按 <c>name@version</c> 精确查」——不需要范围计算。</description>
/// </item>
/// <item>
///   <term><c>yarn.lock</c> v1 / berry</term>
///   <description>键是 <c>name@range</c>（可一行多个），值是 <c>version</c> + <c>dependencies</c>。
///   解析靠 <c>name@range</c> 精确命中：yarn 生成锁文件时已把范围算好写进键里。</description>
/// </item>
/// </list>
/// <para>
/// 🔴 <b>不做版本范围计算</b>（不实现 semver）。锁文件的意义就是「结果已经算好」，
/// 自己再算一遍既容易错又没价值；命中不了就明确记一条 <c>unresolved</c> 警告，
/// 让用户知道图上有一段是断的，而不是悄悄连错边。
/// </para>
/// <para>
/// <b>性能</b>：十万级条目的锁文件用 <see cref="JsonDocument"/> 与逐行读都能压到亚秒级；
/// 解析结果做单条缓存（键含锁文件 <c>LastWriteTime</c> + <c>Length</c>），
/// 因为「先审计、再点某个包看链路」会连续调两次。
/// </para>
/// </remarks>
public static class DependencyTreeService
{
    /// <summary>节点数上限（防超大 monorepo 把内存吃穿）。</summary>
    private const int MaxNodes = 200_000;

    /// <summary>单个锁文件读取上限（字节）。</summary>
    private const long MaxLockBytes = 128L * 1024 * 1024;

    /// <summary>引入链最大深度。</summary>
    private const int MaxChainDepth = 32;

    /// <summary>默认重复包展示条数。</summary>
    private const int DefaultMaxDuplicates = 60;

    /// <summary>锁文件识别顺序：npm 的 shrinkwrap 优先级最高，其次 package-lock，再次 pnpm / yarn。</summary>
    private static readonly string[] LockFileNames =
    {
        "npm-shrinkwrap.json",
        "package-lock.json",
        "pnpm-lock.yaml",
        "yarn.lock",
    };

    /// <summary>Synthetic root 的节点键（三种锁文件都挂到它下面）。</summary>
    private const string RootKey = "#root";

    /// <summary>单条解析缓存（同一目录连续两次调用不必重解析）。</summary>
    private static readonly object CacheLock = new();

    /// <summary>缓存键（目录 + 锁文件 + 时间戳 + 长度）。</summary>
    private static string _cacheKey = string.Empty;

    /// <summary>缓存的图模型。</summary>
    private static DependencyGraph? _cacheGraph;

    /* ---------------------------------------------------------------------- */
    /* 对外入口                                                                */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 审计一个前端工程（或 monorepo 的某个包）的锁文件。
    /// </summary>
    /// <param name="path">项目目录 / 其中的任意文件。</param>
    /// <param name="maxDuplicates">重复包最多列几条（1~500）。</param>
    /// <returns>审计结果。</returns>
    /// <exception cref="HostMessageException">
    /// 路径为空、目录不存在、找不到锁文件时抛出对应 <c>pages.depTree.errors.*</c>。
    /// </exception>
    public static DependencyTreeResult Inspect(string path, int maxDuplicates)
    {
        Stopwatch watch = Stopwatch.StartNew();
        DependencyGraph graph = GetGraph(path);
        int limit = Math.Clamp(maxDuplicates <= 0 ? DefaultMaxDuplicates : maxDuplicates, 1, 500);

        List<DuplicatePackage> duplicates = new();
        foreach (IGrouping<string, DependencyNode> group in graph.Nodes.Values
                     .GroupBy(node => node.Name, StringComparer.Ordinal)
                     .Where(group => group.Select(node => node.Version).Distinct(StringComparer.Ordinal).Count() > 1)
                     .OrderByDescending(group => group.Select(node => node.Version).Distinct(StringComparer.Ordinal).Count())
                     .ThenBy(group => group.Key, StringComparer.Ordinal)
                     .Take(limit))
        {
            List<PackageOccurrence> versions = group
                .GroupBy(node => node.Version, StringComparer.Ordinal)
                .OrderByDescending(byVersion => byVersion.Count())
                .Select(byVersion =>
                {
                    DependencyNode first = byVersion.First();
                    List<string> parents = graph.Reverse(first.Key)
                        .Select(edge => edge.FromName)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(name => name, StringComparer.Ordinal)
                        .Take(6)
                        .ToList();

                    return new PackageOccurrence(
                        byVersion.Key,
                        byVersion.Count(),
                        first.Path,
                        first.Kind,
                        graph.Reverse(first.Key).Count,
                        parents);
                })
                .ToList();

            duplicates.Add(new DuplicatePackage(
                group.Key,
                versions.Count,
                versions.Sum(version => version.Count),
                versions));
        }

        List<DirectDependency> direct = graph.Directs
            .Select(spec =>
            {
                DependencyNode? resolved = graph.ResolveNode(spec.Name, spec.Range, RootKey);
                return new DirectDependency(
                    spec.Name,
                    spec.Range,
                    spec.Kind,
                    resolved?.Version ?? string.Empty,
                    resolved?.Path ?? string.Empty,
                    spec.Kind is "devDependencies" or "dev");
            })
            .ToList();

        HashSet<string> reachable = graph.Reachable();
        List<string> unreachableSample = graph.Nodes.Values
            .Where(node => !reachable.Contains(node.Key))
            .Select(node => $"{node.Name}@{node.Version}")
            .Distinct(StringComparer.Ordinal)
            .OrderBy(text => text, StringComparer.Ordinal)
            .Take(10)
            .ToList();

        return new DependencyTreeResult(
            graph.ProjectDir,
            graph.ProjectName,
            graph.ProjectVersion,
            graph.LockName,
            graph.LockKind,
            graph.LockVersion,
            graph.Nodes.Count,
            graph.Nodes.Values.Select(node => node.Name).Distinct(StringComparer.Ordinal).Count(),
            graph.Nodes.Values.GroupBy(node => node.Name).Count(group => group.Select(node => node.Version).Distinct().Count() > 1),
            direct.Count,
            direct.Count(item => item.Dev),
            direct.Count(item => item.ResolvedVersion.Length == 0),
            graph.Nodes.Values.Count(node => !reachable.Contains(node.Key)),
            unreachableSample,
            graph.EdgeCount,
            graph.UnresolvedCount,
            direct,
            duplicates,
            graph.Warnings,
            watch.ElapsedMilliseconds);
    }

    /// <summary>
    /// 反查一个包的全部引入链（从根到该包的每一条路径取最短的一条）。
    /// </summary>
    /// <param name="path">项目目录。</param>
    /// <param name="packageName">包名（如 <c>esbuild</c> / <c>@types/node</c>）。</param>
    /// <returns>引入链结果。</returns>
    /// <exception cref="HostMessageException">路径为空 / 未找到锁文件 / 包名未安装。</exception>
    public static DependencyExplainResult Explain(string path, string packageName)
    {
        string name = (packageName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new HostMessageException("pages.depTree.errors.packageRequired");
        }

        DependencyGraph graph = GetGraph(path);
        List<DependencyNode> hits = graph.Nodes.Values
            .Where(node => string.Equals(node.Name, name, StringComparison.Ordinal))
            .OrderBy(node => node.Path, StringComparer.Ordinal)
            .ToList();

        if (hits.Count == 0)
        {
            throw HostMessageException.With("pages.depTree.errors.notInstalled", "name", name);
        }

        List<DependencyChain> chains = new();
        foreach (DependencyNode hit in hits)
        {
            List<DependencyEdge>? walk = graph.ShortestPathFromRoot(hit.Key);
            if (walk is null)
            {
                continue;
            }

            chains.Add(new DependencyChain(
                hit.Version,
                hit.Path,
                walk.Select(edge => new ChainStep(edge.ToName, edge.ToVersion, edge.Range, edge.ToPath)).ToList()));
        }

        // 同一版本只留一条链（重复条目通常来自 monorepo 多个包各装一份）
        List<DependencyChain> distinct = chains
            .GroupBy(chain => chain.Version, StringComparer.Ordinal)
            .Select(group => group.OrderBy(chain => chain.Steps.Count).First())
            .OrderBy(chain => chain.Version, StringComparer.Ordinal)
            .ToList();

        return new DependencyExplainResult(name, hits.Count, distinct.Count, distinct);
    }

    /* ---------------------------------------------------------------------- */
    /* 图模型                                                                  */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 一个已安装条目。
    /// </summary>
    /// <param name="Key">节点键（npm 用路径；pnpm/yarn 用 <c>name@version</c>）。</param>
    /// <param name="Name">包名。</param>
    /// <param name="Version">实际版本。</param>
    /// <param name="Path">安装路径（npm 为 <c>node_modules/...</c>；其它为节点键）。</param>
    /// <param name="Kind">prod / dev / optional / peer。</param>
    /// <param name="Dependencies">声明依赖（名字 → 范围或版本）。</param>
    public sealed record DependencyNode(
        string Key,
        string Name,
        string Version,
        string Path,
        string Kind,
        IReadOnlyDictionary<string, string> Dependencies);

    /// <summary>
    /// 一条依赖边。
    /// </summary>
    /// <param name="From">依赖方节点键。</param>
    /// <param name="FromName">依赖方包名（根为 <c>package.json</c>）。</param>
    /// <param name="To">被依赖方节点键。</param>
    /// <param name="ToName">被依赖方包名。</param>
    /// <param name="ToVersion">被依赖方版本。</param>
    /// <param name="ToPath">被依赖方路径。</param>
    /// <param name="Range">声明的版本范围。</param>
    public sealed record DependencyEdge(
        string From,
        string FromName,
        string To,
        string ToName,
        string ToVersion,
        string ToPath,
        string Range);

    /// <summary>
    /// 根 package.json 声明的一条直接依赖。
    /// </summary>
    /// <param name="Name">包名。</param>
    /// <param name="Range">声明范围。</param>
    /// <param name="Kind">dependencies / devDependencies / peerDependencies / optionalDependencies。</param>
    public sealed record DirectSpec(string Name, string Range, string Kind);

    /// <summary>
    /// 图（三种锁文件适配后的统一结果）。
    /// </summary>
    private sealed class DependencyGraph
    {
        /// <summary>项目目录。</summary>
        public string ProjectDir { get; init; } = string.Empty;

        /// <summary>项目名。</summary>
        public string ProjectName { get; init; } = string.Empty;

        /// <summary>项目版本。</summary>
        public string ProjectVersion { get; init; } = string.Empty;

        /// <summary>锁文件完整路径。</summary>
        public string LockName { get; init; } = string.Empty;

        /// <summary>锁文件类型（npm / pnpm / yarn）。</summary>
        public string LockKind { get; init; } = string.Empty;

        /// <summary>锁文件版本（lockfileVersion / format）。</summary>
        public string LockVersion { get; set; } = string.Empty;

        /// <summary>节点表。</summary>
        public Dictionary<string, DependencyNode> Nodes { get; } = new(StringComparer.Ordinal);

        /// <summary>规格 → 节点键（pnpm / yarn 用精确命中，npm 用作兜底索引）。</summary>
        public Dictionary<string, string> BySpec { get; } = new(StringComparer.Ordinal);

        /// <summary>直接依赖。</summary>
        public List<DirectSpec> Directs { get; } = new();

        /// <summary>反向边（被依赖方键 → 边）。</summary>
        public Dictionary<string, List<DependencyEdge>> ReverseEdges { get; } = new(StringComparer.Ordinal);

        /// <summary>警告。</summary>
        public List<string> Warnings { get; } = new();

        /// <summary>解析不到的依赖条数。</summary>
        public int UnresolvedCount { get; set; }

        /// <summary>被跳过的 link 条目数（workspace 软链没有 version）。</summary>
        public int LinkSkipped { get; set; }

        /// <summary>边数（含根发出的边）。</summary>
        public int EdgeCount => ReverseEdges.Values.Sum(list => list.Count);

        /// <summary>
        /// 按名字 + 范围解析到一个节点。
        /// </summary>
        /// <param name="name">包名。</param>
        /// <param name="range">范围 / 版本。</param>
        /// <param name="fromKey">依赖方节点键（npm 需要它做向上查找）。</param>
        /// <returns>命中的节点；解析不到为 <see langword="null"/>。</returns>
        public DependencyNode? ResolveNode(string name, string range, string fromKey)
        {
            if (LockKind == "npm" && fromKey == RootKey)
            {
                // 🔴 根依赖不能只按 `name@range` 查 BySpec：npm 锁里存的是**版本**
                // （`ms@2.1.3`），而 package.json 写的是范围（`^2.1.3`），直接查必然落空，
                // 于是每个直接依赖都变成「解析不到 + 假死链」（明明装了却报 unreachable）。
                // npm 会把直接依赖提升到顶层，先认精确路径，再退到「层级最浅的一个版本」。
                if (Nodes.TryGetValue("node_modules/" + name, out DependencyNode? hoisted))
                {
                    return hoisted;
                }

                DependencyNode? shallowest = Nodes.Values
                    .Where(item => string.Equals(item.Name, name, StringComparison.Ordinal))
                    .OrderBy(item => item.Key.Count(ch => ch == '/'))
                    .ThenBy(item => item.Key, StringComparer.Ordinal)
                    .FirstOrDefault();

                if (shallowest is not null)
                {
                    return shallowest;
                }
            }

            if (LockKind == "npm" && fromKey != RootKey)
            {
                // Node 向上查找：自己的 node_modules → 逐层剥掉尾部 node_modules 再试
                string probe = fromKey;
                while (true)
                {
                    string candidate = probe.Length == 0
                        ? "node_modules/" + name
                        : probe + "/node_modules/" + name;
                    if (Nodes.TryGetValue(candidate, out DependencyNode? found))
                    {
                        return found;
                    }

                    int cut = probe.LastIndexOf("/node_modules/", StringComparison.Ordinal);
                    if (cut < 0)
                    {
                        break;
                    }

                    probe = probe[..cut];
                }
            }

            if (BySpec.TryGetValue(name + "@" + range, out string? direct) && Nodes.TryGetValue(direct, out DependencyNode? node))
            {
                return node;
            }

            // 兜底：同名包只有一个版本时直接用它（yarn/pnpm 的 range 写法可能带 npm: 前缀）
            List<DependencyNode> sameName = Nodes.Values
                .Where(item => string.Equals(item.Name, name, StringComparison.Ordinal))
                .ToList();

            return sameName.Count == 1 ? sameName[0] : null;
        }

        /// <summary>
        /// 从根可达的节点集合。
        /// </summary>
        /// <returns>节点键集合。</returns>
        public HashSet<string> Reachable()
        {
            HashSet<string> seen = new(StringComparer.Ordinal) { RootKey };
            Queue<string> queue = new();
            queue.Enqueue(RootKey);

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                if (!Forward.TryGetValue(current, out List<DependencyEdge>? edges))
                {
                    continue;
                }

                foreach (DependencyEdge edge in edges)
                {
                    if (seen.Add(edge.To))
                    {
                        queue.Enqueue(edge.To);
                    }
                }
            }

            seen.Remove(RootKey);
            return seen;
        }

        /// <summary>正向边（依赖方 → 边）。</summary>
        public Dictionary<string, List<DependencyEdge>> Forward { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// 反向边查询。
        /// </summary>
        /// <param name="key">节点键。</param>
        /// <returns>引用该节点的边（不存在时返回空列表）。</returns>
        public IReadOnlyList<DependencyEdge> Reverse(string key) =>
            ReverseEdges.TryGetValue(key, out List<DependencyEdge>? list) ? list : Array.Empty<DependencyEdge>();

        /// <summary>
        /// 从根到某节点的最短路径（BFS）。
        /// </summary>
        /// <param name="targetKey">目标节点键。</param>
        /// <returns>边序列；不可达时为 <see langword="null"/>。</returns>
        public List<DependencyEdge>? ShortestPathFromRoot(string targetKey)
        {
            Dictionary<string, DependencyEdge> parent = new(StringComparer.Ordinal);
            Queue<string> queue = new();
            queue.Enqueue(RootKey);
            HashSet<string> seen = new(StringComparer.Ordinal) { RootKey };

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                if (current == targetKey)
                {
                    List<DependencyEdge> path = new();
                    string cursor = targetKey;
                    while (parent.TryGetValue(cursor, out DependencyEdge? edge))
                    {
                        path.Insert(0, edge);
                        cursor = edge.From;
                    }

                    return path.Count > MaxChainDepth ? path.GetRange(path.Count - MaxChainDepth, MaxChainDepth) : path;
                }

                if (!Forward.TryGetValue(current, out List<DependencyEdge>? edges))
                {
                    continue;
                }

                foreach (DependencyEdge edge in edges)
                {
                    if (seen.Add(edge.To))
                    {
                        parent[edge.To] = edge;
                        queue.Enqueue(edge.To);
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 建边：根的直接依赖 + 每个节点的声明依赖。
        /// </summary>
        public void BuildEdges()
        {
            foreach (DirectSpec spec in Directs)
            {
                Link(RootKey, "package.json", spec.Name, spec.Range);
            }

            foreach (DependencyNode node in Nodes.Values)
            {
                foreach (KeyValuePair<string, string> dependency in node.Dependencies)
                {
                    Link(node.Key, node.Name, dependency.Key, dependency.Value);
                }
            }
        }

        /// <summary>
        /// 连一条边（解析失败只计数并记一条警告）。
        /// </summary>
        /// <param name="fromKey">依赖方节点键。</param>
        /// <param name="fromName">依赖方包名。</param>
        /// <param name="name">被依赖包名。</param>
        /// <param name="range">声明范围。</param>
        private void Link(string fromKey, string fromName, string name, string range)
        {
            DependencyNode? to = ResolveNode(name, range, fromKey);
            if (to is null || to.Key == fromKey)
            {
                UnresolvedCount++;
                return;
            }

            DependencyEdge edge = new(fromKey, fromName, to.Key, to.Name, to.Version, to.Path, range);

            if (!Forward.TryGetValue(fromKey, out List<DependencyEdge>? forward))
            {
                forward = new List<DependencyEdge>();
                Forward[fromKey] = forward;
            }

            forward.Add(edge);

            if (!ReverseEdges.TryGetValue(to.Key, out List<DependencyEdge>? reverse))
            {
                reverse = new List<DependencyEdge>();
                ReverseEdges[to.Key] = reverse;
            }

            reverse.Add(edge);
        }

        /// <summary>
        /// 登记一个节点（重名同路径只保留第一次）。
        /// </summary>
        /// <param name="node">节点。</param>
        public void AddNode(DependencyNode node)
        {
            if (Nodes.Count >= MaxNodes)
            {
                return;
            }

            Nodes[node.Key] = node;
            BySpec[node.Name + "@" + node.Version] = node.Key;
        }
    }

    /* ---------------------------------------------------------------------- */
    /* 载入：定位锁文件 + 缓存                                                  */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 载入图模型（带单条缓存）。
    /// </summary>
    /// <param name="path">项目目录 / 文件。</param>
    /// <returns>图模型。</returns>
    private static DependencyGraph GetGraph(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new HostMessageException("pages.depTree.errors.pathRequired");
        }

        string full = Path.GetFullPath(path.Trim());
        string dir = File.Exists(full) ? Path.GetDirectoryName(full) ?? full : full;
        if (!Directory.Exists(dir))
        {
            throw HostMessageException.With("pages.depTree.errors.dirMissing", "path", dir);
        }

        string? lockPath = FindLockFile(dir);
        if (lockPath is null)
        {
            throw new HostMessageException("pages.depTree.errors.noLock");
        }

        FileInfo info = new(lockPath);
        string key = string.Join('|', dir, lockPath, info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture), info.Length.ToString(CultureInfo.InvariantCulture));

        lock (CacheLock)
        {
            if (_cacheGraph is not null && string.Equals(_cacheKey, key, StringComparison.Ordinal))
            {
                return _cacheGraph;
            }
        }

        DependencyGraph graph = Load(dir, lockPath);

        lock (CacheLock)
        {
            _cacheKey = key;
            _cacheGraph = graph;
        }

        return graph;
    }

    /// <summary>
    /// 在目录里找锁文件（也接受 path 本身是某个锁文件）。
    /// </summary>
    /// <param name="dir">目录。</param>
    /// <returns>锁文件路径；找不到为 <see langword="null"/>。</returns>
    private static string? FindLockFile(string dir)
    {
        foreach (string name in LockFileNames)
        {
            string candidate = Path.Combine(dir, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 读取并解析锁文件。
    /// </summary>
    /// <param name="dir">项目目录。</param>
    /// <param name="lockPath">锁文件路径。</param>
    /// <returns>图模型。</returns>
    private static DependencyGraph Load(string dir, string lockPath)
    {
        FileInfo info = new(lockPath);
        if (info.Length > MaxLockBytes)
        {
            throw HostMessageException.With("pages.depTree.errors.tooLarge", "size", info.Length);
        }

        (string name, string version) = ReadProjectIdentity(dir);
        string fileName = Path.GetFileName(lockPath);

        DependencyGraph graph = fileName switch
        {
            "pnpm-lock.yaml" => LoadPnpm(dir, lockPath, name, version),
            "yarn.lock" => LoadYarn(dir, lockPath, name, version),
            _ => LoadNpmLock(dir, lockPath, name, version),
        };

        graph.BuildEdges();

        if (graph.UnresolvedCount > 0)
        {
            graph.Warnings.Add("unresolved:" + graph.UnresolvedCount.ToString(CultureInfo.InvariantCulture));
        }

        return graph;
    }

    /// <summary>
    /// 从 package.json 读项目名 / 版本 / 直接依赖。
    /// </summary>
    /// <param name="dir">项目目录。</param>
    /// <returns>项目名与版本。</returns>
    private static (string Name, string Version) ReadProjectIdentity(string dir)
    {
        string file = Path.Combine(dir, "package.json");
        if (!File.Exists(file))
        {
            return (Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)), string.Empty);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file), JsonOptions);
            JsonElement root = doc.RootElement;
            return (ReadString(root, "name"), ReadString(root, "version"));
        }
        catch (JsonException)
        {
            return (Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)), string.Empty);
        }
    }

    /// <summary>JSON 解析选项（允许注释与尾逗号：真实工程里这两种都出现过）。</summary>
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// 读 package.json 里四类直接依赖声明。
    /// </summary>
    /// <param name="dir">项目目录。</param>
    /// <returns>直接依赖列表。</returns>
    private static List<DirectSpec> ReadDirectSpecs(string dir)
    {
        List<DirectSpec> result = new();
        string file = Path.Combine(dir, "package.json");
        if (!File.Exists(file))
        {
            return result;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file), JsonOptions);
            foreach (string kind in new[] { "dependencies", "devDependencies", "peerDependencies", "optionalDependencies" })
            {
                if (!doc.RootElement.TryGetProperty(kind, out JsonElement section) || section.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (JsonProperty property in section.EnumerateObject())
                {
                    string range = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString() ?? string.Empty
                        : string.Empty;
                    result.Add(new DirectSpec(property.Name, range, kind));
                }
            }
        }
        catch (JsonException)
        {
            // package.json 坏了不影响读锁文件，直接忽略
        }

        return result;
    }

    /* ---------------------------------------------------------------------- */
    /* npm lock（v1 / v2 / v3）                                                */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 解析 <c>package-lock.json</c> / <c>npm-shrinkwrap.json</c>。
    /// </summary>
    /// <param name="dir">项目目录。</param>
    /// <param name="lockPath">锁文件路径。</param>
    /// <param name="projectName">项目名。</param>
    /// <param name="projectVersion">项目版本。</param>
    /// <returns>图模型。</returns>
    private static DependencyGraph LoadNpmLock(string dir, string lockPath, string projectName, string projectVersion)
    {
        DependencyGraph graph = new()
        {
            ProjectDir = dir,
            ProjectName = projectName,
            ProjectVersion = projectVersion,
            LockName = lockPath,
            LockKind = "npm",
        };

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(lockPath), JsonOptions);
        JsonElement root = doc.RootElement;
        int lockVersion = root.TryGetProperty("lockfileVersion", out JsonElement lv) && lv.ValueKind == JsonValueKind.Number
            ? lv.GetInt32()
            : 1;
        graph.LockVersion = lockVersion.ToString(CultureInfo.InvariantCulture);

        if (root.TryGetProperty("packages", out JsonElement packages) && packages.ValueKind == JsonValueKind.Object)
        {
            // v2 / v3：路径键 + 自带 name
            foreach (JsonProperty entry in packages.EnumerateObject())
            {
                if (entry.Name.Length == 0)
                {
                    // "" 是根包，依赖由 ReadDirectSpecs 提供
                    continue;
                }

                if (entry.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string path = NormalizePath(entry.Name);
                string name = ReadString(entry.Value, "name");
                if (name.Length == 0)
                {
                    name = NameFromPath(path);
                }

                string version = ReadString(entry.Value, "version");
                if (version.Length == 0)
                {
                    // link: 条目（workspace 软链）没有 version：跳过，最多记 20 条免得刷屏
                    graph.LinkSkipped++;
                    if (graph.LinkSkipped <= 20)
                    {
                        graph.Warnings.Add("link:" + path);
                    }

                    continue;
                }

                graph.AddNode(new DependencyNode(
                    path,
                    name,
                    version,
                    path,
                    KindOf(entry.Value),
                    ReadDependencies(entry.Value)));
            }
        }
        else if (root.TryGetProperty("dependencies", out JsonElement legacy) && legacy.ValueKind == JsonValueKind.Object)
        {
            // v1：嵌套 dependencies
            WalkLegacy(legacy, string.Empty, graph);
        }

        graph.Directs.AddRange(ReadDirectSpecs(dir));
        return graph;
    }

    /// <summary>
    /// 递归展开 v1 锁的嵌套 <c>dependencies</c>。
    /// </summary>
    /// <param name="section">当前层的 dependencies 对象。</param>
    /// <param name="parentPath">父级安装路径（根为空串）。</param>
    /// <param name="graph">图模型。</param>
    private static void WalkLegacy(JsonElement section, string parentPath, DependencyGraph graph)
    {
        foreach (JsonProperty entry in section.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string path = parentPath.Length == 0
                ? "node_modules/" + entry.Name
                : parentPath + "/node_modules/" + entry.Name;

            string version = ReadString(entry.Value, "version");
            if (version.Length > 0)
            {
                graph.AddNode(new DependencyNode(
                    path,
                    entry.Name,
                    version,
                    path,
                    KindOf(entry.Value),
                    ReadDependencies(entry.Value)));
            }

            if (entry.Value.TryGetProperty("dependencies", out JsonElement nested) && nested.ValueKind == JsonValueKind.Object)
            {
                WalkLegacy(nested, path, graph);
            }
        }
    }

    /// <summary>
    /// 把锁文件里的路径键规范化（<c>\</c> → <c>/</c>，去掉末尾斜杠）。
    /// </summary>
    /// <param name="path">路径键。</param>
    /// <returns>规范化结果。</returns>
    private static string NormalizePath(string path) => path.Replace('\\', '/').TrimEnd('/');

    /// <summary>
    /// 从 <c>node_modules/.../node_modules/name</c> 里取包名（含 scope）。
    /// </summary>
    /// <param name="path">安装路径。</param>
    /// <returns>包名。</returns>
    private static string NameFromPath(string path)
    {
        int cut = path.LastIndexOf("node_modules/", StringComparison.Ordinal);
        if (cut < 0)
        {
            return path;
        }

        string tail = path[(cut + "node_modules/".Length)..];
        int slash = tail.IndexOf('/', StringComparison.Ordinal);
        if (tail.StartsWith('@') && slash > 0)
        {
            int second = tail.IndexOf('/', slash + 1);
            return second > 0 ? tail[..second] : tail;
        }

        return slash > 0 ? tail[..slash] : tail;
    }

    /// <summary>
    /// 读 node 的 kind（npm v2/v3 用 <c>dev</c> / <c>optional</c> / <c>peer</c> 布尔位）。
    /// </summary>
    /// <param name="element">条目对象。</param>
    /// <returns>kind。</returns>
    private static string KindOf(JsonElement element)
    {
        if (element.TryGetProperty("dev", out JsonElement dev) && dev.ValueKind == JsonValueKind.True)
        {
            return "dev";
        }

        if (element.TryGetProperty("optional", out JsonElement optional) && optional.ValueKind == JsonValueKind.True)
        {
            return "optional";
        }

        if (element.TryGetProperty("peer", out JsonElement peer) && peer.ValueKind == JsonValueKind.True)
        {
            return "peer";
        }

        return "prod";
    }

    /// <summary>
    /// 读条目的 dependencies（含 optionalDependencies，二者在「谁引入的」这件事上等价）。
    /// </summary>
    /// <param name="element">条目对象。</param>
    /// <returns>名字 → 范围。</returns>
    private static Dictionary<string, string> ReadDependencies(JsonElement element)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (string section in new[] { "dependencies", "optionalDependencies" })
        {
            if (!element.TryGetProperty(section, out JsonElement deps) || deps.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (JsonProperty dep in deps.EnumerateObject())
            {
                result[dep.Name] = dep.Value.ValueKind == JsonValueKind.String ? dep.Value.GetString() ?? string.Empty : string.Empty;
            }
        }

        return result;
    }

    /// <summary>
    /// 安全读字符串属性。
    /// </summary>
    /// <param name="element">对象。</param>
    /// <param name="name">属性名。</param>
    /// <returns>值；不存在或非字符串为空串。</returns>
    private static string ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    /* ---------------------------------------------------------------------- */
    /* pnpm lock                                                               */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 解析 <c>pnpm-lock.yaml</c>（行式解析，不引 YAML 库）。
    /// </summary>
    /// <param name="dir">项目目录。</param>
    /// <param name="lockPath">锁文件路径。</param>
    /// <param name="projectName">项目名。</param>
    /// <param name="projectVersion">项目版本。</param>
    /// <returns>图模型。</returns>
    private static DependencyGraph LoadPnpm(string dir, string lockPath, string projectName, string projectVersion)
    {
        DependencyGraph graph = new()
        {
            ProjectDir = dir,
            ProjectName = projectName,
            ProjectVersion = projectVersion,
            LockName = lockPath,
            LockKind = "pnpm",
        };

        string[] lines = File.ReadAllLines(lockPath);
        int index = 0;

        // 头部：lockfileVersion
        for (; index < lines.Length; index++)
        {
            string trimmed = lines[index].Trim();
            if (trimmed.StartsWith("lockfileVersion:", StringComparison.Ordinal))
            {
                graph.LockVersion = trimmed["lockfileVersion:".Length..].Trim().Trim('\'', '"');
                break;
            }
        }

        // packages: 段
        for (index = 0; index < lines.Length; index++)
        {
            if (string.Equals(lines[index].Trim(), "packages:", StringComparison.Ordinal) && Indent(lines[index]) == 0)
            {
                index++;
                break;
            }
        }

        string? currentKey = null;
        string currentName = string.Empty;
        string currentVersion = string.Empty;
        string currentKind = "prod";
        Dictionary<string, string> currentDeps = new(StringComparer.Ordinal);
        bool inDependencies = false;

        for (; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            int indent = Indent(line);
            if (indent == 0)
            {
                // 离开 packages 段
                break;
            }

            if (indent == 2 && line.TrimEnd().EndsWith(':'))
            {
                if (currentKey is not null)
                {
                    FlushPnpmNode(graph, currentKey, currentName, currentVersion, currentKind, currentDeps);
                }

                currentKey = line.Trim().TrimEnd(':');
                (currentName, currentVersion) = SplitPnpmKey(currentKey);
                currentKind = "prod";
                currentDeps = new Dictionary<string, string>(StringComparer.Ordinal);
                inDependencies = false;
                continue;
            }

            if (currentKey is null)
            {
                continue;
            }

            if (indent == 4)
            {
                string trimmed = line.Trim();
                inDependencies = false;

                if (trimmed.StartsWith("dependencies:", StringComparison.Ordinal))
                {
                    inDependencies = true;
                }
                else if (trimmed.StartsWith("dev:", StringComparison.Ordinal) && trimmed.Contains("true", StringComparison.Ordinal))
                {
                    currentKind = "dev";
                }
                else if (trimmed.StartsWith("optional:", StringComparison.Ordinal) && trimmed.Contains("true", StringComparison.Ordinal))
                {
                    currentKind = "optional";
                }

                continue;
            }

            if (indent >= 6 && inDependencies)
            {
                (string depName, string depVersion) = SplitYamlPair(line.Trim());
                if (depName.Length > 0)
                {
                    currentDeps[depName] = depVersion;
                }
            }
        }

        if (currentKey is not null)
        {
            FlushPnpmNode(graph, currentKey, currentName, currentVersion, currentKind, currentDeps);
        }

        // pnpm 的直接依赖在 importers 段；用 package.json 更稳（v9 的 importers 结构差异较大）
        graph.Directs.AddRange(ReadDirectSpecs(dir));

        // pnpm 的依赖值是版本号，BySpec 里补 name@version 已在 AddNode 里做过
        return graph;
    }

    /// <summary>
    /// 收尾一个 pnpm 包块。
    /// </summary>
    /// <param name="graph">图模型。</param>
    /// <param name="key">块键。</param>
    /// <param name="name">包名。</param>
    /// <param name="version">版本。</param>
    /// <param name="kind">kind。</param>
    /// <param name="deps">声明依赖。</param>
    private static void FlushPnpmNode(
        DependencyGraph graph,
        string key,
        string name,
        string version,
        string kind,
        Dictionary<string, string> deps)
    {
        if (name.Length == 0 || version.Length == 0)
        {
            return;
        }

        string nodeKey = name + "@" + version;
        graph.AddNode(new DependencyNode(nodeKey, name, version, key, kind, new Dictionary<string, string>(deps, StringComparer.Ordinal)));
    }

    /// <summary>
    /// 把 <c>/@scope/name@1.2.3(peer@2.0.0)</c> 拆成名字与版本。
    /// </summary>
    /// <param name="key">包块键。</param>
    /// <returns>名字与版本。</returns>
    private static (string Name, string Version) SplitPnpmKey(string key)
    {
        string text = key.Trim().Trim('\'', '"');
        if (text.StartsWith('/'))
        {
            text = text[1..];
        }

        int peer = text.IndexOf('(', StringComparison.Ordinal);
        if (peer > 0)
        {
            text = text[..peer];
        }

        int at = text.LastIndexOf('@');
        if (at <= 0)
        {
            return (text, string.Empty);
        }

        return (text[..at], text[(at + 1)..]);
    }

    /// <summary>
    /// 拆 <c>name: value</c> 或 <c>"name": value</c>。
    /// </summary>
    /// <param name="line">去掉缩进的行。</param>
    /// <returns>名字与值。</returns>
    private static (string Name, string Value) SplitYamlPair(string line)
    {
        int colon = line.IndexOf(':');
        if (colon <= 0)
        {
            return (string.Empty, string.Empty);
        }

        string name = line[..colon].Trim().Trim('\'', '"');
        string value = line[(colon + 1)..].Trim().Trim('\'', '"');
        return (name, value);
    }

    /* ---------------------------------------------------------------------- */
    /* yarn lock（v1 / berry）                                                 */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 解析 <c>yarn.lock</c>（v1 与 berry 两种写法）。
    /// </summary>
    /// <param name="dir">项目目录。</param>
    /// <param name="lockPath">锁文件路径。</param>
    /// <param name="projectName">项目名。</param>
    /// <param name="projectVersion">项目版本。</param>
    /// <returns>图模型。</returns>
    private static DependencyGraph LoadYarn(string dir, string lockPath, string projectName, string projectVersion)
    {
        DependencyGraph graph = new()
        {
            ProjectDir = dir,
            ProjectName = projectName,
            ProjectVersion = projectVersion,
            LockName = lockPath,
            LockKind = "yarn",
        };

        string[] lines = File.ReadAllLines(lockPath);
        bool berry = lines.Any(line => line.StartsWith("__metadata:", StringComparison.Ordinal));
        graph.LockVersion = berry ? "berry" : "1";

        string currentName = string.Empty;
        List<string> specKeys = new();
        string? blockVersion = null;
        Dictionary<string, string> deps = new(StringComparer.Ordinal);
        bool inDependencies = false;

        void Flush()
        {
            if (blockVersion is null || currentName.Length == 0)
            {
                return;
            }

            string nodeKey = currentName + "@" + blockVersion;
            graph.AddNode(new DependencyNode(
                nodeKey,
                currentName,
                blockVersion,
                nodeKey,
                "prod",
                new Dictionary<string, string>(deps, StringComparer.Ordinal)));

            foreach (string spec in specKeys)
            {
                graph.BySpec[spec] = nodeKey;
            }
        }

        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("__metadata:", StringComparison.Ordinal))
            {
                continue;
            }

            if (Indent(line) == 0 && line.TrimEnd().EndsWith(':'))
            {
                Flush();

                specKeys = new List<string>();
                blockVersion = null;
                deps = new Dictionary<string, string>(StringComparer.Ordinal);
                inDependencies = false;

                foreach (string piece in line.Trim().TrimEnd(':').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    string spec = piece.Trim('\'', '"');
                    (string name, string range) = SplitYarnSpec(spec);
                    if (name.Length == 0)
                    {
                        continue;
                    }

                    currentName = name;
                    specKeys.Add(name + "@" + range);
                    if (range.StartsWith("npm:", StringComparison.Ordinal))
                    {
                        specKeys.Add(name + "@" + range["npm:".Length..]);
                    }
                }

                continue;
            }

            string trimmed = line.Trim();
            int indent = Indent(line);

            if (indent == 2)
            {
                inDependencies = false;

                if (trimmed.StartsWith("version", StringComparison.Ordinal))
                {
                    blockVersion = trimmed.StartsWith("version \"", StringComparison.Ordinal)
                        ? trimmed["version \"".Length..].TrimEnd('"')
                        : SplitYamlPair(trimmed).Value;
                    continue;
                }

                if (trimmed.StartsWith("dependencies:", StringComparison.Ordinal) ||
                    trimmed.StartsWith("optionalDependencies:", StringComparison.Ordinal))
                {
                    inDependencies = true;
                }

                continue;
            }

            if (inDependencies && indent >= 4)
            {
                (string depName, string depValue) = trimmed.Contains(": ", StringComparison.Ordinal) || trimmed.EndsWith(':')
                    ? SplitYamlPair(trimmed)
                    : SplitYarnV1Pair(trimmed);

                if (depName.Length > 0 && depValue.Length > 0)
                {
                    deps[depName] = depValue;
                }
            }
        }

        Flush();
        graph.Directs.AddRange(ReadDirectSpecs(dir));
        return graph;
    }

    /// <summary>
    /// 拆 yarn 的 <c>name@range</c>（range 里可能含 <c>@</c> 之后的 <c>npm:</c> 前缀）。
    /// </summary>
    /// <param name="spec">规格。</param>
    /// <returns>名字与范围。</returns>
    private static (string Name, string Range) SplitYarnSpec(string spec)
    {
        int at = spec.LastIndexOf('@');
        if (at <= 0)
        {
            return (spec, string.Empty);
        }

        return (spec[..at], spec[(at + 1)..]);
    }

    /// <summary>
    /// 拆 yarn v1 的 <c>name "range"</c> 行。
    /// </summary>
    /// <param name="line">已去缩进的行。</param>
    /// <returns>名字与范围。</returns>
    private static (string Name, string Range) SplitYarnV1Pair(string line)
    {
        int quote = line.IndexOf('"');
        if (quote <= 0)
        {
            return (string.Empty, string.Empty);
        }

        string name = line[..quote].Trim().Trim('\'', '"');
        string value = line[quote..].Trim().Trim('"');
        return (name, value);
    }

    /// <summary>
    /// 行首缩进（空格数；tab 记 2）。
    /// </summary>
    /// <param name="line">行。</param>
    /// <returns>缩进宽度。</returns>
    private static int Indent(string line)
    {
        int width = 0;
        foreach (char ch in line)
        {
            if (ch == ' ')
            {
                width++;
            }
            else if (ch == '\t')
            {
                width += 2;
            }
            else
            {
                break;
            }
        }

        return width;
    }
}

/* -------------------------------------------------------------------------- */
/* DTO                                                                        */
/* -------------------------------------------------------------------------- */

/// <summary>
/// 依赖审计结果。
/// </summary>
/// <param name="ProjectDir">项目目录。</param>
/// <param name="ProjectName">项目名。</param>
/// <param name="ProjectVersion">项目版本。</param>
/// <param name="LockFile">锁文件完整路径。</param>
/// <param name="LockKind">锁文件类型（npm / pnpm / yarn）。</param>
/// <param name="LockVersion">锁文件版本描述。</param>
/// <param name="NodeCount">已安装条目数。</param>
/// <param name="UniqueNameCount">去重后的包名数。</param>
/// <param name="DuplicateNameCount">存在多个版本的包数。</param>
/// <param name="DirectCount">直接依赖数。</param>
/// <param name="DevDirectCount">直接依赖中 dev 的数量。</param>
/// <param name="MissingCount">声明了但锁里没有的直接依赖数。</param>
/// <param name="UnreachableCount">锁里存在但从根不可达的条目数（脏条目）。</param>
/// <param name="UnreachableSample">不可达条目样例。</param>
/// <param name="EdgeCount">依赖边数。</param>
/// <param name="UnresolvedCount">解析不到的依赖声明数。</param>
/// <param name="Direct">直接依赖明细。</param>
/// <param name="Duplicates">重复包明细。</param>
/// <param name="Warnings">警告（<c>label:value</c> 形式，前端翻译）。</param>
/// <param name="ElapsedMs">耗时（毫秒）。</param>
public sealed record DependencyTreeResult(
    string ProjectDir,
    string ProjectName,
    string ProjectVersion,
    string LockFile,
    string LockKind,
    string LockVersion,
    int NodeCount,
    int UniqueNameCount,
    int DuplicateNameCount,
    int DirectCount,
    int DevDirectCount,
    int MissingCount,
    int UnreachableCount,
    IReadOnlyList<string> UnreachableSample,
    int EdgeCount,
    int UnresolvedCount,
    IReadOnlyList<DirectDependency> Direct,
    IReadOnlyList<DuplicatePackage> Duplicates,
    IReadOnlyList<string> Warnings,
    long ElapsedMs);

/// <summary>
/// 一条直接依赖。
/// </summary>
/// <param name="Name">包名。</param>
/// <param name="Range">声明范围。</param>
/// <param name="Kind">声明所在字段。</param>
/// <param name="ResolvedVersion">锁里解析到的版本（空 = 没装）。</param>
/// <param name="ResolvedPath">锁里的路径。</param>
/// <param name="Dev">是否 dev 依赖。</param>
public sealed record DirectDependency(
    string Name,
    string Range,
    string Kind,
    string ResolvedVersion,
    string ResolvedPath,
    bool Dev);

/// <summary>
/// 一个重复包（同名字多版本）。
/// </summary>
/// <param name="Name">包名。</param>
/// <param name="VersionCount">版本数。</param>
/// <param name="TotalCount">条目总数。</param>
/// <param name="Versions">各版本明细。</param>
public sealed record DuplicatePackage(
    string Name,
    int VersionCount,
    int TotalCount,
    IReadOnlyList<PackageOccurrence> Versions);

/// <summary>
/// 某个版本的一次安装。
/// </summary>
/// <param name="Version">版本。</param>
/// <param name="Count">该版本的条目数。</param>
/// <param name="Path">示例安装路径。</param>
/// <param name="Kind">prod / dev / optional / peer。</param>
/// <param name="RequiredByCount">被多少个包依赖。</param>
/// <param name="RequiredBySample">依赖它的包名样例。</param>
public sealed record PackageOccurrence(
    string Version,
    int Count,
    string Path,
    string Kind,
    int RequiredByCount,
    IReadOnlyList<string> RequiredBySample);

/// <summary>
/// 引入链反查结果。
/// </summary>
/// <param name="PackageName">查询的包名。</param>
/// <param name="OccurrenceCount">安装条目数。</param>
/// <param name="ChainCount">链数（按版本去重）。</param>
/// <param name="Chains">链明细。</param>
public sealed record DependencyExplainResult(
    string PackageName,
    int OccurrenceCount,
    int ChainCount,
    IReadOnlyList<DependencyChain> Chains);

/// <summary>
/// 一条从根到目标包的链。
/// </summary>
/// <param name="Version">目标版本。</param>
/// <param name="Path">目标安装路径。</param>
/// <param name="Steps">从根往下每一步。</param>
public sealed record DependencyChain(
    string Version,
    string Path,
    IReadOnlyList<ChainStep> Steps);

/// <summary>
/// 链上的一步。
/// </summary>
/// <param name="Name">包名。</param>
/// <param name="Version">版本。</param>
/// <param name="Range">上一级声明的范围。</param>
/// <param name="Path">安装路径。</param>
public sealed record ChainStep(string Name, string Version, string Range, string Path);
