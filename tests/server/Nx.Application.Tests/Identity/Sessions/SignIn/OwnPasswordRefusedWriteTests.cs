// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

/// <summary>The store double refuses an own password change in the same cases as PostgreSQL.</summary>
public sealed class OwnPasswordRefusedWriteTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(MemberStatus.Active, "verified", "verified", true)]
    [InlineData(MemberStatus.Active, null, null, true)]
    [InlineData(MemberStatus.Active, "reset", "verified", false)]
    [InlineData(MemberStatus.Active, "set-since", null, false)]
    [InlineData(MemberStatus.Disabled, "verified", "verified", false)]
    [InlineData(MemberStatus.Disabled, null, "verified", false)]
    [InlineData(MemberStatus.Disabled, null, null, false)]
    [InlineData(MemberStatus.Invited, "verified", "verified", false)]
    public async Task WritesOnlyWhileTheMemberIsActiveWithTheVerifiedHash(MemberStatus status, string? stored, string? verified, bool written)
    {
        InMemoryIdentityStore store = new();
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberRecord member = new()
        {
            OrganizationId = organization,
            Id = MemberId.NewVersion7(),
            DisplayName = "Member",
            Role = OrganizationRole.Member,
            PasswordHash = stored,
            MustChangePassword = true,
            Status = status,
            CreatedAt = s_now,
        };
        await store.CreateProvisionedMemberAsync(
            organization,
            member,
            [],
            AuditLogEntry.Create(organization, member.Id, AuditAction.MemberProvisioned, s_now)).ConfigureAwait(true);

        object? revoked = await store.ChangeOwnPasswordAsync(
            organization,
            member with { PasswordHash = verified },
            "new",
            DeviceSessionId.NewVersion7(),
            SessionRevokeReason.AdminRevoked,
            s_now,
            AuditLogEntry.Create(organization, member.Id, AuditAction.PasswordChanged, s_now),
            CancellationToken.None).ConfigureAwait(true);

        MemberRecord after = (await store.GetMemberAsync(organization, member.Id).ConfigureAwait(true))!;
        Assert.Equal(written, revoked is not null);
        Assert.Equal(written ? "new" : stored, after.PasswordHash);
        Assert.Equal(!written, after.MustChangePassword);
        Assert.Equal(written ? 2 : 1, store.AuditEntriesSnapshot().Count);
    }
}
