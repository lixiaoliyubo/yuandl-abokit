/*
 * 旧 `IconManager.cs` 的编译空壳。
 * ----------------------------------------------------------------------------
 * 旧文件头部有：
 *     using Yuandl.Extensions.Windows;
 *     using Yuandl.Common.Helper;
 * 这两个命名空间在本预言机项目里不存在（它们属于旧工程），
 * 直接 `Compile Include` 会因为"using 不存在的命名空间"而编译失败。
 *
 * 另外旧文件里三处调用了 `string.IsNullOrEmpty()` 扩展方法
 * （`ExtractIconFromProcess` / `GetIconBase64` / `GenerateDefaultIconBase64`），
 * 它来自 `Yuandl.Common.Helper`。
 *
 * 这里给出**语义等价**的最小空壳 —— 行为与旧实现一致（就是 `string.IsNullOrEmpty`），
 * 不引入任何额外逻辑，保证"基准 = 旧实现本人"这条不被动摇。
 */

namespace Yuandl.Extensions.Windows
{
    /// <summary>命名空间占位：旧 IconManager 只是 import 了这个命名空间，未使用其中成员。</summary>
    internal static class LegacyWindowsNamespaceAnchor
    {
    }
}

namespace Yuandl.Common.Helper
{
    /// <summary>旧工程字符串扩展的最小等价实现（仅 `IsNullOrEmpty`）。</summary>
    internal static class LegacyStringExtensions
    {
        /// <summary>转录旧 `Yuandl.Common.Helper` 的 `IsNullOrEmpty`（`string.IsNullOrEmpty` 的扩展形态）。</summary>
        public static bool IsNullOrEmpty(this string value) => string.IsNullOrEmpty(value);
    }
}
