using Yuandl.DevTools.Services.Network;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——端口转发（PortProxy 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：规则要落库（<see cref="PortProxyStore"/>，默认连**远程 TiDB**，
/// 与旧版同源；详见 README §6.47），转发本身是 <see cref="System.Net.Sockets.TcpListener"/> 的双向搬运 ——
/// 两者都在浏览器沙箱之外。
/// </para>
/// <para>
/// <b>会话状态留在宿主侧</b>：运行中的转发器（监听器 + 取消令牌）无法跨 COM 序列化，
/// 页面只持有从 <c>portproxy.log</c> 收到的日志镜像与一份规则快照。
/// </para>
/// <para>
/// <b>转发不随页面卸载停止</b>：旧版 <c>PortProxyPageViewModel.Destroy</c> 只退订事件、
/// 清空列表，服务是单例，转发在后台继续跑。新架构保持同样语义 ——
/// <see cref="PortProxyReset"/> <b>刻意不</b>停转发，只回收数据库句柄。
/// </para>
/// <para>
/// <b>校验下沉到宿主</b>：旧版 <c>ValidatePortProxyItem</c> 在 VM 里同时做"端口范围"、
/// "远程主机非空"、"本地端口重复"、"本地端口已被占用"四类校验，其中只有最后一类需要系统能力。
/// 新版四类全部在宿主做（重复检查直接查库，比旧版比内存列表更可靠），
/// 返回<b>错误码</b>而不是中文文案，话术仍由 Vue 拼（与 §6.45 同一约定）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private readonly object _portProxyGate = new();

    private PortForwardingService? _portForwarding;
    private PortProxyStore? _portProxyStore;

    // ---------------------------------------------------------------------
    // 规则清单（CRUD）
    // ---------------------------------------------------------------------

    /// <summary>取全部转发规则，并附上"当前是否正在转发"。</summary>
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

    /// <summary>当前正在转发的规则 ID（页面挂载时对齐按钮状态）。</summary>
    public Task<string> PortProxyRunningIds()
    {
        lock (_portProxyGate)
        {
            return Task.FromResult(BridgeResult.OkJson(new { ids = GetOrCreateForwardingLocked().GetRunningIds() }));
        }
    }

    /// <summary>新增一条转发规则（校验通过后落库）。</summary>
    /// <param name="localPort">本地端口。</param>
    /// <param name="remoteHost">远程主机。</param>
    /// <param name="remotePort">远程端口。</param>
    /// <param name="remark">备注（可为空）。</param>
    /// <param name="isEnabled">是否启用。</param>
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
                return Task.FromResult(BridgeResult.FailJson(invalid.Value.Code, invalid.Value.Message));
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
                : BridgeResult.FailJson("InsertFailed", "新增失败"));
        }
    }

    /// <summary>保存（更新）一条转发规则。</summary>
    /// <param name="id">规则主键。</param>
    /// <param name="localPort">本地端口。</param>
    /// <param name="remoteHost">远程主机。</param>
    /// <param name="remotePort">远程端口。</param>
    /// <param name="remark">备注（可为空）。</param>
    /// <param name="isEnabled">是否启用。</param>
    public Task<string> PortProxySave(
        string id, string localPort, string remoteHost, string remotePort, string remark, string isEnabled)
    {
        if (!TryReadId(id, out int ruleId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", $"规则 ID 不合法：{id}"));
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
                return Task.FromResult(BridgeResult.FailJson(invalid.Value.Code, invalid.Value.Message));
            }

            PortProxyEntity? entity = store.QueryAll().FirstOrDefault(a => a.Id == ruleId);
            if (entity is null)
            {
                return Task.FromResult(BridgeResult.FailJson("NotFound", $"找不到规则 {ruleId}"));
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

    /// <summary>删除一条转发规则；若它正在转发则先停掉。</summary>
    /// <param name="id">规则主键。</param>
    public Task<string> PortProxyDelete(string id)
    {
        if (!TryReadId(id, out int ruleId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", $"规则 ID 不合法：{id}"));
        }

        lock (_portProxyGate)
        {
            (PortProxyStore? store, string? dbError) = ResolvePortProxyStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            // 旧版直接删库、不停转发 —— 会留下一条"跑到进程结束"的孤儿监听器
            GetOrCreateForwardingLocked().StopForwarding(ruleId);
            int removed = store.Delete(ruleId);
            return Task.FromResult(BridgeResult.OkJson(new { removed }));
        }
    }

    // ---------------------------------------------------------------------
    // 转发启停
    // ---------------------------------------------------------------------

    /// <summary>开始转发指定规则（规则参数从库里读，避免信任页面快照）。</summary>
    /// <param name="id">规则主键。</param>
    public Task<string> PortProxyStart(string id)
    {
        if (!TryReadId(id, out int ruleId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", $"规则 ID 不合法：{id}"));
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
                return Task.FromResult(BridgeResult.FailJson("NotFound", $"找不到规则 {ruleId}"));
            }

            bool started = GetOrCreateForwardingLocked()
                .StartForwarding(rule.Id, rule.LocalPort, rule.RemoteHost, rule.RemotePort);
            return Task.FromResult(BridgeResult.OkJson(new { started }));
        }
    }

    /// <summary>停止转发指定规则。</summary>
    /// <param name="id">规则主键。</param>
    public Task<string> PortProxyStop(string id)
    {
        if (!TryReadId(id, out int ruleId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", $"规则 ID 不合法：{id}"));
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
    /// <remarks>
    /// ⚠️ <b>刻意不停转发</b>：旧版离开页面后转发继续在后台跑（服务是单例），
    /// 这里是"关掉规则库连接"而不是"停服务"。若在这里 <c>StopAll</c>，
    /// 用户配好规则一切走就断流，与旧版行为不符。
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

    // ---------------------------------------------------------------------
    // 内部辅助
    // ---------------------------------------------------------------------

    /// <summary>
    /// 取规则库实例，无则创建（调用方须持锁）。
    /// </summary>
    /// <returns>
    /// <c>Store</c> 为 <see langword="null"/> 表示数据库未配置（远程连接串缺失），
    /// 此时 <c>Error</c> 是给前端的原话说明；配置修好后**下一次调用会重试**，无需重启应用。
    /// </returns>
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

    /// <summary>取转发服务实例，无则创建并挂上日志事件（调用方须持锁）。</summary>
    private PortForwardingService GetOrCreateForwardingLocked()
    {
        if (_portForwarding is null)
        {
            _portForwarding = new PortForwardingService();
            _portForwarding.Message += OnPortProxyLog;
        }

        return _portForwarding;
    }

    /// <summary>把转发日志转成 <c>portproxy.log</c> 消息（时间戳前缀由页面拼）。</summary>
    private void OnPortProxyLog(int id, string message) =>
        _eventHub.Publish(HostMessageNames.PortProxyLog, new { id, message });

    /// <summary>
    /// 校验一条规则；通过返回 <c>null</c>，否则返回 (错误码, 原始说明)。
    /// </summary>
    /// <remarks>
    /// 旧版四类校验的<b>顺序</b>保持不变（本地端口 → 远程端口 → 远程主机 → 重复 → 被占用），
    /// 这样"同时填错两处"时报的是旧版同一条。错误码与旧话术一一对应，由 Vue 复述。
    /// </remarks>
    /// <param name="store">规则库（查重与占用检查用）。</param>
    /// <param name="selfId">当前规则主键（新增传 0，用于排除自身）。</param>
    /// <param name="localPort">本地端口。</param>
    /// <param name="remoteHost">远程主机。</param>
    /// <param name="remotePort">远程端口。</param>
    private static (string Code, string Message)? ValidateRule(
        PortProxyStore store, int selfId, string localPort, string remoteHost, string remotePort)
    {
        if (!int.TryParse(localPort?.Trim(), out int local) || !PortForwardingService.ValidatePort(local))
        {
            return ("InvalidLocalPort", "本地端口必须是 1-65535 之间的数字");
        }

        if (!int.TryParse(remotePort?.Trim(), out int remote) || !PortForwardingService.ValidatePort(remote))
        {
            return ("InvalidRemotePort", "远程端口必须是 1-65535 之间的数字");
        }

        if (string.IsNullOrWhiteSpace(remoteHost))
        {
            return ("EmptyRemoteHost", "远程主机不能为空");
        }

        // 旧版比的是字符串，这里比端口数值（'080' 与 '80' 视为同一个端口）
        bool duplicated = store.QueryAll()
            .Any(a => a.Id != selfId && int.TryParse(a.LocalPort, out int exist) && exist == local);
        if (duplicated)
        {
            return ("DuplicateLocalPort", $"本地端口 {local} 已被使用");
        }

        if (PortForwardingService.IsPortInUse(local))
        {
            return ("LocalPortInUse", $"本地端口 {local} 已被其他程序占用");
        }

        return null;
    }

    /// <summary>解析布尔参数（桥接参数只支持字符串）。</summary>
    private static bool ParseFlag(string value) =>
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";
}
