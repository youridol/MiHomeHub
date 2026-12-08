// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only
// 移植自 georgezhao2010/midea_ac_lan（MIT）的 midea/core/message.py 与 midea/devices/ac/message.py。

using System;
using System.Collections.Generic;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>空调设置项（下发用）。</summary>
internal sealed class MideaAcSet
{
    public bool Power { get; set; }
    public bool PromptTone { get; set; } = true;
    public int Mode { get; set; }               // 0自动 1制冷 2除湿 3制热 4送风
    public double TargetTemperature { get; set; } = 24;
    public int FanRaw { get; set; } = 0x66;      // midea 原始风速字节
    public bool SwingVertical { get; set; }
    public bool SwingHorizontal { get; set; }
}

/// <summary>构造 0xAA 内层命令帧（查询 / 设置），并解析设备回帧为属性字典。</summary>
internal static class MideaMessage
{
    private const byte DeviceTypeAc = 0xAC;
    private const byte MsgSet = 0x02;
    private const byte MsgQuery = 0x03;
    private const byte MsgNotify1 = 0x04;
    private const byte MsgNotify2 = 0x05;

    private static byte _messageSerial;

    // ===== 组帧 =====

    private static byte[] Serialize(byte protocolVersion, byte messageType, byte[] body)
    {
        // body 已含 bodyType + 载荷 + messageId + crc8
        var header = new byte[10];
        header[0] = 0xAA;
        header[1] = (byte)(10 + body.Length);
        header[2] = DeviceTypeAc;
        header[8] = protocolVersion;
        header[9] = messageType;

        var stream = new List<byte>(header);
        stream.AddRange(body);
        var arr = stream.ToArray();
        var res = new byte[arr.Length + 1];
        Array.Copy(arr, res, arr.Length);
        res[^1] = MideaCrc8.Checksum(arr[1..]);
        return res;
    }

    private static byte[] AcBody(byte bodyType, byte[] payload)
    {
        _messageSerial++;
        if (_messageSerial >= 254) _messageSerial = 1;
        var body = new List<byte>(payload.Length + 3) { bodyType };
        body.AddRange(payload);
        body.Add(_messageSerial);
        body.Add(MideaCrc8.Calculate(body.ToArray()));
        return body.ToArray();
    }

    public static byte[] Query(byte protocolVersion)
    {
        var payload = new byte[]
        {
            0x81, 0x00, 0xFF, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00,
        };
        return Serialize(protocolVersion, MsgQuery, AcBody(0x41, payload));
    }

    public static byte[] PowerQuery(byte protocolVersion)
    {
        // 该帧不带 message id，直接 [0x41]+载荷+CRC
        var body = new List<byte> { 0x41, 0x21, 0x01, 0x44, 0x00, 0x01 };
        body.Add(MideaCrc8.Calculate(body.ToArray()));
        return Serialize(protocolVersion, MsgQuery, body.ToArray());
    }

    public static byte[] NewProtocolQuery(byte protocolVersion)
    {
        ushort[] tags = { 0x0042, 0x0018, 0x0015, 0x0017, 0x0233, 0x004b };
        var payload = new List<byte> { (byte)tags.Length };
        foreach (var tag in tags)
        {
            payload.Add((byte)(tag & 0xFF));
            payload.Add((byte)(tag >> 8));
        }
        return Serialize(protocolVersion, MsgQuery, AcBody(0xB1, payload.ToArray()));
    }

    public static byte[] GeneralSet(byte protocolVersion, MideaAcSet s)
    {
        var power = s.Power ? 1 : 0;
        var promptTone = s.PromptTone ? 0x40 : 0;
        // 界面模式 0..4（自动/制冷/除湿/制热/送风）与美的协议模式 1..5 差 1：下发 +1
        var mode = ((s.Mode + 1) << 5) & 0xe0;
        var temp = (int)s.TargetTemperature & 0x0f;
        if ((int)Math.Round(s.TargetTemperature * 2) % 2 != 0) temp |= 0x10;
        var fan = s.FanRaw & 0x7f;
        var swing = 0x30 | (s.SwingVertical ? 0x0c : 0) | (s.SwingHorizontal ? 0x03 : 0);

        var payload = new byte[]
        {
            (byte)(power | promptTone),
            (byte)(mode | temp),
            (byte)fan,
            0x00, 0x00, 0x00,
            (byte)swing,
            0x00,             // boost
            0x00,             // smart_eye|dry|aux|eco
            0x00,             // temp_fahrenheit|sleep|boost1
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00,
            0x00,             // natural_wind
            0x00, 0x00, 0x00,
            0x00,             // frost_protect
            0x00,             // comfort_mode
        };
        return Serialize(protocolVersion, MsgSet, AcBody(0x40, payload));
    }

    // ===== 解析回帧 =====

    /// <summary>
    /// 解析一条解密后的 0xAA 命令回帧，返回本帧携带的属性键值（供实体增量合并）。
    /// 未知 body 类型返回空字典（不是 null）。
    /// </summary>
    public static Dictionary<string, object> ParseResponse(byte[] message)
    {
        var result = new Dictionary<string, object>();
        if (message.Length < 12) return result;

        var messageType = message[9];
        var bodyType = message[10];
        var body = message[10..^1]; // 含 bodyType 于 [0]

        if (bodyType == 0xC0 && (messageType == MsgQuery || messageType == MsgSet))
            ParseXC0(body, result);
        else if (bodyType == 0xA0 && messageType == MsgNotify2)
            ParseXA0(body, result);
        else if (bodyType == 0xA1 && messageType == MsgNotify1)
            ParseXA1(body, result);
        else if (bodyType == 0xBB && body.Length >= 21)
            ParseXBB(body, result);
        else if (bodyType is 0xB0 or 0xB1 or 0xB5)
            ParseXBX(body, result);

        return result;
    }

    private static int B(byte[] b, int i, int def = 0) => i < b.Length ? b[i] : def;

    private static void ParseXC0(byte[] b, Dictionary<string, object> r)
    {
        if (b.Length < 13) return;
        r["power"] = (B(b, 1) & 0x01) > 0;
        r["mode"] = Math.Max(0, ((B(b, 2) & 0xe0) >> 5) - 1); // 协议 1..5 → 界面 0..4
        var target = (B(b, 2) & 0x0F) + 16.0 + ((B(b, 2) & 0x10) > 0 ? 0.5 : 0.0);
        r["target_temperature"] = target;
        r["fan_speed"] = B(b, 3) & 0x7f;
        r["swing_vertical"] = (B(b, 7) & 0x0C) > 0;
        r["swing_horizontal"] = (B(b, 7) & 0x03) > 0;
        r["indoor_temperature"] = ParseTemp(B(b, 11), B(b, 15) & 0x0F);
        var outdoor = ParseNullableTemp(B(b, 12), (B(b, 15) & 0xF0) >> 4);
        if (outdoor is not null) r["outdoor_temperature"] = outdoor;
    }

    private static void ParseXA0(byte[] b, Dictionary<string, object> r)
    {
        if (b.Length < 8) return;
        r["power"] = (B(b, 1) & 0x01) > 0;
        var target = ((B(b, 1) & 0x3E) >> 1) - 4 + 16.0 + ((B(b, 1) & 0x40) > 0 ? 0.5 : 0.0);
        r["target_temperature"] = target;
        r["mode"] = Math.Max(0, ((B(b, 2) & 0xe0) >> 5) - 1); // 协议 1..5 → 界面 0..4
        r["fan_speed"] = B(b, 3) & 0x7f;
        r["swing_vertical"] = (B(b, 7) & 0x0C) > 0;
        r["swing_horizontal"] = (B(b, 7) & 0x03) > 0;
    }

    private static void ParseXA1(byte[] b, Dictionary<string, object> r)
    {
        if (b.Length < 18) return;
        var indoor = ParseNullableTemp(B(b, 13), B(b, 18) & 0x0F);
        if (indoor is not null) r["indoor_temperature"] = indoor;
        var outdoor = ParseNullableTemp(B(b, 14), (B(b, 18) & 0xF0) >> 4);
        if (outdoor is not null) r["outdoor_temperature"] = outdoor;
        r["indoor_humidity"] = B(b, 17);
    }

    private static readonly int[] BbAcModes = { 0, 3, 1, 2, 4, 5 };

    private static void ParseXBB(byte[] b, Dictionary<string, object> r)
    {
        if (b.Length < 6) return;
        var dataType = b[5];
        var sub = b[6..];
        if ((dataType == 0x20 || dataType == 0x11) && sub.Length >= 8)
        {
            r["power"] = (sub[0] & 0x01) > 0;
            var modeVal = sub[5] + 1;
            var idx = Array.IndexOf(BbAcModes, modeVal);
            r["mode"] = idx >= 0 ? idx : 0;
            r["target_temperature"] = (sub[6] - 30) / 2.0;
            r["fan_speed"] = sub[7];
        }
        else if (dataType == 0x10 && sub.Length >= 31)
        {
            var indoor = (sub[7] + sub[8] * 256) / 100.0;
            r["indoor_temperature"] = indoor;
            r["indoor_humidity"] = sub[30];
        }
    }

    private static void ParseXBX(byte[] b, Dictionary<string, object> r)
    {
        // 新协议 TLV：解析出室内湿度（0x0015），其余参数本期略。
        if (b.Length < 2) return;
        try
        {
            var pos = 2;
            var count = b[1];
            for (var i = 0; i < count && pos + 3 < b.Length; i++)
            {
                var param = b[pos] | (b[pos + 1] << 8);
                var len = b[pos + 2];
                if (param == 0x0015 && len >= 1 && pos + 3 < b.Length) r["indoor_humidity"] = b[pos + 3];
                pos += 3 + len;
            }
        }
        catch (IndexOutOfRangeException)
        {
            // 非标准新协议：忽略
        }
    }

    private static double ParseTemp(int raw, int decimalNibble)
    {
        var integer = (raw - 50) / 2.0;
        var dec = decimalNibble * 0.1;
        return raw > 49 ? integer + dec : integer - dec;
    }

    private static double? ParseNullableTemp(int raw, int decimalNibble)
    {
        if (raw == 0xFF) return null;
        return ParseTemp(raw, decimalNibble);
    }
}
