// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using MiHomeHub.Models;
using MiHomeHub.Services;
using MiHomeHub.Services.Plugins;

namespace MiHomeHub.ViewModels;

/// <summary>
/// 桌面「插件分区」：把第三方插件（美的空调等）的实体作为卡片放到桌面。
/// 复用设备分区那套窗口外壳（标题栏 / 拖动 / 折叠 / 菜单），内容换成插件实体卡。
/// </summary>
public partial class DesktopPluginVm : DesktopZoneVm
{
    public ObservableCollection<PluginEntity> Entries { get; } = new();

    private bool _wired;

    public DesktopPluginVm(MainViewModel main, DesktopGroupModel model) : base(main, model)
    {
        RefreshAppearance();
        Wire();
        LoadEntities();
    }

    public override bool ShowCount => true;

    public override string CountText => $"{Entries.Count} 项";

    protected override string DangerText => "关闭插件分区";

    protected override string DangerConfirmText => "确认关闭？";

    public override string EmptyHint => "还没有插件条目，点上方按钮添加";

    public override bool IsEmpty => Entries.Count == 0;

    public bool HasEntries => Entries.Count > 0;

    private void Wire()
    {
        if (_wired) return;
        _wired = true;
        PluginManager.Current.Changed += OnPluginChanged;
        PluginManager.Current.Midea.EntityChanged += OnEntityChanged;
    }

    /// <summary>关闭分区时解挂，避免插件事件继续引用已销毁的 VM。</summary>
    public void Detach()
    {
        if (!_wired) return;
        _wired = false;
        PluginManager.Current.Changed -= OnPluginChanged;
        PluginManager.Current.Midea.EntityChanged -= OnEntityChanged;
    }

    private void OnPluginChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(LoadEntities);

    private void OnEntityChanged(object? sender, PluginEntity entity) => Dispatcher.UIThread.Post(() =>
    {
        if (Model.PluginIds.Contains(entity.Id) && !Entries.Contains(entity)) LoadEntities();
        OnPropertyChanged(nameof(CountText));
    });

    public override void LoadDevices() => LoadEntities();

    public void LoadEntities()
    {
        var pool = PluginManager.Current.Midea.Entities;
        var next = Model.PluginIds
            .Select(id => pool.FirstOrDefault(e => e.Id == id))
            .Where(e => e != null)
            .Select(e => e!)
            .ToList();

        if (next.Count == Entries.Count && next.SequenceEqual(Entries)) return;

        Entries.Clear();
        foreach (var e in next) Entries.Add(e);
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasEntries));
    }

    public void AddEntry(PluginEntity entity)
    {
        if (entity is null) return;
        if (Model.PluginIds.Contains(entity.Id)) return;
        Model.PluginIds.Add(entity.Id);
        DesktopHost.Save();
        LoadEntities();
    }

    public void RemoveEntry(PluginEntity entity)
    {
        if (entity is null) return;
        Model.PluginIds.Remove(entity.Id);
        DesktopHost.Save();
        LoadEntities();
    }

    public bool Contains(string id) => Model.PluginIds.Contains(id);

    /// <summary>空态/标题栏「＋」：打开插件条目选择窗。</summary>
    [RelayCommand]
    private void OpenAddPicker() => DesktopHost.OpenPluginEntryPicker(this);

    /// <summary>点卡片：打开插件设备控制窗。</summary>
    [RelayCommand]
    private void OpenEntity(PluginEntity? entity)
    {
        if (entity is PluginAcEntity ac) MiHomeHub.Views.PluginControlWindow.Show(ac);
    }

    [RelayCommand]
    private void RemoveEntity(PluginEntity? entity)
    {
        if (entity is not null) RemoveEntry(entity);
    }

    protected override void RemoveZone() => Main.DesktopPluginZone = false;
}
