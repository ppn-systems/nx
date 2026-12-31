// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Customers;

/// <summary>
/// Holds rows that may be of an older question for a moment: dimmed, out of reach of the pointer and the keyboard, and
/// not there for a screen reader.
/// </summary>
public sealed class AgedRows : Decorator
{
    /// <summary>Identifies the <see cref="IsOld"/> styled property.</summary>
    public static readonly StyledProperty<bool> IsOldProperty = AvaloniaProperty.Register<AgedRows, bool>(nameof(IsOld));

    private const double Dimmed = 0.45;

    /// <summary>True while the rows inside are of an older question.</summary>
    public bool IsOld
    {
        get => this.GetValue(IsOldProperty);
        set => this.SetValue(IsOldProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == IsOldProperty)
        {
            this.IsEnabled = !this.IsOld;
            this.Opacity = this.IsOld ? Dimmed : 1;
            (ControlAutomationPeer.FromElement(this) as Peer)?.ReadAgain();
        }
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(AgedRows owner) : ControlAutomationPeer(owner)
    {
        public void ReadAgain() => this.InvalidateChildren();

        protected override IReadOnlyList<AutomationPeer> GetChildrenCore()
            => ((AgedRows)this.Owner).IsOld ? [] : base.GetChildrenCore() ?? [];
    }
}
