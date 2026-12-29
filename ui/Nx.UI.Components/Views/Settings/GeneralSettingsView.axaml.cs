// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Interactivity;
using Nx.UI.Components.Services;
using Nx.UI.ViewModels.Settings;

namespace Nx.UI.Components.Views.Settings;

/// <summary>
/// General settings section.
/// </summary>
public sealed partial class GeneralSettingsView : UserControl
{
    /// <summary>Initializes a new <see cref="GeneralSettingsView"/>.</summary>
    public GeneralSettingsView() => this.InitializeComponent();

    private void OnReleaseNotesClick(object? sender, RoutedEventArgs e)
    {
        if (this.DataContext is SettingsViewModel settings)
        {
            _ = ExternalUriLauncher.TryLaunchRawAsync(this, settings.Updates.ReleaseNotesUrl);
        }
    }
}
