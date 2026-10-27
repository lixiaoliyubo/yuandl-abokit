using System.IO;
using NLog;

namespace Yuandl.DevTools.Logging;

/// <summary>
/// 应用日志入口（NLog 的统一门面）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么还要这一层</b>：调用点遍布启动、桥接、清理、同步等模块，直接在每个文件写
/// <c>LogManager.GetLogger(...)</c> 会有两套命名、两套级别约定；统一门面把"取 logger"
/// 和命名规则收口到一处，日后换 sink 也不用改调用方。
/// </para>
/// <para>
/// 日志文本里可以出现中文（日志属于"数据/诊断原文"，不进界面词条），
/// 但**不得写入**连接串、AI Key、Token 等敏感值。
/// </para>
/// </remarks>
internal static class AppLog
{
    /// <summary>
    /// 全局 logger（nlog.config 里 <c>*</c> 规则会把它写进文件与调试器）。
    /// </summary>
    private static readonly Logger Logger = LogManager.GetLogger("App");

    /// <summary>
    /// 写一条调试日志。
    /// </summary>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Debug(string message) => Logger.Debug(message);

    /// <summary>
    /// 写一条信息日志。
    /// </summary>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Info(string message) => Logger.Info(message);

    /// <summary>
    /// 写一条警告日志。
    /// </summary>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Warn(string message) => Logger.Warn(message);

    /// <summary>
    /// 写一条警告日志（带异常）。
    /// </summary>
    /// <param name="exception">
    /// 异常对象（会写入堆栈）。
    /// </param>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Warn(Exception exception, string message) => Logger.Warn(exception, message);

    /// <summary>
    /// 写一条错误日志。
    /// </summary>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Error(string message) => Logger.Error(message);

    /// <summary>
    /// 写一条错误日志（带异常）。
    /// </summary>
    /// <param name="exception">
    /// 异常对象（会写入堆栈）。
    /// </param>
    /// <param name="message">
    /// 日志正文。
    /// </param>
    public static void Error(Exception exception, string message) => Logger.Error(exception, message);

    /// <summary>
    /// 是否已初始化（幂等保护）。
    /// </summary>
    private static bool _initialized;

    /// <summary>
    /// 初始化 NLog：加载 nlog.config，并确定日志目录（不可写时降到 %LOCALAPPDATA%）。
    /// </summary>
    /// <remarks>
    /// 必须在启动最前面调用 —— 启动期异常（WebView2 / 配置 / 数据库）只有落盘才能排障。
    /// 初始化失败一律吞掉：日志不可用不应该让应用起不来。
    /// </remarks>
    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            // 探测安装目录是否可写：Program Files 下通常不可写 → 回落用户目录
            string logDir = Path.Combine(AppContext.BaseDirectory, "logs");
            try
            {
                Directory.CreateDirectory(logDir);
                // 实际写一个探针文件，确认不是"目录能建但文件不能写"
                string probe = Path.Combine(logDir, ".probe");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
            }
            catch
            {
                logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Yuandl",
                    "logs");
                Directory.CreateDirectory(logDir);
            }

            // 先加载配置，再注入变量 —— 否则 target 里的 ${var:logDir} 还是空的
            string configPath = Path.Combine(AppContext.BaseDirectory, "nlog.config");
            LogManager.Setup().LoadConfigurationFromFile(configPath);

            if (LogManager.Configuration is not null)
            {
                LogManager.Configuration.Variables["logDir"] = logDir;
                // 已创建的 logger 仍指向旧配置，必须重建
                LogManager.ReconfigExistingLoggers();
            }
        }
        catch
        {
            // 日志初始化失败不影响应用启动
        }
    }
}
