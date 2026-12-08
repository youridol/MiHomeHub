// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Threading.Tasks;

namespace MiHomeHub.Services.Plugins;

/// <summary>
/// 插件设备的下发契约：让插件设备作为 <see cref="Models.MijiaDevice"/> 复用现有卡片 / 抽屉空调面板时，
/// 空调/开关动作能路由回插件协议层（而不是米家云端 _client）。
/// </summary>
public interface IPluginDeviceController
{
    Task SetPowerAsync(bool on);

    Task SetModeAsync(int mode);

    Task SetTargetAsync(double temp);

    Task SetFanLevelAsync(int level);

    /// <summary>上下摆风开关。</summary>
    Task SetSwingAsync(bool vertical);

    /// <summary>立即向插件设备请求一次最新状态（打开抽屉/控制窗时用，避免等后台轮询）。</summary>
    Task RequestStatusAsync();
}
