// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;

namespace MiHomeHub.Services.Plugins;

/// <summary>一台美的局域网设备的配置（token/key 来自美的美居 App 或上游集成，手动填入）。</summary>
public sealed class MideaDeviceConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    public string Name { get; set; } = "";

    public string Ip { get; set; } = "";

    public int Port { get; set; } = 6444;

    /// <summary>设备 token，十六进制串（如 "a1b2..."）。</summary>
    public string Token { get; set; } = "";

    /// <summary>设备 key，十六进制串。</summary>
    public string Key { get; set; } = "";

    /// <summary>设备 id（UDP 发现能拿到；手填可留 0）。</summary>
    public long DeviceId { get; set; }

    /// <summary>设备类型码（空调 0xAC）。</summary>
    public int Type { get; set; } = 0xAC;

    public string Model { get; set; } = "";

    /// <summary>所在房间：LAN 发现拿不到房间（来自美的账号云端），默认归到「美的设备」分组，可在配置里改。</summary>
    public string Room { get; set; } = "美的设备";

    /// <summary>协议版本：3 = 8370 加密链路（主流），2 = 旧明文链路。</summary>
    public int Protocol { get; set; } = 3;

    /// <summary>配置是否完整到足以尝试连接。</summary>
    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Ip)
        && !string.IsNullOrWhiteSpace(Token)
        && !string.IsNullOrWhiteSpace(Key);
}

/// <summary>插件系统的持久化配置根（保存到 plugins.json）。</summary>
public sealed class PluginsConfig
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>美的空调插件是否启用（默认开启：启动即自动发现本地美的设备）。</summary>
    public bool MideaEnabled { get; set; } = true;

    public List<MideaDeviceConfig> MideaDevices { get; set; } = new();
}
