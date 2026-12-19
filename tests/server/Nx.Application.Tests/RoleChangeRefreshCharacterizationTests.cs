// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// Pins the observable behaviour of the role-edit / role-delete member refresh (which members are refreshed,
/// in which order, with which epoch and permission set, and what happens on a store failure).
/// </summary>
public sealed class RoleChangeRefreshCharacterizationTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Upsert_ExistingRole_RefreshesEachLiveHolderOnce_InListMembersByRolesOrder()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 5, withInheritor: true).ConfigureAwait(true);
        Dictionary<MemberId, int> before = await h.EpochsAsync(h.AllMembers).ConfigureAwait(true);

        await h.EditSupportRoleAsync().ConfigureAwait(true);

        IReadOnlyList<MemberId> expected = await h.AffectedBySupportAsync().ConfigureAwait(true);
        Assert.Equal(6, expected.Count);
        Assert.Equal(expected, [.. h.Realtime.Pushes.Select(static p => p.Member)]);

        IReadOnlyList<OrganizationRoleDefinition> catalog = await h.Store.ListOrganizationRolesAsync(h.OrgId).ConfigureAwait(true);
        foreach (RoleChangeHarness.Push push in h.Realtime.Pushes)
        {
            IReadOnlyList<MemberAssignedRole> assignments = await h.Store.ListMemberRoleAssignmentsAsync(h.OrgId, push.Member).ConfigureAwait(true);
            RoleChangeHarness.AssertSameSet(EffectivePermissionSet.FromAssignedRoles(assignments, catalog, s_now), push.Set);
            Assert.Equal(before[push.Member] + 1, push.Epoch);
            Assert.Equal(before[push.Member] + 1, await h.EpochAsync(push.Member).ConfigureAwait(true));
            Assert.Contains(Permissions.ChatMentionAll, (ISet<string>)push.Set.ExactPermissions);
        }
    }

    [Fact]
    public async Task Upsert_ExistingRole_RefreshesInheritorsAndSkipsExpiredHolderEmptyMemberAndOtherOrg()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 5, withInheritor: true).ConfigureAwait(true);
        Dictionary<MemberId, int> before = await h.EpochsAsync(h.AllMembers).ConfigureAwait(true);
        int otherBefore = await h.EpochAsync(h.OtherOrgId, h.OtherOrgHolder).ConfigureAwait(true);

        await h.EditSupportRoleAsync().ConfigureAwait(true);

        Assert.Contains(h.Realtime.Pushes, p => p.Member == h.Inheritor);
        Assert.DoesNotContain(h.Realtime.Pushes, p => p.Member == h.ExpiredHolder);
        Assert.DoesNotContain(h.Realtime.Pushes, p => p.Member == h.EmptyMember);
        Assert.DoesNotContain(h.Realtime.Pushes, p => p.Member == h.OtherOrgHolder);
        Assert.Equal(before[h.ExpiredHolder], await h.EpochAsync(h.ExpiredHolder).ConfigureAwait(true));
        Assert.Equal(before[h.EmptyMember], await h.EpochAsync(h.EmptyMember).ConfigureAwait(true));
        Assert.Equal(otherBefore, await h.EpochAsync(h.OtherOrgId, h.OtherOrgHolder).ConfigureAwait(true));
    }

    [Fact]
    public async Task Upsert_NewRole_RefreshesNobody()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 3, withInheritor: false).ConfigureAwait(true);
        h.Counting.Reset();

        UpsertCustomRoleOutcome outcome = await h.Rbac.UpsertCustomRoleAsync(
            h.Owner,
            new UpsertCustomRoleCommand
            {
                Slug = "brand-new",
                DisplayName = "Brand new",
                Priority = 40,
                Permissions = [Permissions.ChatMessagePost],
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(0, h.Counting.UpdateSummaryCalls);
        Assert.Empty(h.Realtime.Pushes);
    }

    [Fact]
    public async Task Delete_Role_HolderOfOnlyThatRole_GetsEmptyPermissionsAndEpochBump_HolderOfOtherRoleKeepsThem()
    {
        DeleteScenario s = await DeleteScenario.CreateAsync().ConfigureAwait(true);
        Dictionary<MemberId, int> before = await s.Harness.EpochsAsync([.. s.OnlyTemp, .. s.TempAndOther]).ConfigureAwait(true);

        OpStatus status = await s.Harness.Rbac.DeleteCustomRoleAsync(s.Harness.Owner, "temp").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(4, s.Harness.Realtime.Pushes.Count);
        foreach (MemberId id in s.OnlyTemp)
        {
            RoleChangeHarness.Push push = s.Harness.Realtime.Pushes.Single(p => p.Member == id);
            Assert.Same(EffectivePermissionSet.Empty, push.Set);
            Assert.Equal(before[id] + 1, push.Epoch);
        }

        foreach (MemberId id in s.TempAndOther)
        {
            RoleChangeHarness.Push push = s.Harness.Realtime.Pushes.Single(p => p.Member == id);
            Assert.Equal(["other"], [.. push.Set.RoleSlugs]);
            Assert.Equal(before[id] + 1, push.Epoch);
        }
    }

    [Fact]
    public async Task Upsert_ExistingRole_StoreCallCounts_AreLinearInHolders()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 5, withInheritor: false).ConfigureAwait(true);
        h.Counting.Reset();

        await h.EditSupportRoleAsync().ConfigureAwait(true);

        Assert.Equal(5, h.Counting.ListMemberRoleAssignmentsCalls);
        Assert.Equal(5 + 2, h.Counting.ListOrganizationRolesCalls);
        Assert.Equal(5, h.Counting.UpdateSummaryCalls);
        Assert.Equal(1, h.Counting.ListMembersByRolesCalls);
        Assert.Equal(5, h.Realtime.Pushes.Count);
    }

    [Fact]
    public async Task Delete_Role_StoreCallCounts_AreLinearInHolders()
    {
        DeleteScenario s = await DeleteScenario.CreateAsync().ConfigureAwait(true);
        s.Harness.Counting.Reset();

        OpStatus status = await s.Harness.Rbac.DeleteCustomRoleAsync(s.Harness.Owner, "temp").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(4, s.Harness.Counting.ListMemberRoleAssignmentsCalls);
        Assert.Equal(4, s.Harness.Counting.UpdateSummaryCalls);
        Assert.Equal(1 + s.TempAndOther.Count, s.Harness.Counting.ListOrganizationRolesCalls);
    }

    [Fact]
    public async Task Upsert_ExistingRole_UpdateFailsAtThirdHolder_FirstTwoRefreshedRestUntouched_ExceptionPropagates()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 5, withInheritor: false).ConfigureAwait(true);
        Dictionary<MemberId, int> before = await h.EpochsAsync(h.AllMembers).ConfigureAwait(true);
        IReadOnlyList<MemberId> order = await h.AffectedBySupportAsync().ConfigureAwait(true);
        h.Counting.FailUpdateSummaryOnCall = 3;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(h.EditSupportRoleAsync).ConfigureAwait(true);

        Assert.Equal([.. order.Take(2)], [.. h.Realtime.Pushes.Select(static p => p.Member)]);
        for (int i = 0; i < order.Count; i++)
        {
            int expectedEpoch = i < 2 ? before[order[i]] + 1 : before[order[i]];
            Assert.Equal(expectedEpoch, await h.EpochAsync(order[i]).ConfigureAwait(true));
        }

        // The role definition itself was committed before the refresh started.
        IReadOnlyList<OrganizationRoleDefinition> roles = await h.Store.ListOrganizationRolesAsync(h.OrgId).ConfigureAwait(true);
        Assert.Contains(Permissions.ChatMentionAll, roles.Single(static r => r.Slug == "support").Permissions);
    }

    [Fact]
    public async Task RefreshMemberPermissions_SingleMember_ForceEmptyTrue_Versus_False_WhenNoAssignments()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 1, withInheritor: false).ConfigureAwait(true);

        EffectivePermissionSet forced = await h.Resolver
            .RefreshMemberPermissionsAsync(h.OrgId, h.EmptyMember, forceEmptyWhenNoAssignments: true).ConfigureAwait(true);
        Assert.Same(EffectivePermissionSet.Empty, forced);

        MemberRecord member = (await h.Store.GetMemberAsync(h.OrgId, h.EmptyMember).ConfigureAwait(true))!;
        EffectivePermissionSet fallback = await h.Resolver
            .RefreshMemberPermissionsAsync(h.OrgId, h.EmptyMember, forceEmptyWhenNoAssignments: false).ConfigureAwait(true);
        RoleChangeHarness.AssertSameSet(SystemRoleCatalog.CompileFallback(h.OrgId, member.Role, member.Capabilities), fallback);
        Assert.Equal(2, h.Realtime.Pushes.Count);
    }

    [Fact]
    public async Task RefreshPermissionsIfExpired_NotExpired_ReturnsNullWithZeroStoreCalls()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 1, withInheritor: false).ConfigureAwait(true);
        h.Counting.Reset();

        EffectivePermissionSet? result = await h.Resolver
            .RefreshPermissionsIfExpiredAsync(h.OrgId, h.EmptyMember, EffectivePermissionSet.Empty).ConfigureAwait(true);

        Assert.Null(result);
        Assert.Equal(0, h.Counting.TotalCalls);
        Assert.Empty(h.Realtime.Pushes);
    }

    [Fact]
    public async Task RefreshPermissionsIfExpired_Expired_Refreshes_AndPropagatesStoreFailure()
    {
        RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 1, withInheritor: false).ConfigureAwait(true);
        IReadOnlyList<OrganizationRoleDefinition> catalog = await h.Store.ListOrganizationRolesAsync(h.OrgId).ConfigureAwait(true);
        OrganizationRoleDefinition support = catalog.Single(static r => r.Slug == "support");
        EffectivePermissionSet timeBoxed = EffectivePermissionSet.FromAssignedRoles(
            [new MemberAssignedRole(support, s_now.AddHours(1))],
            catalog,
            s_now);
        _ = Assert.NotNull(timeBoxed.EarliestExpiryUtc);

        h.Time.Advance(TimeSpan.FromHours(2));
        EffectivePermissionSet? refreshed = await h.Resolver
            .RefreshPermissionsIfExpiredAsync(h.OrgId, h.EmptyMember, timeBoxed).ConfigureAwait(true);
        Assert.NotNull(refreshed);
        _ = Assert.Single(h.Realtime.Pushes);

        h.Counting.FailUpdateSummaryOnCall = h.Counting.UpdateSummaryCalls + 1;
        _ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            _ = await h.Resolver.RefreshPermissionsIfExpiredAsync(h.OrgId, h.EmptyMember, timeBoxed).ConfigureAwait(true);
        }).ConfigureAwait(true);
        _ = Assert.Single(h.Realtime.Pushes);
    }

    private sealed class DeleteScenario
    {
        public required RoleChangeHarness Harness { get; init; }

        public required List<MemberId> OnlyTemp { get; init; }

        public required List<MemberId> TempAndOther { get; init; }

        public static async Task<DeleteScenario> CreateAsync()
        {
            RoleChangeHarness h = await RoleChangeHarness.CreateAsync(liveHolders: 1, withInheritor: false).ConfigureAwait(false);
            _ = await h.Rbac.UpsertCustomRoleAsync(h.Owner, new UpsertCustomRoleCommand { Slug = "temp", DisplayName = "Temp", Priority = 30, Permissions = [Permissions.ChatMessagePost] }).ConfigureAwait(false);
            _ = await h.Rbac.UpsertCustomRoleAsync(h.Owner, new UpsertCustomRoleCommand { Slug = "other", DisplayName = "Other", Priority = 20, Permissions = [Permissions.ChatMentionAll] }).ConfigureAwait(false);
            RoleId temp = await h.RoleIdAsync("temp").ConfigureAwait(false);
            RoleId other = await h.RoleIdAsync("other").ConfigureAwait(false);

            List<MemberId> onlyTemp = [];
            List<MemberId> both = [];
            for (int i = 0; i < 2; i++)
            {
                onlyTemp.Add(await h.ProvisionAsync($"only-temp-{i}@rc.vn", [new MemberRoleAssignment(temp, null)]).ConfigureAwait(false));
                both.Add(await h.ProvisionAsync($"both-{i}@rc.vn", [new MemberRoleAssignment(temp, null), new MemberRoleAssignment(other, null)]).ConfigureAwait(false));
            }

            h.Realtime.Pushes.Clear();
            return new DeleteScenario { Harness = h, OnlyTemp = onlyTemp, TempAndOther = both };
        }
    }
}

/// <summary>Forwards to the in-memory store, counts calls, and can fail the n-th summary update.</summary>
internal sealed class CountingRoleStore(IOrganizationRoleStore inner) : IOrganizationRoleStore
{
    public int ListMemberRoleAssignmentsCalls { get; private set; }

    public int ListOrganizationRolesCalls { get; private set; }

    public int ListMembersByRolesCalls { get; private set; }

    public int UpdateSummaryCalls { get; private set; }

    public int ListAssignmentsBatchCalls { get; private set; }

    public int UpdateSummariesBatchCalls { get; private set; }

    public bool FailBatchUpdate { get; set; }

    public int TotalCalls { get; private set; }

    /// <summary>1-based call number of <c>UpdateMemberRoleSummaryAndBumpEpochAsync</c> that throws; <c>0</c> never throws.</summary>
    public int FailUpdateSummaryOnCall { get; set; }

    public void Reset()
    {
        this.ListMemberRoleAssignmentsCalls = 0;
        this.ListOrganizationRolesCalls = 0;
        this.ListMembersByRolesCalls = 0;
        this.UpdateSummaryCalls = 0;
        this.TotalCalls = 0;
        this.ListAssignmentsBatchCalls = 0;
        this.UpdateSummariesBatchCalls = 0;
        this.FailBatchUpdate = false;
        this.FailUpdateSummaryOnCall = 0;
    }

    public Task EnsureSystemRolesSeededAsync(OrganizationId organizationId, IReadOnlyList<OrganizationRoleDefinition> systemRoles, CancellationToken ct = default)
    {
        this.TotalCalls++;
        return inner.EnsureSystemRolesSeededAsync(organizationId, systemRoles, ct);
    }

    public Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        this.TotalCalls++;
        this.ListOrganizationRolesCalls++;
        return inner.ListOrganizationRolesAsync(organizationId, ct);
    }

    public Task<IReadOnlyList<MemberAssignedRole>> ListMemberRoleAssignmentsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        this.TotalCalls++;
        this.ListMemberRoleAssignmentsCalls++;
        return inner.ListMemberRoleAssignmentsAsync(organizationId, memberId, ct);
    }

    public Task<IReadOnlyList<(MemberId MemberId, MemberAssignedRole Assignment)>> ListMemberRoleAssignmentsForMembersAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
    {
        this.TotalCalls++;
        this.ListAssignmentsBatchCalls++;
        return inner.ListMemberRoleAssignmentsForMembersAsync(organizationId, memberIds, ct);
    }

    public Task<IReadOnlyList<(MemberId MemberId, int PermissionEpoch)>> UpdateMemberRoleSummariesAndBumpEpochAsync(OrganizationId organizationId, IReadOnlyList<MemberRoleSummaryUpdate> updates, CancellationToken ct = default)
    {
        this.TotalCalls++;
        this.UpdateSummariesBatchCalls++;
        if (this.FailBatchUpdate)
        {
            throw new InvalidOperationException("simulated batch summary update failure");
        }

        return inner.UpdateMemberRoleSummariesAndBumpEpochAsync(organizationId, updates, ct);
    }

    public Task<IReadOnlyList<MemberId>> ListMembersByRolesAsync(OrganizationId organizationId, IReadOnlyList<RoleId> roleIds, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        this.TotalCalls++;
        this.ListMembersByRolesCalls++;
        return inner.ListMembersByRolesAsync(organizationId, roleIds, nowUtc, ct);
    }

    public Task<int> UpdateMemberRoleSummaryAndBumpEpochAsync(OrganizationId organizationId, MemberId memberId, OrganizationRole summaryRole, OrganizationCapabilities summaryCapabilities, CancellationToken ct = default)
    {
        this.TotalCalls++;
        this.UpdateSummaryCalls++;
        if (this.FailUpdateSummaryOnCall != 0 && this.UpdateSummaryCalls == this.FailUpdateSummaryOnCall)
        {
            throw new InvalidOperationException("simulated summary update failure");
        }

        return inner.UpdateMemberRoleSummaryAndBumpEpochAsync(organizationId, memberId, summaryRole, summaryCapabilities, ct);
    }

    public Task<OrganizationRoleDefinition> UpsertOrganizationRoleAsync(OrganizationId organizationId, OrganizationRoleDefinition role, AuditLogEntry auditEntry, CancellationToken ct = default)
    {
        this.TotalCalls++;
        return inner.UpsertOrganizationRoleAsync(organizationId, role, auditEntry, ct);
    }

    public Task<bool> DeleteCustomOrganizationRoleAsync(OrganizationId organizationId, string slug, AuditLogEntry auditEntry, CancellationToken ct = default)
    {
        this.TotalCalls++;
        return inner.DeleteCustomOrganizationRoleAsync(organizationId, slug, auditEntry, ct);
    }

    public Task<SetMemberRolesOutcome> SetMemberRolesAsync(
        OrganizationId organizationId,
        MemberId targetMemberId,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        OrganizationRole summaryRole,
        OrganizationCapabilities summaryCapabilities,
        bool keepsOwnerRole,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default)
    {
        this.TotalCalls++;
        return inner.SetMemberRolesAsync(organizationId, targetMemberId, roleAssignments, summaryRole, summaryCapabilities, keepsOwnerRole, nowUtc, auditEntry, ct);
    }
}

/// <summary>Shared arrangement for the role-change refresh tests: one organization with a <c>support</c> role and holders.</summary>
internal sealed class RoleChangeHarness
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private RoleChangeHarness()
    {
    }

    public InMemoryIdentityStore Store { get; private init; } = null!;

    public CountingRoleStore Counting { get; private init; } = null!;

    public RecordingRealtime Realtime { get; private init; } = null!;

    public FakeTimeProvider Time { get; private init; } = null!;

    public MemberPermissionResolver Resolver { get; private init; } = null!;

    public OrganizationRbacService Rbac { get; private init; } = null!;

    public RequestContext Owner { get; private set; }

    public OrganizationId OrgId { get; private set; }

    public OrganizationId OtherOrgId { get; private set; }

    public MemberId OtherOrgHolder { get; private set; }

    public List<MemberId> LiveHolders { get; } = [];

    public MemberId ExpiredHolder { get; private set; }

    public MemberId Inheritor { get; private set; }

    public MemberId EmptyMember { get; private set; }

    public IEnumerable<MemberId> AllMembers
    {
        get
        {
            foreach (MemberId id in this.LiveHolders)
            {
                yield return id;
            }

            yield return this.ExpiredHolder;
            yield return this.EmptyMember;
            if (this.Inheritor != default)
            {
                yield return this.Inheritor;
            }
        }
    }

    public static async Task<RoleChangeHarness> CreateAsync(int liveHolders, bool withInheritor)
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(s_now);
        InMemoryIdentityStore store = new();
        CountingRoleStore counting = new(store);
        RecordingRealtime realtime = new();
        MemberPermissionResolver resolver = new(counting, store, realtime, time);
        OrganizationRbacService rbac = new(counting, store, resolver, realtime, time);
        ServerBootstrapService bootstrap = new(store, store, store, store, time);

        (OrganizationId orgId, MemberId ownerId) = await bootstrap.BootstrapAsync(
            Bootstrap("rc-org", "owner@rc.vn")).ConfigureAwait(false);
        (OrganizationId otherId, MemberId otherOwner) = await bootstrap.BootstrapAsync(
            Bootstrap("rc-other", "owner@other.vn")).ConfigureAwait(false);

        RoleChangeHarness h = new()
        {
            Store = store,
            Counting = counting,
            Realtime = realtime,
            Time = time,
            Resolver = resolver,
            Rbac = rbac,
            OrgId = orgId,
            OtherOrgId = otherId,
        };

        IReadOnlyList<OrganizationRoleDefinition> roles = await store.ListOrganizationRolesAsync(orgId).ConfigureAwait(false);
        OrganizationRoleDefinition ownerRole = roles.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug);
        h.Owner = new RequestContext(
            orgId,
            ownerId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([ownerRole]),
            1,
            1UL,
            CancellationToken.None);

        _ = await rbac.UpsertCustomRoleAsync(h.Owner, new UpsertCustomRoleCommand
        {
            Slug = "support",
            DisplayName = "Support",
            Priority = 50,
            Permissions = [Permissions.ChatMessagePost],
        }).ConfigureAwait(false);
        RoleId support = await h.RoleIdAsync("support").ConfigureAwait(false);

        for (int i = 0; i < liveHolders; i++)
        {
            h.LiveHolders.Add(await h.ProvisionAsync($"holder-{i}@rc.vn", [new MemberRoleAssignment(support, null)]).ConfigureAwait(false));
        }

        h.ExpiredHolder = await h.ProvisionAsync("expired@rc.vn", [new MemberRoleAssignment(support, s_now.AddHours(-1))]).ConfigureAwait(false);
        h.EmptyMember = await h.ProvisionAsync("empty@rc.vn", []).ConfigureAwait(false);

        if (withInheritor)
        {
            _ = await rbac.UpsertCustomRoleAsync(h.Owner, new UpsertCustomRoleCommand
            {
                Slug = "support-lead",
                DisplayName = "Support lead",
                Priority = 60,
                Permissions = [Permissions.ChatMessagePost],
                Inherits = ["support"],
            }).ConfigureAwait(false);
            RoleId lead = await h.RoleIdAsync("support-lead").ConfigureAwait(false);
            h.Inheritor = await h.ProvisionAsync("lead@rc.vn", [new MemberRoleAssignment(lead, null)]).ConfigureAwait(false);
        }

        // Second organization with its own `support` holder (strict tenant isolation).
        OrganizationRoleDefinition otherSupport = new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = otherId,
            Slug = "support",
            DisplayName = "Support",
            Priority = 50,
            AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
            Permissions = [Permissions.ChatMessagePost],
            CreatedAt = s_now,
        };
        _ = await store.UpsertOrganizationRoleAsync(otherId, otherSupport, AuditLogEntry.Create(otherId, otherOwner, AuditAction.CustomRoleUpserted, s_now)).ConfigureAwait(false);
        h.OtherOrgHolder = MemberId.NewVersion7();
        await store.CreateProvisionedMemberAsync(
            otherId,
            NewMember(otherId, h.OtherOrgHolder, "holder@other.vn"),
            [new MemberRoleAssignment(otherSupport.Id, null)],
            AuditLogEntry.Create(otherId, otherOwner, AuditAction.MemberProvisioned, s_now, targetMemberId: h.OtherOrgHolder)).ConfigureAwait(false);

        realtime.Pushes.Clear();
        counting.Reset();
        return h;
    }

    public static void AssertSameSet(EffectivePermissionSet expected, EffectivePermissionSet actual)
    {
        Assert.Equal(expected.RoleSlugs.ToArray(), actual.RoleSlugs.ToArray());
        Assert.Equal(expected.MaxPriority, actual.MaxPriority);
        Assert.Equal(expected.AuthorityTier, actual.AuthorityTier);
        Assert.Equal(expected.HasWildcardAll, actual.HasWildcardAll);
        Assert.Equal(expected.ExactPermissions.OrderBy(static s => s, StringComparer.Ordinal), actual.ExactPermissions.OrderBy(static s => s, StringComparer.Ordinal));
        Assert.Equal(expected.WildcardPrefixes.ToArray(), actual.WildcardPrefixes.ToArray());
        Assert.Equal(expected.FlattenedPermissions.ToArray(), actual.FlattenedPermissions.ToArray());
        Assert.Equal(expected.EarliestExpiryUtc, actual.EarliestExpiryUtc);
        Assert.Equal(expected.ToSummaryRole(), actual.ToSummaryRole());
        Assert.Equal(expected.ToSummaryCapabilities(), actual.ToSummaryCapabilities());
    }

    public async Task<RoleId> RoleIdAsync(string slug)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(this.OrgId).ConfigureAwait(false);
        return roles.Single(r => r.Slug == slug).Id;
    }

    public async Task<MemberId> ProvisionAsync(string email, IReadOnlyList<MemberRoleAssignment> assignments)
    {
        MemberId id = MemberId.NewVersion7();
        await this.Store.CreateProvisionedMemberAsync(
            this.OrgId,
            NewMember(this.OrgId, id, email),
            assignments,
            AuditLogEntry.Create(this.OrgId, this.Owner.MemberId, AuditAction.MemberProvisioned, s_now, targetMemberId: id)).ConfigureAwait(false);
        return id;
    }

    public async Task EditSupportRoleAsync()
    {
        UpsertCustomRoleOutcome outcome = await this.Rbac.UpsertCustomRoleAsync(this.Owner, new UpsertCustomRoleCommand
        {
            Slug = "support",
            DisplayName = "Support",
            Priority = 50,
            Permissions = [Permissions.ChatMessagePost, Permissions.ChatMentionAll],
        }).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
    }

    public async Task<IReadOnlyList<MemberId>> AffectedBySupportAsync()
    {
        IReadOnlyList<OrganizationRoleDefinition> catalog = await this.Store.ListOrganizationRolesAsync(this.OrgId).ConfigureAwait(false);
        IReadOnlyList<RoleId> ids = RoleHierarchyCompiler.CollectTransitivelyAffectedRoleIds(catalog, "support");
        return await this.Store.ListMembersByRolesAsync(this.OrgId, ids, s_now).ConfigureAwait(false);
    }

    public Task<int> EpochAsync(MemberId id) => this.EpochAsync(this.OrgId, id);

    public async Task<int> EpochAsync(OrganizationId org, MemberId id)
        => (await this.Store.GetMemberAsync(org, id).ConfigureAwait(false))!.PermissionEpoch;

    public async Task<Dictionary<MemberId, int>> EpochsAsync(IEnumerable<MemberId> ids)
    {
        Dictionary<MemberId, int> result = [];
        foreach (MemberId id in ids)
        {
            result[id] = await this.EpochAsync(id).ConfigureAwait(false);
        }

        return result;
    }

    private static BootstrapOrganizationCommand Bootstrap(string slug, string email) => new()
    {
        OrganizationSlug = slug,
        OrganizationName = slug,
        OwnerEmail = email,
        OwnerDisplayName = "Owner",
        OwnerPassword = "Owner-Password-123!",
    };

    private static MemberRecord NewMember(OrganizationId org, MemberId id, string email) => new()
    {
        OrganizationId = org,
        Id = id,
        DisplayName = email,
        EmailNormalized = email,
        Role = OrganizationRole.Member,
        Status = MemberStatus.Active,
        PasswordHash = "hash",
        CreatedAt = s_now,
    };

    internal sealed class RecordingRealtime : ISessionRealtimeControl
    {
        public List<Push> Pushes { get; } = [];

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
        {
            this.Pushes.Add(new Push(organizationId, memberId, permissions, permissionEpoch));
            return Task.CompletedTask;
        }
    }

    internal readonly record struct Push(OrganizationId Org, MemberId Member, EffectivePermissionSet Set, int Epoch);
}
