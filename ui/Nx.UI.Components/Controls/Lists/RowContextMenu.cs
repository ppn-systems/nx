// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.LogicalTree;
using Avalonia.Metadata;

namespace Nx.UI.Components.Controls.Lists;

/// <summary>A context menu of a row that builds its entries when it is first opened, not with the row.</summary>
public sealed class RowContextMenu : ContextMenu
{
    /// <summary>What builds the entries: the children of the panel it returns.</summary>
    [Content]
    public IDataTemplate? Entries { get; set; }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ContextMenu);

    /// <inheritdoc />
    // A menu joins the tree of its row when it is first opened, however it is opened.
    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        if (this.Items.Count > 0 || this.Entries?.Build(this.DataContext) is not Panel entries)
        {
            return;
        }

        foreach (Control entry in entries.Children.ToArray())
        {
            _ = entries.Children.Remove(entry);
            _ = this.Items.Add(entry);
        }
    }
}
