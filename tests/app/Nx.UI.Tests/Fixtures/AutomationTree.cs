// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>The tree a screen reader walks, read from the automation peers of real controls.</summary>
internal static class AutomationTree
{
    public static AutomationPeer Peer(Control control) => ControlAutomationPeer.CreatePeerForElement(control);

    /// <summary>The peer of <paramref name="root"/> and every peer under it.</summary>
    public static IEnumerable<AutomationPeer> Under(AutomationPeer root)
    {
        yield return root;
        foreach (AutomationPeer child in root.GetChildren())
        {
            foreach (AutomationPeer peer in Under(child))
            {
                yield return peer;
            }
        }
    }

    public static List<AutomationPeer> Rows(Control list)
        => [.. Under(Peer(list)).Where(p => p.GetAutomationControlType() == AutomationControlType.ListItem)];

    /// <summary>
    /// No node is read as a type or a record, and no row, menu entry or combo box is read as nothing.
    /// </summary>
    public static void AssertNamed(Control root)
    {
        foreach (AutomationPeer peer in Under(Peer(root)))
        {
            string name = peer.GetName();
            Assert.False(
                name.StartsWith("Nx.", StringComparison.Ordinal) || name.Contains(" { ", StringComparison.Ordinal),
                peer.GetClassName() + " is read as: " + name);
            if (peer.GetAutomationControlType() is AutomationControlType.ListItem or AutomationControlType.MenuItem or AutomationControlType.ComboBox)
            {
                Assert.False(string.IsNullOrWhiteSpace(name), peer.GetClassName() + " has no name");
            }
        }
    }

    /// <summary>No node under the row says the row's name again.</summary>
    public static void AssertSaidOnce(AutomationPeer row)
        => Assert.DoesNotContain(Under(row).Skip(1), p => p.IsControlElement() && p.GetName() == row.GetName());
}
