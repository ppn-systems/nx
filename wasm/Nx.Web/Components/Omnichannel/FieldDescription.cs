// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.Components.Omnichannel;

/// <summary>What a field with a line of help is described by.</summary>
public static class FieldDescription
{
    /// <summary>
    /// The value of <c>aria-describedby</c>: the help, after what is wrong with the field when something is, so that an error
    /// never takes the help away. <paramref name="attributes"/> are those <c>FieldError</c> hands to the field.
    /// </summary>
    public static string With(IReadOnlyDictionary<string, object> attributes, string helpId)
    {
        System.ArgumentNullException.ThrowIfNull(attributes);
        return attributes.TryGetValue("aria-describedby", out object? error) ? $"{error} {helpId}" : helpId;
    }
}
