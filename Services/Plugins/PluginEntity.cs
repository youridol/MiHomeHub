// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using CommunityToolkit.Mvvm.ComponentModel;

namespace MiHomeHub.Services.Plugins;

/// <summary>
/// 插件暴露给界面的一台设备/实体：身份、在线态与展示文案。
/// 只承载界面需要的字段，不绑定任何协议细节；协议在各自的插件里读写这些属性。
/// </summary>
public abstract partial class PluginEntity : ObservableObject
{
    /// <summary>实体内唯一 id（同一插件内稳定不变，用于桌面分区持久化识别）。</summary>
    public required string Id { get; init; }

    /// <summary>所属插件 id（对应 <see cref="PluginDescriptor.Id"/>）。</summary>
    public required string PluginId { get; init; }

    /// <summary>显示名。</summary>
    public required string Name { get; init; }

    /// <summary>是否在线（能连上并读到状态）。</summary>
    [ObservableProperty] private bool _online;

    /// <summary>实体类别：ac / switch / sensor / light…，决定卡片图标与可控制性。</summary>
    public virtual string Kind => "generic";

    /// <summary>卡片副标题：在线/离线或状态摘要。</summary>
    public virtual string Subtitle => Online ? "在线" : "离线";

    /// <summary>状态变化后由插件调用，刷新派生文案。</summary>
    public virtual void NotifyState() => OnPropertyChanged(nameof(Subtitle));

    partial void OnOnlineChanged(bool value) => OnPropertyChanged(nameof(Subtitle));
}
