// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Identity.Sessions;
using Nx.Application.Tests.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Xunit;
using ResumeHarness = Nx.Application.Tests.Identity.Sessions.SessionResumeCharacterizationTests.ResumeHarness;
using Scenario = Nx.Application.Tests.Identity.Sessions.SessionResumeCharacterizationTests.Scenario;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>Pins the store-call shape of session resume and sign-in after the single-session reads.</summary>
public sealed class SessionResumeReadBatchTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 8, 0, 0, TimeSpan.Zero);

    private static readonly string[] s_oldReads =
    [
        "GetDeviceSessionAsync",
        "GetOrganizationAsync",
        "GetMemberAsync",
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
        Assert.Equal(0, h.Log.Count(static c => c == "ListOrganizationRolesAsync"));
        Assert.Equal(1, h.Log.Count(static c => c == "LoadMemberPermissionInputsAsync"));
        Assert.Equal(
            ["GetOrganizationBySlugAsync", "FindMemberByEmailAsync", "CompletePasswordSignInAsync", "LoadMemberPermissionInputsAsync"],
            h.Log);
    }

    [Fact]
    public async Task Compose_EqualsResolveEffectivePermissionsAsync_ForSameInputs()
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

        EffectivePermissionSet composed = MemberPermissionComposer.Compose(member.OrganizationId, member.Role, member.Capabilities, inputs, h.Time.GetUtcNow());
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
