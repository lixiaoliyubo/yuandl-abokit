using Yuandl.DevTools.Services;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 环境变量可视化（EnvVars 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：读注册表里的用户/系统级环境变量、访问任意 PATH 目录、
/// 判断目录是否存在，WebView2 都做不到（只有"用户手选文件"的能力）。
/// </para>
/// <para>
/// <b>只读，不带写入能力</b>：改环境变量要广播 <c>WM_SETTINGCHANGE</c> 才对新进程生效，
/// 且改错会让整台机器上的工具链失效。这一版只做"看清楚"，写入留给系统设置面板。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private static readonly EnvironmentVariableService EnvVariableServiceInstance = new();

    /// <summary>收集三层环境变量 + PATH 体检结果（通常 &lt; 1s）。</summary>
    public async Task<string> EnvCollect()
    {
        try
        {
            EnvironmentVariableService.EnvOutcome outcome = await EnvVariableServiceInstance
                .CollectAsync()
                .ConfigureAwait(false);
            return BridgeResult.OkJson(outcome);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("CollectFailed", ex.Message);
        }
    }
}
