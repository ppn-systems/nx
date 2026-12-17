// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia.Controls;

namespace Nx.UI.Components.Views;

/// <summary>
/// Contextual right drawer displaying room members (Internal Chat) or customer profile &amp; quick replies (Omnichannel).
/// </summary>
public sealed partial class ConversationDetailsView : UserControl
{
    /// <summary>Initializes a new <see cref="ConversationDetailsView"/>.</summary>
    public ConversationDetailsView() => this.InitializeComponent();
}
