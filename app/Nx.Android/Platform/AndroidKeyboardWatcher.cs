// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Android.App;
using Android.Views;
using AndroidX.Core.View;
using Avalonia;
using Nx.Shell.Platform;

namespace Nx.Android.Platform;

/// <summary>
/// Measures what the on-screen keyboard covers of the activity's content and reports it to
/// <see cref="KeyboardHost"/>. Avalonia's own input pane is not used: in a window the system resizes it names the
/// keyboard's height a second time.
/// </summary>
internal sealed class AndroidKeyboardWatcher : Java.Lang.Object, ViewTreeObserver.IOnGlobalLayoutListener, IOnApplyWindowInsetsListener
{
    private readonly View _content;

    private AndroidKeyboardWatcher(View content) => _content = content;

    /// <summary>Starts watching the content of <paramref name="activity"/>.</summary>
    public static AndroidKeyboardWatcher? Start(Activity activity)
    {
        if (activity.FindViewById(global::Android.Resource.Id.Content) is not { } content)
        {
            return null;
        }

        AndroidKeyboardWatcher watcher = new(content);
        // Two triggers: a resized window lays out again, an edge to edge window only gets new insets.
        content.ViewTreeObserver?.AddOnGlobalLayoutListener(watcher);
        ViewCompat.SetOnApplyWindowInsetsListener(content, watcher);
        return watcher;
    }

    /// <summary>Stops watching; nothing is covered any more as far as this activity knows.</summary>
    public void Stop()
    {
        _content.ViewTreeObserver?.RemoveOnGlobalLayoutListener(this);
        ViewCompat.SetOnApplyWindowInsetsListener(_content, null);
        KeyboardHost.Report(default);
    }

    /// <inheritdoc />
    void ViewTreeObserver.IOnGlobalLayoutListener.OnGlobalLayout() => this.Measure();

    /// <inheritdoc />
    WindowInsetsCompat? IOnApplyWindowInsetsListener.OnApplyWindowInsets(View? v, WindowInsetsCompat? insets)
    {
        // Measured after this pass, when the visible frame has the new insets.
        _ = _content.Post(this.Measure);
        return v is null || insets is null ? insets : ViewCompat.OnApplyWindowInsets(v, insets);
    }

    /// <summary>Measures and reports.</summary>
    public void Measure() => KeyboardHost.Report(this.Covered());

    // In the coordinates of the content, in device independent units.
    private Rect Covered()
    {
        WindowInsetsCompat? insets = ViewCompat.GetRootWindowInsets(_content);
        float density = _content.Resources?.DisplayMetrics?.Density ?? 0;

        // A floating keyboard takes nothing from the window.
        if (insets is null || density <= 0 || !insets.IsVisible(WindowInsetsCompat.Type.Ime())
            || insets.GetInsets(WindowInsetsCompat.Type.Ime())?.Bottom is not > 0)
        {
            return default;
        }

        // The part of the screen nothing covers, and where the content lies on the screen.
        using global::Android.Graphics.Rect visible = new();
        _content.GetWindowVisibleDisplayFrame(visible);
        int[] origin = new int[2];
        _content.GetLocationOnScreen(origin);

        double top = (visible.Bottom - origin[1]) / density;
        double height = (_content.Height / density) - top;
        return height > 0 ? new Rect(0, top, _content.Width / density, height) : default;
    }
}
