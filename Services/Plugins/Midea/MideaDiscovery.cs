// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only
// 移植自 georgezhao2010/midea_ac_lan（MIT）的 midea/core/discover.py。

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>UDP 发现到的一台美的设备。</summary>
public sealed record MideaDiscovered(long DeviceId, int Type, string Ip, int Port, string Model, string Sn, int Protocol)
{
    /// <summary>产品类型名（空调 / 冰箱 / 风扇…），取自 MideaDeviceCatalog。</summary>
    public string TypeName => MideaDeviceCatalog.TypeName(Type);
}

/// <summary>局域网 UDP 广播发现：向每个私有网段广播地址的 6445 / 20086 端口发探测包并解析回包。</summary>
internal static class MideaDiscovery
{
    // 上游 BROADCAST_MSG（72 字节）。
    private static readonly byte[] BroadcastMsg =
    {
        0x5a, 0x5a, 0x01, 0x11, 0x48, 0x00, 0x92, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x7f, 0x75, 0xbd, 0x6b, 0x3e, 0x4f, 0x8b, 0x76,
        0x2e, 0x84, 0x9c, 0x6e, 0x57, 0x8d, 0x65, 0x90,
        0x03, 0x6e, 0x9d, 0x43, 0x42, 0xa5, 0x0f, 0x1f,
        0x56, 0x9e, 0xb8, 0xec, 0x91, 0x8e, 0x92, 0xe5,
    };

    private static readonly int[] Ports = { 6445, 20086 };

    public static async Task<IReadOnlyList<MideaDiscovered>> DiscoverAsync(int timeoutMs = 5000,
        CancellationToken ct = default)
    {
        var found = new List<MideaDiscovered>();
        var seen = new HashSet<long>();

        var targets = AllBroadcastAddresses();

        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.EnableBroadcast = true;
        try { udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0)); }
        catch { /* 绑定失败仍尝试发送 */ }

        // 连发两轮：个别设备对单次广播丢包，补一轮成本极低。
        for (var round = 0; round < 2 && !ct.IsCancellationRequested; round++)
        {
            foreach (var addr in targets)
            {
                if (!IPAddress.TryParse(addr, out var ip)) continue;
                foreach (var port in Ports)
                {
                    try { await udp.SendAsync(BroadcastMsg, BroadcastMsg.Length, new IPEndPoint(ip, port)); }
                    catch { /* 某网段不可达不影响其它网段 */ }
                }
            }
            if (round == 0)
            {
                try { await Task.Delay(150, ct); } catch (OperationCanceledException) { break; }
            }
        }

        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!ct.IsCancellationRequested)
        {
            var remain = deadline - DateTime.UtcNow;
            if (remain <= TimeSpan.Zero) break;

            UdpReceiveResult result;
            try
            {
                var receive = udp.ReceiveAsync();
                var finished = await Task.WhenAny(receive, Task.Delay(remain, ct));
                if (finished != receive) break;
                result = await receive;
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            catch { break; }

            // 关键：IP 取回包来源地址（此前误传空串，导致发现到设备却没有 IP、无法填入）。
            var sourceIp = result.RemoteEndPoint.Address.ToString();
            var parsed = TryParse(result.Buffer, sourceIp);
            if (parsed is not null && seen.Add(parsed.DeviceId)) found.Add(parsed);
        }

        return found;
    }

    /// <summary>解析一条发现回包（协议 2 = 5A5A 明文，协议 3 = 8370 包裹）。协议 1 XML 本期不支持。</summary>
    private static MideaDiscovered? TryParse(byte[] buffer, string sourceIp)
    {
        try
        {
            if (buffer.Length < 104) return null;
            var data = buffer;
            int protocol;
            if (data[0] == 0x5a && data[1] == 0x5a)
            {
                protocol = 2;
            }
            else if (data[0] == 0x83 && data[1] == 0x70)
            {
                protocol = 3;
                if (data.Length >= 26 && data[8] == 0x5a && data[9] == 0x5a)
                    data = data[8..^16];
            }
            else
            {
                return null;
            }

            if (data.Length < 42) return null;

            var deviceId = (long)data[20] | ((long)data[21] << 8) | ((long)data[22] << 16)
                           | ((long)data[23] << 24) | ((long)data[24] << 32) | ((long)data[25] << 40);

            var encrypt = data[40..^16];
            var reply = MideaSecurity.AesEcbDecrypt(encrypt);
            if (reply.Length < 42) return null;

            var ssidLen = reply[40];
            if (41 + ssidLen > reply.Length) return null;
            var ssid = System.Text.Encoding.UTF8.GetString(reply, 41, ssidLen);
            var parts = ssid.Split('_');
            if (parts.Length < 2) return null;
            var deviceType = Convert.ToInt32(parts[1], 16);
            var port = Bytes2Port(reply, 4);
            var model = Sanitize(System.Text.Encoding.UTF8.GetString(reply, 17, 8));
            var sn = Sanitize(System.Text.Encoding.UTF8.GetString(reply, 8, 32));

            return new MideaDiscovered(deviceId, deviceType, sourceIp, port, model, sn, protocol);
        }
        catch
        {
            return null;
        }
    }

    private static int Bytes2Port(byte[] b, int offset)
    {
        return b[offset] | (b[offset + 1] << 8) | (b[offset + 2] << 16) | (b[offset + 3] << 24);
    }

    /// <summary>把 SN / 型号里的非可打印字符与首尾空白清掉，避免读到乱码字节。</summary>
    private static string Sanitize(string s)
    {
        var chars = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch is '\0') break;
            if (char.IsControl(ch)) continue;
            chars.Append(ch);
        }
        return chars.ToString().Trim();
    }

    /// <summary>
    /// 枚举要广播的地址：每个启用网卡的 IPv4 子网广播地址 + 全局受限广播 255.255.255.255。
    /// 跳过回环 / 链路本地（169.254）/ 掩码缺失按 /24 估算 / /32 无广播。
    /// </summary>
    private static List<string> AllBroadcastAddresses()
    {
        var nets = new List<string>();
        void Add(string addr) { if (!nets.Contains(addr)) nets.Add(addr); }

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var ip = ua.Address.GetAddressBytes();
                if (ip.Length != 4) continue;
                if (ip[0] == 127) continue;                       // 回环
                if (ip[0] == 169 && ip[1] == 254) continue;        // 链路本地/APIPA

                var mk = ua.IPv4Mask?.GetAddressBytes();
                if (mk is null || mk.Length != 4)
                    mk = new byte[] { 255, 255, 255, 0 };          // 掩码缺失按 /24 估算

                // /32：自身即广播，跳过
                if (mk[0] == 255 && mk[1] == 255 && mk[2] == 255 && mk[3] == 255) continue;

                var broadcast = new byte[4];
                for (var i = 0; i < 4; i++) broadcast[i] = (byte)(ip[i] | (byte)~mk[i]);
                Add($"{broadcast[0]}.{broadcast[1]}.{broadcast[2]}.{broadcast[3]}");
            }
        }

        Add("255.255.255.255"); // 受限广播兜底
        return nets;
    }
}
