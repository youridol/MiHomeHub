// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Controls;
using MiHomeHub.ViewModels;

namespace MiHomeHub.Views;

public partial class PluginConfigWindow : Window
{
    private static PluginConfigWindow? _open;

    public PluginConfigWindow() => InitializeComponent();

    /// <summary>打开（或复用）插件配置窗。</summary>
    public static void Open()
    {
        if (_open is { IsVisible: true })
        {
            _open.Activate();
            return;
        }
        var win = new PluginConfigWindow();
        var vm = new MideaConfigVm { CloseRequested = win.Close };
        win.DataContext = vm;
        win.Closed += (_, _) => _open = null;
        _open = win;
        win.Show();
        win.Activate();
    }
}
