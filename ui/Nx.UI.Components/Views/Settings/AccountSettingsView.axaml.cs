// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Settings;

namespace Nx.UI.Components.Views.Settings;

/// <summary>Account and security settings section.</summary>
public sealed partial class AccountSettingsView : UserControl
{
    /// <summary>Initializes a new <see cref="AccountSettingsView"/>.</summary>
    public AccountSettingsView() => this.InitializeComponent();

    // Enter goes on to the next field.
    private void OnCurrentKeyDown(object? sender, KeyEventArgs e) => MoveOn(e, this.NewBox);

    private void OnNewKeyDown(object? sender, KeyEventArgs e) => MoveOn(e, this.ConfirmBox);

    private void OnConfirmKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && this.DataContext is SettingsViewModel settings)
        {
            e.Handled = true;
            settings.Password.ChangePasswordCommand.Execute(null);
        }
    }

    private static void MoveOn(KeyEventArgs e, TextBox next)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = next.Focus();
        }
    }
}
