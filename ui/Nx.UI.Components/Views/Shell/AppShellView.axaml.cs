// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Media;
using Nx.UI.Components.Performance;
using Nx.UI.ViewModels.Shell;

namespace Nx.UI.Components.Views.Shell;

/// <summary>
/// Root shell view switching between the Choose-Server onboarding flow and the active 3-pane workspace.
/// </summary>
public sealed partial class AppShellView : UserControl
{
    private const double CompactBreakpointWidth = 780.0;
    private readonly DispatcherTimer _idleTimer;
    private AppShellViewModel? _shell;
    private long _lastPointerMoveTickMs;

    /// <summary>Initializes a new <see cref="AppShellView"/>.</summary>
    public AppShellView()
    {
        this.InitializeComponent();
        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _idleTimer.Tick += this.OnIdleTimerTick;

        this.DataContextChanged += this.OnDataContextChanged;
        this.SizeChanged += this.OnSizeChanged;
        this.PropertyChanged += (_, change) =>
        {
            if (change.Property == PaddingProperty)
            {
                this.ApplyKeyboardLift();
            }
        };
        this.AttachedToVisualTree += this.OnAttachedToVisualTree;
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.AddHandler(PointerPressedEvent, this.OnUserInputActivity, RoutingStrategies.Tunnel);
        this.AddHandler(PointerMovedEvent, this.OnUserInputActivity, RoutingStrategies.Tunnel);
        this.AddHandler(KeyDownEvent, this.OnUserInputActivity, RoutingStrategies.Tunnel, handledEventsToo: true);
        this.WatchSafeArea();
        this.WatchEdgeSwipe(OperatingSystem.IsIOS());
        DialogBehavior.SetFocusFallback(this, this.ComposerOfWideLayout);
    }

    // Where the focus goes when what had it before a dialog is gone. A narrow layout would raise the soft keyboard.
    private TextBox? ComposerOfWideLayout()
        => _shell is { IsCompactLayout: false }
            ? this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(static input => input.Name == "ComposerInput")
            : null;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _shell = this.DataContext as AppShellViewModel;
        _shell?.ForgetDecodedPictures = ThumbnailCache.Shared.Clear;
        _shell?.Performance.Probe = measurement => new PerformanceProbe(this, measurement);
        this.SyncCompactLayout();
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        this.SyncCompactLayout();
        this.ApplyKeyboardLift();
        if (e.HeightChanged && e.NewSize.Height < e.PreviousSize.Height)
        {
            // Some systems make the window itself lower for the keyboard, and then there is nothing to lift.
            this.ShowFocusedFieldOnceLaidOut();
        }
    }

    private void SyncCompactLayout()
    {
        if (_shell is null || this.Bounds.Width <= 0)
        {
            return;
        }

        _shell.SetCompactLayout(this.Bounds.Width < CompactBreakpointWidth);
        Workspace.OnShellMeasured();
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _idleTimer.Tick -= this.OnIdleTimerTick;
        _idleTimer.Tick += this.OnIdleTimerTick;
        _idleTimer.Start();
        this.ListenForBack();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _idleTimer.Stop();
        _idleTimer.Tick -= this.OnIdleTimerTick;
        this.StopListeningForBack();
    }

    private void OnIdleTimerTick(object? sender, EventArgs e) => _ = _shell?.EvaluateIdleLock();

    private void OnUserInputActivity(object? sender, RoutedEventArgs e)
    {
        if (e.RoutedEvent == PointerMovedEvent)
        {
            long now = Environment.TickCount64;
            if ((now - _lastPointerMoveTickMs) < 1000)
            {
                return;
            }

            _lastPointerMoveTickMs = now;
        }

        _shell?.RecordUserActivity();
    }
}
