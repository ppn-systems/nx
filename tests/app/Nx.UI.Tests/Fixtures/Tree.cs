// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace Nx.UI.Tests.Fixtures;

/// <summary>For a test that looks for the roots of dialogs.</summary>
internal static class Tree
{
    /// <summary>
    /// The controls below <paramref name="root"/> in the logical tree, and then those only the visual tree has: the parts
    /// of a template, such as the scrim of a dialog frame.
    /// </summary>
    public static IEnumerable<Control> Below(Control root)
        => root.GetLogicalDescendants().OfType<Control>()
            .Concat(root.GetVisualDescendants().OfType<Control>())
            .Distinct();
}
