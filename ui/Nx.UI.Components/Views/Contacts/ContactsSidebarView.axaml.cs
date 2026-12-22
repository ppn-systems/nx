// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Contacts;

/// <summary>
/// Desktop category sidebar of the contacts workspace.
/// </summary>
public sealed partial class ContactsSidebarView : UserControl
{
    /// <summary>Initializes a new <see cref="ContactsSidebarView"/>.</summary>
    public ContactsSidebarView() => this.InitializeComponent();

    /// <summary>Moves keyboard focus to the contacts search input.</summary>
    public void FocusSearch() => _ = ContactsSidebarSearchInput.Focus();
}
