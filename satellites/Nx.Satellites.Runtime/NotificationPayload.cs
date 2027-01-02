// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Satellites.Runtime;

/// <summary>
/// Allocation-free reader for PostgreSQL <c>NOTIFY</c> routing hints shaped
/// <c>"&lt;organization&gt;:&lt;id&gt;[:&lt;account&gt;[:&lt;more&gt;]]"</c>.
/// </summary>
public static class NotificationPayload
{
    private const char Separator = ':';

    /// <summary>
    /// Reads the organization segment; succeeds only when the payload has at least one separator
    /// and the text before the first separator is a valid <see cref="Guid"/>.
    /// </summary>
    /// <param name="payload">The raw notification payload.</param>
    /// <param name="organization">The parsed organization identifier, or <see cref="Guid.Empty"/>.</param>
    /// <returns><see langword="true"/> when the organization segment was read.</returns>
    public static bool TryReadOrganization(string payload, out Guid organization)
    {
        ArgumentNullException.ThrowIfNull(payload);

        ReadOnlySpan<char> text = payload;
        int first = text.IndexOf(Separator);
        if (first >= 0 && Guid.TryParse(text[..first], CultureInfo.InvariantCulture, out organization))
        {
            return true;
        }

        organization = Guid.Empty;
        return false;
    }

    /// <summary>
    /// Reads the organization (segment 0) and account (segment 2) of a payload that names an account (outbound, media, marker);
    /// succeeds only when there are at least three segments and both parse as <see cref="Guid"/>.
    /// </summary>
    /// <param name="payload">The raw notification payload.</param>
    /// <param name="organization">The parsed organization identifier, or <see cref="Guid.Empty"/>.</param>
    /// <param name="account">The parsed account identifier, or <see cref="Guid.Empty"/>.</param>
    /// <returns><see langword="true"/> when both identifiers were read.</returns>
    public static bool TryReadAccount(string payload, out Guid organization, out Guid account)
    {
        ArgumentNullException.ThrowIfNull(payload);

        ReadOnlySpan<char> text = payload;
        int first = text.IndexOf(Separator);
        if (first >= 0)
        {
            ReadOnlySpan<char> rest = text[(first + 1)..];
            int second = rest.IndexOf(Separator);
            if (second >= 0)
            {
                ReadOnlySpan<char> tail = rest[(second + 1)..];
                int end = tail.IndexOf(Separator);
                ReadOnlySpan<char> accountText = end >= 0 ? tail[..end] : tail;
                if (Guid.TryParse(text[..first], CultureInfo.InvariantCulture, out organization)
                    && Guid.TryParse(accountText, CultureInfo.InvariantCulture, out account))
                {
                    return true;
                }
            }
        }

        organization = Guid.Empty;
        account = Guid.Empty;
        return false;
    }
}
