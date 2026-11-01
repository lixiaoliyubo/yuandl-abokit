// 【宿主桥接】Yuandl.DevTools/Bridge/common/HostInfoDto.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— （方法名与前端词条未能自动配对，人工核对）
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 宿主信息传输对象（序列化为 JSON 后返回给前端）。
/// </summary>
/// <remarks>
/// ⚠️ 刻意**不**把本类型直接作为宿主对象方法的返回值：
/// COM 编组会把返回的 .NET 对象变成"代理对象"，前端需要逐个属性 <c>await</c> 才能取值，
/// 且代理对象无法遍历、序列化限制多。改成 JSON 字符串一次返回，前端 <c>JSON.parse</c> 即可。
/// 字段名与前端 <c>src/types/host.d.ts</c> 的 <c>HostInfo</c> 一一对应（camelCase）。
/// </remarks>
internal sealed class HostInfoDto
{
    /// <summary>
    /// 产品名称（如 "Yuandl.Tools"）。
    /// </summary>
    public required string AppName { get; init; }

    /// <summary>
    /// 宿主程序版本号（<c>AssemblyVersion</c> 的四段式，如 "1.2.0.0"）。
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// 当前计算机名（<see cref="Environment.MachineName"/>）。
    /// </summary>
    public required string MachineName { get; init; }

    /// <summary>
    /// 操作系统版本描述（如 "Microsoft Windows 11 专业版 10.0.26100"）。
    /// </summary>
    public required string OsVersion { get; init; }

    /// <summary>
    /// 宿主进程所用 .NET 运行时版本（如 ".NET 8.0.8"）。
    /// </summary>
    public required string DotnetVersion { get; init; }

    /// <summary>
    /// 用户数据目录的绝对路径（配置、日志、缓存的落盘根目录）。
    /// </summary>
    public required string UserDataFolder { get; init; }

    /// <summary>
    /// WebView2 运行时版本号；未安装时为空字符串。
    /// </summary>
    public required string WebView2Version { get; init; }

    /// <summary>
    /// 宿主进程是否以管理员权限运行。
    /// </summary>
    public required bool IsElevated { get; init; }

    /// <summary>
    /// 宿主启动时间（ISO 8601，往返格式）。
    /// </summary>
    public required string StartedAt { get; init; }
}
