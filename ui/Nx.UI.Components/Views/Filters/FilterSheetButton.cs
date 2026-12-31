// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Filters;

/// <summary>
/// A filter button: a computer opens its flyout, a phone the sheet. A button with a flyout opens it on every press, so
/// on a phone the flyout is taken off the button.
/// </summary>
internal sealed class FilterSheetButton
{
    private readonly Button _button;
    private readonly FlyoutBase? _flyout;
    private WorkspaceViewModel? _workspace;

    public FilterSheetButton(Button button, FilterSheetKind kind)
    {
        ArgumentNullException.ThrowIfNull(button);
        _button = button;
        _flyout = button.Flyout;
        button.Click += (_, _) =>
        {
            if (button.Flyout is null)
            {
                _workspace?.FilterSheet.Open(kind);
            }
        };
    }

    /// <summary>Follows whether the screen of <paramref name="workspace"/> is a phone's.</summary>
    public void Follow(WorkspaceViewModel? workspace)
    {
        _workspace = workspace;
        bool compact = workspace?.Navigation.IsCompactLayout == true;
        if (compact)
        {
            _flyout?.Hide();
        }

        _button.Flyout = compact ? null : _flyout;
    }
}
