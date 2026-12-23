// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Composer;

/// <summary>Composer dock: places the composer parts and connects the mention popup to the input.</summary>
public sealed partial class ComposerView : UserControl
{
    /// <summary>Initializes a new <see cref="ComposerView"/>.</summary>
    public ComposerView()
    {
        this.InitializeComponent();
        Context.ChannelMentionTapped += (_, e) => e.Accepted = Input.TryAcceptChannelMentionAt(e.Index);
    }
}
