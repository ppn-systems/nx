// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Controls.Messages;

/// <summary>
/// Vector delivery tick (single check, double check, alert, or waiting clock) that replaces text glyphs.
/// </summary>
public sealed partial class DeliveryTickIconControl : UserControl
{
    /// <summary>Identifies the <see cref="Kind"/> styled property.</summary>
    public static readonly StyledProperty<DeliveryTickKind> KindProperty =
        AvaloniaProperty.Register<DeliveryTickIconControl, DeliveryTickKind>(nameof(Kind));

    /// <summary>Identifies the <see cref="TickSize"/> styled property.</summary>
    public static readonly StyledProperty<double> TickSizeProperty =
        AvaloniaProperty.Register<DeliveryTickIconControl, double>(nameof(TickSize), 12.0);

    /// <summary>Initializes a new <see cref="DeliveryTickIconControl"/>.</summary>
    public DeliveryTickIconControl()
    {
        this.InitializeComponent();
        this.UpdateKind();
    }

    /// <summary>Which tick to render; <see cref="DeliveryTickKind.None"/> hides the control.</summary>
    public DeliveryTickKind Kind
    {
        get => this.GetValue(KindProperty);
        set => this.SetValue(KindProperty, value);
    }

    /// <summary>Icon width and height in device-independent pixels.</summary>
    public double TickSize
    {
        get => this.GetValue(TickSizeProperty);
        set => this.SetValue(TickSizeProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        if (change.Property == KindProperty)
        {
            this.UpdateKind();
        }
    }

    private void UpdateKind()
    {
        DeliveryTickKind kind = this.Kind;
        this.IsVisible = kind != DeliveryTickKind.None;
        SentIcon.IsVisible = kind == DeliveryTickKind.Sent;
        DeliveredIcon.IsVisible = kind == DeliveryTickKind.Delivered;
        AlertIcon.IsVisible = kind == DeliveryTickKind.Alert;
        WaitingIcon.IsVisible = kind == DeliveryTickKind.Waiting;
    }
}
