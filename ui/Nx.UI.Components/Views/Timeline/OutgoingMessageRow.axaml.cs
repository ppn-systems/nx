// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>One message of the member's own: actions, bubble, reactions and send state.</summary>
public sealed partial class OutgoingMessageRow : Border
{
    /// <summary>Initializes a new <see cref="OutgoingMessageRow"/>.</summary>
    public OutgoingMessageRow()
    {
        this.InitializeComponent();
        BubbleHold.Attach(Bubble, ActionsBar);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Border);
}
