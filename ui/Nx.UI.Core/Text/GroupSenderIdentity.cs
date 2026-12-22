// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;

namespace Nx.UI.Core.Text;

/// <summary>
/// Derives a stable local sender identity for a group participant. The raw provider id is never stored by the client;
/// only this hash-derived <see cref="Guid"/> is kept. A collision only merges two senders' bubble runs and is accepted.
/// </summary>
public static class GroupSenderIdentity
{
    private const ulong Prime = 0x100000001B3UL;
    private const ulong SeedA = 0xCBF29CE484222325UL;
    private const ulong SeedB = 0x84222325CBF29CE4UL;

    /// <summary>
    /// Deterministic, culture-free, non-cryptographic mapping of a provider user id to a <see cref="Guid"/>;
    /// empty or whitespace input returns <see cref="Guid.Empty"/>.
    /// </summary>
    public static Guid ToSenderId(string providerUserId)
    {
        if (string.IsNullOrWhiteSpace(providerUserId))
        {
            return Guid.Empty;
        }

        ulong a = SeedA;
        ulong b = SeedB;
        for (int i = 0; i < providerUserId.Length; i++)
        {
            ulong c = providerUserId[i];
            a = (a ^ c) * Prime;
            b = (b ^ c) * Prime;
        }

        byte[] bytes = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0, 8), a);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(8, 8), b);
        return new Guid(bytes);
    }
}
