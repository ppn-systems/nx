// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Reflection;

namespace Nx.Web.Tests;

/// <summary>Reads every resource key a presentation record carries, so a new text property is covered without a test edit.</summary>
internal static class TextKeys
{
    /// <summary>Returns the non-empty string properties of <paramref name="record"/> and of its nested text records.</summary>
    public static IEnumerable<string> Of(object record)
    {
        foreach (PropertyInfo property in record.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            object? value = property.GetValue(record);
            if (value is string key)
            {
                if (key.Length != 0)
                {
                    yield return key;
                }
            }
            else if (value is not null && property.PropertyType.Name.EndsWith("TextKeys", System.StringComparison.Ordinal))
            {
                foreach (string nested in Of(value))
                {
                    yield return nested;
                }
            }
        }
    }
}
