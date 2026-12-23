// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;
using Nx.UI.ViewModels.Workspace.Profile;

namespace Nx.UI.Components.Views;

/// <summary>
/// Zalo-style User and Colleague Profile modal with S3-backed avatar/cover upload and personal info editing.
/// </summary>
public sealed partial class ProfileModalView : UserControl
{
    /// <summary>Initializes a new <see cref="ProfileModalView"/>.</summary>
    public ProfileModalView() => this.InitializeComponent();

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && this.DataContext is ProfileModalViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}
