// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace Nx.UI.Components.Behaviors;

/// <summary>Runs a command when a <see cref="ScrollViewer"/> is scrolled to the end of its content.</summary>
public static class ScrollEndBehavior
{
    // How close to the end counts as the end.
    private const double Reach = 48;

    /// <summary>The command to run; it decides itself whether there is anything more to do.</summary>
    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, ICommand?>("Command", typeof(ScrollEndBehavior));

    static ScrollEndBehavior() => CommandProperty.Changed.AddClassHandler<ScrollViewer>(OnCommandChanged);

    /// <summary>Gets the command of <paramref name="viewer"/>.</summary>
    public static ICommand? GetCommand(ScrollViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        return viewer.GetValue(CommandProperty);
    }

    private static void OnCommandChanged(ScrollViewer viewer, AvaloniaPropertyChangedEventArgs change)
    {
        viewer.ScrollChanged -= OnScrollChanged;
        if (change.NewValue is ICommand)
        {
            viewer.ScrollChanged += OnScrollChanged;
        }
    }

    private static void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is ScrollViewer viewer
            && viewer.Extent.Height > 0
            && viewer.Offset.Y + viewer.Viewport.Height >= viewer.Extent.Height - Reach
            && GetCommand(viewer) is { } command
            && command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}
