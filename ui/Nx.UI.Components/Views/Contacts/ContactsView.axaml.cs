// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Contacts;

/// <summary>
/// Two-pane Zalo-style Contacts workspace view with Friends list,
/// Joined groups, Friend requests, and Group invitations.
/// </summary>
public sealed partial class ContactsView : UserControl
{
    /// <summary>Initializes a new <see cref="ContactsView"/>.</summary>
    public ContactsView() => this.InitializeComponent();

    /// <summary>Moves keyboard focus to the contacts search input.</summary>
    public void FocusSearch() => Sidebar.FocusSearch();
}
