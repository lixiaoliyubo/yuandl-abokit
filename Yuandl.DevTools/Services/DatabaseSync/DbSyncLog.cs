using System.Diagnostics;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// 数据库同步服务的轻量日志出口。
/// </summary>
/// <remarks>
/// <para>
/// <b>日志约定</b>：直写 <see cref="Debug.WriteLine(string)"/>，不引日志框架：
/// </para>
/// <list type="bullet">
///   <item>无 <c>ILogger</c> 形参，避免依赖注入链条；</item>
///   <item>日志文本用插值字符串（<c>$"开始同步 {tables.Count} 个表"</c>）——
///         宿主侧没有日志渲染器，结构化占位符只会打印出 <c>{Count}</c> 原文。</item>
/// </list>
/// <para>
/// 保留四个分级方法（信息/警告/错误）而不是统一成 <c>Write</c>：
/// 调用点语义不同，保留分级便于日后接真实 sink 时按级别过滤。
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
