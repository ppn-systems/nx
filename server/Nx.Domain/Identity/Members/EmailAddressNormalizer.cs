// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;

namespace Nx.Domain.Identity.Members;

/// <summary>
/// Normalizes email addresses using trim + Unicode NFC + invariant lowercase without provider-specific dot-stripping.
/// </summary>
public static class EmailAddressNormalizer
{
    /// <summary>
    /// Attempts to normalize <paramref name="rawEmail"/> for invite matching.
    /// </summary>
    /// <param name="rawEmail">Raw email string.</param>
    /// <param name="normalized">Normalized email string when valid.</param>
    /// <returns><see langword="true"/> if <paramref name="rawEmail"/> has valid local and domain parts; otherwise <see langword="false"/>.</returns>
    public static bool TryNormalize(string? rawEmail, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawEmail))
        {
            return false;
        }

        string candidate = rawEmail.Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant();
        if (candidate.Length > IdentityValidationPolicy.MaxEmailLength)
        {
            return false;
        }

        int atIndex = candidate.IndexOf('@', StringComparison.Ordinal);
        if (atIndex <= 0 || atIndex == candidate.Length - 1)
        {
            return false;
        }

        if (candidate.IndexOf('@', atIndex + 1) >= 0)
        {
            return false;
        }

        normalized = candidate;
        return true;
    }
}
