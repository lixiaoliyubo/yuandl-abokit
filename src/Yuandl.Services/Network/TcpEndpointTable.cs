// 【模块】src/Yuandl.Services/Network/TcpEndpointTable.cs
// 【前端入口】经宿主桥接 NativeBridge.Duplicate 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Net;
using System.Runtime.InteropServices;
using Yuandl.Platform.Interop;

namespace Yuandl.Services.Network;

/// <summary>
/// 一个 TCP 端点（监听器或已建立的连接）。
/// </summary>
/// <param name="Port">本地端口。</param>
/// <param name="Address">本地地址（<c>IPAddress.ToString()</c> 的文本）。</param>
/// <param name="ProcessId">拥有该端点的进程 ID。</param>
/// <param name="IsListener">是否为监听状态（否则是已建立的连接）。</param>
internal readonly record struct TcpEndpoint(int Port, string Address, int ProcessId, bool IsListener);

/// <summary>
/// 读取系统 TCP 端点表（<c>GetExtendedTcpTable</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 一次调用即拿到「地址 / 端口 / 状态 / 拥有者 PID」全表，PID 来自内核而非文本解析
/// （<c>line.Contains($":{port} ")</c> 之类文本匹配会把连接行的端口误命中，返回错误的 PID）。
/// </para>
/// <para>
/// <b>枚举顺序</b>：先全部监听器、再全部连接，因为页面按 <c>(端口, 协议)</c> 去重时
/// 「先到者胜」—— 一个端口若同时有 IPv4/IPv6 监听，最终展示哪个地址取决于这个顺序。
/// </para>
/// </remarks>
internal static class TcpEndpointTable
{
    /// <summary>
    /// MIB_TCPROW_OWNER_PID 的字节数（6 个 DWORD）。
    /// </summary>
    private const int RowSizeV4 = 24;

    /// <summary>
    /// MIB_TCP6ROW_OWNER_PID 的字节数。
    /// </summary>
    private const int RowSizeV6 = 56;

    /// <summary>
    /// 查询全部 TCP 端点（监听器在前，连接在后；IPv4 与 IPv6 混排）。
    /// </summary>
    /// <returns>端点列表；端口或 PID 非正的无效行已剔除，查询失败的一族地址直接跳过。</returns>
    public static List<TcpEndpoint> QueryAll()
    {
        var listeners = new List<TcpEndpoint>();
        var connections = new List<TcpEndpoint>();

        foreach (bool ipv6 in new[] { false, true })
        {
            IntPtr buffer = Query(ipv6 ? PortInterop.AF_INET6 : PortInterop.AF_INET);
            if (buffer == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                Parse(buffer, ipv6, listeners, connections);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        listeners.AddRange(connections);
        return listeners;
    }

    /// <summary>
    /// 调用 <c>GetExtendedTcpTable</c>，返回非托管缓冲区（调用方负责 <c>FreeHGlobal</c>）。
    /// </summary>
    /// <param name="addressFamily"><c>AF_INET</c> 或 <c>AF_INET6</c>。</param>
    /// <returns>非托管缓冲区指针；查询失败或无数据时返回 <see cref="IntPtr.Zero"/>。</returns>
    private static IntPtr Query(int addressFamily)
    {
        int size = 0;
        int status = PortInterop.GetExtendedTcpTable(
            IntPtr.Zero, ref size, false, addressFamily, PortInterop.TCP_TABLE_OWNER_PID_ALL, 0);
        if (status != PortInterop.ERROR_INSUFFICIENT_BUFFER || size <= 0)
        {
            return IntPtr.Zero;
        }

        IntPtr buffer = Marshal.AllocHGlobal(size);
        status = PortInterop.GetExtendedTcpTable(
            buffer, ref size, false, addressFamily, PortInterop.TCP_TABLE_OWNER_PID_ALL, 0);
        if (status != PortInterop.NO_ERROR)
        {
            Marshal.FreeHGlobal(buffer);
            return IntPtr.Zero;
        }

        return buffer;
    }

    /// <summary>
    /// 解析表体（前 4 字节为行数，随后是紧凑排列的定长行）。
    /// </summary>
    /// <param name="buffer">来自 <see cref="Query"/> 的非托管表体（调用方负责释放）。</param>
    /// <param name="ipv6">是否按 IPv6 行结构（56 字节）解析。</param>
    /// <param name="listeners">接收监听态端点的列表。</param>
    /// <param name="connections">接收已建立连接端点的列表。</param>
    private static void Parse(IntPtr buffer, bool ipv6, List<TcpEndpoint> listeners, List<TcpEndpoint> connections)
    {
        int count = Marshal.ReadInt32(buffer, 0);
        int rowSize = ipv6 ? RowSizeV6 : RowSizeV4;
        IntPtr row = IntPtr.Add(buffer, 4);

        for (int i = 0; i < count; i++, row = IntPtr.Add(row, rowSize))
        {
            int state = Marshal.ReadInt32(row, 0);
            string address;
            int port;
            int processId;

            if (ipv6)
            {
                byte[] bytes = new byte[16];
                Marshal.Copy(IntPtr.Add(row, 4), bytes, 0, 16);
                address = new IPAddress(bytes).ToString();
                port = DecodePort(Marshal.ReadInt32(row, 24));
                processId = Marshal.ReadInt32(row, 52);
            }
            else
            {
                int raw = Marshal.ReadInt32(row, 4);
                address = new IPAddress(new[]
                {
                    (byte)(raw & 0xFF),
                    (byte)((raw >> 8) & 0xFF),
                    (byte)((raw >> 16) & 0xFF),
                    (byte)((raw >> 24) & 0xFF),
                }).ToString();
                port = DecodePort(Marshal.ReadInt32(row, 8));
                processId = Marshal.ReadInt32(row, 20);
            }

            if (port <= 0 || processId <= 0)
            {
                continue;
            }

            var endpoint = new TcpEndpoint(port, address, processId, state == PortInterop.MIB_TCP_STATE_LISTEN);
            (endpoint.IsListener ? listeners : connections).Add(endpoint);
        }
    }

    /// <summary>
    /// 端口字段按网络字节序存放于低 16 位，故高低字节互换才是实际端口号。
    /// </summary>
    /// <param name="raw">内核返回的原始 DWORD（网络字节序）。</param>
    /// <returns>主机字节序的端口号。</returns>
    private static int DecodePort(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);
}
