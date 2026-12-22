// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Members;

/// <summary>
/// Provisioning lifecycle state of a member inside an organization.
/// </summary>
public enum MemberStatus : byte
{
    /// <summary>Account created by an organization admin and awaiting first sign-in.</summary>
    Invited = 1,

    /// <summary>Member has signed in at least once and may sign in again.</summary>
    Active = 2,

    /// <summary>Member is disabled; all sessions are revoked.</summary>
    Disabled = 3,
}
