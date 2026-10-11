namespace Yuandl.DevTools.Services.ScreenCut;

/// <summary>
/// 截图标注的当前工具（转录旧 <c>CutToolStrip.DrawStyleButton</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 旧枚举名 <c>Arraw</c> 是 <c>Arrow</c> 的拼写笔误，这里改正（枚举是宿主内部类型，
/// 不进任何持久化/桥接契约，改名无行为影响）。旧成员 <c>CutMouse</c> 从未被赋值，
/// 属死代码，未转录。
/// </para>
/// <para>
/// <see cref="Default"/> 同时承担旧 <c>Default</c>（框选/移动）与四个**动作类**按钮
/// （撤销/保存/退出/完成）的"不改当前工具"语义 —— 动作在按钮点击处直接执行。
/// </para>
/// </remarks>
internal enum CutTool
{
    /// <summary>框选 / 移动选区。</summary>
    Default,

    /// <summary>拖动选区（保留旧枚举位次：旧 <c>DrawMouse</c> 实际未使用，见 README §6.61）。</summary>
    DrawMouse,

    /// <summary>添加矩形。</summary>
    Rectangle,

    /// <summary>添加椭圆。</summary>
    Ellipse,

    /// <summary>添加箭头（旧拼写 <c>Arraw</c>）。</summary>
    Arrow,

    /// <summary>画笔（自由手绘；旧名 <c>Line/直线</c>，按微信截图语义正名）。</summary>
    Line,

    /// <summary>马赛克（微信截图语义；把选区内冻结快照按块放大成像素块，新增于微信化重构）。</summary>
    Mosaic,

    /// <summary>添加文本。</summary>
    Text,
}
