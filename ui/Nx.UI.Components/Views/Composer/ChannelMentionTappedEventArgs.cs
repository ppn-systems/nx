// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Components.Views.Composer;

/// <summary>A tap on a row of the channel mention popup.</summary>
public sealed class ChannelMentionTappedEventArgs : EventArgs
{
    /// <summary>Initializes a new <see cref="ChannelMentionTappedEventArgs"/>.</summary>
    public ChannelMentionTappedEventArgs(int index) => this.Index = index;

    /// <summary>Position of the tapped candidate.</summary>
    public int Index { get; }

    /// <summary>Set by the handler when the mention went into the composer.</summary>
    public bool Accepted { get; set; }
}
