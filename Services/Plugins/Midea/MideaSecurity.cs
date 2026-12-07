// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only
// 移植自 georgezhao2010/midea_ac_lan（MIT，Copyright (c) 2021 George Zhao）的 midea/core/security.py（LocalSecurity）。

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>
/// 美的局域网链路安全层：固定 AES-128-ECB 主密钥、MD5+盐的整帧校验、8370 分帧
/// 与握手派生会话 key（CBC / SHA-256 签名）。逐项对应上游 LocalSecurity。
/// </summary>
internal sealed class MideaSecurity
{
    public const int MsgHandshakeRequest = 0x0;
    public const int MsgHandshakeResponse = 0x1;
    public const int MsgEncryptedResponse = 0x3;
    public const int MsgEncryptedRequest = 0x6;

    // 上游 format(141661095494369103254425781617665632877, 'x') → 16 字节固定主密钥。
    private static readonly byte[] AesKey = Convert.FromHexString("6a92ef406bad2f0359baad994171ea6d");

    // 上游 salt：
    // format(233912452794221312800602098970898185176935770387238278451789080441632479840061417076563,'x')
    private static readonly byte[] Salt = Convert.FromHexString(
        "78686469776a6e6368656b6434643531326368646a783564386534633339344432443753");

    private static readonly byte[] ZeroIv = new byte[16];

    private byte[]? _tcpKey;
    private int _requestCount;

    /// <summary>整帧 MD5 校验（packet + salt）。</summary>
    public static byte[] Encode32(byte[] packet) => MD5.HashData(Concat(packet, Salt));

    public static byte[] AesEcbEncrypt(byte[] raw)
    {
        using var aes = Aes.Create();
        aes.Key = AesKey;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var enc = aes.CreateEncryptor();
        return enc.TransformFinalBlock(raw, 0, raw.Length);
    }

    public static byte[] AesEcbDecrypt(byte[] raw)
    {
        if (raw.Length == 0 || raw.Length % 16 != 0) return Array.Empty<byte>();
        using var aes = Aes.Create();
        aes.Key = AesKey;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var dec = aes.CreateDecryptor();
        try { return dec.TransformFinalBlock(raw, 0, raw.Length); }
        catch (CryptographicException) { return Array.Empty<byte>(); }
    }

    private static byte[] AesCbcDecrypt(byte[] raw, byte[] key)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.CBC;
        aes.IV = ZeroIv;
        aes.Padding = PaddingMode.None;
        using var dec = aes.CreateDecryptor();
        return dec.TransformFinalBlock(raw, 0, raw.Length);
    }

    private static byte[] AesCbcEncrypt(byte[] raw, byte[] key)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.CBC;
        aes.IV = ZeroIv;
        aes.Padding = PaddingMode.None;
        using var enc = aes.CreateEncryptor();
        return enc.TransformFinalBlock(raw, 0, raw.Length);
    }

    /// <summary>握手响应派生会话 key：plain = CBC 解密(response[0:32])，校对 SHA-256 后与设备 key 异或。</summary>
    public void DeriveTcpKey(byte[] response, byte[] key)
    {
        if (response.Length != 64) throw new InvalidOperationException("握手响应长度异常");
        var payload = response[..32];
        var sign = response[32..64];
        var plain = AesCbcDecrypt(payload, key);
        if (!SHA256.HashData(plain).SequenceEqual(sign)) throw new InvalidOperationException("握手签名不匹配");
        var tk = new byte[plain.Length];
        for (var i = 0; i < plain.Length; i++) tk[i] = (byte)(plain[i] ^ key[i % key.Length]);
        _tcpKey = tk;
        _requestCount = 0;
    }

    /// <summary>按上游 encode_8370 组包：6 字节头 + (请求计数 + 载荷)，加密帧尾部附 32 字节 SHA-256 签名。</summary>
    public byte[] Encode8370(byte[] data, int msgType)
    {
        var body = (byte[])data.Clone();
        var padding = 0;
        var size = body.Length;
        var encrypted = msgType is MsgEncryptedResponse or MsgEncryptedRequest;

        if (encrypted && (size + 2) % 16 != 0)
        {
            padding = 16 - ((size + 2) & 0xf);
            size += padding + 32;
            var padded = new byte[body.Length + padding];
            Array.Copy(body, padded, body.Length);
            RandomNumberGenerator.Fill(padded.AsSpan(body.Length, padding));
            body = padded;
        }

        var header = new byte[6];
        header[0] = 0x83;
        header[1] = 0x70;
        header[2] = (byte)(size >> 8);
        header[3] = (byte)(size & 0xff);
        header[4] = 0x20;
        header[5] = (byte)((padding << 4) | msgType);

        var dataBuf = new List<byte>(2 + body.Length)
        {
            (byte)(_requestCount >> 8),
            (byte)(_requestCount & 0xff)
        };
        dataBuf.AddRange(body);
        _requestCount++;
        if (_requestCount >= 0xFFFF) _requestCount = 0;

        if (!encrypted) return Concat(header, dataBuf.ToArray());

        if (_tcpKey is null) throw new InvalidOperationException("会话 key 未建立");
        var payload = dataBuf.ToArray();
        var sign = SHA256.HashData(Concat(header, payload));
        var cipher = AesCbcEncrypt(payload, _tcpKey);
        return Concat(Concat(header, cipher), sign);
    }

    /// <summary>按上游 decode_8370 解包，返回其中内层命令帧（已剥离计数/填充/签名）。</summary>
    public (List<byte[]> Messages, byte[] Leftover) Decode8370(byte[] data)
    {
        var messages = new List<byte[]>();
        while (true)
        {
            if (data.Length < 6) return (messages, data);
            if (data[0] != 0x83 || data[1] != 0x70) throw new InvalidOperationException("非 8370 帧");

            var size = ((data[2] << 8) | data[3]) + 8;
            byte[] frame;
            byte[] leftover;
            if (data.Length < size) return (messages, data);
            if (data.Length == size)
            {
                frame = data;
                leftover = Array.Empty<byte>();
            }
            else
            {
                frame = data[..size];
                leftover = data[size..];
            }

            if (frame[4] != 0x20) throw new InvalidOperationException("8370 帧缺少 0x20");
            var padding = frame[5] >> 4;
            var msgType = frame[5] & 0xf;
            var payload = frame[6..];

            if (msgType is MsgEncryptedResponse or MsgEncryptedRequest)
            {
                if (payload.Length < 32 || _tcpKey is null) throw new InvalidOperationException("加密帧不完整");
                var sign = payload[^32..];
                var cipher = payload[..^32];
                var dec = AesCbcDecrypt(cipher, _tcpKey);
                if (!SHA256.HashData(Concat(frame[..6], dec)).SequenceEqual(sign))
                    throw new InvalidOperationException("8370 签名不匹配");
                if (padding > 0) dec = dec[..^padding];
                payload = dec;
            }

            if (payload.Length < 2) throw new InvalidOperationException("帧载荷过短");
            messages.Add(payload[2..]); // 去掉 2 字节请求计数
            if (leftover.Length == 0) return (messages, Array.Empty<byte>());
            data = leftover;
        }
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var r = new byte[a.Length + b.Length];
        Array.Copy(a, r, a.Length);
        Array.Copy(b, 0, r, a.Length, b.Length);
        return r;
    }
}
