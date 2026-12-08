// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Linq;
using MiHomeHub.Services.Plugins;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>云端设备快照：只保留自动配置需要的字段，便于独立测试。</summary>
public sealed record MideaCloudSnapshot(
    string Name,
    string Room,
    int Type,
    string Sn,
    string Model,
    bool Online,
    long ApplianceCode);

/// <summary>局域网发现快照：与云端快照分开，避免测试依赖网络与 UDP 类型。</summary>
public sealed record MideaLanSnapshot(
    long DeviceId,
    int Type,
    string Ip,
    int Port,
    string Model,
    string Sn,
    int Protocol);

public sealed record MideaCloudMergeResult(int Added, int Updated, int RoomAssigned, int TokenApplied);

public sealed record MideaLanMergeResult(int IpFilled, int LanOnlyAdded);

/// <summary>
/// 登录后的纯逻辑合并器：云端设备去重、写入配置、分配房间、回填 Token/Key，
/// 再把局域网发现的 IP/端口按 SN / DeviceId 合并进来。无网络、无 UI，可直接测试。
/// </summary>
public static class MideaProvisionPlanner
{
    private const string DefaultRoom = "美的设备";
    private const string DefaultAcName = "美的空调";

    /// <summary>同一台设备可能出现在多个家庭/房间，按 SN 优先、ApplianceCode 次之去重。</summary>
    public static IReadOnlyList<MideaCloudSnapshot> DedupeCloud(IEnumerable<MideaCloudSnapshot> cloud)
    {
        var map = new Dictionary<string, MideaCloudSnapshot>(StringComparer.Ordinal);
        foreach (var item in cloud)
        {
            var key = KeyOf(item);
            if (!map.TryGetValue(key, out var old) || Prefer(item, old))
                map[key] = item;
        }
        return map.Values.ToList();
    }

    /// <summary>把云端设备并入配置：缺的补、旧的更新、房间按云端回填、Token/Key 有则写入。</summary>
    public static MideaCloudMergeResult MergeCloud(
        PluginsConfig cfg,
        IReadOnlyList<MideaCloudSnapshot> cloud,
        IReadOnlyDictionary<long, (string token, string key)> tokens,
        Func<int, string>? typeName = null)
    {
        var added = 0;
        var updated = 0;
        var roomAssigned = 0;
        var tokenApplied = 0;
        typeName ??= type => $"美的设备 0x{type:X2}";

        foreach (var item in cloud)
        {
            var target = FindCloudTarget(cfg, item);
            if (target is null)
            {
                target = new MideaDeviceConfig();
                cfg.MideaDevices.Add(target);
                added++;
            }
            else
            {
                updated++;
            }

            // 名称：保留用户改过的名字；空名、占位名、旧自动名才用云端名称覆盖。
            if (string.IsNullOrWhiteSpace(target.Name)
                || string.Equals(target.Name, DefaultAcName, StringComparison.Ordinal)
                || target.Name.StartsWith("美的设备", StringComparison.Ordinal))
            {
                target.Name = DisplayName(item, typeName);
            }

            // 房间：云端有真实房间就落到对应房间；用户手改过的房间优先保留。
            var cloudRoom = NormalizeRoom(item.Room);
            if (IsDefaultRoom(target.Room) && !IsDefaultRoom(cloudRoom))
            {
                target.Room = cloudRoom;
                roomAssigned++;
            }
            else if (string.IsNullOrWhiteSpace(target.Room))
            {
                target.Room = cloudRoom;
            }

            if (item.Type != 0) target.Type = item.Type;
            if (!string.IsNullOrWhiteSpace(item.Model) && string.IsNullOrWhiteSpace(target.Model))
                target.Model = item.Model.Trim();
            if (!string.IsNullOrWhiteSpace(item.Sn) && string.IsNullOrWhiteSpace(target.Sn))
                target.Sn = item.Sn.Trim();
            if (item.ApplianceCode != 0 && target.DeviceId == 0)
                target.DeviceId = item.ApplianceCode;
            if (target.Protocol == 0) target.Protocol = 3;

            if (item.ApplianceCode != 0
                && tokens.TryGetValue(item.ApplianceCode, out var tk)
                && !string.IsNullOrWhiteSpace(tk.token)
                && !string.IsNullOrWhiteSpace(tk.key))
            {
                target.Token = tk.token;
                target.Key = tk.key;
                tokenApplied++;
            }
        }

        return new MideaCloudMergeResult(added, updated, roomAssigned, tokenApplied);
    }

    /// <summary>把局域网发现并入配置：按 SN / DeviceId / IP+端口匹配，补 IP、端口、SN、型号；匹配不到的新增。</summary>
    public static MideaLanMergeResult MergeLan(PluginsConfig cfg, IReadOnlyList<MideaLanSnapshot> lan)
    {
        var ipFilled = 0;
        var lanOnlyAdded = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in lan)
        {
            var key = item.DeviceId != 0
                ? "id:" + item.DeviceId
                : $"ip:{item.Ip}:{item.Port}";
            if (!seen.Add(key)) continue;

            var target = FindLanTarget(cfg, item);
            if (target is null)
            {
                target = new MideaDeviceConfig
                {
                    Name = "",
                    Ip = item.Ip,
                    Port = item.Port,
                    Type = item.Type,
                    Model = item.Model,
                    Sn = item.Sn,
                    DeviceId = item.DeviceId,
                    Protocol = item.Protocol,
                    Room = DefaultRoom,
                };
                cfg.MideaDevices.Add(target);
                lanOnlyAdded++;
                continue;
            }

            var changed = false;
            if (!string.Equals(target.Ip, item.Ip, StringComparison.Ordinal))
            {
                target.Ip = item.Ip;
                changed = true;
            }
            if (target.Port != item.Port)
            {
                target.Port = item.Port;
                changed = true;
            }
            if (changed) ipFilled++;

            if (item.Type != 0) target.Type = item.Type;
            if (string.IsNullOrWhiteSpace(target.Sn)) target.Sn = item.Sn;
            if (string.IsNullOrWhiteSpace(target.Model)) target.Model = item.Model;
            if (target.DeviceId == 0) target.DeviceId = item.DeviceId;
            if (target.Protocol == 0) target.Protocol = item.Protocol;
        }

        return new MideaLanMergeResult(ipFilled, lanOnlyAdded);
    }

    private static MideaDeviceConfig? FindCloudTarget(PluginsConfig cfg, MideaCloudSnapshot item)
    {
        if (!string.IsNullOrWhiteSpace(item.Sn))
        {
            var bySn = cfg.MideaDevices.FirstOrDefault(d =>
                !string.IsNullOrWhiteSpace(d.Sn) && d.Sn == item.Sn);
            if (bySn is not null) return bySn;
        }

        if (item.ApplianceCode != 0)
        {
            var byCode = cfg.MideaDevices.FirstOrDefault(d => d.DeviceId == item.ApplianceCode);
            if (byCode is not null) return byCode;
        }

        return cfg.MideaDevices.FirstOrDefault(d =>
            d.Type == item.Type
            && string.IsNullOrWhiteSpace(d.Sn)
            && !string.IsNullOrWhiteSpace(item.Model)
            && d.Model == item.Model);
    }

    private static MideaDeviceConfig? FindLanTarget(PluginsConfig cfg, MideaLanSnapshot item)
    {
        if (!string.IsNullOrWhiteSpace(item.Sn))
        {
            var bySn = cfg.MideaDevices.FirstOrDefault(d =>
                !string.IsNullOrWhiteSpace(d.Sn) && d.Sn == item.Sn);
            if (bySn is not null) return bySn;
        }

        if (item.DeviceId != 0)
        {
            var byId = cfg.MideaDevices.FirstOrDefault(d => d.DeviceId == item.DeviceId);
            if (byId is not null) return byId;
        }

        return cfg.MideaDevices.FirstOrDefault(d =>
            string.Equals(d.Ip, item.Ip, StringComparison.Ordinal) && d.Port == item.Port);
    }

    private static string KeyOf(MideaCloudSnapshot item)
    {
        if (!string.IsNullOrWhiteSpace(item.Sn)) return "sn:" + item.Sn.Trim();
        if (item.ApplianceCode != 0) return "code:" + item.ApplianceCode;
        return $"tm:{item.Type}:{item.Model}:{item.Room}";
    }

    private static bool Prefer(MideaCloudSnapshot candidate, MideaCloudSnapshot current)
    {
        if (candidate.Online && !current.Online) return true;
        if (!candidate.Online && current.Online) return false;
        if (IsDefaultRoom(current.Room) && !IsDefaultRoom(candidate.Room)) return true;
        if (!string.IsNullOrWhiteSpace(candidate.Name) && string.IsNullOrWhiteSpace(current.Name)) return true;
        return false;
    }

    private static string DisplayName(MideaCloudSnapshot item, Func<int, string> typeName)
    {
        if (!string.IsNullOrWhiteSpace(item.Name)) return item.Name.Trim();
        var type = typeName(item.Type);
        return string.IsNullOrWhiteSpace(item.Model) ? type : $"{type} {item.Model.Trim()}";
    }

    private static string NormalizeRoom(string? room)
        => string.IsNullOrWhiteSpace(room) ? DefaultRoom : room.Trim();

    private static bool IsDefaultRoom(string? room)
        => string.IsNullOrWhiteSpace(room) || string.Equals(room.Trim(), DefaultRoom, StringComparison.Ordinal);
}
