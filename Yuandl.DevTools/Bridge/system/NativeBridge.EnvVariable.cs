// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.EnvVariable.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services;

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
/// <b>写入边界</b>：用户/系统层可通过 <see cref="EnvSetValue"/> / <see cref="EnvDeleteValue"/> /
/// <see cref="EnvCleanPath"/> 修改（.NET 会广播 <c>WM_SETTINGCHANGE</c>，新开的进程立即生效）；
/// 进程层是本会话继承的快照，一律只读。系统层写入需要管理员身份，失败时原样回传异常信息。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 无状态服务实例，三层变量的读 / 写 / 清理都经它完成。
    /// </summary>
    private static readonly EnvironmentVariableService EnvVariableServiceInstance = new();

    /// <summary>
    /// 收集三层环境变量 + PATH 体检结果（通常 &lt; 1s）。
    /// </summary>
    /// <returns>返回三层变量的完整快照与 PATH 问题明细；采集异常时返回 <c>CollectFailed</c>。</returns>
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
            return BridgeResult.FailJsonFromException("CollectFailed", ex);
        }
    }

    /// <summary>
    /// 写入一个用户/系统层变量（value 空串 = 删除）。进程层不接受写入。
    /// </summary>
    /// <param name="scope">作用域：<c>user</c> / <c>system</c>（<c>process</c> 会被拒绝）。</param>
    /// <param name="name">变量名。</param>
    /// <param name="value">变量值；空串表示删除该变量。</param>
    /// <returns>写入结果（含是否成功与失败原因）；异常时返回 <c>SetFailed</c>。</returns>
    public async Task<string> EnvSetValue(string scope, string name, string value)
    {
        try
        {
            EnvironmentVariableService.WriteResult result = await EnvVariableServiceInstance
                .SetValueAsync(scope, name, value)
                .ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("SetFailed", ex);
        }
    }

    /// <summary>
    /// 删除一个用户/系统层变量。
    /// </summary>
    /// <param name="scope">作用域：<c>user</c> / <c>system</c>。</param>
    /// <param name="name">变量名。</param>
    /// <returns>同 <see cref="EnvSetValue"/>：写入结果；异常时返回 <c>SetFailed</c>。</returns>
    public Task<string> EnvDeleteValue(string scope, string name) => EnvSetValue(scope, name, "");

    /// <summary>
    /// 一键清理用户层 PATH（删掉不存在/空/重复条目），返回删除明细。
    /// </summary>
    /// <returns>清理结果（删除条目数与明细）；异常时返回 <c>CleanFailed</c>。</returns>
    public async Task<string> EnvCleanPath()
    {
        try
        {
            EnvironmentVariableService.WriteResult result = await EnvVariableServiceInstance
                .CleanUserPathAsync()
                .ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("CleanFailed", ex);
        }
    }

    /// <summary>
    /// 读取用户层 PATH 的原始值（未展开 %VAR%），供前端做单条目删除。
    /// </summary>
    /// <returns>原始 PATH 字符串；读取异常时返回 <c>GetUserPathFailed</c>。</returns>
    public async Task<string> EnvGetUserPath()
    {
        try
        {
            return await EnvVariableServiceInstance.GetUserRawPathAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("GetUserPathFailed", ex);
        }
    }

    /// <summary>
    /// 整体写回用户层 PATH（REG_EXPAND_SZ，保留 %VAR% 引用）。
    /// </summary>
    /// <param name="raw">完整 PATH 原文（分号分隔，可含未展开的 <c>%VAR%</c>）。</param>
    /// <returns>写入结果；异常时返回 <c>SetUserPathFailed</c>。</returns>
    public async Task<string> EnvSetUserPath(string raw)
    {
        try
        {
            EnvironmentVariableService.WriteResult result = await EnvVariableServiceInstance
                .SetUserPathRawAsync(raw)
                .ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("SetUserPathFailed", ex);
        }
    }
}
