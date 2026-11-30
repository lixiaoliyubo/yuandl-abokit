// 【模块】src/Yuandl.Common/CommonAssembly.cs
// 【性质】通用工具库（宿主与 Services 共用，无前端直连）
namespace Yuandl.Common;

/// <summary>
/// <c>Yuandl.Common</c> —— 通用基础层（阶段 0 占位工程）。
/// </summary>
/// <remarks>
/// 本工程提供宿主与 Services 共用的通用能力，例如：
/// <list type="bullet">
///   <item>结果模式类型（避免 try-catch 泛滥）</item>
///   <item>日志、配置、常量与共享 DTO 基础设施</item>
/// </list>
/// </remarks>
public static class CommonAssembly
{
    /// <summary>
    /// 工程标识，便于运行时确认程序集已正确加载。
    /// </summary>
    public const string Name = "Yuandl.Common";
}
