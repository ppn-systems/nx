// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views;

/// <summary>One open conversation: header, banners, message list, composer and message dialogs.</summary>
public sealed partial class ConversationTimelineView : UserControl
{
    /// <summary>Initializes a new <see cref="ConversationTimelineView"/>.</summary>
    public ConversationTimelineView() => this.InitializeComponent();

    /// <summary>Shows or hides the narrow-viewport back button.</summary>
    public void SetCompactMode(bool isCompact) => Header.SetCompactMode(isCompact);
}
