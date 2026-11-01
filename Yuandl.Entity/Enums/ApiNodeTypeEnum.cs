// 【模块】Yuandl.Entity/Enums/ApiNodeTypeEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;

/// <summary>
/// 资源树节点类型（<c>RequestGroup_info.NodeType</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <c>RequestGroup_info</c> 表上通过 <c>NodeType</c> + <c>ParentId</c> 两列构成自引用树，
/// 表达 <c>实现功能清单.txt</c> ②.1 的四层结构
/// （工作区 → 集合 → 文件夹 → 请求），<b>不新建表、不改既有数据语义</b>。
/// </para>
/// <para>
/// 🔴 <b><see cref="Folder"/> 必须为 0</b>：既有数据没有这两列的新值，
/// 建列时统一回落到 <c>0</c>；把 0 定义成 <see cref="Folder"/>
/// 才能与「新建目录」的语义严格对齐，
/// 既有数据无需任何脚本就有正确含义。
/// </para>
/// <para>
/// <see cref="Global"/> 是**单例**行：全局变量 / 全局环境 / 全局 Cookie 的落点
/// （清单③ 的"全局环境"作用域）。它不出现在资源树里，由前端单独取用。
/// </para>
/// <para>🔴 数值会被写进远程库，<b>不可重排</b>。</para>
/// </remarks>
public enum ApiNodeTypeEnum
{
    /// <summary>
    /// 文件夹（可含子文件夹与请求）。旧数据的默认归属。
    /// </summary>
    Folder = 0,

    /// <summary>
    /// 集合（一个 API 项目单元，承载环境 / Cookie / 历史 / 文档）。
    /// </summary>
    Collection = 1,

    /// <summary>
    /// 工作区（集合的容器，四层树的顶层）。
    /// </summary>
    Workspace = 2,

    /// <summary>
    /// 全局配置单例行（全局变量 / 全局环境 / 全局 Cookie）。
    /// </summary>
    Global = 3,
}
