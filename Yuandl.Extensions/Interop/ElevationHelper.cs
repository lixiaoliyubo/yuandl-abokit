using System.Security.Principal;

namespace Yuandl.Extensions.Interop;

/// <summary>
/// 进程权限相关辅助。
/// </summary>
internal static class ElevationHelper
{
    /// <summary>
    /// 当前进程是否以管理员身份运行。
    /// </summary>
    /// <remarks>
    /// 阶段 0 的 <c>app.manifest</c> 为 <c>asInvoker</c>，此处通常返回 <see langword="false"/>；
    /// 接入全局钩子 / 注册表 / 端口转发等能力后会把清单改为 <c>requireAdministrator</c>。
    /// </remarks>
    public static bool IsElevated()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
