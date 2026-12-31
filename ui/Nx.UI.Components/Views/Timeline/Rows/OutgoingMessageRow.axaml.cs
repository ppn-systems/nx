// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Nx.UI.Components.Views.Timeline.Rows;

/// <summary>One message of the member's own: actions, bubble, reactions and send state.</summary>
public sealed partial class OutgoingMessageRow : Border
{
    /// <summary>Initializes a new <see cref="OutgoingMessageRow"/>.</summary>
    public OutgoingMessageRow()
    {
        this.InitializeComponent();
        BubbleHold.Attach(Bubble, ActionsSlot);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Border);

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty && this.IsPointerOver)
        {
            this.ReachPointerParts();
        }
    }

    /// <inheritdoc />
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        this.ReachPointerParts();
    }

    /// <inheritdoc />
    // A row is reused for another message where the pointer may already rest: no change of the pointer says so.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsPointerOver && this.DataContext is not null)
        {
            Dispatcher.UIThread.Post(this.ReachPointerParts);
        }
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new MessageRowAutomationPeer(this, this.ReachPointerParts);

    private void ReachPointerParts()
    {
        _ = QuickReactSlot.Reach();
        _ = PickerSlot.Reach();
        _ = ActionsSlot.Reach();
    }
}
