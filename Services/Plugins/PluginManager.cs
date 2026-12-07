// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using MiHomeHub.Services.Plugins.Midea;

namespace MiHomeHub.Services.Plugins;

/// <summary>
/// 插件系统单例：持有持久化配置、构建/驱动已实现插件、对外提供插件条目列表。
/// 与项目里其它 Store 单例同一套惰性加载模式（<see cref="Current"/>）。
/// </summary>
public sealed class PluginManager
{
    public const string MideaPluginId = "midea-ac-lan";

    public static PluginManager Current { get; } = new();

    private readonly PluginsConfig _config;
    private bool _initialized;

    private PluginManager()
    {
        _config = PluginConfigStore.Load();
        Midea = new MideaPlugin(_config);
    }

    /// <summary>美的空调插件实例。</summary>
    public MideaPlugin Midea { get; }

    public PluginsConfig Config => _config;

    /// <summary>插件启用态或配置变化后通知设置页。</summary>
    public event EventHandler? Changed;

    /// <summary>应用启动时调用一次：按配置启动已启用插件。</summary>
    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        if (_config.MideaEnabled) _ = Midea.StartAsync();
    }

    public bool MideaEnabled
    {
        get => _config.MideaEnabled;
        set
        {
            if (_config.MideaEnabled == value) return;
            _config.MideaEnabled = value;
            PluginConfigStore.Save(_config);
            if (value) _ = Midea.StartAsync();
            else _ = Midea.StopAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>美的设备配置改动后：落盘并重建客户端。</summary>
    public void ReloadMidea()
    {
        PluginConfigStore.Save(_config);
        if (_config.MideaEnabled) Midea.Rebuild();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>设置页列出的插件条目：美的空调为已实现，其余为上游覆盖但本期未移植的占位。</summary>
    public IReadOnlyList<PluginDescriptor> Descriptors { get; } = new List<PluginDescriptor>
    {
        new(MideaPluginId, "美的空调（局域网）", "georgezhao2010/midea_ac_lan", "1.0.0",
            "美的空调 LAN 直连：UDP 自动发现 + 8370 加密链路，支持开关 / 模式 / 温度 / 风速 / 摆风。",
            "https://github.com/georgezhao2010/midea_ac_lan", PluginAvailability.Available, true),
        new("midea-fan", "美的风扇", "georgezhao2010/midea_ac_lan", "上游", "上游 midea_ac_lan 已覆盖，本期未移植（占位）。",
            "https://github.com/georgezhao2010/midea_ac_lan", PluginAvailability.Planned, false),
        new("midea-water-heater", "美的热水器", "georgezhao2010/midea_ac_lan", "上游", "上游 midea_ac_lan 已覆盖，本期未移植（占位）。",
            "https://github.com/georgezhao2010/midea_ac_lan", PluginAvailability.Planned, false),
        new("midea-humidifier", "美的加湿器", "georgezhao2010/midea_ac_lan", "上游", "上游 midea_ac_lan 已覆盖，本期未移植（占位）。",
            "https://github.com/georgezhao2010/midea_ac_lan", PluginAvailability.Planned, false),
        new("midea-light", "美的照明", "georgezhao2010/midea_ac_lan", "上游", "上游 midea_ac_lan 已覆盖，本期未移植（占位）。",
            "https://github.com/georgezhao2010/midea_ac_lan", PluginAvailability.Planned, false),
        new("midea-lock", "美的门锁", "georgezhao2010/midea_ac_lan", "上游", "上游 midea_ac_lan 已覆盖，本期未移植（占位）。",
            "https://github.com/georgezhao2010/midea_ac_lan", PluginAvailability.Planned, false),
    };
}
