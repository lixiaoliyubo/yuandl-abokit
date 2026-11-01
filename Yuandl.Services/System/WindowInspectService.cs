// 【模块】Yuandl.Services/System/WindowInspectService.cs
// 【前端入口】经宿主桥接 NativeBridge.WindowSpy 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Yuandl.Platform.Windows;

namespace Yuandl.Services.SystemInfo;

/// <summary>
/// 窗口探测器（#49，Spy++ 简版）：枚举顶层窗口、展开控件树、解析样式位。
/// </summary>
/// <remarks>
/// <para>
/// <b>只读</b>：全程不做 <c>SetWindowLong</c> / <c>SendMessage</c> —— 一旦给别的进程的窗口
/// 改样式或发消息，轻则界面错乱，重则让对方进程崩掉，这不是「探器」该干的事。
/// </para>
/// <para>
/// 🔴 <b>子窗口用 <c>GW_CHILD</c> + <c>GW_HWNDNEXT</c> 逐层走，不用 <c>EnumChildWindows</c></b>：
/// 后者会把所有后代拍平返回，拿不到层级；而「控件在哪一层容器里」正是排查布局问题时
/// 最关键的信息。
/// </para>
/// <para>
/// <b>跨位数/跨权限</b>：UIPI 限制下对管理员进程的窗口仍能读到标题、类名、矩形与 PID
/// （这些是窗口管理器层面的信息），但取不到进程路径与启动时间 —— 这类字段允许为空。
/// </para>
/// <para>
/// <b>上限</b>：一次展开最多 <see cref="MaxNodes"/> 个节点。某些 Electron 应用的
/// 无障碍层能挂上万个子窗口，全量展开会卡死 UI 线程。
/// </para>
/// </remarks>
public static class WindowInspectService
{
    /// <summary>
    /// 一次展开的最大节点数。
    /// </summary>
    public const int MaxNodes = 500;

    /// <summary>
    /// 顶层窗口枚举的常见「噪声」类名（IME、输入法、隐形消息窗）。
    /// </summary>
    private static readonly HashSet<string> NoiseClasses = new(StringComparer.Ordinal)
    {
        "IME",
        "MSCTFIME UI",
        "Default IME",
        "GDI+ Hook Window Class",
    };

    /// <summary>
    /// 枚举顶层窗口。
    /// </summary>
    /// <param name="includeInvisible">是否包含不可见窗口（默认排除，Spy++ 默认也排除）。</param>
    /// <param name="includeNoise">是否包含 IME / 钩子类噪声窗口。</param>
    /// <returns>窗口列表（按 Z 序，即前台在前）。</returns>
    public static IReadOnlyList<WindowNodeInfo> ListTopLevel(bool includeInvisible, bool includeNoise)
    {
        var result = new List<WindowNodeInfo>(128);
        var processNames = new Dictionary<int, string>();

        Win32Api.EnumWindows(
            (hwnd, _) =>
            {
                WindowNodeInfo node = BuildNode(hwnd, 0, processNames);
                if (!includeInvisible && !node.Visible)
                {
                    return true;
                }

                if (!includeNoise && NoiseClasses.Contains(node.ClassName))
                {
                    return true;
                }

                result.Add(node);
                return true;
            },
            0);

        return result;
    }

    /// <summary>
    /// 取单个窗口的详情。
    /// </summary>
    /// <param name="handle">窗口句柄。</param>
    /// <returns>详情；句柄已失效时返回 <see langword="null"/>。</returns>
    public static WindowDetailInfo? Inspect(long handle)
    {
        nint hwnd = ToHandle(handle);
        if (hwnd == nint.Zero || !Win32Api.IsWindow(hwnd))
        {
            return null;
        }

        int pid = GetProcessId(hwnd);
        (int x, int y, int width, int height) = GetBounds(hwnd);
        long style = (long)Win32Api.GetWindowLong(hwnd, Win32Api.GetWindowLongValue.Style);
        long exStyle = (long)Win32Api.GetWindowLong(hwnd, Win32Api.GetWindowLongValue.ExStyle);
        long controlId = (long)Win32Api.GetWindowLong(hwnd, Win32Api.GetWindowLongValue.Id);

        (string processPath, DateTimeOffset? startTime) = GetProcessInfo(pid);
        nint parent = Win32Api.GetParent(hwnd);
        nint owner = Win32Api.GetWindowOwner(hwnd);
        nint root = Win32Api.GetAncestor(hwnd, 2);

        return new WindowDetailInfo(
            handle,
            Win32Api.SafeGetWindowText(hwnd),
            Win32Api.SafeGetClassName(hwnd),
            pid,
            GetProcessName(pid, null),
            (int)Win32Api.GetWindowThreadProcessId(hwnd, out _),
            Win32Api.IsWindowVisible(hwnd),
            Win32Api.IsWindowEnabled(hwnd),
            owner,
            parent,
            root,
            (int)controlId,
            "0x" + style.ToString("X8", CultureInfo.InvariantCulture),
            "0x" + exStyle.ToString("X8", CultureInfo.InvariantCulture),
            DescribeStyle(style, exStyle),
            x,
            y,
            width,
            height,
            Win32Api.IsZoomed(hwnd),
            processPath,
            startTime,
            CountDirectChildren(hwnd),
            GetDepth(hwnd));
    }

    /// <summary>
    /// 展开某窗口的后代（深度优先，先序）。
    /// </summary>
    /// <param name="handle">根窗口句柄。</param>
    /// <param name="maxDepth">最大深度（1 = 只列直接子窗口）。</param>
    /// <returns>节点列表；超过 <see cref="MaxNodes"/> 时截断并在末条之后停止。</returns>
    public static IReadOnlyList<WindowNodeInfo> ListDescendants(long handle, int maxDepth)
    {
        nint root = ToHandle(handle);
        if (root == nint.Zero || !Win32Api.IsWindow(root))
        {
            return [];
        }

        var result = new List<WindowNodeInfo>(64);
        var processNames = new Dictionary<int, string>();
        int depthLimit = Math.Clamp(maxDepth, 1, 32);
        Walk(root, 1, depthLimit, result, processNames);
        return result;
    }

    /// <summary>
    /// 取屏幕坐标处的窗口（穿透到最内层子窗口）。
    /// </summary>
    /// <param name="x">屏幕 X（物理像素）。</param>
    /// <param name="y">屏幕 Y（物理像素）。</param>
    /// <returns>窗口节点；坐标处没有窗口时 <see langword="null"/>。</returns>
    public static WindowNodeInfo? FromPoint(int x, int y)
    {
        var point = new Win32Api.PointInter { X = x, Y = y };
        nint hwnd = Win32Api.WindowFromPoint(point);
        if (hwnd == nint.Zero)
        {
            return null;
        }

        return BuildNode(hwnd, 0, new Dictionary<int, string>());
    }

    /// <summary>
    /// 取当前鼠标位置下的窗口。
    /// </summary>
    /// <returns>窗口节点；取不到时为 <see langword="null"/>。</returns>
    public static WindowNodeInfo? FromCursor()
    {
        if (!Win32Api.GetCursorPos(out Win32Api.PointInter point))
        {
            return null;
        }

        return FromPoint(point.X, point.Y);
    }

    /// <summary>
    /// 深度优先遍历后代。
    /// </summary>
    /// <param name="parent">父窗口。</param>
    /// <param name="depth">当前深度（从 1 开始）。</param>
    /// <param name="depthLimit">深度上限。</param>
    /// <param name="sink">结果收集器。</param>
    /// <param name="processNames">进程名缓存（同一批共享）。</param>
    private static void Walk(
        nint parent,
        int depth,
        int depthLimit,
        List<WindowNodeInfo> sink,
        Dictionary<int, string> processNames)
    {
        if (depth > depthLimit)
        {
            return;
        }

        for (nint child = Win32Api.GetWindow(parent, Win32Api.GetWindowCommands.GW_CHILD);
             child != nint.Zero;
             child = Win32Api.GetWindow(child, Win32Api.GetWindowCommands.GW_HWNDNEXT))
        {
            if (sink.Count >= MaxNodes)
            {
                return;
            }

            sink.Add(BuildNode(child, depth, processNames));
            Walk(child, depth + 1, depthLimit, sink, processNames);

            if (sink.Count >= MaxNodes)
            {
                return;
            }
        }
    }

    /// <summary>
    /// 按窗口句柄构造节点。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="depth">层级（顶层为 0）。</param>
    /// <param name="processNames">进程名缓存。</param>
    /// <returns>节点信息（含标题、类名、矩形与直接子窗口数）。</returns>
    private static WindowNodeInfo BuildNode(nint hwnd, int depth, Dictionary<int, string> processNames)
    {
        int pid = GetProcessId(hwnd);
        (int x, int y, int width, int height) = GetBounds(hwnd);

        return new WindowNodeInfo(
            (long)hwnd,
            Win32Api.SafeGetWindowText(hwnd),
            Win32Api.SafeGetClassName(hwnd),
            pid,
            GetProcessName(pid, processNames),
            Win32Api.IsWindowVisible(hwnd),
            Win32Api.IsWindowEnabled(hwnd),
            x,
            y,
            width,
            height,
            depth,
            CountDirectChildren(hwnd));
    }

    /// <summary>
    /// 取窗口所属进程 Id。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <returns>进程 Id；失败返回 0。</returns>
    private static int GetProcessId(nint hwnd)
    {
        _ = Win32Api.GetWindowThreadProcessId(hwnd, out int pid);
        return pid;
    }

    /// <summary>
    /// 取窗口矩形（屏幕坐标）；失败时回全 0。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <returns>屏幕坐标下的左上角 X / Y 与宽高（像素）；失败时全为 0。</returns>
    private static (int X, int Y, int Width, int Height) GetBounds(nint hwnd)
    {
        if (!Win32Api.GetWindowRect(hwnd, out Win32Api.RECT rect))
        {
            return (0, 0, 0, 0);
        }

        return (rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    /// <summary>
    /// 取进程名（带缓存；权限不足时回 <c>pid:xxxx</c> 形式）。
    /// </summary>
    /// <param name="pid">进程 Id。</param>
    /// <param name="cache">缓存（可空）。</param>
    /// <returns>进程名；进程不存在或权限不足时为空串。</returns>
    private static string GetProcessName(int pid, Dictionary<int, string>? cache)
    {
        if (pid <= 0)
        {
            return string.Empty;
        }

        if (cache is not null && cache.TryGetValue(pid, out string? cached))
        {
            return cached;
        }

        string name;
        try
        {
            using Process process = Process.GetProcessById(pid);
            name = process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            name = string.Empty;
        }

        // 🔴 不用 C# 14 的 cache?[pid] = name（空条件赋值）：
        // CI 的 build@dotnet 插件是 .NET 8 SDK（C# 12），不认识该语法（CS0131）
        if (cache is not null)
        {
            cache[pid] = name;
        }
        return name;
    }

    /// <summary>
    /// 取进程可执行文件路径与启动时间（权限不足时回空）。
    /// </summary>
    /// <param name="pid">进程 Id。</param>
    /// <returns>可执行文件路径（取不到为空串）与 UTC 启动时间（取不到为 <see langword="null"/>）。</returns>
    private static (string Path, DateTimeOffset? StartTime) GetProcessInfo(int pid)
    {
        if (pid <= 0)
        {
            return (string.Empty, null);
        }

        try
        {
            using Process process = Process.GetProcessById(pid);
            string path = process.MainModule?.FileName ?? string.Empty;
            DateTimeOffset? start = null;
            try
            {
                start = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                start = null;
            }

            return (path, start);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (string.Empty, null);
        }
    }

    /// <summary>
    /// 统计直接子窗口数量。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <returns>直接子窗口数，上限 9999。</returns>
    private static int CountDirectChildren(nint hwnd)
    {
        int count = 0;
        for (nint child = Win32Api.GetWindow(hwnd, Win32Api.GetWindowCommands.GW_CHILD);
             child != nint.Zero;
             child = Win32Api.GetWindow(child, Win32Api.GetWindowCommands.GW_HWNDNEXT))
        {
            count++;
            if (count >= 9999)
            {
                break;
            }
        }

        return count;
    }

    /// <summary>
    /// 取窗口层级（顶层 = 0）。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <returns>向上追溯到无父窗口为止的层数，上限 64。</returns>
    private static int GetDepth(nint hwnd)
    {
        int depth = 0;
        nint current = hwnd;
        while (true)
        {
            nint parent = Win32Api.GetParent(current);
            if (parent == nint.Zero)
            {
                return depth;
            }

            depth++;
            current = parent;
            if (depth > 64)
            {
                return depth;
            }
        }
    }

    /// <summary>
    /// 把样式位翻译成可读标志名。
    /// </summary>
    /// <param name="style">窗口样式（GWL_STYLE）。</param>
    /// <param name="exStyle">扩展样式（GWL_EXSTYLE）。</param>
    /// <returns>命中的样式标志名列表，未命中任何位时为空列表。</returns>
    private static IReadOnlyList<string> DescribeStyle(long style, long exStyle)
    {
        var flags = new List<string>(16);

        // WS_*（各标志位含义见 winuser.h）
        AddFlag(flags, style, 0x80000000, "WS_POPUP");
        AddFlag(flags, style, 0x40000000, "WS_CHILD");
        AddFlag(flags, style, 0x20000000, "WS_MINIMIZE");
        AddFlag(flags, style, 0x10000000, "WS_VISIBLE");
        AddFlag(flags, style, 0x08000000, "WS_DISABLED");
        AddFlag(flags, style, 0x04000000, "WS_CLIPSIBLINGS");
        AddFlag(flags, style, 0x02000000, "WS_CLIPCHILDREN");
        AddFlag(flags, style, 0x01000000, "WS_MAXIMIZE");
        AddFlag(flags, style, 0x00800000, "WS_BORDER");
        AddFlag(flags, style, 0x00400000, "WS_DLGFRAME");
        AddFlag(flags, style, 0x00200000, "WS_VSCROLL");
        AddFlag(flags, style, 0x00100000, "WS_HSCROLL");
        AddFlag(flags, style, 0x00080000, "WS_SYSMENU");
        AddFlag(flags, style, 0x00040000, "WS_THICKFRAME");
        AddFlag(flags, style, 0x00020000, "WS_GROUP");
        AddFlag(flags, style, 0x00010000, "WS_TABSTOP");

        // WS_EX_*
        AddFlag(flags, exStyle, 0x00000100, "WS_EX_WINDOWEDGE");
        AddFlag(flags, exStyle, 0x00000200, "WS_EX_CLIENTEDGE");
        AddFlag(flags, exStyle, 0x00000008, "WS_EX_TOPMOST");
        AddFlag(flags, exStyle, 0x00000020, "WS_EX_TRANSPARENT");
        AddFlag(flags, exStyle, 0x00000080, "WS_EX_TOOLWINDOW");
        AddFlag(flags, exStyle, 0x00040000, "WS_EX_APPWINDOW");
        AddFlag(flags, exStyle, 0x00080000, "WS_EX_LAYERED");
        AddFlag(flags, exStyle, 0x08000000, "WS_EX_NOACTIVATE");

        return flags;
    }

    /// <summary>
    /// 位命中则追加标志名。
    /// </summary>
    /// <param name="flags">结果列表。</param>
    /// <param name="value">样式值。</param>
    /// <param name="bit">标志位。</param>
    /// <param name="name">标志名。</param>
    private static void AddFlag(List<string> flags, long value, long bit, string name)
    {
        if ((value & bit) == bit)
        {
            flags.Add(name);
        }
    }

    /// <summary>
    /// 长整型句柄 → 原生句柄。
    /// </summary>
    /// <param name="handle">前端传来的句柄数值。</param>
    /// <returns>可直接传给 Win32 API 的原生句柄。</returns>
    private static nint ToHandle(long handle) => unchecked((nint)handle);
}

/// <summary>
/// 窗口节点（列表 / 树用）。
/// </summary>
/// <param name="Handle">窗口句柄（前端按 <see cref="long"/> 传递，避免 JS 精度问题）。</param>
/// <param name="Title">标题。</param>
/// <param name="ClassName">类名。</param>
/// <param name="ProcessId">进程 Id。</param>
/// <param name="ProcessName">进程名。</param>
/// <param name="Visible">是否可见。</param>
/// <param name="Enabled">是否可交互（非 <c>WS_DISABLED</c>）。</param>
/// <param name="X">屏幕坐标 X。</param>
/// <param name="Y">屏幕坐标 Y。</param>
/// <param name="Width">宽。</param>
/// <param name="Height">高。</param>
/// <param name="Depth">层级（顶层 0，子窗口从 1 开始）。</param>
/// <param name="ChildCount">直接子窗口数。</param>
public sealed record WindowNodeInfo(
    long Handle,
    string Title,
    string ClassName,
    int ProcessId,
    string ProcessName,
    bool Visible,
    bool Enabled,
    int X,
    int Y,
    int Width,
    int Height,
    int Depth,
    int ChildCount);

/// <summary>
/// 单窗口详情。
/// </summary>
/// <param name="Handle">窗口句柄。</param>
/// <param name="Title">标题。</param>
/// <param name="ClassName">类名。</param>
/// <param name="ProcessId">进程 Id。</param>
/// <param name="ProcessName">进程名。</param>
/// <param name="ThreadId">所属线程 Id。</param>
/// <param name="Visible">是否可见。</param>
/// <param name="Enabled">是否可交互。</param>
/// <param name="Owner">Owner 句柄（模态对话框的属主）。</param>
/// <param name="Parent">父窗口句柄。</param>
/// <param name="Root">根（顶层）窗口句柄。</param>
/// <param name="ControlId">控件 Id（GWL_ID）。</param>
/// <param name="StyleHex">样式（十六进制）。</param>
/// <param name="ExStyleHex">扩展样式（十六进制）。</param>
/// <param name="StyleFlags">样式位的中文/英文可读名（标志名本身是 API 原名，不翻译）。</param>
/// <param name="X">屏幕坐标 X。</param>
/// <param name="Y">屏幕坐标 Y。</param>
/// <param name="Width">宽。</param>
/// <param name="Height">高。</param>
/// <param name="Maximized">是否最大化。</param>
/// <param name="ProcessPath">进程可执行文件路径（权限不足时为空）。</param>
/// <param name="ProcessStartUtc">进程启动时间（权限不足时为 <see langword="null"/>）。</param>
/// <param name="ChildCount">直接子窗口数。</param>
/// <param name="Depth">层级。</param>
public sealed record WindowDetailInfo(
    long Handle,
    string Title,
    string ClassName,
    int ProcessId,
    string ProcessName,
    int ThreadId,
    bool Visible,
    bool Enabled,
    long Owner,
    long Parent,
    long Root,
    int ControlId,
    string StyleHex,
    string ExStyleHex,
    IReadOnlyList<string> StyleFlags,
    int X,
    int Y,
    int Width,
    int Height,
    bool Maximized,
    string ProcessPath,
    DateTimeOffset? ProcessStartUtc,
    int ChildCount,
    int Depth);
