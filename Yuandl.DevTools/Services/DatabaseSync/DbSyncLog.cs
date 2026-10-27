using NLog;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// 数据库同步服务的轻量日志出口（转发到 NLog，方案第 17 条）。
/// </summary>
/// <remarks>
/// <para>
/// 保留四个分级方法与静态 API —— 调用点遍布同步引擎与 6 个备份 Provider，
/// 改成注入 <c>ILogger</c> 需要改一长串构造签名，收益与风险不成比例；
/// 这里只把落点从 <c>Debug.WriteLine</c>（用户机器上等于没有）换成 NLog 文件。
/// </para>
/// <para>
/// 日志文本用插值字符串（<c>$"开始同步 {tables.Count} 个表"</c>）：
/// 宿主侧没有结构化渲染器，占位符只会打印出 <c>{Count}</c> 原文。
/// </para>
/// </remarks>
public static class DbSyncLog
{
    /// <summary>
    /// 数据库同步专用 logger（nlog.config 的 <c>*</c> 规则会写进文件）。
    /// </summary>
    private static readonly Logger Logger = LogManager.GetLogger("DatabaseSync");

    /// <summary>
    /// 调试级（旧 <c>LogDebug</c>）。
    /// </summary>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Debug(string message) => Logger.Debug(message);

    /// <summary>
    /// 信息级（旧 <c>LogInformation</c>）。
    /// </summary>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Info(string message) => Logger.Info(message);

    /// <summary>
    /// 警告级（旧 <c>LogWarning</c>）。
    /// </summary>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Warn(string message) => Logger.Warn(message);

    /// <summary>
    /// 警告级，附带异常（旧 <c>LogWarning(ex, ...)</c>）。
    /// </summary>
    /// <param name="exception">
    /// 异常对象（会写入堆栈）。
    /// </param>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Warn(Exception exception, string message) => Logger.Warn(exception, message);

    /// <summary>
    /// 错误级（旧 <c>LogError</c>）。
    /// </summary>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Error(string message) => Logger.Error(message);

    /// <summary>
    /// 错误级，附带异常（旧 <c>LogError(ex, ...)</c>）。
    /// </summary>
    /// <param name="exception">
    /// 异常对象（会写入堆栈）。
    /// </param>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Error(Exception exception, string message) => Logger.Error(exception, message);
}
