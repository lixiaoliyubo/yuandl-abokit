// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.WakeOnLan.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——Wake-on-LAN 网络唤醒（远程开机页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么放宿主</b>：浏览器不允许往任意端口发原始 UDP 广播
/// （<c>fetch</c>/<c>WebSocket</c> 都做不了），只有原生 socket 能发魔术包。
/// </para>
/// <para>
/// <b>魔术包格式</b>：6 字节 <c>0xFF</c> + 目标 MAC 重复 16 次（102 字节），
/// 以 UDP 广播到指定端口（默认 9，常见还有 7）。兼容
/// <c>AA-BB-CC-DD-EE-FF</c> / <c>AA:BB:CC:DD:EE:FF</c> / 无分隔共三种写法。
/// </para>
/// <para>
/// <b>为什么连发三包</b>：UDP 广播不可靠，且唤醒成功与否前端无从感知
/// （目标机刚开机时网络栈未就绪）。间隔 200ms 连发降低丢包概率。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 向目标 MAC 发送 Wake-on-LAN 魔术包（UDP 广播，连发 3 包）。
    /// </summary>
    /// <param name="mac">MAC 地址，支持 <c>-</c> / <c>:</c> 分隔或无分隔</param>
    /// <param name="port">目标 UDP 端口，默认 9；空串 / 0 用默认值</param>
    /// <returns>BridgeResult JSON：<c>{ sent, packets, mac, broadcast }</c></returns>
    public Task<string> WakeOnLan(string mac, string port)
    {
        // 解析 MAC：剥离分隔符后必须恰好 12 位十六进制
        string hex = new string((mac ?? "").Where(char.IsAsciiLetterOrDigit).ToArray());
        if (hex.Length != 12 || hex.Any(c => !Uri.IsHexDigit(c)))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidMac", string.Empty, "pages.host.errors.InvalidMac"));
        }

        byte[] macBytes = Enumerable.Range(0, 6)
            .Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16))
            .ToArray();

        if (!int.TryParse(port, out int portNum) || portNum is < 1 or > 65535)
        {
            portNum = 9;
        }

        // 魔术包：6 × 0xFF + 16 × MAC
        byte[] packet = new byte[6 + 16 * 6];
        Array.Fill(packet, (byte)0xFF, 0, 6);
        for (int i = 0; i < 16; i++)
        {
            Array.Copy(macBytes, 0, packet, 6 + i * 6, 6);
        }

        string macText = string.Join(':', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));

        return Task.Run(() =>
        {
            try
            {
                // 取本机各网卡的广播地址（点分 + 255 结尾兜底），逐个广播提高跨网段命中率
                var targets = new List<string> { "255.255.255.255" };
                try
                {
                    foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (nic.OperationalStatus != OperationalStatus.Up ||
                            nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        {
                            continue;
                        }
                        foreach (UnicastIPAddressInformation info in nic.GetIPProperties().UnicastAddresses)
                        {
                            if (info.Address.AddressFamily != AddressFamily.InterNetwork ||
                                info.IPv4Mask is null)
                            {
                                continue;
                            }
                            byte[] addr = info.Address.GetAddressBytes();
                            byte[] mask = info.IPv4Mask.GetAddressBytes();
                            byte[] bcast = new byte[4];
                            for (int i = 0; i < 4; i++)
                            {
                                bcast[i] = (byte)(addr[i] | ~mask[i]);
                            }
                            string s = new IPAddress(bcast).ToString();
                            if (!targets.Contains(s))
                            {
                                targets.Add(s);
                            }
                        }
                    }
                }
                catch
                {
                    // 枚举网卡失败不致命：255.255.255.255 全局广播兜底
                }

                int sent = 0;
                using var udp = new UdpClient();
                udp.EnableBroadcast = true;
                foreach (string target in targets)
                {
                    var endpoint = new IPEndPoint(IPAddress.Parse(target), portNum);
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        udp.Send(packet, packet.Length, endpoint);
                        sent++;
                        Thread.Sleep(200);
                    }
                }

                return BridgeResult.OkJson(new
                {
                    sent,
                    packets = sent,
                    mac = macText,
                    port = portNum,
                    broadcast = targets.ToArray(),
                });
            }
            catch (Exception)
            {
                return BridgeResult.FailJson("WakeFailed", string.Empty, "pages.host.errors.WakeFailed");
            }
        });
    }
}
