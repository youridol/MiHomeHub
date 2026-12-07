// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MiHomeHub.Services.Plugins;

/// <summary>
/// 空调实体：开关、模式、目标/室内温度、风速、摆风。
/// 状态由插件轮询回填；控制通过构造时注入的下发通道（<see cref="PowerSink"/> 等）交给协议层，
/// 实体本身不依赖任何美的/米家协议类型。
/// </summary>
public sealed partial class PluginAcEntity : PluginEntity
{
    public override string Kind => "ac";

    /// <summary>运行模式：0 自动 / 1 制冷 / 2 除湿 / 3 制热 / 4 送风。</summary>
    public static readonly string[] ModeNames = { "自动", "制冷", "除湿", "制热", "送风" };

    /// <summary>风速档位（展示用），与 midea 原始 fan_speed 字节的映射见 <see cref="FanRawToLevel"/>。</summary>
    public static readonly string[] FanNames = { "自动", "低速", "中速", "高速" };

    [ObservableProperty] private bool _power;
    [ObservableProperty] private int _mode;
    [ObservableProperty] private double _targetTemperature = 26;
    [ObservableProperty] private double _indoorTemperature = double.NaN;
    [ObservableProperty] private int _fanRaw = 0x66;
    [ObservableProperty] private bool _swingVertical;
    [ObservableProperty] private bool _swingHorizontal;

    public override string Subtitle => Online
        ? $"{ModeText} · {IndoorTempText}"
        : "离线";

    public string ModeText => Mode >= 0 && Mode < ModeNames.Length ? ModeNames[Mode] : "自动";

    public string IndoorTempText => double.IsNaN(IndoorTemperature) ? "--" : $"{IndoorTemperature:0.0}℃";

    public string FanText => FanNames[FanRawToLevel(FanRaw)];

    /// <summary>当前风速档位下标（0 自动 / 1 低 / 2 中 / 3 高），供控制窗高亮。</summary>
    public int FanLevel => FanRawToLevel(FanRaw);

    public string PowerText => Power ? "开" : "关";

    /// <summary>midea 原始风速字节 → 展示档位下标（0 自动 / 1 低 / 2 中 / 3 高）。</summary>
    public static int FanRawToLevel(int raw) => (raw & 0x7f) switch
    {
        0x20 or 0x1d => 1,
        0x40 or 0x3d => 2,
        0x60 or 0x5d or 0x66 or 0x7d => 3,
        _ => 0,
    };

    /// <summary>展示档位下标 → midea 原始风速字节（下发用）。</summary>
    public static int FanLevelToRaw(int level) => level switch
    {
        1 => 0x20,
        2 => 0x40,
        3 => 0x60,
        _ => 0x66,
    };

    // ===== 下发通道：由插件在构造时注入，避免实体直接依赖协议层 =====
    public Func<bool, Task>? PowerSink { get; set; }
    public Func<int, Task>? ModeSink { get; set; }
    public Func<double, Task>? TemperatureSink { get; set; }
    public Func<int, Task>? FanSink { get; set; }
    public Func<bool, Task>? SwingSink { get; set; }

    public Task SetPowerAsync(bool on) => PowerSink?.Invoke(on) ?? Task.CompletedTask;
    public Task SetModeAsync(int mode) => ModeSink?.Invoke(mode) ?? Task.CompletedTask;
    public Task SetTargetAsync(double temp) => TemperatureSink?.Invoke(temp) ?? Task.CompletedTask;
    public Task SetFanLevelAsync(int level) => FanSink?.Invoke(FanLevelToRaw(level)) ?? Task.CompletedTask;
    public Task SetSwingAsync(bool vertical) => SwingSink?.Invoke(vertical) ?? Task.CompletedTask;

    partial void OnModeChanged(int value) => OnPropertyChanged(nameof(ModeText));
    partial void OnIndoorTemperatureChanged(double value) => OnPropertyChanged(nameof(IndoorTempText));
    partial void OnFanRawChanged(int value)
    {
        OnPropertyChanged(nameof(FanText));
        OnPropertyChanged(nameof(FanLevel));
    }
    partial void OnPowerChanged(bool value) => OnPropertyChanged(nameof(PowerText));

    public override void NotifyState()
    {
        base.NotifyState();
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(IndoorTempText));
        OnPropertyChanged(nameof(FanText));
        OnPropertyChanged(nameof(PowerText));
    }
}
