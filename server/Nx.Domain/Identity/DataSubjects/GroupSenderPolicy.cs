// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Identity.DataSubjects;

/// <summary>Limits and markers for Zalo group-sender data-subject requests.</summary>
public static class GroupSenderPolicy
{
    /// <summary>Maximum length of a provider user id accepted for a group-sender request.</summary>
    public const int MaxProviderUserIdLength = 128;

    /// <summary>Prefix of the random token that replaces an erased group sender's provider id.</summary>
    public const string ErasedPrefix = "erased-sender:";
}
