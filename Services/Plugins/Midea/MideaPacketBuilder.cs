// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only
// 移植自 georgezhao2010/midea_ac_lan（MIT）的 midea/core/packet_builder.py。

using System;
using System.Collections.Generic;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>组 0x5A5A 外层帧：填充时间与设备 id、AES-ECB 加密命令、尾部 16 字节 MD5 校验。</summary>
internal static class MideaPacketBuilder
{
    public static byte[] Build(long deviceId, byte[] command, int msgType = 1)
    {
        var packet = new List<byte>(new byte[40]);
        packet[0] = 0x5a;
        packet[1] = 0x5a;
        packet[2] = 0x01;
        packet[3] = 0x11;
        packet[6] = 0x20; // [4],[5] 为长度占位，稍后回填
        var time = PacketTime();
        for (var i = 0; i < 8; i++) packet[12 + i] = time[i];
        var id = BitConverter.GetBytes(deviceId);
        for (var i = 0; i < 8 && i < id.Length; i++) packet[20 + i] = id[i];

        if (msgType != 1)
        {
            packet[3] = 0x10;
            packet[6] = 0x7b;
        }
        else
        {
            packet.AddRange(MideaSecurity.AesEcbEncrypt(command));
        }

        var len = packet.Count + 16;
        packet[4] = (byte)(len & 0xff);
        packet[5] = (byte)((len >> 8) & 0xff);
        packet.AddRange(MideaSecurity.Encode32(packet.ToArray()));
        return packet.ToArray();
    }

    /// <summary>上游 packet_time：yyyyMMddHHmmss + 厘秒，两两一组倒序写成 8 字节。</summary>
    private static byte[] PacketTime()
    {
        var now = DateTime.Now;
        var s = now.ToString("yyyyMMddHHmmss") + (now.Millisecond / 10).ToString("00");
        var b = new byte[8];
        for (var i = 0; i < 16; i += 2)
        {
            var d = int.Parse(s.Substring(i, 2));
            b[7 - i / 2] = (byte)d;
        }
        return b;
    }
}
