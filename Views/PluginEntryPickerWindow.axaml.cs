// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Controls;
using MiHomeHub.ViewModels;

namespace MiHomeHub.Views;

public partial class PluginEntryPickerWindow : Window
{
    public PluginEntryPickerWindow() => InitializeComponent();

    public void Bind(DesktopPluginVm zone)
    {
        var vm = new PluginEntryPickerVm();
        vm.CloseRequested = Close;
        vm.Bind(zone);
        DataContext = vm;
    }
}
