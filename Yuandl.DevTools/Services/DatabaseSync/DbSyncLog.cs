using System.Diagnostics;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// 数据库同步服务的轻量日志出口。
/// </summary>
/// <remarks>
/// <para>
/// <b>迁移差异（已登记）</b>：旧实现用 <c>Microsoft.Extensions.Logging.ILogger</c>，
/// 并把 <c>logger</c> 一路穿到 <c>DatabaseBackupFactory</c> / <c>DatabaseBackupHelper</c> /
/// 6 个 Provider 的构造函数。新架构的红线是<b>不引日志框架</b>
/// （与 §6.41 垃圾清理、§6.42 系统优化同款处理），故：
/// </para>
/// <list type="bullet">
///   <item>去掉所有 <c>ILogger</c> 形参，改为本静态类直写 <see cref="Debug.WriteLine(string)"/>；</item>
///   <item>旧版的<b>结构化占位符</b>（<c>"开始同步 {Count} 个表"</c>）在搬运时改写为
///         插值字符串（<c>$"开始同步 {tables.Count} 个表"</c>）——输出文本逐字一致，
///         只是不再有占位符语义（宿主侧没有日志渲染器，保留占位符只会打印出 <c>{Count}</c>）。</item>
/// </list>
/// <para>
/// 之所以保留四个分级方法而不是统一成 <c>Write</c>：调用点语义（信息/警告/错误）
/// 是从旧版原样带过来的，保留分级便于日后接真实 sink 时按级别过滤。
/// </para>
/// </remarks>
public static class DbSyncLog
{
    /// <summary>调试级（旧 <c>LogDebug</c>）。</summary>
    public static void Debug(string message) => Write("DBG", message);

    /// <summary>信息级（旧 <c>LogInformation</c>）。</summary>
    public static void Info(string message) => Write("INF", message);

    /// <summary>警告级（旧 <c>LogWarning</c>）。</summary>
    public static void Warn(string message) => Write("WRN", message);

    /// <summary>警告级，附带异常（旧 <c>LogWarning(ex, ...)</c>）。</summary>
    public static void Warn(Exception ex, string message) => Write("WRN", $"{message}：{ex.Message}");

    /// <summary>错误级（旧 <c>LogError</c>）。</summary>
    public static void Error(string message) => Write("ERR", message);

    /// <summary>错误级，附带异常（旧 <c>LogError(ex, ...)</c>）。</summary>
    public static void Error(Exception ex, string message) => Write("ERR", $"{message}：{ex.Message}");

    private static void Write(string level, string message) =>
        System.Diagnostics.Debug.WriteLine($"[DatabaseSync/{level}] {message}");
}
