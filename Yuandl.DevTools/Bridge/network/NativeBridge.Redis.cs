// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Redis.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.Network;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— Redis 调试客户端（#44）。
/// </summary>
/// <remarks>
/// 连接是**会话级**资源：`RedisConnect` 拿到的 id 要保管好，
/// 页面卸载时调 `RedisDisconnect`，否则多开几次页面会在宿主里堆连接池。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 建立 Redis 连接。
    /// </summary>
    /// <param name="requestJson"><see cref="RedisConnectRequest"/> 的 JSON。</param>
    /// <returns><see cref="RedisConnectResult"/> 的 JSON。</returns>
    public async Task<string> RedisConnect(string requestJson)
    {
        try
        {
            RedisConnectRequest request = BridgeJson.Deserialize<RedisConnectRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.redis.errors.hostRequired");

            RedisConnectResult result = await RedisClientService.ConnectAsync(request).ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("RedisConnectFailed", ex);
        }
    }

    /// <summary>
    /// SCAN 一页键。
    /// </summary>
    /// <param name="requestJson"><see cref="RedisScanRequest"/> 的 JSON。</param>
    /// <returns><see cref="RedisScanResult"/> 的 JSON。</returns>
    public async Task<string> RedisScan(string requestJson)
    {
        try
        {
            RedisScanRequest request = BridgeJson.Deserialize<RedisScanRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.redis.errors.notConnected");

            RedisScanResult result = await RedisClientService.ScanAsync(request).ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("RedisScanFailed", ex);
        }
    }

    /// <summary>
    /// 读键详情（类型 / TTL / 值）。
    /// </summary>
    /// <param name="requestJson"><see cref="RedisKeyRequest"/> 的 JSON。</param>
    /// <returns><see cref="RedisKeyDetail"/> 的 JSON。</returns>
    public async Task<string> RedisGet(string requestJson)
    {
        try
        {
            RedisKeyRequest request = BridgeJson.Deserialize<RedisKeyRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.redis.errors.keyRequired");

            RedisKeyDetail result = await RedisClientService.GetAsync(request).ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("RedisGetFailed", ex);
        }
    }

    /// <summary>
    /// 写字符串键。
    /// </summary>
    /// <param name="requestJson"><see cref="RedisSetRequest"/> 的 JSON。</param>
    /// <returns><see cref="RedisSetResult"/> 的 JSON。</returns>
    public async Task<string> RedisSet(string requestJson)
    {
        try
        {
            RedisSetRequest request = BridgeJson.Deserialize<RedisSetRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.redis.errors.keyRequired");

            RedisSetResult result = await RedisClientService.SetAsync(request).ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("RedisSetFailed", ex);
        }
    }

    /// <summary>
    /// 删除键。
    /// </summary>
    /// <param name="requestJson"><see cref="RedisDeleteRequest"/> 的 JSON。</param>
    /// <returns><see cref="RedisDeleteResult"/> 的 JSON。</returns>
    public async Task<string> RedisDelete(string requestJson)
    {
        try
        {
            RedisDeleteRequest request = BridgeJson.Deserialize<RedisDeleteRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.redis.errors.keyRequired");

            RedisDeleteResult result = await RedisClientService.DeleteAsync(request).ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("RedisDeleteFailed", ex);
        }
    }

    /// <summary>
    /// 设置 / 移除过期时间。
    /// </summary>
    /// <param name="requestJson"><see cref="RedisTtlRequest"/> 的 JSON。</param>
    /// <returns><see cref="RedisTtlResult"/> 的 JSON。</returns>
    public async Task<string> RedisTtl(string requestJson)
    {
        try
        {
            RedisTtlRequest request = BridgeJson.Deserialize<RedisTtlRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.redis.errors.keyRequired");

            RedisTtlResult result = await RedisClientService.SetTtlAsync(request).ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("RedisTtlFailed", ex);
        }
    }

    /// <summary>
    /// 命令台：执行一条 Redis 命令。
    /// </summary>
    /// <param name="requestJson"><see cref="RedisCommandRequest"/> 的 JSON。</param>
    /// <returns><see cref="RedisCommandResult"/> 的 JSON。</returns>
    public async Task<string> RedisCommand(string requestJson)
    {
        try
        {
            RedisCommandRequest request = BridgeJson.Deserialize<RedisCommandRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.redis.errors.commandRequired");

            RedisCommandResult result = await RedisClientService.ExecuteAsync(request).ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("RedisCommandFailed", ex);
        }
    }

    /// <summary>
    /// 关闭 Redis 连接会话。
    /// </summary>
    /// <param name="connectionId">会话 id。</param>
    /// <returns><see cref="RedisDisconnectResult"/> 的 JSON。</returns>
    public Task<string> RedisDisconnect(string connectionId)
    {
        try
        {
            RedisDisconnectResult result = RedisClientService.Disconnect(connectionId ?? string.Empty);
            return Task.FromResult(BridgeResult.OkJson(result));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("RedisDisconnectFailed", ex));
        }
    }
}
