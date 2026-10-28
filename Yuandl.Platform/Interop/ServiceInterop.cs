using System.Runtime.InteropServices;

namespace Yuandl.Platform.Interop;

/// <summary>
/// Windows 服务控制管理器（SCM）入口 —— 服务与计划任务页的「新建 / 修改 / 删除服务」用。
/// </summary>
/// <remarks>
/// <para>
/// 与 <see cref="NativeMethods"/> / <see cref="PortInterop"/> 同属「P/Invoke 集中放置、便于审计」的约定。
/// </para>
/// <para>
/// 🔴 <b>为什么不用 <c>sc.exe</c> 子进程</b>（这是本文件存在的全部理由）：
/// </para>
/// <list type="bullet">
/// <item><b>文案是本地化的</b>：<c>sc.exe</c> 的输出 / 错误信息在中文 Windows 上是中文，
///       解析它就等于把中文又塞回宿主（与全站 i18n 治理方向相反）；
///       P/Invoke 直接给 <c>GetLastError()</c> 的**数字错误码**，由前端词条渲染。</item>
/// <item><b>引号地狱</b>：<c>sc create</c> 的 <c>binPath=</c> 含空格时要写成
///       <c>binPath= "\"C:\a b\x.exe\""</c>（外层引号 + 转义内层引号），
///       经过 <c>ProcessStartInfo.Arguments</c> 再被 cmd 规则解析一遍，
///       极易少一层/多一层引号 → 服务建出来是坏的。</item>
/// <item><b>多一个进程</b>：每次操作 spawn 一次 <c>sc.exe</c>，
///       而 <c>ChangeServiceConfig</c> 是一次同步 RPC，量级完全不同。</item>
/// </list>
/// <para>
/// ⚠️ <b>权限</b>：改启动类型 / 建服务 / 删服务都要管理员。
/// 应用清单是 <c>requireAdministrator</c>，正常路径下天然满足；
/// 仍由调用方显式做 <see cref="ElevationHelper.IsElevated"/> 检查，
/// 便于在清单被改回 <c>asInvoker</c> 时给出可读提示而不是原始 Win32 错误。
/// </para>
/// </remarks>
internal static class ServiceInterop
{
    // ------------------------------------------------------------------
    // 访问权限（advapi32 的 SC_MANAGER_* / SERVICE_*）
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>SC_MANAGER_ALL_ACCESS</c> —— 打开 SCM 所需的全部权限。
    /// </summary>
    public const uint ScManagerAllAccess = 0x000F003F;

    /// <summary>
    /// <c>SERVICE_CHANGE_CONFIG</c> —— 改启动类型 / 显示名 / 描述。
    /// </summary>
    public const uint ServiceChangeConfig = 0x0002;

    /// <summary>
    /// <c>SERVICE_QUERY_CONFIG</c> —— 查询配置。
    /// </summary>
    public const uint ServiceQueryConfig = 0x0001;

    /// <summary>
    /// <c>SERVICE_QUERY_STATUS</c> —— 查询状态。
    /// </summary>
    public const uint ServiceQueryStatus = 0x0004;

    /// <summary>
    /// <c>SERVICE_DELETE</c> —— 删除服务。
    /// </summary>
    public const uint ServiceDelete = 0x0001;

    /// <summary>
    /// <c>SERVICE_ALL_ACCESS</c> —— 建服务时申请的权限。
    /// </summary>
    public const uint ServiceAllAccess = 0x000F01FF;

    // ------------------------------------------------------------------
    // 服务类型 / 启动类型 / 错误控制
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>SERVICE_WIN32_OWN_PROCESS</c> —— 独占进程型服务（最常见）。
    /// </summary>
    public const uint ServiceWin32OwnProcess = 0x00000010;

    /// <summary>
    /// <c>SERVICE_ERROR_NORMAL</c> —— 启动失败按「正常」处理（记日志，不崩系统）。
    /// </summary>
    public const uint ServiceErrorNormal = 0x00000001;

    /// <summary>
    /// <c>SERVICE_BOOT_START</c> —— 引导系统启动。
    /// </summary>
    public const uint ServiceBootStart = 0x00000000;

    /// <summary>
    /// <c>SERVICE_SYSTEM_START</c> —— 系统启动时启动。
    /// </summary>
    public const uint ServiceSystemStart = 0x00000001;

    /// <summary>
    /// <c>SERVICE_AUTO_START</c> —— 自动启动。
    /// </summary>
    public const uint ServiceAutoStart = 0x00000002;

    /// <summary>
    /// <c>SERVICE_DEMAND_START</c> —— 手动启动。
    /// </summary>
    public const uint ServiceDemandStart = 0x00000003;

    /// <summary>
    /// <c>SERVICE_DISABLED</c> —— 禁用。
    /// </summary>
    public const uint ServiceDisabled = 0x00000004;

    /// <summary>
    /// <c>SERVICE_NO_CHANGE</c> —— 改配置时「此项不改」。
    /// </summary>
    public const uint ServiceNoChange = 0xFFFFFFFF;

    // ------------------------------------------------------------------
    // ChangeServiceConfig2 的 InfoLevel
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>SERVICE_CONFIG_DESCRIPTION</c> —— 服务描述。
    /// </summary>
    public const int ServiceConfigDescription = 1;

    /// <summary>
    /// <c>SERVICE_CONFIG_DELAYED_AUTO_START_INFO</c> —— 延迟自动启动标志。
    /// </summary>
    public const int ServiceConfigDelayedAutoStartInfo = 3;

    // ⚠️ 这里**没有** SERVICE_CONFIG_DISPLAY_NAME 这种 InfoLevel —— 它不存在。
    //    ChangeServiceConfig2 的 2 号是 SERVICE_CONFIG_FAILURE_ACTIONS（要 SERVICE_FAILURE_ACTIONSW
    //    结构体：dwResetPeriod + 两个字符串 + 动作数组）。曾经把它当「显示名」用（塞一个只有
    //    单个指针的结构）→ 原生层按大结构体解析栈上垃圾 → 访问违例 → 进程直接崩溃、无日志。
    //    🔴 改显示名必须走 <see cref="ChangeServiceConfig"/> 的最后一个参数 <c>lpDisplayName</c>。

    // ------------------------------------------------------------------
    // Win32 错误码（只取本文件会用到的）
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>ERROR_ACCESS_DENIED</c> —— 权限不足。
    /// </summary>
    public const int ErrorAccessDenied = 5;

    /// <summary>
    /// <c>ERROR_SERVICE_DOES_NOT_EXIST</c> —— 服务不存在。
    /// </summary>
    public const int ErrorServiceDoesNotExist = 1060;

    /// <summary>
    /// <c>ERROR_SERVICE_EXISTS</c> —— 服务已存在。
    /// </summary>
    public const int ErrorServiceExists = 1073;

    /// <summary>
    /// <c>ERROR_SERVICE_MARKED_FOR_DELETE</c> —— 服务已被标记删除。
    /// </summary>
    public const int ErrorServiceMarkedForDelete = 1072;

    /// <summary>
    /// <c>ERROR_SERVICE_ALREADY_RUNNING</c> —— 服务正在运行，不能删除。
    /// </summary>
    public const int ErrorServiceAlreadyRunning = 1052;

    // ------------------------------------------------------------------
    // 入口
    // ------------------------------------------------------------------

    /// <summary>
    /// 打开服务控制管理器（<c>SC_MANAGER_CONNECT</c> 级别即可创建服务）。
    /// </summary>
    /// <param name="machineName">
    /// 目标机器；<see langword="null"/> 表示本机。
    /// </param>
    /// <param name="databaseName">
    /// 数据库名；<see langword="null"/> 表示 <c>Services</c>。
    /// </param>
    /// <param name="desiredAccess">
    /// 申请的权限。
    /// </param>
    /// <returns>
    /// SCM 句柄；失败返回 <see cref="IntPtr.Zero"/>（调 <c>GetLastError</c> 取原因）。
    /// </returns>
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenSCManagerW")]
    public static extern IntPtr OpenSCManager(
        string? machineName,
        string? databaseName,
        uint desiredAccess);

    /// <summary>
    /// 打开指定服务。
    /// </summary>
    /// <param name="scManager">
    /// SCM 句柄。
    /// </param>
    /// <param name="serviceName">
    /// 服务名（ServiceName，非显示名）。
    /// </param>
    /// <param name="desiredAccess">
    /// 申请的权限。
    /// </param>
    /// <returns>
    /// 服务句柄；失败返回 <see cref="IntPtr.Zero"/>。
    /// </returns>
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenServiceW")]
    public static extern IntPtr OpenService(
        IntPtr scManager,
        string serviceName,
        uint desiredAccess);

    /// <summary>
    /// 关闭 SCM / 服务句柄。
    /// </summary>
    /// <param name="handle">
    /// 句柄。
    /// </param>
    /// <returns>
    /// 是否成功。
    /// </returns>
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseServiceHandle(IntPtr handle);

    /// <summary>
    /// 创建服务。
    /// </summary>
    /// <param name="scManager">
    /// SCM 句柄。
    /// </param>
    /// <param name="serviceName">
    /// 服务名。
    /// </param>
    /// <param name="displayName">
    /// 显示名。
    /// </param>
    /// <param name="desiredAccess">
    /// 服务对象的权限。
    /// </param>
    /// <param name="serviceType">
    /// 服务类型。
    /// </param>
    /// <param name="startType">
    /// 启动类型。
    /// </param>
    /// <param name="errorControl">
    /// 错误控制。
    /// </param>
    /// <param name="binaryPathName">
    /// 可执行文件路径（含空格时需自行加引号）。
    /// </param>
    /// <param name="loadOrderGroup">
    /// 加载顺序组；<see langword="null"/> 表示不指定。
    /// </param>
    /// <param name="tagId">
    /// 标签；<see langword="null"/> 表示不指定。
    /// </param>
    /// <param name="dependencies">
    /// 依赖服务；<see langword="null"/> 表示无依赖。
    /// </param>
    /// <param name="serviceStartName">
    /// 运行账户；<see langword="null"/> 表示 LocalSystem。
    /// </param>
    /// <param name="password">
    /// 密码；<see langword="null"/> 表示无密码。
    /// </param>
    /// <returns>
    /// 新服务句柄；失败返回 <see cref="IntPtr.Zero"/>。
    /// </returns>
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateServiceW")]
    public static extern IntPtr CreateService(
        IntPtr scManager,
        string serviceName,
        string displayName,
        uint desiredAccess,
        uint serviceType,
        uint startType,
        uint errorControl,
        string binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password);

    /// <summary>
    /// 修改服务配置。
    /// </summary>
    /// <param name="service">
    /// 服务句柄。
    /// </param>
    /// <param name="serviceType">
    /// 服务类型；<see cref="ServiceNoChange"/> 表示不改。
    /// </param>
    /// <param name="startType">
    /// 启动类型；<see cref="ServiceNoChange"/> 表示不改。
    /// </param>
    /// <param name="errorControl">
    /// 错误控制；<see cref="ServiceNoChange"/> 表示不改。
    /// </param>
    /// <param name="binaryPathName">
    /// 可执行文件路径；<see langword="null"/> 表示不改。
    /// </param>
    /// <param name="loadOrderGroup">
    /// 加载顺序组；<see langword="null"/> 表示不改。
    /// </param>
    /// <param name="tagId">
    /// 标签；<see cref="IntPtr.Zero"/> 表示不改。
    /// </param>
    /// <param name="dependencies">
    /// 依赖服务；<see langword="null"/> 表示不改。
    /// </param>
    /// <param name="serviceStartName">
    /// 运行账户；<see langword="null"/> 表示不改。
    /// </param>
    /// <param name="password">
    /// 密码；<see langword="null"/> 表示不改。
    /// </param>
    /// <param name="displayName">
    /// 显示名；<see langword="null"/> 表示不改。
    /// </param>
    /// <returns>
    /// 是否成功。
    /// </returns>
    /// <remarks>
    /// 🔴 <b>签名必须与 Win32 完全一致（共 11 个参数）</b>：原生 <c>ChangeServiceConfigW</c>
    ///    最后一个参数是 <c>lpDisplayName</c>。若托管声明漏掉它，x64 调用约定下
    ///    原生函数会从栈上读到垃圾指针当 <c>lpDisplayName</c> 用 → 访问违例 →
    ///    进程直接崩溃（不抛托管异常、无日志可查）。
    ///    「修改服务就崩、一点日志没有」即由此而来。
    /// </remarks>
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "ChangeServiceConfigW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ChangeServiceConfig(
        IntPtr service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName);

    /// <summary>
    /// 修改服务的扩展配置（描述 / 显示名 / 延迟自动启动）。
    /// </summary>
    /// <param name="service">
    /// 服务句柄。
    /// </param>
    /// <param name="infoLevel">
    /// 配置项类型（<see cref="ServiceConfigDescription"/> 等）。
    /// </param>
    /// <param name="info">
    /// 指向对应结构体的指针。
    /// </param>
    /// <returns>
    /// 是否成功。
    /// </returns>
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "ChangeServiceConfig2W")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ChangeServiceConfig2(IntPtr service, int infoLevel, IntPtr info);

    /// <summary>
    /// 删除服务（服务正在运行时会标记为待删除，重启后彻底移除）。
    /// </summary>
    /// <param name="service">
    /// 服务句柄。
    /// </param>
    /// <returns>
    /// 是否成功。
    /// </returns>
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteService(IntPtr service);

    // ------------------------------------------------------------------
    // 传给 ChangeServiceConfig2 的结构体
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>SERVICE_DESCRIPTIONW</c> —— 描述。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ServiceDescription
    {
        /// <summary>
        /// 描述文本指针（<c>LPWSTR</c>）。
        /// </summary>
        public IntPtr Description;
    }

    // ⚠️ 刻意**不提供**「显示名结构体」：ChangeServiceConfig2 没有显示名这个 InfoLevel，
    //    显示名走 ChangeServiceConfig 的 lpDisplayName 参数。留一个同名结构体只会诱使
    //    后来者再踩一次「塞错结构体 → 原生解析栈垃圾 → 进程崩溃」。详见文件顶部常量区的说明。

    /// <summary>
    /// <c>SERVICE_DELAYED_AUTO_START_INFO</c> —— 延迟自动启动标志。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ServiceDelayedAutoStartInfo
    {
        /// <summary>
        /// 是否延迟自动启动。
        /// </summary>
        [MarshalAs(UnmanagedType.Bool)]
        public bool DelayedAutostart;
    }
}
