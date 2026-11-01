// 【模块】Yuandl.Entity/EntityAssembly.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity;

/// <summary>
/// <c>Yuandl.Entity</c> —— 数据实体与持久化层。
/// </summary>
/// <remarks>
/// <para>
/// 按方案 §1.1 / §7.1 的分工，原 <c>E:\开发工具集\Yuandl.Entity</c> 中的
/// <b>实体定义与 SqlSugar 映射</b>逐步迁入此处。已迁入：
/// </para>
/// <list type="bullet">
///   <item>数据库同步（§6.45）：<c>RootTkey/DateEntityTkey.cs</c>（实体基类）、
///         <c>Models/DatabaseSyncInfo.cs</c>（同步任务表映射）、
///         <c>Enums/DatabaseSync/*</c>、<c>ExtModels/DatabaseSync.cs</c>、
///         <c>Models/DatabaseSync/*</c>（连接/任务配置与进度模型）。</item>
/// </list>
/// <para>
/// 需留意：数据库同步的<b>页面级服务实现</b>不在本工程，而与其它页面一致地放在
/// <c>Yuandl.DevTools/Services/DatabaseSync/</c>（沿用 §6.41 垃圾清理的目录约定
/// —— 页面专用服务现分布在 <c>Yuandl.Services</c> / <c>Yuandl.Services.Desktop</c>）。
/// </para>
/// </remarks>
public static class EntityAssembly
{
    /// <summary>
    /// 工程标识，便于运行时确认程序集已正确加载。
    /// </summary>
    public const string Name = "Yuandl.Entity";
}
