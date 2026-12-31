// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Controls.Messages;

/// <summary>
/// Reusable inline quote-reply card adapting its tint for incoming and outgoing message bubbles.
/// </summary>
public sealed partial class QuoteReplyCardControl : UserControl
{
    /// <summary>Initializes a new <see cref="QuoteReplyCardControl"/>.</summary>
    public QuoteReplyCardControl() => this.InitializeComponent();
}
