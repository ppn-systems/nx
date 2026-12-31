// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;

namespace Nx.UI.Components.Views.Onboarding;

/// <summary>Full-window screen of a temporary password; it has no close button.</summary>
public sealed partial class RequiredPasswordView : UserControl
{
    /// <summary>Initializes a new <see cref="RequiredPasswordView"/>.</summary>
    public RequiredPasswordView() => this.InitializeComponent();

    // Enter goes on to the next field.
    private void OnCurrentKeyDown(object? sender, KeyEventArgs e) => MoveOn(e, this.NewBox);

    private void OnNewKeyDown(object? sender, KeyEventArgs e) => MoveOn(e, this.ConfirmBox);

    private static void MoveOn(KeyEventArgs e, TextBox next)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = next.Focus();
        }
    }
}
