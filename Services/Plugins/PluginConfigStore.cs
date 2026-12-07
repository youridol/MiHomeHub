// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.IO;
using System.Text.Json;

namespace MiHomeHub.Services.Plugins;

/// <summary>
/// plugins.json 的读写：与 auth.json / devices.json 同放在 <see cref="AppPaths.Dir"/>。
/// 配置损坏时按「无配置」处理，不阻塞启动（与 AppSettings 同口径）。
/// </summary>
public static class PluginConfigStore
{
    public static string FilePath => Path.Combine(AppPaths.Dir, "plugins.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static PluginsConfig Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new PluginsConfig();
            var text = File.ReadAllText(FilePath);
            var cfg = JsonSerializer.Deserialize<PluginsConfig>(text, Json);
            if (cfg is null) return new PluginsConfig();
            if (cfg.MideaDevices is null) cfg.MideaDevices = new();
            return cfg;
        }
        catch
        {
            // 配置写坏了就当没配：插件不启用，用户可在设置页重建
            return new PluginsConfig();
        }
    }

    public static void Save(PluginsConfig config)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(config, Json));
        }
        catch
        {
            // 落盘失败不抛出：下次改动会重试，运行期状态仍在内存里
        }
    }
}
