// 【宿主桥接】Yuandl.DevTools/Bridge/utility/NativeBridge.Vault.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.Security;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— API 密钥保险箱（#48）。
/// </summary>
/// <remarks>
/// <para>
/// 加密与落盘全在 <see cref="SecretVaultService"/>（DPAPI，当前用户作用域）。
/// 桥接层只做三件事：转发、参数校验、以及**把明文直接写进剪贴板**。
/// </para>
/// <para>
/// 🔴 <see cref="VaultCopy"/> 刻意让明文不经前端往返：页面点「复制」时前端只知道条目 Id，
/// 明文在宿主内取出后立刻交给剪贴板，DevTools 的页面脚本与扩展都拿不到它。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 列出保险箱条目（**不含明文**）。
    /// </summary>
    /// <returns><see cref="SecretVaultSnapshot"/> 的 JSON。</returns>
    public Task<string> VaultList()
    {
        try
        {
            return Task.FromResult(BridgeResult.OkJson(SecretVaultService.List()));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VaultListFailed", ex));
        }
    }

    /// <summary>
    /// 取单条明文（仅供编辑回填）。
    /// </summary>
    /// <param name="id">条目 Id。</param>
    /// <returns><c>{ value }</c>；条目不存在时 <c>NotFound</c>。</returns>
    public Task<string> VaultReveal(string id)
    {
        try
        {
            string? value = SecretVaultService.Reveal((id ?? string.Empty).Trim());
            return Task.FromResult(value is null
                ? BridgeResult.FailJson("NotFound", id ?? string.Empty, "pages.vault.errors.notFound")
                : BridgeResult.OkJson(new { value }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VaultRevealFailed", ex));
        }
    }

    /// <summary>
    /// 新增或更新一条密钥。
    /// </summary>
    /// <param name="requestJson"><see cref="SecretVaultSaveRequest"/> 的 JSON。</param>
    /// <returns>保存后的条目视图（掩码）。</returns>
    public Task<string> VaultSave(string requestJson)
    {
        try
        {
            SecretVaultSaveRequest? request =
                BridgeJson.Deserialize<SecretVaultSaveRequest>(requestJson ?? string.Empty);
            if (request is null)
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidParams", "requestJson is required"));
            }

            return Task.FromResult(BridgeResult.OkJson(SecretVaultService.Save(request)));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VaultSaveFailed", ex));
        }
    }

    /// <summary>
    /// 删除条目。
    /// </summary>
    /// <param name="idsJson">条目 Id 的 JSON 数组。</param>
    /// <returns><c>{ removed }</c>。</returns>
    public Task<string> VaultDelete(string idsJson)
    {
        try
        {
            string[]? ids = BridgeJson.Deserialize<string[]>(idsJson ?? string.Empty);
            if (ids is null || ids.Length == 0)
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty));
            }

            return Task.FromResult(BridgeResult.OkJson(new { removed = SecretVaultService.Delete(ids) }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VaultDeleteFailed", ex));
        }
    }

    /// <summary>
    /// 把某条密钥的明文直接复制到系统剪贴板（明文不进前端）。
    /// </summary>
    /// <param name="id">条目 Id。</param>
    /// <returns>与 <see cref="CopyText"/> 相同的返回结构；条目不存在时 <c>NotFound</c>。</returns>
    public async Task<string> VaultCopy(string id)
    {
        try
        {
            string? value = SecretVaultService.ResolveForCopy((id ?? string.Empty).Trim());
            if (value is null)
            {
                return BridgeResult.FailJson("NotFound", id ?? string.Empty, "pages.vault.errors.notFound");
            }

            return await CopyText(value);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("VaultCopyFailed", ex);
        }
    }
}
