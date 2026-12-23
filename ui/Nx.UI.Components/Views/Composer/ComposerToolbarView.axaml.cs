// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;

namespace Nx.UI.Components.Views.Composer;

/// <summary>Desktop action toolbar of the composer.</summary>
public sealed partial class ComposerToolbarView : UserControl
{
    /// <summary>Initializes a new <see cref="ComposerToolbarView"/>.</summary>
    public ComposerToolbarView()
    {
        this.InitializeComponent();
        this.DataContextChanged += this.OnDataContextChanged;
    }

    private MessageComposerViewModel? _composer;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _composer?.PropertyChanged -= this.OnComposerPropertyChanged;
        _composer = (this.DataContext as WorkspaceViewModel)?.MessageComposer;
        _composer?.PropertyChanged += this.OnComposerPropertyChanged;
    }

    // Hiding the dock does not close a popup: without this a flyout stays over a room with no composer.
    private void OnComposerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MessageComposerViewModel.IsComposerVisible) && _composer is { IsComposerVisible: false })
        {
            foreach (Button button in this.GetLogicalDescendants().OfType<Button>())
            {
                button.Flyout?.Hide();
            }
        }
    }
}
