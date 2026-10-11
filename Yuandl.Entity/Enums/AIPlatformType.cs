namespace Yuandl.Entity.Enums;

/// <summary>
/// AI 平台类型 —— 供「AI 助手」页选择模型服务商。
/// </summary>
/// <remarks>
/// <para>
/// 逐行搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\Enums\AIPlatformType.cs</c>。
/// 🔴 <b>枚举成员顺序即界面下拉顺序，也是取值来源</b>，不得重排：
/// 旧 XAML 用 <c>Enumeration</c> 标记扩展按**底层 int 值升序**枚举填充下拉框，
/// 默认选中 <see cref="GiteeAI"/>（值为 1，不是第一项）。
/// </para>
/// <para>
/// <b>显示名 = 成员名</b>：旧工程该枚举**没有</b> <c>[Description]</c> 特性，
/// <c>EnumerationExtension</c> 的 <c>GetDescription</c> 取不到特性时回退到
/// <c>enumValue.ToString()</c>，因此下拉项文案就是 <c>DeepSeek</c> / <c>GiteeAI</c> /
/// <c>AliyunAI</c> / <c>Siliconflow</c> 四个原名（不是中文）。
/// </para>
/// </remarks>
public enum AIPlatformType
{
    /// <summary>深度求索（旧版未配 Key，请求会 401 —— 与旧一致）。</summary>
    DeepSeek,

    /// <summary>Gitee AI（旧版默认选中的平台）。</summary>
    GiteeAI,

    /// <summary>阿里云百炼 / 通义（DashScope 兼容模式）。</summary>
    AliyunAI,

    /// <summary>硅基流动。</summary>
    Siliconflow,
}
