using System.ComponentModel;

namespace Yuandl.Entity.Enums;

/// <summary>
/// 工具页面的分组枚举 —— 旧工程 <c>Assets</c> 里「页面属于哪一组」的唯一编码。
/// </summary>
/// <remarks>
/// <para>
/// 逐行搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\Enums\PageClassEnum.cs</c>（60 行）。
/// </para>
/// <para>
/// <b>为什么搬</b>：<c>NavigationCard.ToolType</c> 是这张表的真实列（远程库 <c>ToolType int</c>，
/// 实测取值 4/5/6/7/8），映射成枚举才能让「这一组」的语义在代码里可读。
/// 旧工程另外用它做 <c>[GalleryPage(..., PageToolEnum.X, ...)]</c> 的页面分组，
/// 那套反射发现机制在新架构里已由前端路由表取代，故本枚举目前只服务实体映射。
/// </para>
/// <para>
/// 🔴 <b>成员顺序即列取值，不得调整</b>：<c>Node=0 … Management=8</c>，
/// 与远程库既有行的 <c>ToolType</c> 一一对应；重排会让存量数据错组。
/// </para>
/// </remarks>
public enum PageToolEnum
{
    /// <summary>
    /// 系统设置
    /// </summary>
    [Description("系统设置")]
    Node,

    /// <summary>
    /// 数据转换
    /// </summary>
    [Description("数据转换")]
    Converters,

    /// <summary>
    /// 编码与解码
    /// </summary>
    [Description("编码/解码")]
    Encoding,

    /// <summary>
    /// 数据格式化
    /// </summary>
    [Description("数据格式化")]
    DataFormat,

    /// <summary>
    /// 媒体处理
    /// </summary>
    [Description("媒体处理")]
    Mediaing,

    /// <summary>
    /// 本文处理
    /// </summary>
    [Description("本文处理")]
    String,

    /// <summary>
    /// 实用工具
    /// </summary>
    [Description("实用工具")]
    Utility,

    /// <summary>
    /// 调试与测试
    /// </summary>
    [Description("调试与测试")]
    Debugging,

    /// <summary>
    /// 系统管理
    /// </summary>
    [Description("系统管理")]
    Management
}
