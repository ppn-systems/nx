// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Codec.Security.Primitives;
using Nalix.Environment.Random;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>
/// Mints the opaque token that replaces an erased Zalo group sender's provider id.
/// </summary>
/// <remarks>
/// The token is 128 random bits from the Nalix CSPRNG, drawn once per erasure request and applied to every message matched in
/// that run. It is derived from nothing (not the provider id, the organization or the account) and nothing links it back to the
/// original id, so it cannot be recomputed even by someone who guesses the id. Consequently two erasures of the same person yield
/// different tokens, and a run that is resumed after a crash may use a second token for the rows it still has to change.
/// </remarks>
public static class GroupSenderPseudonym
{
    private const int TokenByteLength = 16;

    /// <summary>Returns <see cref="GroupSenderPolicy.ErasedPrefix"/> followed by 32 random lowercase hex characters.</summary>
    public static string Create()
    {
        Span<byte> random = stackalloc byte[TokenByteLength];
        try
        {
            Csprng.Fill(random);
            return GroupSenderPolicy.ErasedPrefix + Convert.ToHexStringLower(random);
        }
        finally
        {
            MemorySecurity.ZeroMemory(random);
        }
    }
}
