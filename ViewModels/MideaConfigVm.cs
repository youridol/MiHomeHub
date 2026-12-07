// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiHomeHub.Services.Plugins;
using MiHomeHub.Services.Plugins.Midea;

namespace MiHomeHub.ViewModels;

/// <summary>
/// 美的空调插件配置窗的视图模型：管理插件下的设备清单（新增 / 编辑 / 删除 / 网络发现）。
/// 保存即写 plugins.json 并重建插件客户端。
/// </summary>
public partial class MideaConfigVm : ObservableObject
{
    private string? _editingId;

    public ObservableCollection<MideaDeviceItemVm> Devices { get; } = new();
    public ObservableCollection<MideaDiscoveredItem> Discovered { get; } = new();

    [ObservableProperty] private MideaDeviceItemVm? _selected;
    [ObservableProperty] private string _editName = "";
    [ObservableProperty] private string _editIp = "";
    [ObservableProperty] private string _editPort = "6444";
    [ObservableProperty] private string _editToken = "";
    [ObservableProperty] private string _editKey = "";
    [ObservableProperty] private string _editDeviceId = "0";
    [ObservableProperty] private string _editModel = "";
    [ObservableProperty] private string _editRoom = "美的设备";
    [ObservableProperty] private string _editType = "172";
    [ObservableProperty] private string _editProtocol = "3";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _isDiscovering;

    public bool HasSelection => Selected != null;

    /// <summary>关闭回调，由窗口挂上。</summary>
    public Action? CloseRequested { get; set; }

    public MideaConfigVm() => Reload();

    public void Reload()
    {
        Devices.Clear();
        foreach (var d in PluginManager.Current.Config.MideaDevices)
            Devices.Add(new MideaDeviceItemVm(d));
    }

    partial void OnSelectedChanged(MideaDeviceItemVm? value)
    {
        if (value is not null)
        {
            _editingId = value.Config.Id;
            LoadForm(value.Config);
        }
        OnPropertyChanged(nameof(HasSelection));
    }

    private void LoadForm(MideaDeviceConfig c)
    {
        EditName = c.Name;
        EditIp = c.Ip;
        EditPort = c.Port.ToString();
        EditToken = c.Token;
        EditKey = c.Key;
        EditDeviceId = c.DeviceId.ToString();
        EditModel = c.Model;
        EditRoom = string.IsNullOrWhiteSpace(c.Room) ? "美的设备" : c.Room;
        EditType = c.Type.ToString();
        EditProtocol = c.Protocol.ToString();
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        _editingId = null;
        LoadForm(new MideaDeviceConfig { Name = "" });
        EditName = "美的空调";
        EditRoom = "美的设备";
        StatusText = "填写 IP / Token / Key 后保存";
        OnPropertyChanged(nameof(HasSelection));
    }

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(EditIp) || string.IsNullOrWhiteSpace(EditToken) || string.IsNullOrWhiteSpace(EditKey))
        {
            StatusText = "IP / Token / Key 不能为空";
            return;
        }

        var cfg = _editingId is not null
            ? PluginManager.Current.Config.MideaDevices.FirstOrDefault(d => d.Id == _editingId)
            : null;
        if (cfg is null)
        {
            cfg = new MideaDeviceConfig();
            PluginManager.Current.Config.MideaDevices.Add(cfg);
        }

        cfg.Name = EditName.Trim();
        cfg.Ip = EditIp.Trim();
        cfg.Port = int.TryParse(EditPort, out var port) ? port : 6444;
        cfg.Token = EditToken.Trim();
        cfg.Key = EditKey.Trim();
        cfg.DeviceId = long.TryParse(EditDeviceId, out var id) ? id : 0;
        cfg.Model = EditModel.Trim();
        cfg.Room = string.IsNullOrWhiteSpace(EditRoom) ? "美的设备" : EditRoom.Trim();
        cfg.Type = int.TryParse(EditType, out var type) ? type : 0xAC;
        cfg.Protocol = int.TryParse(EditProtocol, out var proto) ? proto : 3;

        _editingId = cfg.Id;
        PluginManager.Current.ReloadMidea();
        Reload();
        Selected = Devices.FirstOrDefault(x => x.Config.Id == cfg.Id);
        StatusText = "已保存并重建连接";
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is null) return;
        PluginManager.Current.Config.MideaDevices.Remove(Selected.Config);
        PluginManager.Current.ReloadMidea();
        _editingId = null;
        Selected = null;
        LoadForm(new MideaDeviceConfig());
        Reload();
        StatusText = "已删除";
    }

    [RelayCommand]
    private async Task Discover()
    {
        IsDiscovering = true;
        StatusText = "正在广播发现（约 5 秒）…";
        Discovered.Clear();
        try
        {
            var list = await MideaDiscovery.DiscoverAsync(5000);
            foreach (var d in list) Discovered.Add(new MideaDiscoveredItem(d));
            StatusText = $"发现 {Discovered.Count} 台设备；点一条填入 IP/端口/类型/型号，再补 Token/Key";
        }
        catch (Exception ex)
        {
            StatusText = "发现失败：" + ex.Message;
        }
        finally
        {
            IsDiscovering = false;
        }
    }

    [RelayCommand]
    private void ApplyDiscovered(MideaDiscoveredItem? item)
    {
        if (item is null) return;
        var d = item.Discovered;
        EditIp = d.Ip;
        EditPort = d.Port.ToString();
        EditDeviceId = d.DeviceId.ToString();
        EditModel = d.Model;
        EditType = d.Type.ToString();
        EditProtocol = d.Protocol.ToString();
        if (string.IsNullOrWhiteSpace(EditName) || EditName == "美的空调")
            EditName = $"{MideaDeviceCatalog.TypeName(d.Type)} {(string.IsNullOrWhiteSpace(d.Model) ? "" : d.Model)}".Trim();
        if (string.IsNullOrWhiteSpace(EditRoom)) EditRoom = "美的设备";
        StatusText = "已填入发现信息，补全 Token / Key 后点保存";
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}

/// <summary>设备清单里的一行。</summary>
public sealed class MideaDeviceItemVm
{
    public MideaDeviceItemVm(MideaDeviceConfig config) => Config = config;

    public MideaDeviceConfig Config { get; }

    public string DisplayLine => string.IsNullOrWhiteSpace(Config.Name) ? Config.Ip : Config.Name;

    public string SubLine => $"{Config.Ip}:{Config.Port}" + (Config.IsComplete ? "" : " · 未填全");
}

/// <summary>发现结果里的一条。</summary>
public sealed class MideaDiscoveredItem
{
    public MideaDiscoveredItem(MideaDiscovered d) => Discovered = d;

    public MideaDiscovered Discovered { get; }

    public string DisplayLine => string.IsNullOrWhiteSpace(Discovered.Model)
        ? $"类型 0x{Discovered.Type:X} · 端口 {Discovered.Port}"
        : $"{Discovered.Model} · 类型 0x{Discovered.Type:X}";

    public string SubLine => $"{Discovered.Ip}:{Discovered.Port} · id {Discovered.DeviceId} · 协议 v{Discovered.Protocol}";
}
