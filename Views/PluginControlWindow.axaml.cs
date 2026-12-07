// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Controls;
using MiHomeHub.Services.Plugins;
using MiHomeHub.ViewModels;

namespace MiHomeHub.Views;

public partial class PluginControlWindow : Window
{
    private static readonly System.Collections.Generic.Dictionary<string, PluginControlWindow> Open = new();

    public PluginControlWindow() => InitializeComponent();

    /// <summary>为某台插件空调打开（或复用）一块控制窗。</summary>
    public static void Show(PluginAcEntity entity)
    {
        if (Open.TryGetValue(entity.Id, out var existing) && existing.IsVisible)
        {
            existing.Activate();
            return;
        }
        var win = new PluginControlWindow();
        var vm = new PluginControlVm(entity);
        vm.CloseRequested = win.Close;
        win.DataContext = vm;
        win.Closed += (_, _) => Open.Remove(entity.Id);
        Open[entity.Id] = win;
        win.Show();
        win.Activate();
    }
}
