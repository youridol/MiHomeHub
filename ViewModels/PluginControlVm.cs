// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiHomeHub.Services.Plugins;

namespace MiHomeHub.ViewModels;

/// <summary>美的空调控制窗的视图模型：把按钮动作翻成实体下发调用。</summary>
public partial class PluginControlVm : ObservableObject
{
    public PluginControlVm(PluginAcEntity entity) => Entity = entity;

    public PluginAcEntity Entity { get; }

    public string Title => Entity.Name;

    public string[] ModeNames => PluginAcEntity.ModeNames;

    public string[] FanNames => PluginAcEntity.FanNames;

    public Action? CloseRequested { get; set; }

    [RelayCommand]
    private async Task TogglePower()
    {
        await Entity.SetPowerAsync(!Entity.Power);
    }

    [RelayCommand]
    private async Task SetMode(string? index)
    {
        if (!int.TryParse(index, out var mode)) return;
        Entity.Mode = mode;
        await Entity.SetModeAsync(mode);
    }

    [RelayCommand]
    private async Task TempUp()
    {
        var t = Math.Clamp(Entity.TargetTemperature + 0.5, 16, 30);
        Entity.TargetTemperature = t;
        await Entity.SetTargetAsync(t);
    }

    [RelayCommand]
    private async Task TempDown()
    {
        var t = Math.Clamp(Entity.TargetTemperature - 0.5, 16, 30);
        Entity.TargetTemperature = t;
        await Entity.SetTargetAsync(t);
    }

    [RelayCommand]
    private async Task SetFan(string? index)
    {
        if (!int.TryParse(index, out var level)) return;
        await Entity.SetFanLevelAsync(level);
    }

    [RelayCommand]
    private async Task ToggleSwing()
    {
        await Entity.SetSwingAsync(!Entity.SwingVertical);
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}
