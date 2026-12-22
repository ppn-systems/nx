// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Microsoft.AspNetCore.Components;

namespace Nx.Web.Components;

/// <summary>Applies a checkbox change to the set of ticked values.</summary>
internal static class CheckboxSelection
{
    public static void Toggle(HashSet<string> set, string value, ChangeEventArgs e)
    {
        if (e.Value is true)
        {
            _ = set.Add(value);
        }
        else
        {
            _ = set.Remove(value);
        }
    }
}
