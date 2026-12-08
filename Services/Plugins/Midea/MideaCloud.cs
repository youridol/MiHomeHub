// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only
// 移植自 georgezhao2010/midea_ac_lan（MIT）的 midea/core/cloud.py（MeijuCloud / 美的美居）+ security.py（CloudSecurity）。

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>美的云上的一台设备（登录后拉到的名称/房间/型号/SN/所属家庭等）。</summary>
public sealed record MideaCloudDevice(
    string Name,
    string Room,
    int Type,
    string Sn,
    string Model,
    bool Online,
    long ApplianceCode,
    string HomeId);

/// <summary>
/// 美的美居账号云端：账号密码登录 → 家庭/设备列表 → 每台设备的 Token/Key。
/// 仅用于「配置时自动取 Token/Key」，拿到后即可删除账号，设备走局域网不受影响。
/// </summary>
public sealed class MideaCloudClient
{
    private const string AppId = "900";
    private const string AppKey = "46579c15";
    private const string ApiUrl = "https://mp-prod.smartmidea.net/mas/v5/app/proxy?alias=";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly MideaCloudSecurity _sec = new();
    private string _account = "";
    private string _password = "";
    private string _deviceId = "";
    private string? _accessToken;
    private string? _uid;

    public bool IsLoggedIn => _accessToken is not null;

    public async Task<bool> LoginAsync(string account, string password, CancellationToken ct = default)
    {
        _account = account.Trim();
        _password = password;
        _deviceId = MideaCloudSecurity.DeviceId(_account);

        var loginId = await GetLoginIdAsync(ct);
        if (string.IsNullOrEmpty(loginId)) return false;

        var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
        var iotData = new JsonObject
        {
            ["clientType"] = 1,
            ["deviceId"] = _deviceId,
            ["iampwd"] = MideaCloudSecurity.EncryptIamPassword(_password),
            ["iotAppId"] = AppId,
            ["loginAccount"] = _account,
            ["password"] = _sec.EncryptPassword(loginId, _password),
            ["reqId"] = Guid.NewGuid().ToString("N"),
            ["stamp"] = stamp,
        };
        var data = new JsonObject
        {
            ["iotData"] = iotData,
            ["data"] = new JsonObject { ["appKey"] = AppKey, ["deviceId"] = _deviceId, ["platform"] = 2 },
            ["timestamp"] = stamp,
            ["stamp"] = stamp,
        };

        var resp = await ApiAsync("/mj/user/login", data, ct);
        var token = resp?["mdata"]?["accessToken"]?.GetValue<string>();
        if (string.IsNullOrEmpty(token)) return false;

        _accessToken = token;
        var keyHex = resp?["key"]?.GetValue<string>();
        if (!string.IsNullOrEmpty(keyHex))
        {
            var aesKey = _sec.AesDecryptFixed(keyHex);
            if (!string.IsNullOrEmpty(aesKey)) _sec.SetAesKey(aesKey);
        }
        return true;
    }

    private async Task<string?> GetLoginIdAsync(CancellationToken ct)
    {
        var data = new JsonObject { ["loginAccount"] = _account };
        var resp = await ApiAsync("/v1/user/login/id/get", data, ct);
        return resp?["loginId"]?.GetValue<string>();
    }

    public async Task<List<(string Id, string Name)>> ListHomesAsync(CancellationToken ct = default)
    {
        var homes = new List<(string, string)>();
        var resp = await ApiAsync("/v1/homegroup/list/get", new JsonObject(), ct);
        if (resp?["homeList"] is JsonArray list)
            foreach (var h in list)
                if (h is JsonObject ho && ho["homegroupId"] is not null)
                    homes.Add((ho["homegroupId"]!.ToString(), ho["name"]?.GetValue<string>() ?? "家"));
        return homes;
    }

    public async Task<List<MideaCloudDevice>> ListAppliancesAsync(string homeId, CancellationToken ct = default)
    {
        var result = new List<MideaCloudDevice>();
        var resp = await ApiAsync("/v1/appliance/home/list/get", new JsonObject { ["homegroupId"] = homeId }, ct);
        if (resp?["homeList"] is not JsonArray homes) return result;
        foreach (var h in homes)
        {
            if (h is not JsonObject ho) continue;
            if (ho["roomList"] is not JsonArray rooms) continue;
            foreach (var r in rooms)
            {
                if (r is not JsonObject ro) continue;
                var roomName = ro["name"]?.GetValue<string>()
                               ?? ro["roomName"]?.GetValue<string>()
                               ?? "美的设备";
                if (ro["applianceList"] is not JsonArray apps) continue;
                foreach (var a in apps)
                {
                    if (a is not JsonObject ao) continue;
                    try
                    {
                        var typeHex = (ao["type"]?.GetValue<string>() ?? "0").Trim();
                        // 兼容 "AC" 与 "0xAC" 两种写法；0x 前缀直接喂 Convert 会抛，整台设备会被跳过。
                        if (typeHex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) typeHex = typeHex[2..];
                        var type = Convert.ToInt32(typeHex, 16);
                        var snEnc = ao["sn"]?.GetValue<string>();
                        var sn = string.IsNullOrEmpty(snEnc) ? "" : _sec.AesDecrypt(snEnc);
                        var sn8 = ao["sn8"]?.GetValue<string>() ?? "";
                        var model = ao["productModel"]?.GetValue<string>();
                        if (string.IsNullOrEmpty(model)) model = sn8;
                        var code = ao["applianceCode"] is null ? 0L : long.Parse(ao["applianceCode"]!.ToString());
                        var applianceRoom = ao["roomName"]?.GetValue<string>();
                        result.Add(new MideaCloudDevice(
                            ao["name"]?.GetValue<string>() ?? $"美的设备 {model}",
                            string.IsNullOrWhiteSpace(applianceRoom) ? roomName : applianceRoom,
                            type, sn, model ?? "", ao["onlineStatus"]?.ToString() == "1", code, homeId));
                    }
                    catch
                    {
                        // 单台解析失败跳过，不影响其它设备
                    }
                }
            }
        }
        return result;
    }

    public async Task<List<MideaCloudDevice>> GetAllDevicesAsync(CancellationToken ct = default)
    {
        var all = new List<MideaCloudDevice>();
        foreach (var (id, _) in await ListHomesAsync(ct))
            all.AddRange(await ListAppliancesAsync(id, ct));
        return all;
    }

    /// <summary>
    /// 取一台设备的 Token/Key（method 1 优先，回退 2）。
    /// 美的网关已下线 v1 getToken；优先走 v2（需 homegroupId + applianceCodes 列表），
    /// v2 无结果再回退 v1，兼容仍服务 v1 的账号。
    /// </summary>
    public async Task<(string token, string key)?> GetTokenKeyAsync(
        long applianceCode,
        string? homeId = null,
        CancellationToken ct = default)
    {
        (string token, string key)? fallback = null;

        foreach (var method in new[] { 1, 2 })
        {
            var udpId = _sec.UdpId(applianceCode, method);
            if (string.IsNullOrEmpty(udpId)) continue;

            var codes = new JsonArray();
            codes.Add(JsonValue.Create(applianceCode.ToString()));
            var data = new JsonObject { ["udpid"] = udpId, ["applianceCodes"] = codes };
            if (!string.IsNullOrWhiteSpace(homeId)) data["homegroupId"] = homeId;

            var resp = await ApiAsync("/v2/iot/secure/getToken", data, ct);
            var tk = ParseToken(resp, udpId);
            if (tk is not { } v) continue;
            if (method == 1) return v;
            fallback ??= v;
        }

        foreach (var method in new[] { 1, 2 })
        {
            var udpId = _sec.UdpId(applianceCode, method);
            if (string.IsNullOrEmpty(udpId)) continue;

            var data = new JsonObject
            {
                ["udpid"] = udpId,
                ["applianceCodes"] = applianceCode.ToString(),
            };
            var resp = await ApiAsync("/v1/iot/secure/getToken", data, ct);
            var tk = ParseToken(resp, udpId);
            if (tk is not { } v) continue;
            if (method == 1) return v;
            fallback ??= v;
        }

        return fallback;
    }

    private static (string token, string key)? ParseToken(JsonObject? resp, string udpId)
    {
        if (resp?["tokenlist"] is not JsonArray tokens) return null;
        (string token, string key)? result = null;
        foreach (var t in tokens)
        {
            if (t is not JsonObject to || to["udpId"]?.ToString() != udpId) continue;
            var token = to["token"]?.GetValue<string>()?.ToLowerInvariant() ?? "";
            var key = to["key"]?.GetValue<string>()?.ToLowerInvariant() ?? "";
            if (token.Length > 0 && key.Length > 0) result = (token, key);
        }
        return result;
    }

    private async Task<JsonObject?> ApiAsync(string endpoint, JsonObject data, CancellationToken ct)
    {
        if (data["reqId"] is null) data["reqId"] = Guid.NewGuid().ToString("N");
        if (data["stamp"] is null) data["stamp"] = DateTime.Now.ToString("yyyyMMddHHmmss");
        var body = data.ToJsonString();
        var random = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, ApiUrl + endpoint);
                var content = new StringContent(body, Encoding.UTF8);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
                req.Content = content;
                req.Headers.TryAddWithoutValidation("secretVersion", "1");
                req.Headers.TryAddWithoutValidation("sign", _sec.Sign(body, random));
                req.Headers.TryAddWithoutValidation("random", random);
                if (!string.IsNullOrEmpty(_uid)) req.Headers.TryAddWithoutValidation("uid", _uid);
                if (!string.IsNullOrEmpty(_accessToken)) req.Headers.TryAddWithoutValidation("accessToken", _accessToken);

                using var resp = await Http.SendAsync(req, ct);
                var raw = await resp.Content.ReadAsStringAsync(ct);
                var node = JsonNode.Parse(raw) as JsonObject;
                if (node?["code"]?.ToString() == "0" && node["data"] is JsonObject d)
                    return d;
                return null;
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // 网络抖动重试
            }
        }
        return null;
    }
}

/// <summary>美的云 CloudSecurity（MeijuCloudSecurity）：签名、口令加密、云 AES。</summary>
internal sealed class MideaCloudSecurity
{
    private const string IotKey = "prod_secret123@muc";
    private const string HmacKey = "PROD_VnoClJI9aikS8dyy";
    private const string LoginKey = "ad0ee21d48a64bf49f4fb583ab76e799";

    // format(10864842703515613082,'x').encode('ascii')
    private static readonly byte[] FixedKey = Encoding.ASCII.GetBytes("96c7acdfdb8af79a");

    private byte[]? _aesKey;

    public string Sign(string data, string random)
    {
        var msg = IotKey + data + random;
        using var hmac = new HMACSHA256(Encoding.ASCII.GetBytes(HmacKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.ASCII.GetBytes(msg))).ToLowerInvariant();
    }

    public static string DeviceId(string account)
    {
        using var sha = SHA256.Create();
        var hash = Convert.ToHexString(sha.ComputeHash(Encoding.ASCII.GetBytes($"Hello, {account}!"))).ToLowerInvariant();
        return hash[..16];
    }

    public string EncryptPassword(string loginId, string password)
    {
        using var sha = SHA256.Create();
        var h1 = Convert.ToHexString(sha.ComputeHash(Encoding.ASCII.GetBytes(password))).ToLowerInvariant();
        return Convert.ToHexString(sha.ComputeHash(Encoding.ASCII.GetBytes(loginId + h1 + LoginKey))).ToLowerInvariant();
    }

    public static string EncryptIamPassword(string password)
    {
        using var md5 = MD5.Create();
        var h = Convert.ToHexString(md5.ComputeHash(Encoding.ASCII.GetBytes(password))).ToLowerInvariant();
        return Convert.ToHexString(md5.ComputeHash(Encoding.ASCII.GetBytes(h))).ToLowerInvariant();
    }

    public void SetAesKey(string key) => _aesKey = Encoding.ASCII.GetBytes(key);

    public string AesDecryptFixed(string hex) => AesEcbDecrypt(Convert.FromHexString(hex), FixedKey);

    public string AesDecrypt(string hex)
    {
        if (_aesKey is null) return "";
        try { return AesEcbDecrypt(Convert.FromHexString(hex), _aesKey); }
        catch { return ""; }
    }

    private static string AesEcbDecrypt(byte[] data, byte[] key)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var dec = aes.CreateDecryptor();
        try { return Encoding.UTF8.GetString(dec.TransformFinalBlock(data, 0, data.Length)); }
        catch { return ""; }
    }

    public string UdpId(long applianceId, int method)
    {
        byte[] idBytes = method switch
        {
            0 => Reverse(BE(applianceId, 8)),
            1 => BE(applianceId, 6),
            2 => LE(applianceId, 6),
            _ => Array.Empty<byte>(),
        };
        if (idBytes.Length == 0) return "";
        using var sha = SHA256.Create();
        var data = sha.ComputeHash(idBytes);
        for (var i = 0; i < 16; i++) data[i] ^= data[i + 16];
        return Convert.ToHexString(data[..16]).ToLowerInvariant();
    }

    private static byte[] BE(long v, int len)
    {
        var b = new byte[len];
        for (var i = len - 1; i >= 0; i--) { b[i] = (byte)(v & 0xff); v >>= 8; }
        return b;
    }

    private static byte[] LE(long v, int len)
    {
        var b = new byte[len];
        for (var i = 0; i < len; i++) { b[i] = (byte)(v & 0xff); v >>= 8; }
        return b;
    }

    private static byte[] Reverse(byte[] b)
    {
        Array.Reverse(b);
        return b;
    }
}
