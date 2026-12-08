// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using MiHomeHub.Models;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>
/// 美的空调局域网插件：读配置里的设备清单，逐台建 <see cref="MideaAirConditioner"/> 并轮询。
/// 对外同时产出两种视图：
/// - <see cref="Entities"/>（PluginAcEntity）：设置页「插件」区/专属插件分区的摘要；
/// - <see cref="Devices"/>（MijiaDevice）：注入主设备清单，复用现有设备卡 / 房间分组 / 抽屉空调面板 / 桌面分区。
/// </summary>
public sealed class MideaPlugin : IPlugin
{
    private readonly PluginsConfig _config;
    private readonly List<MideaAirConditioner> _clients = new();
    private readonly List<PluginEntity> _entities = new();
    private readonly List<MijiaDevice> _devices = new();
    private CancellationTokenSource? _cts;
    private bool _running;

    public MideaPlugin(PluginsConfig config) => _config = config;

    public string Id => PluginManager.MideaPluginId;
    public string Name => "美的空调（局域网）";
    public string Vendor => "georgezhao2010/midea_ac_lan";
    public string Version => "1.0.0";
    public string Description => "美的空调 LAN 直连：UDP 自动发现 + 8370 加密链路，支持开关 / 模式 / 温度 / 风速 / 摆风。";
    public bool IsRunning => _running;
    public IReadOnlyList<PluginEntity> Entities => _entities;

    /// <summary>注入主设备清单的 MijiaDevice（复用现有卡片/房间/桌面组件）。</summary>
    public IReadOnlyList<MijiaDevice> Devices => _devices;

    public event EventHandler? EntitiesChanged;
    public event EventHandler<PluginEntity>? EntityChanged;
    public event EventHandler? DevicesChanged;

    public Task StartAsync()
    {
        if (_running) return Task.CompletedTask;
        _running = true;
        Rebuild();
        // 启动即后台自动发现，把本地美的设备并入配置 / 主页。
        _ = AutoDiscoverAsync();
        return Task.CompletedTask;
    }

    /// <summary>后台 UDP 发现本地美的设备，去重后自动写进配置并重建（设备随即出现在主页对应房间）。</summary>
    public async Task AutoDiscoverAsync()
    {
        var ct = _cts?.Token ?? CancellationToken.None;
        try
        {
            var found = await MideaDiscovery.DiscoverAsync(5000, ct);
            if (found.Count == 0) return;
            var changed = false;
            foreach (var d in found)
            {
                var dup = _config.MideaDevices.Any(c =>
                    (d.DeviceId != 0 && c.DeviceId == d.DeviceId)
                    || (string.Equals(c.Ip, d.Ip, StringComparison.Ordinal) && c.Type == d.Type));
                if (dup) continue;
                _config.MideaDevices.Add(new MideaDeviceConfig
                {
                    Name = "",
                    Ip = d.Ip,
                    Port = d.Port,
                    Type = d.Type,
                    Model = d.Model,
                    Sn = d.Sn,
                    DeviceId = d.DeviceId,
                    Protocol = d.Protocol,
                    Room = "美的设备",
                });
                changed = true;
            }
            if (changed)
            {
                PluginConfigStore.Save(_config);
                if (_running) Rebuild();
            }
        }
        catch
        {
            // 发现失败不影响手动配置的设备
        }
    }

    public Task StopAsync()
    {
        _running = false;
        Teardown();
        _entities.Clear();
        _devices.Clear();
        EntitiesChanged?.Invoke(this, EventArgs.Empty);
        DevicesChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    /// <summary>配置变更后重建全部客户端、实体与设备（保持当前启用态）。</summary>
    public void Rebuild()
    {
        Teardown();
        _entities.Clear();
        _devices.Clear();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        // 云端登录新增的设备可能还没发现局域网 IP；也先建出来上主页（离线、可后续补填）。
        // 只有配置完整（IP + Token + Key）的才真正发起连接与轮询。
        foreach (var cfg in _config.MideaDevices)
        {
            var client = new MideaAirConditioner(cfg);
            var entity = new PluginAcEntity { Id = cfg.Id, PluginId = Id, Name = DisplayName(cfg) };
            var device = BuildDevice(cfg, client);
            Wire(client, entity, device);
            _clients.Add(client);
            _entities.Add(entity);
            _devices.Add(device);
            if (cfg.IsComplete) _ = Task.Run(() => client.RunAsync(token), token);
        }

        if (_running)
        {
            EntitiesChanged?.Invoke(this, EventArgs.Empty);
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Teardown()
    {
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        foreach (var client in _clients) client.Dispose();
        _clients.Clear();
    }

    /// <summary>
    /// 详情抽屉 / 桌面控制窗拿到设备实例后，确保空调控制参数仍在。
    /// 插件设备换代会新建 MijiaDevice；若旧实例或绑定路径把 AcSchema 丢了，
    /// 这里按 plugins.json 里的类型补回同一套标准面板参数，避免出现「未获取到控制参数」。
    /// </summary>
    public bool EnsureAcSchema(MijiaDevice device)
    {
        if (device.AcSchema is { Valid: true }) return true;
        if (!device.IsPluginDevice) return false;

        var cfg = _config.MideaDevices.FirstOrDefault(d =>
            string.Equals("midea:" + d.Id, device.Did, StringComparison.Ordinal));
        if (cfg is null) return false;

        var schema = MideaDeviceCatalog.BuildAcSchema(cfg.Type);
        if (schema is null) return false;
        device.AcSchema = schema;
        return true;
    }

    /// <summary>显示名：用户填了就用；否则「类型名 + 型号」。</summary>
    private static string DisplayName(MideaDeviceConfig cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.Name)) return cfg.Name.Trim();
        var typeName = MideaDeviceCatalog.TypeName(cfg.Type);
        var model = (cfg.Model ?? "").Trim();
        return string.IsNullOrEmpty(model) ? typeName : $"{typeName} {model}";
    }

    /// <summary>把一条美的设备配置包成一个可复用现有界面组件的 MijiaDevice。</summary>
    private static MijiaDevice BuildDevice(MideaDeviceConfig cfg, MideaAirConditioner client)
    {
        var device = new MijiaDevice
        {
            Did = "midea:" + cfg.Id,
            Name = DisplayName(cfg),
            Model = cfg.Model,
            RoomName = string.IsNullOrWhiteSpace(cfg.Room) ? "美的设备" : cfg.Room.Trim(),
            SpecType = MideaDeviceCatalog.SpecType(cfg.Type),
            HasPower = MideaDeviceCatalog.HasPower(cfg.Type),
            IsOnline = false,
            AcTargetTemp = 26,
            AcMode = 1,
            AcFanLevel = 0,
            IsPluginDevice = true,
            Plugin = new DeviceController(client),
        };
        var schema = MideaDeviceCatalog.BuildAcSchema(cfg.Type);
        if (schema is not null) device.AcSchema = schema;
        return device;
    }

    private void Wire(MideaAirConditioner client, PluginAcEntity entity, MijiaDevice device)
    {
        entity.PowerSink = on => client.SetPowerAsync(on);
        entity.ModeSink = mode => client.SetModeAsync(mode);
        entity.TemperatureSink = temp => client.SetTargetAsync(temp);
        entity.FanSink = raw => client.SetFanAsync(raw);
        entity.SwingSink = vertical => client.SetSwingAsync(vertical);

        client.OnlineChanged += online => Post(() =>
        {
            entity.Online = online;
            entity.NotifyState();
            device.IsOnline = online;
            EntityChanged?.Invoke(this, entity);
        });

        client.StatusReceived += attrs => Post(() =>
        {
            ApplyStatus(entity, attrs);
            ApplyStatusToDevice(device, attrs);
            entity.Online = true;
            device.IsOnline = true;
            entity.NotifyState();
            EntityChanged?.Invoke(this, entity);
        });
    }

    private static void ApplyStatus(PluginAcEntity e, Dictionary<string, object> a)
    {
        if (a.TryGetValue("power", out var v) && v is bool p) e.Power = p;
        if (a.TryGetValue("mode", out v) && v is int m) e.Mode = m is >= 0 and <= 4 ? m : 0;
        if (a.TryGetValue("target_temperature", out v) && v is double t) e.TargetTemperature = t;
        if (a.TryGetValue("fan_speed", out v) && v is int f) e.FanRaw = f;
        if (a.TryGetValue("swing_vertical", out v) && v is bool sv) e.SwingVertical = sv;
        if (a.TryGetValue("swing_horizontal", out v) && v is bool sh) e.SwingHorizontal = sh;
        if (a.TryGetValue("indoor_temperature", out v) && v is double it) e.IndoorTemperature = it;
    }

    private static void ApplyStatusToDevice(MijiaDevice d, Dictionary<string, object> a)
    {
        if (a.TryGetValue("power", out var v) && v is bool p) d.IsOn = p;
        if (a.TryGetValue("mode", out v) && v is int m) d.AcMode = m is >= 0 and <= 4 ? m : 0;
        if (a.TryGetValue("target_temperature", out v) && v is double t) d.AcTargetTemp = t;
        if (a.TryGetValue("fan_speed", out v) && v is int f) d.AcFanLevel = PluginAcEntity.FanRawToLevel(f);
        if (a.TryGetValue("swing_vertical", out v) && v is bool swv) d.AcSwingOn = swv;
        if (a.TryGetValue("indoor_temperature", out v) && v is double it) d.TemperatureC = it;
    }

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    /// <summary>把 MijiaDevice 的空调动作路由回美的客户端的适配器。</summary>
    private sealed class DeviceController : IPluginDeviceController
    {
        private readonly MideaAirConditioner _client;

        public DeviceController(MideaAirConditioner client) => _client = client;

        public Task SetPowerAsync(bool on) => _client.SetPowerAsync(on);
        public Task SetModeAsync(int mode) => _client.SetModeAsync(mode);
        public Task SetTargetAsync(double temp) => _client.SetTargetAsync(temp);
        public Task SetFanLevelAsync(int level) => _client.SetFanAsync(PluginAcEntity.FanLevelToRaw(level));
        public Task SetSwingAsync(bool vertical) => _client.SetSwingAsync(vertical);
        public Task RequestStatusAsync() => _client.RequestStatusAsync();
    }
}
