// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.PortProxy.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services.Network;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——端口转发（PortProxy 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：规则要落库（<see cref="PortProxyStore"/>，默认连**远程 TiDB**；
/// 详见 README §6.47），转发本身是 <see cref="System.Net.Sockets.TcpListener"/> 的双向搬运 ——
/// 两者都在浏览器沙箱之外。
/// </para>
/// <para>
/// <b>会话状态留在宿主侧</b>：运行中的转发器（监听器 + 取消令牌）无法跨 COM 序列化，
/// 页面只持有从 <c>portproxy.log</c> 收到的日志镜像与一份规则快照。
/// </para>
/// <para>
/// <b>转发不随页面卸载停止</b>：转发服务是单例，页面卸载后转发在后台继续跑 ——
/// <see cref="PortProxyReset"/> <b>刻意不</b>停转发，只回收数据库句柄。
/// </para>
/// <para>
/// <b>校验下沉到宿主</b>："端口范围"、"远程主机非空"、"本地端口重复"、"本地端口已被占用"
/// 四类校验全部在宿主做（重复检查直接查库，比比内存列表更可靠），
/// 返回<b>错误码</b>而不是中文文案，话术仍由 Vue 拼（与 §6.45 同一约定）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 规则库与转发服务的创建 / 取用互斥锁。
    /// </summary>
    private readonly object _portProxyGate = new();

    /// <summary>
    /// 转发服务单例；<c>null</c> 表示尚未创建（不随页面卸载销毁）。
    /// </summary>
    private PortForwardingService? _portForwarding;

    /// <summary>
    /// 规则库实例；<c>null</c> 表示未连接或已在 <see cref="PortProxyReset"/> 中回收。
    /// </summary>
    private PortProxyStore? _portProxyStore;

    // 规则清单（CRUD）

    /// <summary>
    /// 取全部转发规则，并附上"当前是否正在转发"。
    /// </summary>
    /// <returns><c>{ rules }</c> 的 JSON，每条含 id / 端口 / 备注 / 启用态与运行中的 <c>running</c>；数据库未配置时为失败 JSON。</returns>
    public Task<string> PortProxyList()
    {
        lock (_portProxyGate)
        {
            (PortProxyStore? store, string? dbError) = ResolvePortProxyStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            List<PortProxyEntity> rules = store.QueryAll();
            PortForwardingService forwarding = GetOrCreateForwardingLocked();

            var items = rules.Select(rule => new
            {
                id = rule.Id,
                localPort = rule.LocalPort,
                remoteHost = rule.RemoteHost,
                remotePort = rule.RemotePort,
                remark = rule.Remark,
                isEnabled = rule.IsEnabled,
                running = forwarding.IsRunning(rule.Id),
            }).ToList();

            return Task.FromResult(BridgeResult.OkJson(new { rules = items }));
        }
    }

    /// <summary>
    /// 当前正在转发的规则 ID（页面挂载时对齐按钮状态）。
    /// </summary>
    /// <returns><c>{ ids }</c> 的 JSON，<c>ids</c> 为运行中的规则主键数组（为空表示当前没有转发）。</returns>
    public Task<string> PortProxyRunningIds()
    {
        lock (_portProxyGate)
        {
            return Task.FromResult(BridgeResult.OkJson(new { ids = GetOrCreateForwardingLocked().GetRunningIds() }));
        }
    }

    /// <summary>
    /// 新增一条转发规则（校验通过后落库）。
    /// </summary>
    /// <param name="localPort">本地端口。</param>
    /// <param name="remoteHost">远程主机。</param>
    /// <param name="remotePort">远程端口。</param>
    /// <param name="remark">备注（可为空）。</param>
    /// <param name="isEnabled">是否启用。</param>
    /// <returns>成功为 <c>{ id }</c> 的新主键 JSON；校验不通过 / 落库失败 / 数据库未配置时为失败 JSON（含错误码）。</returns>
    public Task<string> PortProxyAdd(
        string localPort, string remoteHost, string remotePort, string remark, string isEnabled)
    {
        lock (_portProxyGate)
        {
            (PortProxyStore? store, string? dbError) = ResolvePortProxyStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            (string Code, string Message)? invalid = ValidateRule(store, 0, localPort, remoteHost, remotePort);
            if (invalid is not null)
            {
                return Task.FromResult(BridgeResult.FailJson(invalid.Value.Code, string.Empty));
            }

            var entity = new PortProxyEntity
            {
                LocalPort = localPort.Trim(),
                RemoteHost = remoteHost.Trim(),
                RemotePort = remotePort.Trim(),
                IsEnabled = ParseFlag(isEnabled),
                // 远程库 PortProxy.Remark 是 NOT NULL（本机遗留库反而可空）→ 空备注写空串，不能写 null
                Remark = remark?.Trim() ?? string.Empty,
            };

            int id = store.Insert(entity);
            return Task.FromResult(id > 0
                ? BridgeResult.OkJson(new { id })
                : BridgeResult.FailJson("InsertFailed", string.Empty, "pages.host.errors.InsertFailed"));
        }
    }

    /// <summary>
    /// 保存（更新）一条转发规则。
    /// </summary>
    /// <param name="id">规则主键。</param>
    /// <param name="localPort">本地端口。</param>
    /// <param name="remoteHost">远程主机。</param>
    /// <param name="remotePort">远程端口。</param>
    /// <param name="remark">备注（可为空）。</param>
    /// <param name="isEnabled">是否启用。</param>
    /// <returns>成功为 <c>{ affected }</c> 的影响行数 JSON；主键非法 / 规则不存在 / 校验失败 / 数据库未配置时为失败 JSON。</returns>
    public Task<string> PortProxySave(
        string id, string localPort, string remoteHost, string remotePort, string remark, string isEnabled)
    {
        if (!TryReadId(id, out int ruleId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", string.Empty, "pages.host.errors.InvalidId"));
        }

        lock (_portProxyGate)
        {
            (PortProxyStore? store, string? dbError) = ResolvePortProxyStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            (string Code, string Message)? invalid = ValidateRule(store, ruleId, localPort, remoteHost, remotePort);
            if (invalid is not null)
            {
                return Task.FromResult(BridgeResult.FailJson(invalid.Value.Code, string.Empty));
            }

            PortProxyEntity? entity = store.QueryAll().FirstOrDefault(a => a.Id == ruleId);
            if (entity is null)
            {
                return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.errors.NotFound"));
            }

            entity.LocalPort = localPort.Trim();
            entity.RemoteHost = remoteHost.Trim();
            entity.RemotePort = remotePort.Trim();
            entity.IsEnabled = ParseFlag(isEnabled);
            // 同上：远程列 NOT NULL，空备注写空串
            entity.Remark = remark?.Trim() ?? string.Empty;

            int affected = store.Update(entity);
            return Task.FromResult(BridgeResult.OkJson(new { affected }));
        }
    }

    /// <summary>
    /// 删除一条转发规则；若它正在转发则先停掉。
    /// </summary>
    /// <param name="id">规则主键。</param>
    /// <returns>成功为 <c>{ removed }</c> 的删除行数 JSON；主键非法或数据库未配置时为失败 JSON。</returns>
    public Task<string> PortProxyDelete(string id)
    {
        if (!TryReadId(id, out int ruleId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", string.Empty, "pages.host.errors.InvalidId"));
        }

        lock (_portProxyGate)
        {
            (PortProxyStore? store, string? dbError) = ResolvePortProxyStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            // 删除规则前必须先停转发 —— 否则会留下一条"跑到进程结束"的孤儿监听器
            GetOrCreateForwardingLocked().StopForwarding(ruleId);
            int removed = store.Delete(ruleId);
            return Task.FromResult(BridgeResult.OkJson(new { removed }));
        }
    }

    // 转发启停

    /// <summary>
    /// 开始转发指定规则（规则参数从库里读，避免信任页面快照）。
    /// </summary>
    /// <param name="id">规则主键。</param>
    /// <returns>成功为 <c>{ started }</c> 的 JSON，<c>false</c> 表示监听端口失败（如已被占用）；主键非法 / 规则不存在 / 数据库未配置时为失败 JSON。</returns>
    public Task<string> PortProxyStart(string id)
    {
        if (!TryReadId(id, out int ruleId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", string.Empty, "pages.host.errors.InvalidId"));
        }

        lock (_portProxyGate)
        {
            (PortProxyStore? store, string? dbError) = ResolvePortProxyStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            PortProxyEntity? rule = store.QueryAll().FirstOrDefault(a => a.Id == ruleId);
            if (rule is null)
            {
                return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.errors.NotFound"));
            }

            bool started = GetOrCreateForwardingLocked()
                .StartForwarding(rule.Id, rule.LocalPort, rule.RemoteHost, rule.RemotePort);
            return Task.FromResult(BridgeResult.OkJson(new { started }));
        }
    }

    /// <summary>
    /// 停止转发指定规则。
    /// </summary>
    /// <param name="id">规则主键。</param>
    /// <returns>成功为 <c>{ stopped = true }</c> 的 JSON；主键非法时为失败 JSON。</returns>
    public Task<string> PortProxyStop(string id)
    {
        if (!TryReadId(id, out int ruleId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", string.Empty, "pages.host.errors.InvalidId"));
        }

        lock (_portProxyGate)
        {
            GetOrCreateForwardingLocked().StopForwarding(ruleId);
            return Task.FromResult(BridgeResult.OkJson(new { stopped = true }));
        }
    }

    /// <summary>
    /// 页面卸载时回收数据库句柄。
    /// </summary>
    /// <returns><c>{ reset = true }</c> 的 JSON，恒为成功。</returns>
    /// <remarks>
    /// ⚠️ <b>刻意不停转发</b>：转发服务是单例、离开页面后继续在后台跑，
    /// 这里是"关掉规则库连接"而不是"停服务"。若在这里 <c>StopAll</c>，
    /// 用户配好规则一切走就断流。
    /// </remarks>
    public Task<string> PortProxyReset()
    {
        PortProxyStore? store;
        lock (_portProxyGate)
        {
            store = _portProxyStore;
            _portProxyStore = null;
        }

        store?.Dispose();
        return Task.FromResult(BridgeResult.OkJson(new { reset = true }));
    }

    // 内部辅助

    /// <summary>
    /// 取规则库实例，无则创建（调用方须持锁）。
    /// </summary>
    /// <returns><c>Store</c> 为 <see langword="null"/> 表示数据库未配置（远程连接串缺失），此时 <c>Error</c> 是给前端的原话说明；配置修好后**下一次调用会重试**，无需重启应用。</returns>
    private (PortProxyStore? Store, string? Error) ResolvePortProxyStoreLocked()
    {
        if (_portProxyStore is not null)
        {
            return (_portProxyStore, null);
        }

        (PortProxyStore? store, string? problem) = PortProxyStore.Create();
        _portProxyStore = store;
        return (store, problem);
    }

    /// <summary>
    /// 取转发服务实例，无则创建并挂上日志事件（调用方须持锁）。
    /// </summary>
    /// <returns>应用级的转发服务实例，多次调用返回同一对象。</returns>
    private PortForwardingService GetOrCreateForwardingLocked()
    {
        if (_portForwarding is null)
        {
            _portForwarding = new PortForwardingService();
            _portForwarding.Message += OnPortProxyLog;
        }

        return _portForwarding;
    }

    /// <summary>
    /// 把转发日志转成 <c>portproxy.log</c> 消息（时间戳前缀由页面拼）。
    /// </summary>
    /// <param name="entry">转发服务产生的一条日志（含规则 Id、词条键与参数）。</param>
    private void OnPortProxyLog(PortForwardLogEntry entry) =>
        _eventHub.Publish(HostMessageNames.PortProxyLog, new
        {
            id = entry.Id,
            message = entry.Detail ?? string.Empty,
            // 有限模板只回词条键 + 参数，界面文案由前端渲染
            messageKey = entry.MessageKey,
            messageParams = entry.MessageParams,
        });

    /// <summary>
    /// 校验一条规则；通过返回 <c>null</c>，否则返回 (错误码, 原始说明)。
    /// </summary>
    /// <remarks>
    /// 四类校验的<b>顺序</b>保持不变（本地端口 → 远程端口 → 远程主机 → 重复 → 被占用），
    /// 这样"同时填错两处"时报的是同一条。错误码与话术一一对应，由 Vue 复述。
    /// </remarks>
    /// <param name="store">规则库（查重与占用检查用）。</param>
    /// <param name="selfId">当前规则主键（新增传 0，用于排除自身）。</param>
    /// <param name="localPort">本地端口。</param>
    /// <param name="remoteHost">远程主机。</param>
    /// <param name="remotePort">远程端口。</param>
    /// <returns>校验通过返回 <c>null</c>；否则返回 (错误码, 原始英文说明) 供调用方回给前端。</returns>
    private static (string Code, string Message)? ValidateRule(
        PortProxyStore store, int selfId, string localPort, string remoteHost, string remotePort)
    {
        if (!int.TryParse(localPort?.Trim(), out int local) || !PortForwardingService.ValidatePort(local))
        {
            return ("InvalidLocalPort", "Local port must be a number between 1 and 65535");
        }

        if (!int.TryParse(remotePort?.Trim(), out int remote) || !PortForwardingService.ValidatePort(remote))
        {
            return ("InvalidRemotePort", "Remote port must be a number between 1 and 65535");
        }

        if (string.IsNullOrWhiteSpace(remoteHost))
        {
            return ("EmptyRemoteHost", "Remote host cannot be empty");
        }

        // 比端口数值而不是字符串（'080' 与 '80' 视为同一个端口）
        bool duplicated = store.QueryAll()
            .Any(a => a.Id != selfId && int.TryParse(a.LocalPort, out int exist) && exist == local);
        if (duplicated)
        {
            return ("DuplicateLocalPort", $"Local port {local} is already in use");
        }

        if (PortForwardingService.IsPortInUse(local))
        {
            return ("LocalPortInUse", $"Local port {local} is taken by another program");
        }

        return null;
    }

    /// <summary>
    /// 解析布尔参数（桥接参数只支持字符串）。
    /// </summary>
    /// <param name="value">桥接传来的字符串，<c>"true"</c>（大小写不敏感）或 <c>"1"</c> 视为真。</param>
    /// <returns>解析出的布尔值；其余任何取值（含 <c>null</c>）均为 <c>false</c>。</returns>
    private static bool ParseFlag(string value) =>
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";
}
