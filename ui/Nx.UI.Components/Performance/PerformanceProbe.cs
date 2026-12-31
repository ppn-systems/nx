// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Customers;
using Nx.UI.ViewModels.Performance;

namespace Nx.UI.Components.Performance;

/// <summary>
/// Tells a measurement about the frames of a window and about the lists that move under one root, until it is
/// disposed. It asks for one frame after another, which keeps the frame loop running.
/// </summary>
internal sealed class PerformanceProbe : IDisposable
{
    private readonly Control _root;
    private readonly PerformanceMeasurement _measurement;
    private readonly TopLevel? _topLevel;
    private readonly Action<TimeSpan> _frame;
    private bool _disposed;

    public PerformanceProbe(Control root, PerformanceMeasurement measurement)
    {
        _root = root;
        _measurement = measurement;
        _topLevel = TopLevel.GetTopLevel(root);
        _frame = this.OnFrame;
        root.AddHandler(ScrollViewer.ScrollChangedEvent, this.OnScrollChanged, RoutingStrategies.Bubble, handledEventsToo: true);
        _topLevel?.RequestAnimationFrame(_frame);
    }

    public void Dispose()
    {
        _disposed = true;
        _root.RemoveHandler(ScrollViewer.ScrollChangedEvent, this.OnScrollChanged);
    }

    // A frame asked for cannot be taken back: the last one finds the probe gone and asks for no other.
    private void OnFrame(TimeSpan time)
    {
        if (!_disposed)
        {
            _measurement.Frame();
            _topLevel!.RequestAnimationFrame(_frame);
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta.Y != 0 && ListOf(e.Source as Visual) is { } list)
        {
            _measurement.Moved(list);
        }
    }

    // Which list a scroll viewer belongs to: itself, or what is above it.
    private static PerformanceList? ListOf(Visual? source)
    {
        for (Visual? at = source; at is not null; at = at.GetVisualParent())
        {
            switch (at)
            {
                // Text that scrolls in a box is no list.
                case TextBox:
                    return null;
                case ContactsView:
                    return PerformanceList.Contacts;
                case CustomerSectionView:
                    return PerformanceList.Customers;
                case Control { Name: "TimelineListBox" }:
                    return PerformanceList.Messages;
                case Control { Name: "ConversationsListBox" }:
                    return PerformanceList.Chats;
                default:
                    break;
            }
        }

        return null;
    }
}
