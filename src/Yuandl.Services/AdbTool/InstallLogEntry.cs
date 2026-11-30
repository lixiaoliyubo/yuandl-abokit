// 【模块】src/Yuandl.Services/AdbTool/InstallLogEntry.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
namespace Yuandl.Services.AdbTool;

/// <summary>
/// 安装 / 环境检查的一条日志（界面文案由前端词条渲染，宿主不拼句子）。
/// </summary>
/// <param name="MessageKey">词条键；为 null 表示原始输出（外部工具 stderr、路径明细等）。</param>
/// <param name="MessageParams">词条占位符参数。</param>
/// <param name="Detail">原始文本（异常原文 / 工具输出 / 数据明细）。</param>
public sealed record InstallLogEntry(
    string? MessageKey = null,
    Dictionary<string, string>? MessageParams = null,
    string? Detail = null);
