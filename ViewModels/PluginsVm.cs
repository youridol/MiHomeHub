// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiHomeHub.Services.Plugins;

namespace MiHomeHub.ViewModels;

/// <summary>
/// 设置「插件」页的视图模型：美的空调一行（启用 / 配置 / 摘要）+ 上游其余设备类别占位条目。
/// 数据全部来自 <see cref="PluginManager"/>，启用态或配置变化时自动刷新。
/// </summary>
public partial class PluginsVm : ObservableObject
{
    private bool _loading;

    /// <summary>上游覆盖但本期未移植的设备类别占位条目。</summary>
    public ObservableCollection<PluginDescriptor> Planned { get; } = new();

    [ObservableProperty] private bool _mideaEnabled;
    [ObservableProperty] private string _mideaSummary = "尚未添加设备";

    public PluginsVm()
    {
        Reload();
        PluginManager.Current.Changed += (_, _) => Reload();
    }

    public void Reload()
    {
        _loading = true;
        try
        {
            var mgr = PluginManager.Current;
            MideaEnabled = mgr.MideaEnabled;
            var count = mgr.Config.MideaDevices.Count;
            MideaSummary = count == 0
                ? "尚未添加设备 · 点「配置」添加美的空调"
                : $"已配置 {count} 台设备" + (mgr.MideaEnabled ? " · 已启用" : " · 未启用");

            Planned.Clear();
            foreach (var d in mgr.Descriptors.Where(d => d.Availability == PluginAvailability.Planned))
                Planned.Add(d);
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnMideaEnabledChanged(bool value)
    {
        if (_loading) return;
        PluginManager.Current.MideaEnabled = value;
        Reload();
    }

    [RelayCommand]
    private void OpenConfig() => MiHomeHub.Views.PluginConfigWindow.Open();

    [RelayCommand]
    private void OpenHomepage()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/georgezhao2010/midea_ac_lan")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // 打开浏览器失败不影响功能
        }
    }

    [RelayCommand]
    private void Refresh() => Reload();
}
