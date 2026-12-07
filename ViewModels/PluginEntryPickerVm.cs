// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiHomeHub.Services.Plugins;

namespace MiHomeHub.ViewModels;

/// <summary>桌面插件分区「添加插件条目」弹窗：列出全部插件实体，勾选即刻加入 / 移出该分区。</summary>
public partial class PluginEntryPickerVm : ObservableObject
{
    private DesktopPluginVm? _zone;

    public ObservableCollection<PluginEntryItem> Items { get; } = new();

    [ObservableProperty] private string _subtitle = "勾选要放到桌面的插件条目";

    public Action? CloseRequested { get; set; }

    public void Bind(DesktopPluginVm zone)
    {
        _zone = zone;
        Items.Clear();
        foreach (var e in PluginManager.Current.Midea.Entities)
            Items.Add(new PluginEntryItem(e) { IsIn = zone.Contains(e.Id) });
        Subtitle = Items.Count == 0
            ? "还没有可用插件条目，请先在设置 → 插件里添加美的空调并启用"
            : "勾选要放到桌面的插件条目 · 再点一次移出";
    }

    [RelayCommand]
    private void Toggle(PluginEntryItem? item)
    {
        if (item is null || _zone is null) return;
        if (item.IsIn)
        {
            _zone.RemoveEntry(item.Entity);
            item.IsIn = false;
        }
        else
        {
            _zone.AddEntry(item.Entity);
            item.IsIn = true;
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}

/// <summary>选择窗里的一条插件实体。</summary>
public partial class PluginEntryItem : ObservableObject
{
    public PluginEntryItem(PluginEntity entity) => Entity = entity;

    public PluginEntity Entity { get; }

    public string Name => Entity.Name;

    public string Subtitle => Entity.Subtitle;

    [ObservableProperty] private bool _isIn;
}
