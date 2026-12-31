// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Nx.UI.Components.Views.Shell;

namespace Nx.Shell.Platform;

/// <summary>Brings what the platform says about the on-screen keyboard to the root view.</summary>
internal static class KeyboardBinder
{
    /// <summary>Makes <paramref name="root"/> follow the keyboard until the result is disposed.</summary>
    /// <param name="root">The root view of the application.</param>
    /// <param name="paneOf">Where the input pane of a window is found; the window's own unless given.</param>
    public static IDisposable Bind(AppShellView root, Func<TopLevel, IInputPane?>? paneOf = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        Binding binding = new(root, paneOf ?? (static window => window.InputPane));
        KeyboardHost.AreaChanged += root.CoverWithKeyboard;
        root.CoverWithKeyboard(KeyboardHost.Area);
        root.AttachedToVisualTree += binding.OnAttached;
        return binding;
    }

    /// <summary>Follows <paramref name="pane"/>, whose area is in the coordinates of the window's content.</summary>
    public static IDisposable Follow(IInputPane pane, Action<Rect> cover)
    {
        ArgumentNullException.ThrowIfNull(pane);
        ArgumentNullException.ThrowIfNull(cover);
        pane.StateChanged += Changed;
        return new Subscription(() => pane.StateChanged -= Changed);

        void Changed(object? sender, InputPaneStateEventArgs e)
            => cover(e.NewState == InputPaneState.Open ? e.EndRect : default);
    }

    private sealed class Binding(AppShellView root, Func<TopLevel, IInputPane?> paneOf) : IDisposable
    {
        private IDisposable? _pane;

        // The window is there only once the view is in it, and it is another one after the activity is created again.
        public void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            _pane?.Dispose();
            _pane = !KeyboardHost.IsReportedByHead && TopLevel.GetTopLevel(root) is { } window && paneOf(window) is { } pane
                ? Follow(pane, root.CoverWithKeyboard)
                : null;
        }

        public void Dispose()
        {
            KeyboardHost.AreaChanged -= root.CoverWithKeyboard;
            root.AttachedToVisualTree -= this.OnAttached;
            _pane?.Dispose();
        }
    }

    private sealed class Subscription(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
