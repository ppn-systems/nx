// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Avalonia.LogicalTree;
using Nx.UI.Components.Controls;

namespace Nx.UI.Tests.Fixtures;

/// <summary>For a test that looks over every dialog and section there is, also those nothing has shown yet.</summary>
internal static class KeptParts
{
    /// <summary>Builds every part below <paramref name="root"/>, and every part inside those.</summary>
    public static void BuildAll(ILogical root)
    {
        KeptPart[] unbuilt;
        do
        {
            unbuilt = [.. root.GetLogicalDescendants().OfType<KeptPart>().Where(static part => part.Child is null)];
            foreach (KeptPart part in unbuilt)
            {
                part.IsShown = true;
            }
        }
        while (unbuilt.Length > 0);
    }
}
