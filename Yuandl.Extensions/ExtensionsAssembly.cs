namespace Yuandl.Extensions;

/// <summary>
/// <c>Yuandl.Extensions</c> —— 通用扩展方法层（阶段 0 占位工程）。
/// </summary>
/// <remarks>
/// 本工程当前为**空壳占位**，尚未迁入实现。后续阶段将把原
/// <c>E:\开发工具集\Yuandl.Extensions</c>（约 6.9 万行中的扩展部分）迁入此处。
/// <para>
/// ⚠️ 迁入时须遵守项目既有约定——<b>禁用</b> <c>Convert.ToXxx</c> / <c>Xxx.Parse</c> /
/// <c>JsonConvert</c>，统一改用本层扩展方法：
/// <c>ToInt32</c> / <c>ToLong</c> / <c>ToJson</c> / <c>ToObject&lt;T&gt;</c> / <c>ObjToString</c> 等。
/// </para>
/// </remarks>
public static class ExtensionsAssembly
{
    /// <summary>
    /// 工程标识，便于运行时确认程序集已正确加载。
    /// </summary>
    public const string Name = "Yuandl.Extensions";
}
