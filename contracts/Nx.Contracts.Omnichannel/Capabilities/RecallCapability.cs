// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Omnichannel.Capabilities;

/// <summary>
/// The platform lets an agent recall an own sent message younger than or equal to <see cref="Window"/>. This is the Nx
/// pre-check only; the provider stays the authority.
/// </summary>
public sealed record RecallCapability
{
    /// <summary>Initializes a recall capability.</summary>
    /// <param name="window">Largest message age that may still be recalled; must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="window"/> is zero or negative.</exception>
    public RecallCapability(TimeSpan window)
    {
        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), window, "The recall window must be positive.");
        }

        this.Window = window;
    }

    /// <summary>Gets the largest message age that may still be recalled.</summary>
    public TimeSpan Window { get; }
}
