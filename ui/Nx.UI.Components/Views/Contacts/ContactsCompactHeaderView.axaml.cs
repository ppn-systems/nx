// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Contacts;

/// <summary>
/// Compact header with search and the sub-tab bar.
/// </summary>
public sealed partial class ContactsCompactHeaderView : UserControl
{
    // Below this width four equal tabs crowd the two with a count, so those two take more of the line.
    private const double NarrowBar = 350;

    /// <summary>Initializes a new <see cref="ContactsCompactHeaderView"/>.</summary>
    public ContactsCompactHeaderView()
    {
        this.InitializeComponent();
        this.SizeChanged += (_, e) => this.ShareTabBar(e.NewSize.Width < NarrowBar);
    }

    private void ShareTabBar(bool narrow)
    {
        double[] shares = narrow ? [1, 1, 1.4, 1.7] : [1, 1, 1, 1];
        for (int i = 0; i < shares.Length; i++)
        {
            MobileContactsTabBar.ColumnDefinitions[i].Width = new GridLength(shares[i], GridUnitType.Star);
        }
    }
}
