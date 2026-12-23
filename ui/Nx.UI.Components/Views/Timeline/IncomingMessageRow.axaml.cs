// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>One message of a peer: avatar, bubble, actions and reactions.</summary>
public sealed partial class IncomingMessageRow : Border
{
    /// <summary>Initializes a new <see cref="IncomingMessageRow"/>.</summary>
    public IncomingMessageRow()
    {
        this.InitializeComponent();
        BubbleHold.Attach(Bubble, ActionsBar);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Border);
}
