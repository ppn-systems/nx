// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Server.TestDoubles.Seeding;

/// <summary>Member records for tests. A test sets anything else it depends on with a <c>with</c> expression.</summary>
public static class TestMembers
{
    /// <summary>
    /// Makes a record whose password hash is a word that no password verifies against, for a member who never signs in.
    /// </summary>
    public static MemberRecord Record(
        OrganizationId organization,
        MemberId member,
        string displayName,
        string? email,
        DateTimeOffset createdAt,
        OrganizationRole role = OrganizationRole.Member,
        MemberStatus status = MemberStatus.Active)
        => new()
        {
            OrganizationId = organization,
            Id = member,
            DisplayName = displayName,
            EmailNormalized = email,
            Role = role,
            Status = status,
            PasswordHash = "test-hash",
            CreatedAt = createdAt,
        };
}
