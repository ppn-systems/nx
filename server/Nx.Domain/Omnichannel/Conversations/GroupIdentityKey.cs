// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>Builds the contact identity key of a group conversation, so a user identity can never be reused as a group contact.</summary>
public static class GroupIdentityKey
{
    /// <summary>Prefix of the identity key of a group contact.</summary>
    public const string Prefix = "group:";

    /// <summary>Returns the identity key of the group contact for a provider thread id.</summary>
    /// <param name="providerThreadId">The provider group thread id.</param>
    /// <returns>The identity key.</returns>
    public static string For(string providerThreadId)
    {
        ArgumentException.ThrowIfNullOrEmpty(providerThreadId);
        return string.Concat(Prefix, providerThreadId);
    }
}
