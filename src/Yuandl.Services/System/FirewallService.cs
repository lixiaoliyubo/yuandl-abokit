// 【模块】src/Yuandl.Services/System/FirewallService.cs
// 【前端入口】经宿主桥接 NativeBridge.Firewall 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Runtime.InteropServices;
using System.Security.Principal;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.SystemTools;

/// <summary>
/// Windows 防火墙规则管理（B-14）：走官方 <c>HNetCfg.FwPolicy2</c> COM 的 IDispatch 晚绑定。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么用 dynamic 而不是 ComImport 接口</b>：<c>INetFwPolicy2</c> 是双接口，
/// ComImport 声明按 vtable 位置匹配，成员顺序抄错一个就调用到相邻方法且无任何编译期警告；
/// IDispatch 晚绑定按名字分发，天然免疫布局问题，且无需任何包/互操作程序集。
/// </para>
/// <para>
/// <b>权限边界</b>：读规则与配置文件状态普通用户即可；启停规则 / 建规则 / 删规则需要管理员，
/// 拒绝访问时抛 <see cref="HostMessageException"/>（键 <c>FirewallAdminRequired</c>）。
/// </para>
/// <para>
/// <b>规则身份</b>：COM 集合只有「按名字定位」的入口，而同名规则真实存在（如分组共享名），
/// 因此对外的规则键 = 名字 + 协议 + 方向 + 本地端口 + 程序 + 服务 的组合串；
/// 删除调用 <c>Rules.Remove(name)</c> 会移除<b>所有同名规则</b>，数量在列表里随行返回由前端提示。
/// </para>
/// </remarks>
public sealed class FirewallService
{
    private const string PolicyProgId = "HNetCfg.FwPolicy2";
    private const string RuleProgId = "HNetCfg.FWRule";

    /// <summary>
    /// 协议号 → 展示名（NET_FW_IP_PROTOCOL_*）。
    /// </summary>
    private const int ProtocolTcp = 6;
    private const int ProtocolUdp = 17;
    private const int ProtocolIcmpV4 = 1;
    private const int ProtocolIcmpV6 = 58;
    private const int ProtocolAny = 256;

    /// <summary>
    /// 方向（NET_FW_RULE_DIRECTION_）。
    /// </summary>
    private const int DirectionIn = 1;
    private const int DirectionOut = 2;

    /// <summary>
    /// 动作（NET_FW_ACTION_）。
    /// </summary>
    private const int ActionBlock = 0;
    private const int ActionAllow = 1;

    /// <summary>
    /// 配置文件位掩码（NET_FW_PROFILE_TYPE2_）：域 1 / 专用 2 / 公用 4，全部 = 0x7FFFFFFF。
    /// </summary>
    private const int ProfileAll = unchecked((int)0x7FFFFFFF);

    /// <summary>
    /// 单次返回规则数上限，防止几千条规则一次性压爆桥接。
    /// </summary>
    private const int MaxRules = 1000;

    private static readonly char[] KeySeparator = ['\u001F'];

    /// <summary>
    /// 防火墙配置文件状态（域 / 专用 / 公用）。
    /// </summary>
    /// <param name="Enabled">是否启用防火墙。</param>
    /// <param name="DefaultInboundAction">默认入站动作（allow/block）。</param>
    /// <param name="DefaultOutboundAction">默认出站动作（allow/block）。</param>
    /// <param name="BlockAllInboundTraffic">是否阻止所有入站连接（含例外列表）。</param>
    public sealed record FirewallProfileStatus(
        bool Enabled,
        string DefaultInboundAction,
        string DefaultOutboundAction,
        bool BlockAllInboundTraffic);

    /// <summary>
    /// 防火墙总览：三个配置文件 + 当前生效掩码 + 规则总数。
    /// </summary>
    /// <param name="Domain">域配置文件。</param>
    /// <param name="Private">专用配置文件。</param>
    /// <param name="Public">公用配置文件。</param>
    /// <param name="ActiveProfiles">当前活动的配置文件位掩码（1/2/4 组合）。</param>
    /// <param name="RuleCount">规则总数（过滤前）。</param>
    public sealed record FirewallStatus(
        FirewallProfileStatus Domain,
        FirewallProfileStatus Private,
        FirewallProfileStatus Public,
        int ActiveProfiles,
        int RuleCount);

    /// <summary>
    /// 单条防火墙规则。
    /// </summary>
    /// <param name="Key">稳定身份键（启停/删除时原样回传）。</param>
    /// <param name="Name">规则名。</param>
    /// <param name="Description">描述。</param>
    /// <param name="GroupName">所属规则组（本地化组名或 @dll,-id 形式）。</param>
    /// <param name="ApplicationName">关联程序路径（空 = 不限程序）。</param>
    /// <param name="ServiceName">关联服务名（空 = 不限服务）。</param>
    /// <param name="Protocol">协议号（6 TCP / 17 UDP / 1 ICMPv4 / 58 ICMPv6 / 256 任意）。</param>
    /// <param name="ProtocolName">协议展示名。</param>
    /// <param name="LocalPorts">本地端口（空 = 全部）。</param>
    /// <param name="RemotePorts">远程端口（空 = 全部）。</param>
    /// <param name="LocalAddresses">本地地址（空 = 全部）。</param>
    /// <param name="RemoteAddresses">远程地址（空 = 全部）。</param>
    /// <param name="Direction">方向（in/out）。</param>
    /// <param name="Action">动作（allow/block）。</param>
    /// <param name="Enabled">是否启用。</param>
    /// <param name="Profiles">生效配置文件位掩码。</param>
    /// <param name="SameNameCount">集合里同名规则数（删除提示用，列表首条为准确值）。</param>
    public sealed record FirewallRuleInfo(
        string Key,
        string Name,
        string Description,
        string GroupName,
        string ApplicationName,
        string ServiceName,
        int Protocol,
        string ProtocolName,
        string LocalPorts,
        string RemotePorts,
        string LocalAddresses,
        string RemoteAddresses,
        string Direction,
        string Action,
        bool Enabled,
        int Profiles,
        int SameNameCount);

    /// <summary>
    /// 规则过滤条件（全部可选，叠加生效）。
    /// </summary>
    /// <param name="Keyword">关键字（匹配名字/描述/程序/服务/端口/组名，忽略大小写）。</param>
    /// <param name="Direction">方向过滤：in / out / 空。</param>
    /// <param name="Action">动作过滤：allow / block / 空。</param>
    /// <param name="Protocol">协议号过滤（null = 不过滤）。</param>
    /// <param name="EnabledOnly">true = 只看启用的；false = 不过滤。</param>
    /// <param name="MaxCount">返回条数上限（1~1000，缺省 500）。</param>
    public sealed record FirewallRuleFilter(
        string Keyword = "",
        string Direction = "",
        string Action = "",
        int? Protocol = null,
        bool EnabledOnly = false,
        int MaxCount = 500);

    /// <summary>
    /// 新建端口规则入参。
    /// </summary>
    /// <param name="Name">规则名（非空；同名规则已存在时报错）。</param>
    /// <param name="Description">描述。</param>
    /// <param name="Protocol">协议：tcp / udp。</param>
    /// <param name="LocalPorts">本地端口（单个、逗号分隔或范围如 8000-8100）。</param>
    /// <param name="Direction">方向：in / out。</param>
    /// <param name="Action">动作：allow / block。</param>
    /// <param name="Profiles">生效配置文件位掩码（缺省 = 全部）。</param>
    public sealed record FirewallCreateRequest(
        string Name,
        string Description,
        string Protocol,
        string LocalPorts,
        string Direction,
        string Action,
        int Profiles = ProfileAll);

    /// <summary>
    /// 读取防火墙总览（三个配置文件状态 + 规则总数）。不需要管理员。
    /// </summary>
    /// <returns>总览数据。</returns>
    public FirewallStatus GetStatus()
    {
        dynamic policy = CreatePolicy();
        return new FirewallStatus(
            ReadProfile(policy, 1),
            ReadProfile(policy, 2),
            ReadProfile(policy, 4),
            (int)policy.CurrentProfileTypes,
            (int)policy.Rules.Count);
    }

    /// <summary>
    /// 按条件列出规则（服务端过滤，最多 <see cref="MaxRules"/> 条）。不需要管理员。
    /// </summary>
    /// <param name="filter">过滤条件。</param>
    /// <returns>(规则列表, 集合总数, 是否因上限截断)。</returns>
    public (IReadOnlyList<FirewallRuleInfo> Rules, int Total, bool Truncated) ListRules(FirewallRuleFilter filter)
    {
        dynamic policy = CreatePolicy();
        dynamic rules = policy.Rules;

        // 同名规则计数先算好，删除提示要用（COM 只提供按名移除）
        var sameName = new Dictionary<string, int>(StringComparer.Ordinal);
        int total = (int)rules.Count;

        var result = new List<FirewallRuleInfo>();
        int max = Math.Clamp(filter.MaxCount > 0 ? filter.MaxCount : 500, 1, MaxRules);
        bool truncated = false;

        foreach (dynamic rule in rules)
        {
            FirewallRuleInfo info = ReadRule(rule, sameName);
            if (!Matches(info, filter))
            {
                continue;
            }

            if (result.Count >= max)
            {
                truncated = true;
                break;
            }

            result.Add(info);
        }

        // SameNameCount 在过滤循环里只统计了已见过的同名项；用集合层面的计数重建
        var fixedList = result
            .Select(r => r with { SameNameCount = sameName.TryGetValue(r.Name, out int c) ? c : 1 })
            .ToList();
        return (fixedList, total, truncated);
    }

    /// <summary>
    /// 启用 / 停用一条规则（按身份键定位，需要管理员）。
    /// </summary>
    /// <param name="key">列表返回的规则键。</param>
    /// <param name="enabled">目标状态。</param>
    /// <returns>受影响规则数。</returns>
    public int SetRuleEnabled(string key, bool enabled)
    {
        int touched = 0;
        dynamic policy = CreatePolicy();
        foreach (dynamic rule in policy.Rules)
        {
            if (BuildKey(rule) != key)
            {
                continue;
            }

            rule.Enabled = enabled;
            touched++;
        }

        if (touched == 0)
        {
            throw new HostMessageException("pages.host.errors.FirewallRuleGone");
        }

        return touched;
    }

    /// <summary>
    /// 删除规则。按名字移除，<b>会同时删除所有同名规则</b>（数量由列表行的 SameNameCount 提示）。需要管理员。
    /// </summary>
    /// <param name="key">列表返回的规则键。</param>
    /// <returns>实际删除的规则数。</returns>
    public int DeleteRule(string key)
    {
        string? name = null;
        dynamic policy = CreatePolicy();
        foreach (dynamic rule in policy.Rules)
        {
            if (BuildKey(rule) == key)
            {
                name = (string)rule.Name;
                break;
            }
        }

        if (name is null)
        {
            throw new HostMessageException("pages.host.errors.FirewallRuleGone");
        }

        int before = (int)policy.Rules.Count;
        policy.Rules.Remove(name);
        int after = (int)policy.Rules.Count;
        return before - after;
    }

    /// <summary>
    /// 新建端口规则（需要管理员）。同名规则已存在时拒绝。
    /// </summary>
    /// <param name="request">创建入参。</param>
    /// <returns>新规则的身份键。</returns>
    public string CreatePortRule(FirewallCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new HostMessageException("pages.host.errors.FirewallRuleNameRequired");
        }

        int protocol = request.Protocol.Trim().ToLowerInvariant() switch
        {
            "tcp" => ProtocolTcp,
            "udp" => ProtocolUdp,
            _ => throw new HostMessageException(
                "pages.host.errors.FirewallProtocolUnsupported",
                new Dictionary<string, string> { ["protocol"] = request.Protocol }),
        };

        if (string.IsNullOrWhiteSpace(request.LocalPorts))
        {
            throw new HostMessageException("pages.host.errors.FirewallPortRequired");
        }

        int direction = request.Direction.Trim().ToLowerInvariant() switch
        {
            "in" => DirectionIn,
            "out" => DirectionOut,
            _ => throw new HostMessageException(
                "pages.host.errors.FirewallDirectionUnsupported",
                new Dictionary<string, string> { ["direction"] = request.Direction }),
        };

        int action = request.Action.Trim().ToLowerInvariant() switch
        {
            "allow" => ActionAllow,
            "block" => ActionBlock,
            _ => throw new HostMessageException(
                "pages.host.errors.FirewallActionUnsupported",
                new Dictionary<string, string> { ["action"] = request.Action }),
        };

        dynamic policy = CreatePolicy();

        // 建规则前先查重：COM 不阻止同名，但同名会让后续「按名删除」误伤
        foreach (dynamic rule in policy.Rules)
        {
            if (string.Equals((string)rule.Name, request.Name, StringComparison.Ordinal))
            {
                throw new HostMessageException(
                    "pages.host.errors.FirewallRuleNameExists",
                    new Dictionary<string, string> { ["name"] = request.Name });
            }
        }

        dynamic newRule = Activator.CreateInstance(Type.GetTypeFromProgID(RuleProgId, throwOnError: true)!)!;
        newRule.Name = request.Name;
        if (!string.IsNullOrWhiteSpace(request.Description))
        {
            newRule.Description = request.Description;
        }

        newRule.Protocol = protocol;
        newRule.LocalPorts = request.LocalPorts;
        newRule.Direction = direction;
        newRule.Action = action;
        newRule.Enabled = true;
        newRule.Profiles = request.Profiles == 0 ? ProfileAll : request.Profiles;
        policy.Rules.Add(newRule);

        return BuildKey(newRule);
    }

    /// <summary>
    /// 当前进程是否管理员（决定 UI 是否给写操作的入口）。
    /// </summary>
    /// <returns>管理员为真。</returns>
    public static bool IsAdmin()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// 创建 FwPolicy2 COM 实例；把创建失败翻译成统一错误。
    /// </summary>
    /// <returns>晚绑定的策略对象。</returns>
    private static dynamic CreatePolicy()
    {
        Type? type = Type.GetTypeFromProgID(PolicyProgId, throwOnError: false);
        if (type is null)
        {
            throw new HostMessageException("pages.host.errors.FirewallUnavailable");
        }

        try
        {
            return Activator.CreateInstance(type)!;
        }
        catch (COMException ex)
        {
            throw MapComError(ex, "FirewallPolicyOpenFailed");
        }
    }

    /// <summary>
    /// 读单个配置文件的状态。
    /// </summary>
    /// <param name="policy">策略对象。</param>
    /// <param name="profileType">配置文件类型（1 域 / 2 专用 / 4 公用）。</param>
    /// <returns>配置文件状态。</returns>
    private static FirewallProfileStatus ReadProfile(dynamic policy, int profileType)
    {
        return new FirewallProfileStatus(
            (bool)policy.FirewallEnabled[profileType],
            NormalizeAction(policy.DefaultInboundAction[profileType]),
            NormalizeAction(policy.DefaultOutboundAction[profileType]),
            (bool)policy.BlockAllInboundTraffic[profileType]);
    }

    /// <summary>
    /// 把 COM 的默认动作枚举归一成 allow / block。
    /// </summary>
    /// <param name="value">原始值。</param>
    /// <returns>动作名。</returns>
    private static string NormalizeAction(object value)
    {
        return Convert.ToInt32(value) == ActionAllow ? "allow" : "block";
    }

    /// <summary>
    /// 读取一条规则并构造身份键。
    /// </summary>
    /// <param name="rule">规则 COM 对象。</param>
    /// <param name="sameName">同名计数累积表（调用方共享）。</param>
    /// <returns>规则信息。</returns>
    private static FirewallRuleInfo ReadRule(dynamic rule, Dictionary<string, int> sameName)
    {
        string name = SafeString((object)rule.Name);
        if (sameName.TryGetValue(name, out int count))
        {
            sameName[name] = count + 1;
        }
        else
        {
            sameName[name] = 1;
        }

        int protocol = SafeInt((object)rule.Protocol);
        return new FirewallRuleInfo(
            BuildKey(rule),
            name,
            SafeString((object)rule.Description),
            SafeString((object)rule.Grouping),
            SafeString((object)rule.ApplicationName),
            SafeString((object)rule.ServiceName),
            protocol,
            ProtocolName(protocol),
            SafeString((object)rule.LocalPorts),
            SafeString((object)rule.RemotePorts),
            SafeString((object)rule.LocalAddresses),
            SafeString((object)rule.RemoteAddresses),
            SafeInt((object)rule.Direction) == DirectionIn ? "in" : "out",
            NormalizeAction((object)rule.Action),
            (bool)rule.Enabled,
            SafeInt((object)rule.Profiles),
            1);
    }

    /// <summary>
    /// 构造规则的稳定身份键：名字\u001F协议\u001F方向\u001F本地端口\u001F程序\u001F服务。
    /// </summary>
    /// <remarks>
    /// <b>动态性收敛</b>：每个属性读取都先转 <c>object</c>，否则整个方法动态绑定、扩展方法失效。
    /// </remarks>
    /// <param name="rule">规则 COM 对象。</param>
    /// <returns>身份键。</returns>
    private static string BuildKey(dynamic rule)
    {
        return string.Join('\u001F',
            SafeString((object)rule.Name),
            SafeInt((object)rule.Protocol).ToStringInvariant(),
            SafeInt((object)rule.Direction).ToStringInvariant(),
            SafeString((object)rule.LocalPorts),
            SafeString((object)rule.ApplicationName),
            SafeString((object)rule.ServiceName));
    }

    /// <summary>
    /// 判断规则是否匹配过滤条件。
    /// </summary>
    /// <param name="info">规则信息。</param>
    /// <param name="filter">过滤条件。</param>
    /// <returns>匹配为真。</returns>
    private static bool Matches(FirewallRuleInfo info, FirewallRuleFilter filter)
    {
        if (!string.IsNullOrEmpty(filter.Direction) &&
            !string.Equals(info.Direction, filter.Direction, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(filter.Action) &&
            !string.Equals(info.Action, filter.Action, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filter.Protocol is int protocol && info.Protocol != protocol)
        {
            return false;
        }

        if (filter.EnabledOnly && !info.Enabled)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            string keyword = filter.Keyword.Trim();
            bool hit = info.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || info.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || info.GroupName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || info.ApplicationName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || info.ServiceName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || info.LocalPorts.Contains(keyword, StringComparison.OrdinalIgnoreCase);
            if (!hit)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 协议号的展示名。
    /// </summary>
    /// <param name="protocol">协议号。</param>
    /// <returns>TCP / UDP / ICMPv4 / ICMPv6 / Any / 数字。</returns>
    private static string ProtocolName(int protocol)
    {
        return protocol switch
        {
            ProtocolTcp => "TCP",
            ProtocolUdp => "UDP",
            ProtocolIcmpV4 => "ICMPv4",
            ProtocolIcmpV6 => "ICMPv6",
            ProtocolAny => "Any",
            _ => protocol.ToStringInvariant(),
        };
    }

    /// <summary>
    /// 读 COM 属性为字符串；规则里允许为空的字段可能返回 null/DBNull，统一转空串。
    /// </summary>
    /// <remarks>
    /// 🔴 参数必须是 <c>object</c> 而不是 <c>dynamic</c>：dynamic 实参会让整个调用走运行时绑定，
    /// 返回值变成 dynamic，后续扩展方法 / 强类型成员全部失效（RuntimeBinderException）。
    /// dynamic → object 的转换是静态绑定的，在这里收敛动态性。
    /// </remarks>
    /// <param name="value">原始值。</param>
    /// <returns>字符串（永不为 null）。</returns>
    private static string SafeString(object value)
    {
        return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    /// <summary>
    /// 读 COM 属性为 int；空值按 0（ANY）处理。参数为 <c>object</c> 的原因见 <see cref="SafeString"/>。
    /// </summary>
    /// <param name="value">原始值。</param>
    /// <returns>整数。</returns>
    private static int SafeInt(object value)
    {
        try
        {
            return Convert.ToInt32(value);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 把 COM 异常映射成带词条键的业务错误；拒绝访问单列。
    /// </summary>
    /// <param name="exception">COM 异常。</param>
    /// <param name="fallbackCode">非拒绝访问时的错误键后缀。</param>
    /// <returns>可抛出的业务异常。</returns>
    private static HostMessageException MapComError(COMException exception, string fallbackCode)
    {
        if (exception.HResult == unchecked((int)0x80070005))
        {
            return new HostMessageException("pages.host.errors.FirewallAdminRequired");
        }

        return new HostMessageException(
            $"pages.host.errors.{fallbackCode}",
            new Dictionary<string, string> { ["detail"] = exception.Message });
    }
}

/// <summary>
/// int 的不变文化扩展（服务内部小工具）。
/// </summary>
internal static class FirewallIntExtensions
{
    /// <summary>
    /// 按不变文化转字符串。
    /// </summary>
    /// <param name="value">整数。</param>
    /// <returns>字符串。</returns>
    public static string ToStringInvariant(this int value)
    {
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
