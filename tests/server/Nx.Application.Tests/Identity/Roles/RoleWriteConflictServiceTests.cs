// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>The service refuses a role or member change that is based on an older state, and writes nothing.</summary>
public sealed class RoleWriteConflictServiceTests
{
    [Theory]
    [InlineData("does-not-exist")]
    [InlineData("support")]
    public async Task Update_NamingAnOlderRevision_IsStale_BeforeTheInputIsChecked(string inherited)
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 0, withInheritor: false).ConfigureAwait(true);
        long older = await h.StoredRevisionAsync("support").ConfigureAwait(true);
        await h.EditSupportRoleAsync().ConfigureAwait(true);

        UpsertOrganizationRoleOutcome outcome = await h.Rbac.UpsertOrganizationRoleAsync(h.Owner, Command("support", older) with { Inherits = [inherited] }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Stale, outcome.Status);
        Assert.NotEqual(older, await h.StoredRevisionAsync("support").ConfigureAwait(true));
    }

    [Fact]
    public async Task Create_OverAnExistingCode_IsStale()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 0, withInheritor: false).ConfigureAwait(true);
        long stored = await h.StoredRevisionAsync("support").ConfigureAwait(true);

        UpsertOrganizationRoleOutcome outcome = await h.Rbac.UpsertOrganizationRoleAsync(h.Owner, Command("support", 0)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Stale, outcome.Status);
        Assert.Equal(stored, await h.StoredRevisionAsync("support").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_NamingAnOlderRevision_IsStale_AlsoWhenTheRoleIsInherited(bool inherited)
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 0, withInheritor: inherited).ConfigureAwait(true);
        long older = await h.StoredRevisionAsync("support").ConfigureAwait(true);
        await h.EditSupportRoleAsync().ConfigureAwait(true);

        OpStatus status = await h.Rbac.DeleteOrganizationRoleAsync(h.Owner, "support", older).ConfigureAwait(true);

        Assert.Equal(OpStatus.Stale, status);
        Assert.NotEqual(0, await h.StoredRevisionAsync("support").ConfigureAwait(true));
    }

    [Fact]
    public async Task MemberRoles_NamingAnOlderBase_IsStale_AndTheGrantsStay()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 1, withInheritor: false).ConfigureAwait(true);
        MemberId member = h.LiveHolders[0];
        IReadOnlyList<MemberRoleGrant> stored = await GrantsAsync(h, member).ConfigureAwait(true);

        OpStatus status = await h.Rbac.SetMemberRolesAsync(h.Owner, member, [SystemRoleCatalog.MemberSlug], basedOn: []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Stale, status);
        Assert.Equal(stored, await GrantsAsync(h, member).ConfigureAwait(true));
    }

    [Fact]
    public async Task MemberRoles_AGrantThatRanOutSinceItWasRead_IsNoConflict_AndDoesNotComeBack()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 1, withInheritor: false).ConfigureAwait(true);
        MemberId member = h.LiveHolders[0];
        DateTimeOffset end = h.Time.GetUtcNow().AddHours(1);
        Assert.Equal(OpStatus.Ok, await h.Rbac.SetMemberRolesAsync(h.Owner, member, ["support", SystemRoleCatalog.MemberSlug], [end, null]).ConfigureAwait(true));
        IReadOnlyList<MemberRoleGrant> read = await GrantsAsync(h, member).ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromHours(2));

        OpStatus status = await h.Rbac.SetMemberRolesAsync(
            h.Owner, member, ["support", SystemRoleCatalog.MemberSlug, SystemRoleCatalog.SupervisorSlug], [end, null, null], read).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(
            [SystemRoleCatalog.MemberSlug, SystemRoleCatalog.SupervisorSlug],
            (await GrantsAsync(h, member).ConfigureAwait(true)).Select(static g => g.Slug).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task MemberRoles_AHeldRoleDeletedSinceItWasRead_IsStale()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 1, withInheritor: false).ConfigureAwait(true);
        MemberId member = h.LiveHolders[0];
        IReadOnlyList<MemberRoleGrant> read = await GrantsAsync(h, member).ConfigureAwait(true);
        Assert.Contains(read, static g => g.Slug == "support");
        Assert.Equal(OpStatus.Ok, await h.Rbac.DeleteCurrentRoleAsync(h.Owner, "support").ConfigureAwait(true));

        OpStatus status = await h.Rbac.SetMemberRolesAsync(h.Owner, member, [.. read.Select(static g => g.Slug)], basedOn: read).ConfigureAwait(true);

        Assert.Equal(OpStatus.Stale, status);
    }

    private static UpsertOrganizationRoleCommand Command(string slug, long baseRevision)
        => new() { Slug = slug, DisplayName = "Late", Priority = 50, Permissions = [Permissions.ChatMessagePost], BaseRevision = baseRevision };

    private static async Task<IReadOnlyList<MemberRoleGrant>> GrantsAsync(RoleChangeHarness h, MemberId member)
        => (await h.Store.ListMembersForAdminAsync(h.OrganizationId, h.Time.GetUtcNow()).ConfigureAwait(false)).Single(r => r.Id == member).RoleGrants;
}
