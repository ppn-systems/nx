// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.Components.Views;

/// <summary>
/// The confirmation before a history is cleared or a group is left or dissolved.
/// </summary>
public sealed partial class DangerConfirmModalView : UserControl
{
    /// <summary>Initializes a new <see cref="DangerConfirmModalView"/>.</summary>
    public DangerConfirmModalView() => this.InitializeComponent();

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        // Cancel holds the first focus. Posted, after the dialog took the focus for its root and was laid out.
        if (change.Property == IsVisibleProperty && this.IsVisible)
        {
            Dispatcher.UIThread.Post(() => _ = DangerCancel.Focus(), DispatcherPriority.Loaded);
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && this.DataContext is DangerConfirmViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}
