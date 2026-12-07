// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MiHomeHub.Services.Plugins;

/// <summary>
/// 第三方插件契约：一个插件负责一类设备的连接、轮询与控制，
/// 把状态映射成一组 <see cref="PluginEntity"/> 供设置页与桌面分区渲染。
/// </summary>
public interface IPlugin
{
    /// <summary>插件唯一标识（持久化与注册表用）。</summary>
    string Id { get; }

    string Name { get; }

    string Vendor { get; }

    string Version { get; }

    string Description { get; }

    /// <summary>当前是否正在运行（已连接并轮询）。</summary>
    bool IsRunning { get; }

    /// <summary>当前暴露的实体（设备）。未启用或无配置时为空。</summary>
    IReadOnlyList<PluginEntity> Entities { get; }

    /// <summary>实体集合整体变化（新增/移除设备）。</summary>
    event EventHandler? EntitiesChanged;

    /// <summary>单个实体状态刷新。</summary>
    event EventHandler<PluginEntity>? EntityChanged;

    Task StartAsync();

    Task StopAsync();
}
