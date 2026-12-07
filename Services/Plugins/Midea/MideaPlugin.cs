// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>
/// 美的空调局域网插件：读配置里的设备清单，逐台建 <see cref="MideaAirConditioner"/> 并轮询，
/// 把状态映射成 <see cref="PluginAcEntity"/>。启用/停用与设备增删由 <see cref="PluginManager"/> 驱动。
/// </summary>
public sealed class MideaPlugin : IPlugin
{
    private readonly PluginsConfig _config;
    private readonly List<MideaAirConditioner> _clients = new();
    private readonly List<PluginEntity> _entities = new();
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

    public event EventHandler? EntitiesChanged;
    public event EventHandler<PluginEntity>? EntityChanged;

    public Task StartAsync()
    {
        if (_running) return Task.CompletedTask;
        _running = true;
        Rebuild();
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _running = false;
        Teardown();
        _entities.Clear();
        EntitiesChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    /// <summary>配置变更后重建全部客户端与实体（保持当前启用态）。</summary>
    public void Rebuild()
    {
        Teardown();
        _entities.Clear();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        foreach (var cfg in _config.MideaDevices.Where(d => d.IsComplete))
        {
            var client = new MideaAirConditioner(cfg);
            var entity = new PluginAcEntity
            {
                Id = cfg.Id,
                PluginId = Id,
                Name = string.IsNullOrWhiteSpace(cfg.Name) ? cfg.Ip : cfg.Name,
                FanRaw = 0x66,
                TargetTemperature = 24,
            };
            Wire(client, entity);
            _clients.Add(client);
            _entities.Add(entity);
            _ = Task.Run(() => client.RunAsync(token), token);
        }

        if (_running) EntitiesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Teardown()
    {
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        foreach (var client in _clients)
        {
            client.Dispose();
        }
        _clients.Clear();
    }

    private void Wire(MideaAirConditioner client, PluginAcEntity entity)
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
            EntityChanged?.Invoke(this, entity);
        });

        client.StatusReceived += attrs => Post(() =>
        {
            ApplyStatus(entity, attrs);
            entity.Online = true;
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

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }
}
