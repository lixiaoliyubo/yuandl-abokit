// 【模块】Yuandl.Services.Desktop/ScreenCut/CutTool.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
namespace Yuandl.Services.Desktop.ScreenCut;

/// <summary>
/// 截图标注的当前工具。
/// </summary>
/// <remarks>
/// <para>
/// <c>Arrow</c> 的拼写已改正（枚举是宿主内部类型，
/// 不进任何持久化/桥接契约，改名无行为影响）。成员 <c>CutMouse</c> 从未被赋值，
/// 属死代码，故不再收录。
/// </para>
/// <para>
/// <see cref="Default"/> 同时承担框选/移动与四个**动作类**按钮
/// （撤销/保存/退出/完成）的"不改当前工具"语义 —— 动作在按钮点击处直接执行。
/// </para>
/// </remarks>
internal enum CutTool
{
    /// <summary>
    /// 框选 / 移动选区。
    /// </summary>
    Default,

    /// <summary>
    /// 拖动选区（占位成员：本枚举内实际未使用）。
    /// </summary>
    DrawMouse,

    /// <summary>
    /// 添加矩形。
    /// </summary>
    Rectangle,

    /// <summary>
    /// 添加椭圆。
    /// </summary>
    Ellipse,

    /// <summary>
    /// 添加箭头。
    /// </summary>
    Arrow,

    /// <summary>
    /// 画笔（自由手绘；按微信截图语义命名）。
    /// </summary>
    Line,

    /// <summary>
    /// 马赛克（微信截图语义；把选区内冻结快照按块放大成像素块，新增于微信化重构）。
    /// </summary>
    Mosaic,

    /// <summary>
    /// 添加文本。
    /// </summary>
    Text,
}
