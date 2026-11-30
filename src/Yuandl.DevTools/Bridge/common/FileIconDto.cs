// 【宿主桥接】Yuandl.DevTools/Bridge/common/FileIconDto.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— （方法名与前端词条未能自动配对，人工核对）
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native.GetFileIcons</c> 返回的元素：一个"来源路径 → 图标 data URI"的映射。
/// </summary>
/// <remarks>
/// 用数组而不是 <c>Dictionary&lt;string,string&gt;</c>：字典的键要原样穿过 JSON，
/// 而键恰好是**文件路径**（可能含 <c>"</c>、反斜杠、中文），集中在一处并显式声明
/// <c>Path</c> 字段，比依赖"字典键不被命名策略改写"这条隐含约定更经得起改动。
/// </remarks>
internal sealed class FileIconDto
{
    /// <summary>
    /// 前端原样回传的来源路径（未规范化），作为前端查表用的键。
    /// </summary>
    public string Path { get; init; } = "";

    /// <summary>
    /// <c>data:image/png;base64,…</c>；提取失败时为兜底图标（不会是空串）。
    /// </summary>
    public string DataUri { get; init; } = "";
}
