// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

namespace MiHomeHub.Services.Plugins;

/// <summary>插件可用状态。</summary>
public enum PluginAvailability
{
    /// <summary>已实现、可启用。</summary>
    Available,

    /// <summary>上游集成已覆盖、本程序尚未移植（占位条目）。</summary>
    Planned,
}

/// <summary>
/// 插件条目描述：设置「插件」页里列出的每一行。
/// 已实现的插件（如美的空调）为 <see cref="PluginAvailability.Available"/>；
/// 上游 midea_ac_lan 覆盖但本期未移植的其它设备类别为 <see cref="PluginAvailability.Planned"/> 占位。
/// </summary>
public sealed record PluginDescriptor(
    string Id,
    string Name,
    string Vendor,
    string Version,
    string Description,
    string Homepage,
    PluginAvailability Availability,
    bool Builtin);
