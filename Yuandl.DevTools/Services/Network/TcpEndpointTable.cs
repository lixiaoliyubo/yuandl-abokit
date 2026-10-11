using System.Net;
using System.Runtime.InteropServices;
using Yuandl.DevTools.Interop;

namespace Yuandl.DevTools.Services.Network;

/// <summary>
/// 一个 TCP 端点（监听器或已建立的连接）。
/// </summary>
/// <param name="Port">本地端口。</param>
/// <param name="Address">本地地址（<c>IPAddress.ToString()</c> 的文本，与旧版一致）。</param>
/// <param name="ProcessId">拥有该端点的进程 ID。</param>
/// <param name="IsListener">是否为监听状态（否则是已建立的连接）。</param>
internal readonly record struct TcpEndpoint(int Port, string Address, int ProcessId, bool IsListener);

/// <summary>
/// 读取系统 TCP 端点表（<c>GetExtendedTcpTable</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 替换旧版的两处实现：
/// </para>
/// <list type="number">
/// <item>端点枚举：旧版用 BCL 的 <c>IPGlobalProperties.GetActiveTcpListeners()</c> +
///       <c>GetActiveTcpConnections()</c>（这两者**不带进程 ID**）；</item>
/// <item>端口 → 进程 ID：旧版对**每一个端口**执行一次 <c>netstat -ano</c> 再解析文本
///       （端口多时是几十次进程创建，且 <c>line.Contains($":{port} ")</c> 的匹配方式
///       会把连接行的端口也误命中，从而可能返回**错误的 PID**）。</item>
/// </list>
/// <para>
/// 现在一次调用即拿到「地址 / 端口 / 状态 / 拥有者 PID」全表，既去掉 N 次进程创建，
/// 也让 PID 来自内核而非文本解析。
/// </para>
/// <para>
/// <b>枚举顺序刻意与旧版对齐</b>：先全部监听器、再全部连接（旧版就是先 listeners 后
/// connections 拼接），因为页面按 <c>(端口, 协议)</c> 去重时「先到者胜」——
/// 一个端口若同时有 IPv4/IPv6 监听，最终展示哪个地址取决于这个顺序。
/// </para>
/// </remarks>
internal static class TcpEndpointTable
{
    /// <summary>MIB_TCPROW_OWNER_PID 的字节数（6 个 DWORD）。</summary>
    private const int RowSizeV4 = 24;

    /// <summary>MIB_TCP6ROW_OWNER_PID 的字节数。</summary>
    private const int RowSizeV6 = 56;

    /// <summary>
    /// 查询全部 TCP 端点（监听器在前，连接在后；IPv4 与 IPv6 混排）。
    /// </summary>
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

    /// <summary>调用 <c>GetExtendedTcpTable</c>，返回非托管缓冲区（调用方负责 <c>FreeHGlobal</c>）。</summary>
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

    /// <summary>解析表体（前 4 字节为行数，随后是紧凑排列的定长行）。</summary>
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
    private static int DecodePort(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);
}
