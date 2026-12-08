// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Services.Plugins;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>一次「登录 → 拉设备 → 写配置 → 分配房间 → 取 Token/Key → 局域网补 IP」的结果。</summary>
public sealed record MideaProvisionResult(
    bool LoginOk,
    int CloudDevices,
    int Added,
    int Updated,
    int RoomAssigned,
    int TokenOk,
    int TokenFailed,
    int IpFilled,
    int LanOnlyAdded,
    string? Warning)
{
    public string BuildSummary()
    {
        if (!LoginOk)
        {
            return string.IsNullOrWhiteSpace(Warning)
                ? "登录失败：账号或密码错误，或被美的风控拦截"
                : "登录失败：" + Warning;
        }
        if (CloudDevices == 0)
        {
            var none = "登录成功，但云端没有设备；请确认账号下已绑定美的设备";
            return string.IsNullOrWhiteSpace(Warning) ? none : none + "；" + Warning;
        }

        var text = $"全流程完成：云端 {CloudDevices} 台；新增 {Added}、更新 {Updated}；"
                   + $"Token/Key {TokenOk} 台（失败 {TokenFailed}）；"
                   + $"局域网补 IP {IpFilled} 台、新增本地设备 {LanOnlyAdded} 台；"
                   + $"房间已分配 {RoomAssigned} 台。";
        return string.IsNullOrWhiteSpace(Warning) ? text : text + "；" + Warning;
    }
}

/// <summary>
/// 美的账号登录后的全流程编排：登录 → 家庭/设备 → 去重合并 → 逐台取 Token/Key →
/// 局域网发现补 IP/端口 → 交回配置。失败点只记录、不中断其余设备。
/// </summary>
public static class MideaAutoProvision
{
    public static async Task<MideaProvisionResult> RunAsync(
        PluginsConfig cfg,
        string account,
        string password,
        Action<string>? report = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cfg);

        var client = new MideaCloudClient();
        bool loginOk;
        try
        {
            loginOk = await client.LoginAsync(account, password, ct);
        }
        catch (Exception ex)
        {
            return Failed(loginOk: false, ex.Message);
        }

        if (!loginOk) return Failed(loginOk: false, null);

        report?.Invoke("登录成功，正在读取家庭与设备…");
        List<MideaCloudDevice> cloud;
        try
        {
            cloud = await client.GetAllDevicesAsync(ct);
        }
        catch (Exception ex)
        {
            return Failed(loginOk: true, "读取云端设备失败：" + ex.Message);
        }

        var unique = MideaProvisionPlanner.DedupeCloud(cloud.Select(ToSnapshot));
        if (unique.Count == 0)
            return new MideaProvisionResult(true, 0, 0, 0, 0, 0, 0, 0, 0, null);

        // v2 getToken 需要 homegroupId；同一台设备只取一个家庭 id 即可（设备只属于一个家庭）。
        var homeByCode = new Dictionary<long, string>();
        foreach (var d in cloud)
            if (d.ApplianceCode != 0) homeByCode[d.ApplianceCode] = d.HomeId;

        report?.Invoke($"已读取 {unique.Count} 台云端设备，正在提取 Token/Key…");
        var tokens = await FetchTokensAsync(client, unique, homeByCode, ct);

        var cloudMerge = MideaProvisionPlanner.MergeCloud(cfg, unique, tokens, MideaDeviceCatalog.TypeName);

        report?.Invoke($"云端设备已写入配置（新增 {cloudMerge.Added}、更新 {cloudMerge.Updated}），正在局域网发现补全 IP/端口…");
        var warning = default(string);
        var lanMerge = new MideaLanMergeResult(0, 0);
        try
        {
            var found = await MideaDiscovery.DiscoverAsync(3500, ct);
            var lan = found.Select(ToSnapshot).ToList();
            if (lan.Count > 0) lanMerge = MideaProvisionPlanner.MergeLan(cfg, lan);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            warning = "局域网发现失败：" + ex.Message;
        }

        report?.Invoke("配置已写入，正在刷新界面…");
        return new MideaProvisionResult(
            LoginOk: true,
            CloudDevices: unique.Count,
            Added: cloudMerge.Added,
            Updated: cloudMerge.Updated,
            RoomAssigned: cloudMerge.RoomAssigned,
            TokenOk: tokens.Count,
            TokenFailed: unique.Count - tokens.Count,
            IpFilled: lanMerge.IpFilled,
            LanOnlyAdded: lanMerge.LanOnlyAdded,
            Warning: warning);
    }

    private static async Task<Dictionary<long, (string token, string key)>> FetchTokensAsync(
        MideaCloudClient client,
        IReadOnlyList<MideaCloudSnapshot> devices,
        IReadOnlyDictionary<long, string> homeByCode,
        CancellationToken ct)
    {
        var tokens = new ConcurrentDictionary<long, (string token, string key)>();
        using var gate = new SemaphoreSlim(3, 3);

        var tasks = devices
            .Where(d => d.ApplianceCode != 0)
            .Select(async d =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    homeByCode.TryGetValue(d.ApplianceCode, out var homeId);
                    var tk = await client.GetTokenKeyAsync(d.ApplianceCode, homeId, ct);
                    if (tk is { } v
                        && !string.IsNullOrWhiteSpace(v.token)
                        && !string.IsNullOrWhiteSpace(v.key))
                    {
                        tokens[d.ApplianceCode] = (v.token, v.key);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    // 单台失败不影响其它设备；最终以 TokenFailed 计数暴露。
                }
                finally
                {
                    gate.Release();
                }
            });

        await Task.WhenAll(tasks);
        return tokens.ToDictionary(p => p.Key, p => p.Value);
    }

    private static MideaCloudSnapshot ToSnapshot(MideaCloudDevice d)
        => new(d.Name, d.Room, d.Type, d.Sn, d.Model, d.Online, d.ApplianceCode);

    private static MideaLanSnapshot ToSnapshot(MideaDiscovered d)
        => new(d.DeviceId, d.Type, d.Ip, d.Port, d.Model, d.Sn, d.Protocol);

    private static MideaProvisionResult Failed(bool loginOk, string? warning)
        => new(loginOk, 0, 0, 0, 0, 0, 0, 0, 0, warning);
}
