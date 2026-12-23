// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Identity;
using Nx.Application.Identity;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Xunit;
using ResumeHarness = Nx.Application.Tests.SessionResumeCharacterizationTests.ResumeHarness;
using Scenario = Nx.Application.Tests.SessionResumeCharacterizationTests.Scenario;

namespace Nx.Application.Tests;

/// <summary>Pins the store-call shape of session resume and sign-in after the single-session reads.</summary>
public sealed class SessionResumeReadBatchTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 8, 0, 0, TimeSpan.Zero);

    private static readonly string[] s_oldReads =
    [
        "GetDeviceSessionAsync",
        "GetOrganizationAsync",
        "GetMemberAsync",
        "ListMemberRoleAssignmentsAsync",
        "ListOrganizationRolesAsync",
        "LoadMemberPermissionInputsAsync",
    ];

    [Fact]
    public async Task Resume_Rotating_StoreCalls_AreExactlyTokenLookupSnapshotRotate()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        h.Log.Clear();

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        Assert.Equal(
            ["ResolveSessionByTokenHashAsync", "LoadSessionResumeSnapshotAsync", "RotateDeviceSessionTokenAsync"],
            h.Log);
        AssertNoOldReads(h.Log);
    }

    [Fact]
    public async Task Resume_Overlap_StoreCalls_AreExactlyTokenLookupSnapshotAuditedTouch()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromSeconds(30));
        h.Log.Clear();

        AuthenticateSessionOutcome overlap = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.True(overlap.Succeeded);
        Assert.Equal(
            ["ResolveSessionByTokenHashAsync", "LoadSessionResumeSnapshotAsync", "TouchDeviceSessionForReissueAsync"],
            h.Log);
        AssertNoOldReads(h.Log);
    }

    [Fact]
    public async Task Resume_RevokedSession_StoreCalls_AreTokenLookupAndSnapshotOnly()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(revokedAt: s_now).ConfigureAwait(true);
        h.Log.Clear();

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.Equal(IdentityAuthFailure.SessionRevoked, outcome.Failure);
        Assert.Equal(["ResolveSessionByTokenHashAsync", "LoadSessionResumeSnapshotAsync"], h.Log);
    }

    [Fact]
    public async Task Resume_TokenReuse_StoreCalls_AreTokenLookupSnapshotRevoke()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromSeconds(DeviceSessionRecord.RotationOverlapWindow.TotalSeconds + 5));
        h.Log.Clear();

        AuthenticateSessionOutcome theft = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.Equal(IdentityAuthFailure.SessionRevoked, theft.Failure);
        Assert.Equal(
            ["ResolveSessionByTokenHashAsync", "LoadSessionResumeSnapshotAsync", "RevokeDeviceSessionAsync"],
            h.Log);
    }

    [Fact]
    public async Task Resume_MemberWithoutAssignments_StillOneSnapshotCall()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(assignments: []).ConfigureAwait(true);
        h.Log.Clear();

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        Assert.Equal(
            ["ResolveSessionByTokenHashAsync", "LoadSessionResumeSnapshotAsync", "RotateDeviceSessionTokenAsync"],
            h.Log);
    }

    [Fact]
    public async Task SignIn_Success_StoreCalls_PermissionsComeFromOneLoadPermissionInputsCall()
    {
        ResumeHarness h = new();
        _ = await h.SeedMemberWithCustomAndExpiredRolesAsync(createSession: false).ConfigureAwait(true);
        h.Log.Clear();

        SignInWithPasswordOutcome outcome = await h.SignInAsync(1UL, "school-a", "user@school.vn", "Test-Password-123!").ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        Assert.Equal(0, h.Log.Count(static c => c == "ListMemberRoleAssignmentsAsync"));
        Assert.Equal(0, h.Log.Count(static c => c == "ListOrganizationRolesAsync"));
        Assert.Equal(1, h.Log.Count(static c => c == "LoadMemberPermissionInputsAsync"));
        Assert.Equal(
            ["GetOrganizationBySlugAsync", "FindMemberByEmailAsync", "CompletePasswordSignInAsync", "LoadMemberPermissionInputsAsync"],
            h.Log);
    }

    [Fact]
    public async Task SignIn_LockedAccount_StillZeroStoreCalls()
    {
        ResumeHarness h = new();
        _ = await h.SeedAsync(createSession: false).ConfigureAwait(true);
        for (ulong i = 0; i < ConnectionAuthThrottle.MaxFailedAttemptsPerAccount; i++)
        {
            _ = await h.SignInAsync(200UL + i, "school-a", "user@school.vn", "wrong-password").ConfigureAwait(true);
        }

        h.Log.Clear();
        SignInWithPasswordOutcome locked = await h.SignInAsync(900UL, "school-a", "user@school.vn", "Test-Password-123!").ConfigureAwait(true);

        Assert.Equal(IdentityAuthFailure.RateLimited, locked.Failure);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task Snapshot_OtherOrganization_ReturnsNull_AndNeverLeaksRows()
    {
        ResumeHarness h = new();
        Scenario a = await h.SeedAsync().ConfigureAwait(true);
        OrganizationId organizationB = OrganizationId.NewVersion7();
        await h.Store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationB,
            Slug = "school-b",
            Name = "School B",
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(true);

        SessionResumeSnapshot? crossOrganization = await h.Store.LoadSessionResumeSnapshotAsync(organizationB, a.SessionId).ConfigureAwait(true);
        MemberPermissionInputs crossInputs = await h.Store.LoadMemberPermissionInputsAsync(organizationB, a.MemberId).ConfigureAwait(true);
        SessionResumeSnapshot? own = await h.Store.LoadSessionResumeSnapshotAsync(a.OrganizationId, a.SessionId).ConfigureAwait(true);

        Assert.Null(crossOrganization);
        Assert.Empty(crossInputs.Assignments);
        Assert.Empty(crossInputs.Catalog);
        Assert.NotNull(own);
    }

    [Fact]
    public async Task Snapshot_MemberStatusAndOrganizationStatus_AreReturnedVerbatim()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(status: MemberStatus.Invited).ConfigureAwait(true);
        OrganizationRecord organization = (await h.Store.GetOrganizationAsync(s.OrganizationId).ConfigureAwait(true))!;
        await h.Store.UpsertOrganizationAsync(organization with { Status = OrganizationStatus.Suspended }).ConfigureAwait(true);

        SessionResumeSnapshot? snapshot = await h.Store.LoadSessionResumeSnapshotAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true);

        Assert.NotNull(snapshot);
        Assert.Equal(MemberStatus.Invited, snapshot.Member!.Status);
        Assert.Equal(OrganizationStatus.Suspended, snapshot.Organization!.Status);
        Assert.Equal(s.SessionId, snapshot.Session.Id);
        Assert.Equal(s.MemberId, snapshot.Member.Id);
    }

    [Fact]
    public async Task PermissionInputs_NoAssignments_EmptyCatalog()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(assignments: []).ConfigureAwait(true);

        MemberPermissionInputs inputs = await h.Store.LoadMemberPermissionInputsAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true);
        SessionResumeSnapshot? snapshot = await h.Store.LoadSessionResumeSnapshotAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true);

        Assert.Empty(inputs.Assignments);
        Assert.Empty(inputs.Catalog);
        Assert.Empty(snapshot!.Permissions.Assignments);
        Assert.Empty(snapshot.Permissions.Catalog);
    }

    [Fact]
    public async Task PermissionInputs_WithAssignments_CatalogIsWholeOrganizationCatalogOrderedByPriorityDescSlug()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedMemberWithCustomAndExpiredRolesAsync().ConfigureAwait(true);
        IReadOnlyList<OrganizationRoleDefinition> catalog = await h.Store.ListOrganizationRolesAsync(s.OrganizationId).ConfigureAwait(true);
        IReadOnlyList<MemberAssignedRole> assignments = await h.Store.ListMemberRoleAssignmentsAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true);

        MemberPermissionInputs inputs = await h.Store.LoadMemberPermissionInputsAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true);
        SessionResumeSnapshot? snapshot = await h.Store.LoadSessionResumeSnapshotAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true);

        Assert.Equal(catalog.Select(static r => r.Id), inputs.Catalog.Select(static r => r.Id));
        Assert.Equal(
            catalog.OrderByDescending(static r => r.Priority).ThenBy(static r => r.Slug, StringComparer.Ordinal).Select(static r => r.Id),
            inputs.Catalog.Select(static r => r.Id));
        Assert.Equal(assignments.Select(static a => (a.Role.Id, a.ExpiresAtUtc)), inputs.Assignments.Select(static a => (a.Role.Id, a.ExpiresAtUtc)));
        Assert.Equal(inputs.Assignments.Select(static a => a.Role.Id), snapshot!.Permissions.Assignments.Select(static a => a.Role.Id));
        Assert.Equal(inputs.Catalog.Select(static r => r.Id), snapshot.Permissions.Catalog.Select(static r => r.Id));
    }

    [Fact]
    public async Task ComposeEffectivePermissions_EqualsResolveEffectivePermissionsAsync_ForSameInputs()
    {
        ResumeHarness h = new();
        Scenario withRoles = await h.SeedMemberWithCustomAndExpiredRolesAsync(createSession: false).ConfigureAwait(true);
        await AssertEqualAsync(h, withRoles).ConfigureAwait(true);

        ResumeHarness g = new();
        Scenario without = await g.SeedAsync(assignments: [], createSession: false).ConfigureAwait(true);
        await AssertEqualAsync(g, without).ConfigureAwait(true);
    }

    private static async Task AssertEqualAsync(ResumeHarness h, Scenario s)
    {
        MemberRecord member = (await h.Store.GetMemberAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true))!;
        MemberPermissionInputs inputs = await h.Store.LoadMemberPermissionInputsAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true);

        EffectivePermissionSet composed = MemberPermissionResolver.ComposeEffectivePermissions(member, inputs, h.Time.GetUtcNow());
        EffectivePermissionSet resolved = await h.Resolver.ResolveEffectivePermissionsAsync(member).ConfigureAwait(true);

        RoleChangeHarness.AssertSameSet(resolved, composed);
    }

    private static void AssertNoOldReads(List<string> log)
    {
        foreach (string oldRead in s_oldReads)
        {
            Assert.DoesNotContain(oldRead, log);
        }
    }
}
