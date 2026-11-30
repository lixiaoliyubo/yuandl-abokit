// 【模块】src/Yuandl.Services/FileSystem/OutcomeFailure.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
namespace Yuandl.Services.FileSystem;

/// <summary>
/// 文件系统类服务结果中的失败信息。
/// </summary>
/// <remarks>
/// 宿主不产出任何界面文案：服务层只回词条键（<paramref name="MessageKey"/>）、
/// 词条参数（<paramref name="MessageParams"/>）与可选的诊断原文
/// （<paramref name="Detail"/>，仅作数据透出，不直接上屏）。
/// </remarks>
/// <param name="MessageKey">前端词条键，如 <c>pages.diskUsage.errors.pathNotAccessible</c></param>
/// <param name="MessageParams">词条占位符参数</param>
/// <param name="Detail">诊断原文（路径 / 异常信息），由前端决定是否附加展示</param>
public sealed record OutcomeFailure(
    string MessageKey,
    Dictionary<string, string>? MessageParams = null,
    string? Detail = null);

/// <summary>
/// 文件系统类服务结果中的提示项（不阻断流程，例如"某个文件读不了"）。
/// </summary>
/// <remarks>
/// 与 <see cref="OutcomeFailure"/> 一样只携带词条键与参数，
/// 由前端用 <c>t(key, params)</c> 渲染，宿主不产出任何界面文案。
/// </remarks>
/// <param name="MessageKey">前端词条键，如 <c>pages.directoryDiff.warnings.readFailed</c></param>
/// <param name="MessageParams">词条占位符参数</param>
public sealed record OutcomeWarning(
    string MessageKey,
    Dictionary<string, string>? MessageParams = null);
