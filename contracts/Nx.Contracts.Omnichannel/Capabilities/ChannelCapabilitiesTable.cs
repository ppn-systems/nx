// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Capabilities.Platforms;

namespace Nx.Contracts.Omnichannel.Capabilities;

/// <summary>
/// The single explicit table that names each channel platform. Each platform owns its row and limits in its own class under
/// <c>Capabilities/Platforms</c>; this table only lists them. A pure data table: no I/O, no parsing, no logging.
/// </summary>
public static class ChannelCapabilitiesTable
{
    private static readonly ChannelCapabilities[] s_all = [ZaloPersonalCapabilities.Row, FacebookPageCapabilities.Row];

    /// <summary>Gets every row, in <see cref="ChannelKind"/> order.</summary>
    public static IReadOnlyList<ChannelCapabilities> All => s_all;

    /// <summary>Gets the capabilities of <paramref name="kind"/>; an undefined kind yields <see cref="ChannelCapabilities.Unsupported(ChannelKind)"/>.</summary>
    /// <param name="kind">The channel kind.</param>
    /// <returns>The row, never <see langword="null"/>.</returns>
    public static ChannelCapabilities For(ChannelKind kind)
    {
        foreach (ChannelCapabilities row in s_all)
        {
            if (row.Kind == kind)
            {
                return row;
            }
        }

        return ChannelCapabilities.Unsupported(kind);
    }
}
