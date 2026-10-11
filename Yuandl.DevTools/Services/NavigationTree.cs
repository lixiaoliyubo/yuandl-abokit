using Yuandl.DevTools.Models;

namespace Yuandl.DevTools.Services;

/// <summary>
/// 侧边导航树的 JSON 投影（供前端 <c>el-menu</c> 消费）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有这层投影、而不是让前端自己维护一份菜单</b>：
/// 菜单的「唯一权威」是宿主侧 <see cref="NavItems"/>（它同时被全局热键、
/// <c>LegacyPageRoutes</c> 对账与 e2e 断言消费）。若前端再抄一份，
/// 就会回到"两边手工同步、漏改表现为菜单点不到新页"的老问题。
/// 因此由宿主序列化下发，前端只做渲染 —— 新增页面只需改 <c>NavItems</c> 一处。
/// </para>
/// <para>
/// <b>图标码位怎么传</b>：<see cref="NavItem.Icon"/> 是 Segoe MDL2 Assets 的十六进制字形
/// （如 <c>E714</c>）。这里**原样传十六进制串**，由前端用
/// <c>String.fromCharCode(parseInt(hex, 16))</c> 还原 ——
/// 与 <c>Services/Home/NavCardIcons.cs</c> 的既有做法一致，避免第二份映射表。
/// </para>
/// </remarks>
internal static class NavigationTree
{
    /// <summary>
    /// 把 <see cref="NavItems.Groups"/> 投影为可直接序列化的对象图。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>返回对象图而不是 JSON 字符串</b>：调用方（<c>ShellBridge.GetNavigation</c>）
    /// 会把本方法的结果嵌进 <c>new { groups = … }</c> 再统一序列化。
    /// 若这里先序列化成字符串、外层再序列化一次，前端拿到的 <c>groups</c> 就成了
    /// **被二次编码的字符串** —— <c>v-for</c> 会去遍历字符串的字符，
    /// 表现为"菜单渲染出一堆空行"。这是本次已实测踩过的坑。
    /// </remarks>
    public static object GroupsObject() => NavItems.Groups.Select(group => new
    {
        title = group.Title,
        icon = group.Icon,
        items = group.Items.Select(item => new
        {
            title = item.Title,
            route = item.Route,
            icon = item.Icon,
        }),
    });

    /// <summary>平铺后的叶子项总数（供宿主启动日志与 e2e 断言使用）。</summary>
    public static int ItemCount => NavItems.AllItems.Count();

    /// <summary>分组总数。</summary>
    public static int GroupCount => NavItems.Groups.Count;
}
