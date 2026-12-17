// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia.Controls;

namespace Nx.UI.Components.Views;

/// <summary>
/// Sidebar conversation list with Vietnamese diacritic-insensitive search and virtualized room items.
/// </summary>
public sealed partial class ConversationListView : UserControl
{
    /// <summary>Initializes a new <see cref="ConversationListView"/>.</summary>
    public ConversationListView() => this.InitializeComponent();
}
