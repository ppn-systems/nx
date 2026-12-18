// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Nx.UI.Components.Behaviors;

/// <summary>
/// Provides frame-rate-independent damped interpolation for discrete mouse-wheel scrolling
/// while preserving native precision-touchpad gestures and compensating for virtualized item realization shifts.
/// </summary>
public sealed class SmoothWheelScrollBehavior
{
    private const double WheelStepPixels = 84.0;
    private const double DiscreteDeltaThreshold = 0.5;
    private const double DampingRate = 22.0;
    private const double StopEpsilonPixels = 0.5;
    private const double MaxExternalAnchorCompensation = 240.0;

    private readonly Control _host;
    private readonly DispatcherTimer _timer;
    private ScrollViewer? _scrollViewer;
    private bool _isAnimating;
    private bool _disposed;
    private double _targetOffsetY;
    private double _lastAppliedOffsetY;
    private long _lastTickTimestamp;

    /// <summary>Initializes a new <see cref="SmoothWheelScrollBehavior"/> attached to <paramref name="host"/>.</summary>
    public SmoothWheelScrollBehavior(Control host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(8),
        };
        _timer.Tick += this.OnFrameTick;
        _host.AddHandler(InputElement.PointerWheelChangedEvent, this.OnPointerWheelChanged, RoutingStrategies.Tunnel);
    }

    /// <summary>Updates the resolved <see cref="ScrollViewer"/> managed by the host control.</summary>
    public void SetScrollViewer(ScrollViewer? scrollViewer)
    {
        if (!ReferenceEquals(_scrollViewer, scrollViewer))
        {
            this.Cancel();
            _scrollViewer = scrollViewer;
        }
    }

    /// <summary>True while an interpolated mouse-wheel scroll animation is active.</summary>
    public bool IsAnimating => _isAnimating;

    /// <summary>Stops any active scroll interpolation immediately.</summary>
    public void Cancel()
    {
        _isAnimating = false;
        _timer.Stop();
    }

    /// <summary>Advances one interpolation frame using an explicit delta time in seconds.</summary>
    public void StepFrame(double dtSeconds)
    {
        if (!_isAnimating)
        {
            return;
        }

        ScrollViewer? scrollViewer = this.ResolveScrollViewer();
        if (scrollViewer is null)
        {
            this.Cancel();
            return;
        }

        double maxOffset = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        double currentY = scrollViewer.Offset.Y;
        double externalShift = currentY - _lastAppliedOffsetY;

        if (Math.Abs(externalShift) > StopEpsilonPixels)
        {
            if (Math.Abs(externalShift) > MaxExternalAnchorCompensation)
            {
                this.Cancel();
                return;
            }

            _targetOffsetY = Math.Clamp(_targetOffsetY + externalShift, 0.0, maxOffset);
        }

        _targetOffsetY = Math.Clamp(_targetOffsetY, 0.0, maxOffset);
        double clampedDt = Math.Clamp(dtSeconds, 0.001, 0.05);
        double factor = 1.0 - Math.Exp(-DampingRate * clampedDt);
        double diff = _targetOffsetY - currentY;

        if (Math.Abs(diff) <= StopEpsilonPixels)
        {
            double finalY = _targetOffsetY;
            _lastAppliedOffsetY = finalY;
            scrollViewer.Offset = new Vector(scrollViewer.Offset.X, finalY);
            this.Cancel();
            return;
        }

        double nextY = currentY + (diff * factor);
        _lastAppliedOffsetY = nextY;
        scrollViewer.Offset = new Vector(scrollViewer.Offset.X, nextY);
    }

    /// <summary>Detaches handlers and stops any active interpolation timer.</summary>
    public void Detach()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        this.Cancel();
        _timer.Tick -= this.OnFrameTick;
        _host.RemoveHandler(InputElement.PointerWheelChangedEvent, this.OnPointerWheelChanged);
        _scrollViewer = null;
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_disposed
            || e.KeyModifiers.HasFlag(KeyModifiers.Control)
            || e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            || Math.Abs(e.Delta.Y) < double.Epsilon)
        {
            return;
        }

        ScrollViewer? scrollViewer = this.ResolveScrollViewer();
        if (scrollViewer is null)
        {
            return;
        }

        if (e.Source is Visual sourceVisual)
        {
            if (sourceVisual.FindAncestorOfType<TextBox>(includeSelf: true) is not null)
            {
                return;
            }

            ScrollViewer? innerScrollViewer = sourceVisual.FindAncestorOfType<ScrollViewer>(includeSelf: true);
            if (innerScrollViewer is not null && !ReferenceEquals(innerScrollViewer, scrollViewer))
            {
                return;
            }
        }

        // Let precision touchpads stream continuous sub-notch deltas natively.
        if (Math.Abs(e.Delta.Y) < DiscreteDeltaThreshold)
        {
            this.Cancel();
            return;
        }

        double maxOffset = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        if (maxOffset <= 0.0)
        {
            this.Cancel();
            return;
        }

        if (!_isAnimating)
        {
            double currentY = scrollViewer.Offset.Y;
            _targetOffsetY = currentY;
            _lastAppliedOffsetY = currentY;
            _lastTickTimestamp = Stopwatch.GetTimestamp();
            _isAnimating = true;
            _timer.Start();
        }

        _targetOffsetY = Math.Clamp(_targetOffsetY - (e.Delta.Y * WheelStepPixels), 0.0, maxOffset);
        e.Handled = true;
    }

    private void OnFrameTick(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = _lastTickTimestamp == 0
            ? 0.008
            : (double)(now - _lastTickTimestamp) / Stopwatch.Frequency;
        _lastTickTimestamp = now;
        this.StepFrame(dt);
    }

    private ScrollViewer? ResolveScrollViewer()
    {
        _scrollViewer ??= _host.FindDescendantOfType<ScrollViewer>();
        return _scrollViewer;
    }
}
