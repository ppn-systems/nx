// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Role edit / delete refreshes every affected member with a constant number of store calls.</summary>
public sealed class RoleChangeRefreshBatchTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(50)]
    public async Task Upsert_ExistingRole_ConstantStoreCalls_PushOrderPreserved(int holders)
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(holders, withInheritor: false).ConfigureAwait(true);
        Dictionary<MemberId, int> before = await h.EpochsAsync(h.AllMembers).ConfigureAwait(true);
        int otherBefore = await h.EpochAsync(h.OtherOrganizationId, h.OtherOrganizationHolder).ConfigureAwait(true);
        IReadOnlyList<MemberId> expectedOrder = await h.AffectedBySupportAsync().ConfigureAwait(true);
        h.Counting.Reset();

        await h.EditSupportRoleAsync().ConfigureAwait(true);

        Assert.Equal(1, h.Counting.ListAssignmentsBatchCalls);
        Assert.Equal(1, h.Counting.UpdateSummariesBatchCalls);
        Assert.Equal(0, h.Counting.ListMemberRoleAssignmentsCalls);
        Assert.Equal(0, h.Counting.UpdateSummaryCalls);
        Assert.Equal(2, h.Counting.ListOrganizationRolesCalls);
        Assert.Equal(1, h.Counting.ListMembersByRolesCalls);
        Assert.Equal(holders, h.Realtime.Pushes.Count);
        Assert.Equal(expectedOrder, [.. h.Realtime.Pushes.Select(static p => p.Member)]);
        foreach (RoleChangeHarness.Push push in h.Realtime.Pushes)
        {
            Assert.Equal(before[push.Member] + 1, push.Epoch);
            Assert.Equal(push.Epoch, await h.EpochAsync(push.Member).ConfigureAwait(true));
        }

        Assert.Equal(before[h.ExpiredHolder], await h.EpochAsync(h.ExpiredHolder).ConfigureAwait(true));
        Assert.Equal(otherBefore, await h.EpochAsync(h.OtherOrganizationId, h.OtherOrganizationHolder).ConfigureAwait(true));
    }

    [Fact]
    public async Task Upsert_ExistingRole_WithoutLiveHolders_NoAssignmentOrUpdateCalls_NoPushes()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 0, withInheritor: false).ConfigureAwait(true);
        h.Counting.Reset();

        await h.EditSupportRoleAsync().ConfigureAwait(true);

        Assert.Equal(0, h.Counting.ListAssignmentsBatchCalls);
        Assert.Equal(0, h.Counting.UpdateSummariesBatchCalls);
        Assert.Equal(0, h.Counting.ListMemberRoleAssignmentsCalls);
        Assert.Empty(h.Realtime.Pushes);
    }

    [Fact]
    public async Task Upsert_ExistingRole_BatchUpdateFails_NobodyRefreshedNobodyPushed_ExceptionPropagates()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 5, withInheritor: false).ConfigureAwait(true);
        Dictionary<MemberId, int> before = await h.EpochsAsync(h.AllMembers).ConfigureAwait(true);
        h.Counting.FailBatchUpdate = true;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(h.EditSupportRoleAsync).ConfigureAwait(true);

        Assert.Empty(h.Realtime.Pushes);
        foreach (KeyValuePair<MemberId, int> kv in before)
        {
            Assert.Equal(kv.Value, await h.EpochAsync(kv.Key).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Delete_Role_ConstantStoreCalls_EmptyForOnlyHolder()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 0, withInheritor: false).ConfigureAwait(true);
        _ = await h.Rbac.UpsertOrganizationRoleAsync(h.Owner, new UpsertOrganizationRoleCommand { Slug = "temp", DisplayName = "Temp", Priority = 30, Permissions = [Permissions.ChatMessagePost] }).ConfigureAwait(true);
        _ = await h.Rbac.UpsertOrganizationRoleAsync(h.Owner, new UpsertOrganizationRoleCommand { Slug = "other", DisplayName = "Other", Priority = 20, Permissions = [Permissions.ChatMentionAll] }).ConfigureAwait(true);
        RoleId temp = await h.RoleIdAsync("temp").ConfigureAwait(true);
        RoleId other = await h.RoleIdAsync("other").ConfigureAwait(true);

        List<MemberId> onlyTemp = [];
        List<MemberId> both = [];
        for (int i = 0; i < 25; i++)
        {
            onlyTemp.Add(await h.ProvisionAsync($"only-{i}@rc.vn", [new MemberRoleAssignment(temp, null)]).ConfigureAwait(true));
            both.Add(await h.ProvisionAsync($"both-{i}@rc.vn", [new MemberRoleAssignment(temp, null), new MemberRoleAssignment(other, null)]).ConfigureAwait(true));
        }

        Dictionary<MemberId, int> before = await h.EpochsAsync([.. onlyTemp, .. both]).ConfigureAwait(true);
        IReadOnlyList<MemberId> order = await h.Store.ListMembersByRolesAsync(h.OrganizationId, [temp], new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero)).ConfigureAwait(true);
        h.Realtime.Pushes.Clear();
        h.Counting.Reset();

        OpStatus status = await h.Rbac.DeleteOrganizationRoleAsync(h.Owner, "temp").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, h.Counting.ListAssignmentsBatchCalls);
        Assert.Equal(1, h.Counting.UpdateSummariesBatchCalls);
        Assert.Equal(0, h.Counting.ListMemberRoleAssignmentsCalls);
        Assert.Equal(0, h.Counting.UpdateSummaryCalls);
        Assert.Equal(2, h.Counting.ListOrganizationRolesCalls);
        Assert.Equal(order, [.. h.Realtime.Pushes.Select(static p => p.Member)]);
        foreach (RoleChangeHarness.Push push in h.Realtime.Pushes)
        {
            Assert.Equal(before[push.Member] + 1, push.Epoch);
            if (onlyTemp.Contains(push.Member))
            {
                Assert.Same(EffectivePermissionSet.Empty, push.Set);
            }
            else
            {
                Assert.Equal(["other"], [.. push.Set.RoleSlugs]);
            }
        }
    }

    [Fact]
    public async Task RefreshMembersPermissions_EmptyInput_ZeroStoreCalls()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 1, withInheritor: false).ConfigureAwait(true);
        h.Counting.Reset();

        IReadOnlyList<EffectivePermissionSet> result = await h.Resolver.RefreshMembersPermissionsAsync(h.OrganizationId, []).ConfigureAwait(true);

        Assert.Empty(result);
        Assert.Equal(0, h.Counting.TotalCalls);
        Assert.Empty(h.Realtime.Pushes);
    }

    [Fact]
    public async Task RefreshMembersPermissions_IsIndexAlignedAndScopedToOrganization()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 2, withInheritor: false).ConfigureAwait(true);
        int otherBefore = await h.EpochAsync(h.OtherOrganizationId, h.OtherOrganizationHolder).ConfigureAwait(true);
        List<MemberId> ids = [h.EmptyMember, h.LiveHolders[0], h.OtherOrganizationHolder, h.LiveHolders[1]];

        IReadOnlyList<EffectivePermissionSet> sets = await h.Resolver.RefreshMembersPermissionsAsync(h.OrganizationId, ids).ConfigureAwait(true);

        Assert.Equal(4, sets.Count);
        Assert.Same(EffectivePermissionSet.Empty, sets[0]);
        Assert.Equal(["support"], [.. sets[1].RoleSlugs]);
        Assert.Same(EffectivePermissionSet.Empty, sets[2]);
        Assert.Equal(["support"], [.. sets[3].RoleSlugs]);

        // The foreign-organization id matches no row: its epoch is untouched and it is pushed with the default epoch.
        Assert.Equal(otherBefore, await h.EpochAsync(h.OtherOrganizationId, h.OtherOrganizationHolder).ConfigureAwait(true));
        Assert.Equal(1, h.Realtime.Pushes.Single(p => p.Member == h.OtherOrganizationHolder).Epoch);
    }
}
