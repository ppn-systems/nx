// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace Nx.UI.Tests.Fixtures;

/// <summary>Finds the text fields of a view, those behind a flyout too, without opening anything.</summary>
internal static class FlyoutFields
{
    /// <summary>A view inside this one has its own markup: <paramref name="intoViews"/> says whether to look into it.</summary>
    public static List<TextBox> Fields(Control view, Func<TextBox, bool> wanted, bool intoViews = true)
    {
        List<TextBox> fields = [];
        Collect(view);
        return fields;

        void Collect(ILogical node)
        {
            if (node is TextBox box && wanted(box))
            {
                fields.Add(box);
            }

            if (node is Button { Flyout: Flyout { Content: ILogical content } })
            {
                Collect(content);
            }

            foreach (ILogical child in node.GetLogicalChildren())
            {
                if (intoViews || child is not UserControl)
                {
                    Collect(child);
                }
            }
        }
    }

    /// <summary>Takes what the flyout around the field holds out of it.</summary>
    public static Control Detach(Control view, TextBox field)
    {
        foreach (Button button in view.GetLogicalDescendants().OfType<Button>())
        {
            if (button.Flyout is Flyout { Content: Control content } flyout && field.GetLogicalAncestors().Contains(content))
            {
                flyout.Content = null;
                return content;
            }
        }

        throw new InvalidOperationException("The field is in no flyout.");
    }
}
