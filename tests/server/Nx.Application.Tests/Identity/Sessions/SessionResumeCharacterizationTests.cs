// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Tests.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Domain.Push;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>
/// Pins the observable behaviour of session resume (<c>AuthenticateSession</c>) and email + password sign-in:
/// every typed failure, the order of the checks, token rotation / overlap / theft handling, the audit rows,
/// the throttle rules and the effective permissions that are returned.
/// </summary>
public sealed class SessionResumeCharacterizationTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Resume_Success_RotatesToken_ReturnsSameEffectivePermissionsAsFromAssignedRoles()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedMemberWithCustomAndExpiredRolesAsync().ConfigureAwait(true);

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.None, outcome.Failure);
        Assert.NotEqual(string.Empty, outcome.RotatedSessionToken);
        Assert.NotEqual(s.Token, outcome.RotatedSessionToken);

        IReadOnlyList<MemberAssignedRole> assignments = (await h.Store.LoadMemberPermissionInputsAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true)).Assignments;
        IReadOnlyList<OrganizationRoleDefinition> catalog = await h.Store.ListOrganizationRolesAsync(s.OrganizationId).ConfigureAwait(true);
        Assert.Equal(3, assignments.Count);
        RoleChangeHarness.AssertSameSet(EffectivePermissionSet.FromAssignedRoles(assignments, catalog, s_now), outcome.Permissions);

        MemberRecord member = (await h.Store.GetMemberAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true))!;
        DeviceSessionRecord session = (await h.Store.GetDeviceSessionAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true))!;
        Assert.Equal(session.RevocationEpoch, outcome.RevocationEpoch);
        Assert.Equal(member.DisplayName, outcome.DisplayName);
        Assert.Equal(outcome.Permissions.ToSummaryRole(), outcome.Role);
        Assert.Equal(outcome.Permissions.ToSummaryCapabilities(), outcome.Capabilities);
        Assert.Equal(s.OrganizationId, outcome.OrganizationId);
        Assert.Equal(s.MemberId, outcome.MemberId);
        Assert.Equal(s.SessionId, outcome.DeviceSessionId);
        Assert.Equal(s.DeviceId, outcome.DeviceId);
    }

    [Fact]
    public async Task Resume_MemberWithoutAssignments_UsesSystemRoleFallback()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(assignments: []).ConfigureAwait(true);

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        MemberRecord member = (await h.Store.GetMemberAsync(s.OrganizationId, s.MemberId).ConfigureAwait(true))!;
        RoleChangeHarness.AssertSameSet(
            SystemRoleCatalog.CompileFallback(s.OrganizationId, member.Role, member.Capabilities),
            outcome.Permissions);
    }

    [Fact]
    public async Task Resume_WithinOverlapWindow_TouchesSession_DoesNotRotate_ReturnsTheReplacementToken()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);

        AuthenticateSessionOutcome rotated = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        Assert.True(rotated.Succeeded);
        DeviceSessionRecord before = (await h.Store.GetDeviceSessionAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true))!;

        h.Time.Advance(TimeSpan.FromSeconds(30));
        DateTimeOffset now = h.Time.GetUtcNow();
        AuthenticateSessionOutcome overlap = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.True(overlap.Succeeded);
        Assert.Equal(rotated.RotatedSessionToken, overlap.RotatedSessionToken);
        DeviceSessionRecord after = (await h.Store.GetDeviceSessionAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true))!;
        Assert.Equal(now, after.LastSeenAt);
        Assert.Equal(before.ComputeClampedIdleExpiry(now, SignInRules.Default), after.IdleExpiresAt);
        Assert.True(BitwiseOperations.FixedTimeEquals(before.TokenHash, after.TokenHash));
        Assert.NotNull(before.PrevTokenHash);
        Assert.NotNull(after.PrevTokenHash);
        Assert.True(BitwiseOperations.FixedTimeEquals(before.PrevTokenHash, after.PrevTokenHash));
    }

    [Fact]
    public async Task Resume_UnknownToken_SessionExpired()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        (string unknownToken, _) = SessionToken.Mint();

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(unknownToken, s.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionExpired, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_SessionRevoked_SessionRevoked()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(revokedAt: s_now).ConfigureAwait(true);

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionRevoked, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_WrongDeviceId_SessionRevoked()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, Guid.NewGuid()).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionRevoked, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_IdleExpired_SessionExpired()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        h.Time.Advance(DeviceSessionRecord.IdleLifetime + TimeSpan.FromMinutes(1));

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionExpired, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_AbsoluteExpired_SessionExpired()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(
            idleExpiresAt: s_now.AddDays(365),
            absoluteExpiresAt: s_now.AddMinutes(10)).ConfigureAwait(true);
        h.Time.Advance(TimeSpan.FromMinutes(11));

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionExpired, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_OrganizationSuspended_OrganizationSuspended_NoRotation()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        OrganizationRecord organization = (await h.Store.GetOrganizationAsync(s.OrganizationId).ConfigureAwait(true))!;
        await h.Store.UpsertOrganizationAsync(organization with { Status = OrganizationStatus.Suspended }).ConfigureAwait(true);

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.OrganizationSuspended, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_MemberDisabled_AccountDisabled_NoRotation()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(extraOwner: true).ConfigureAwait(true);
        MemberMutationOutcome disabled = await h.Store.DisableMemberAsync(
            s.OrganizationId,
            s.MemberId,
            SessionRevokeReason.AccountDisabled,
            s_now,
            AuditLogEntry.Create(s.OrganizationId, s.MemberId, AuditAction.MemberDisabled, s_now, targetMemberId: s.MemberId)).ConfigureAwait(true);
        Assert.Equal(MemberMutationStatus.Applied, disabled.Status);

        // DisableMember revokes the member's sessions; seed a fresh live session row so the member check is what rejects.
        Scenario live = await h.MintSessionAsync(s.OrganizationId, s.MemberId, Guid.NewGuid()).ConfigureAwait(true);

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(live.Token, live.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.AccountDisabled, outcome.Failure);
        await h.AssertUntouchedAsync(live).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_MemberInvited_AccountDisabled_NoRotation()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(status: MemberStatus.Invited).ConfigureAwait(true);

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.AccountDisabled, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_MemberRowMissing_NotProvisioned_NoRotation()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        h.HideMemberRow = true;

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.NotProvisioned, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_OrganizationRowMissing_NotProvisioned_NoRotation()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);
        h.HideOrganizationRow = true;

        AuthenticateSessionOutcome outcome = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.NotProvisioned, outcome.Failure);
        await h.AssertUntouchedAsync(s).ConfigureAwait(true);
    }

    [Fact]
    public async Task Resume_TokenReuseAfterOverlap_RevokesSession_WritesTokenReuseDetectedAudit_InvalidatesPush_Disconnects()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);

        AuthenticateSessionOutcome rot = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        Assert.True(rot.Succeeded);
        h.Time.Advance(TimeSpan.FromSeconds(DeviceSessionRecord.RotationOverlapWindow.TotalSeconds + 5));

        AuthenticateSessionOutcome theft = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.False(theft.Succeeded);
        Assert.Equal(IdentityAuthFailure.SessionRevoked, theft.Failure);

        IReadOnlyList<AuditLogListItem> audits = await h.Store.ListAuditEntriesAsync(
            s.OrganizationId,
            new AuditLogQuery { Actions = [AuditAction.TokenReuseDetected], Limit = 100 }).ConfigureAwait(true);
        AuditLogEntry audit = Assert.Single(audits).Entry;
        Assert.Equal(s.MemberId, audit.ActorMemberId);
        Assert.Equal(s.MemberId, audit.TargetMemberId);
        Assert.Equal(s.SessionId, audit.TargetSessionId);

        (OrganizationId pushOrganization, Guid pushSession) = Assert.Single(h.Push.InvalidatedSessions);
        Assert.Equal(s.OrganizationId, pushOrganization);
        Assert.Equal(s.SessionId.Value, pushSession);

        Assert.Contains(
            h.Realtime.Disconnected,
            d => d.OrganizationId == s.OrganizationId && d.MemberId == s.MemberId && d.SessionId == s.SessionId && d.Reason == SessionRevokeReason.TokenReuseDetected);

        DeviceSessionRecord stored = (await h.Store.GetDeviceSessionAsync(s.OrganizationId, s.SessionId).ConfigureAwait(true))!;
        _ = Assert.NotNull(stored.RevokedAt);

        AuthenticateSessionOutcome oldToken = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);
        AuthenticateSessionOutcome newToken = await h.Service.AuthenticateSessionAsync(rot.RotatedSessionToken, s.DeviceId).ConfigureAwait(true);
        Assert.Equal(IdentityAuthFailure.SessionExpired, oldToken.Failure);
        Assert.Equal(IdentityAuthFailure.SessionExpired, newToken.Failure);
    }

    [Fact]
    public async Task Resume_ThatFailsAfterThePasswordFreeChecks_RecordsNoFailedAttemptInTheThrottle()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync().ConfigureAwait(true);

        _ = await h.Service.AuthenticateSessionAsync(s.Token, Guid.NewGuid()).ConfigureAwait(true);
        (string unknownToken, _) = SessionToken.Mint();
        _ = await h.Service.AuthenticateSessionAsync(unknownToken, s.DeviceId).ConfigureAwait(true);
        h.Time.Advance(DeviceSessionRecord.IdleLifetime + TimeSpan.FromMinutes(1));
        _ = await h.Service.AuthenticateSessionAsync(s.Token, s.DeviceId).ConfigureAwait(true);

        Assert.Equal(0, h.Throttle.TrackedAccountCount);
    }

    [Fact]
    public async Task SignIn_LockedAccount_ReturnsRateLimited_WithZeroStoreCalls()
    {
        ResumeHarness h = new();
        _ = await h.SeedAsync().ConfigureAwait(true);

        for (ulong i = 0; i < ConnectionAuthThrottle.MaxFailedAttemptsPerAccount; i++)
        {
            SignInWithPasswordOutcome wrong = await h.SignInAsync(100UL + i, "school-a", "user@school.vn", "wrong-password").ConfigureAwait(true);
            Assert.Equal(IdentityAuthFailure.InvalidCredentials, wrong.Failure);
        }

        h.Log.Clear();
        SignInWithPasswordOutcome locked = await h.SignInAsync(999UL, "school-a", "user@school.vn", "Test-Password-123!").ConfigureAwait(true);

        Assert.False(locked.Succeeded);
        Assert.Equal(IdentityAuthFailure.RateLimited, locked.Failure);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task SignIn_Success_LeadingStoreCallOrder_And_ExactlyOneAuditRow()
    {
        ResumeHarness h = new();
        Scenario s = await h.SeedAsync(assignments: null, createSession: false).ConfigureAwait(true);
        h.Log.Clear();

        SignInWithPasswordOutcome outcome = await h.SignInAsync(7UL, "school-a", "user@school.vn", "Test-Password-123!").ConfigureAwait(true);

        Assert.True(outcome.Succeeded);

        // Organization lookup, member lookup and the sign-in write keep their order; the permission read that follows is
        // pinned to exactly one call in SessionResumeReadBatchTests.
        Assert.Equal(
            ["GetOrganizationBySlugAsync", "FindMemberByEmailAsync", "CompletePasswordSignInAsync"],
            h.Log.Take(3));

        IReadOnlyList<AuditLogListItem> audits = await h.Store.ListAuditEntriesAsync(
            s.OrganizationId,
            new AuditLogQuery { Actions = [AuditAction.PasswordSignInSucceeded], Limit = 100 }).ConfigureAwait(true);
        AuditLogEntry audit = Assert.Single(audits).Entry;
        Assert.Equal(s.MemberId, audit.ActorMemberId);
        Assert.Equal(s.MemberId, audit.TargetMemberId);
        Assert.Equal(outcome.DeviceSessionId, audit.TargetSessionId);
        Assert.Equal(0, h.Throttle.TrackedAccountCount);
    }

    [Fact]
    public async Task SignIn_WrongPassword_And_UnknownOrganization_MakeNoPermissionOrSessionStoreCalls()
    {
        ResumeHarness h = new();
        _ = await h.SeedAsync(createSession: false).ConfigureAwait(true);
        h.Log.Clear();

        SignInWithPasswordOutcome wrong = await h.SignInAsync(1UL, "school-a", "user@school.vn", "wrong-password").ConfigureAwait(true);
        SignInWithPasswordOutcome unknownOrganization = await h.SignInAsync(2UL, "no-such-organization", "user@school.vn", "Test-Password-123!").ConfigureAwait(true);

        Assert.Equal(IdentityAuthFailure.InvalidCredentials, wrong.Failure);
        Assert.Equal(IdentityAuthFailure.InvalidCredentials, unknownOrganization.Failure);
        Assert.DoesNotContain("CompletePasswordSignInAsync", h.Log);
        Assert.DoesNotContain("ListOrganizationRolesAsync", h.Log);
    }

    [Fact]
    public async Task SignIn_Success_PermissionsEqualResolver_ForMemberWithAndWithoutAssignments()
    {
        ResumeHarness h = new();
        Scenario with = await h.SeedMemberWithCustomAndExpiredRolesAsync(createSession: false).ConfigureAwait(true);
        SignInWithPasswordOutcome signedWith = await h.SignInAsync(1UL, "school-a", "user@school.vn", "Test-Password-123!").ConfigureAwait(true);
        Assert.True(signedWith.Succeeded);
        MemberRecord memberWith = (await h.Store.GetMemberAsync(with.OrganizationId, with.MemberId).ConfigureAwait(true))!;
        RoleChangeHarness.AssertSameSet(
            await h.Resolver.ResolveEffectivePermissionsAsync(memberWith).ConfigureAwait(true),
            signedWith.Permissions);

        ResumeHarness g = new();
        Scenario without = await g.SeedAsync(assignments: [], createSession: false).ConfigureAwait(true);
        SignInWithPasswordOutcome signedWithout = await g.SignInAsync(2UL, "school-a", "user@school.vn", "Test-Password-123!").ConfigureAwait(true);
        Assert.True(signedWithout.Succeeded);
        MemberRecord memberWithout = (await g.Store.GetMemberAsync(without.OrganizationId, without.MemberId).ConfigureAwait(true))!;
        RoleChangeHarness.AssertSameSet(
            SystemRoleCatalog.CompileFallback(without.OrganizationId, memberWithout.Role, memberWithout.Capabilities),
            signedWithout.Permissions);
    }

    internal sealed record Scenario(OrganizationId OrganizationId, MemberId MemberId, DeviceSessionId SessionId, Guid DeviceId, string Token);

    /// <summary>Arrangement: in-memory store behind ordered call-recording decorators.</summary>
    internal sealed class ResumeHarness
    {
        public ResumeHarness()
        {
            TestPbkdf2Config.EnsureFastIterations();
            this.Time = new FakeTimeProvider(s_now);
            this.Organizations = new CountingOrganizationStore(this.Store, this.Log, this);
            this.Sessions = new CountingDeviceSessionStore(this.Store, this.Log);
            this.Members = new CountingMemberDirectory(this.Store, this.Log, this);
            this.Roles = new LoggedRoleStore(this.Store, this.Log);
            this.Resolver = new MemberPermissionResolver(this.Roles, this.Roles, this.Members, this.Realtime, this.Time);
            this.Service = new IdentitySessionService(
                this.Organizations,
                this.Members,
                this.Sessions,
                this.Throttle,
                this.Resolver,
                this.Realtime,
                this.Time,
                NullLogger<IdentitySessionService>.Instance,
                this.Push, new InMemoryIdentityStore());
        }

        public FakeTimeProvider Time { get; }

        public InMemoryIdentityStore Store { get; } = new();

        public List<string> Log { get; } = [];

        public CountingOrganizationStore Organizations { get; }

        public CountingDeviceSessionStore Sessions { get; }

        public CountingMemberDirectory Members { get; }

        public LoggedRoleStore Roles { get; }

        public MemberPermissionResolver Resolver { get; }

        public ConnectionAuthThrottle Throttle { get; } = new();

        public RecordingSessionControl Realtime { get; } = new();

        public RecordingPushRegistry Push { get; } = new();

        public IdentitySessionService Service { get; }

        public bool HideOrganizationRow { get; set; }

        public bool HideMemberRow { get; set; }

        public Task<SignInWithPasswordOutcome> SignInAsync(ulong connectionKey, string slug, string email, string password)
            => this.Service.SignInWithPasswordAsync(new SignInWithPasswordCommand
            {
                ConnectionKey = connectionKey,
                OrganizationSlug = slug,
                Email = email,
                Password = password,
                DeviceId = Guid.NewGuid(),
                DeviceName = "TestDevice",
            });

        public Task<Scenario> SeedMemberWithCustomAndExpiredRolesAsync(bool createSession = true)
            => this.SeedAsync(assignments: null, createSession: createSession, withCustomRoles: true);

        /// <summary>
        /// Seeds organization <c>school-a</c>, a member <c>user@school.vn</c> and (optionally) one live device session.
        /// <paramref name="assignments"/>: <see langword="null"/> = the system member role, empty = no assignment.
        /// </summary>
        public async Task<Scenario> SeedAsync(
            IReadOnlyList<MemberRoleAssignment>? assignments = null,
            MemberStatus status = MemberStatus.Active,
            DateTimeOffset? revokedAt = null,
            DateTimeOffset? idleExpiresAt = null,
            DateTimeOffset? absoluteExpiresAt = null,
            bool createSession = true,
            bool withCustomRoles = false,
            bool extraOwner = false)
        {
            OrganizationId organizationId = OrganizationId.NewVersion7();
            await this.Store.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = organizationId,
                Slug = "school-a",
                Name = "School A",
                Status = OrganizationStatus.Active,
                CreatedAt = s_now,
            }).ConfigureAwait(false);
            await this.Store.EnsureSystemRolesSeededAsync(organizationId, SystemRoleCatalog.CreateSystemRoles(organizationId, s_now)).ConfigureAwait(false);
            IReadOnlyList<OrganizationRoleDefinition> roles = await this.Store.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);

            if (extraOwner)
            {
                RoleId ownerRole = roles.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug).Id;
                await this.ProvisionAsync(organizationId, MemberId.NewVersion7(), "owner@school.vn", [new MemberRoleAssignment(ownerRole, null)], MemberStatus.Active).ConfigureAwait(false);
            }

            IReadOnlyList<MemberRoleAssignment> effective;
            if (withCustomRoles)
            {
                OrganizationRoleDefinition support = await this.UpsertCustomRoleAsync(organizationId, "support", 50).ConfigureAwait(false);
                OrganizationRoleDefinition temp = await this.UpsertCustomRoleAsync(organizationId, "temp", 40).ConfigureAwait(false);
                effective =
                [
                    new MemberRoleAssignment(roles.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Id, null),
                    new MemberRoleAssignment(support.Id, null),
                    new MemberRoleAssignment(temp.Id, s_now.AddHours(-1)),
                ];
            }
            else
            {
                effective = assignments ?? [new MemberRoleAssignment(roles.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Id, null)];
            }

            // A sign-in activates an invited member, so an invited member with a session is set back after the sign-in.
            bool invitedAfterSignIn = createSession && status == MemberStatus.Invited;
            MemberId memberId = MemberId.NewVersion7();
            await this.ProvisionAsync(organizationId, memberId, "user@school.vn", effective, invitedAfterSignIn ? MemberStatus.Active : status).ConfigureAwait(false);
            if (!createSession)
            {
                return new Scenario(organizationId, memberId, default, Guid.Empty, string.Empty);
            }

            Scenario scenario = await this.MintSessionAsync(organizationId, memberId, Guid.NewGuid(), revokedAt, idleExpiresAt, absoluteExpiresAt).ConfigureAwait(false);
            if (invitedAfterSignIn)
            {
                await this.ProvisionAsync(organizationId, memberId, "user@school.vn", effective, status).ConfigureAwait(false);
            }

            return scenario;
        }

        public async Task<Scenario> MintSessionAsync(
            OrganizationId organizationId,
            MemberId memberId,
            Guid deviceId,
            DateTimeOffset? revokedAt = null,
            DateTimeOffset? idleExpiresAt = null,
            DateTimeOffset? absoluteExpiresAt = null)
        {
            (string token, byte[] hash) = SessionToken.Mint();
            DeviceSessionRecord session = DeviceSessionRecord.CreateNew(organizationId, memberId, deviceId, "TestDevice", hash, this.Time.GetUtcNow(), SignInRules.Default) with
            {
                RevokedAt = revokedAt,
                RevokeReason = revokedAt is null ? null : SessionRevokeReason.AdminRevoked,
                IdleExpiresAt = idleExpiresAt ?? (this.Time.GetUtcNow() + DeviceSessionRecord.IdleLifetime),
                AbsoluteExpiresAt = absoluteExpiresAt ?? (this.Time.GetUtcNow() + DeviceSessionRecord.AbsoluteLifetime),
            };
            _ = await this.Store.CompletePasswordSignInAsync(
                organizationId,
                (await this.Store.GetMemberAsync(organizationId, memberId).ConfigureAwait(false))!,
                session,
                AuditLogEntry.Create(organizationId, memberId, AuditAction.PasswordSignInSucceeded, this.Time.GetUtcNow(), targetMemberId: memberId, targetSessionId: session.Id),
                [],
                static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false);
            return new Scenario(organizationId, memberId, session.Id, deviceId, token);
        }

        /// <summary>Asserts a rejected resume neither rotated nor touched the session row.</summary>
        public async Task AssertUntouchedAsync(Scenario scenario)
        {
            DeviceSessionRecord? stored = await this.Store.GetDeviceSessionAsync(scenario.OrganizationId, scenario.SessionId).ConfigureAwait(false);
            Assert.NotNull(stored);
            Assert.True(SessionToken.TryHash(scenario.Token, out byte[] hash));
            Assert.True(BitwiseOperations.FixedTimeEquals(hash, stored.TokenHash));
            Assert.Null(stored.PrevTokenHash);
            Assert.Equal(s_now, stored.LastSeenAt);
        }

        private async Task ProvisionAsync(
            OrganizationId organizationId,
            MemberId memberId,
            string email,
            IReadOnlyList<MemberRoleAssignment> assignments,
            MemberStatus status)
        {
            await this.Store.CreateProvisionedMemberAsync(
                organizationId,
                new MemberRecord
                {
                    OrganizationId = organizationId,
                    Id = memberId,
                    DisplayName = email,
                    EmailNormalized = email,
                    Role = OrganizationRole.Member,
                    Status = status,
                    PasswordHash = Pbkdf2.Encoded.Hash("Test-Password-123!"),
                    CreatedAt = s_now,
                },
                assignments,
                AuditLogEntry.Create(organizationId, memberId, AuditAction.MemberProvisioned, s_now, targetMemberId: memberId)).ConfigureAwait(false);
        }

        private async Task<OrganizationRoleDefinition> UpsertCustomRoleAsync(OrganizationId organizationId, string slug, short priority)
        {
            OrganizationRoleDefinition role = new()
            {
                Id = RoleId.NewVersion7(),
                OrganizationId = organizationId,
                Slug = slug,
                DisplayName = slug,
                Priority = priority,
                AuthorityTier = PermissionLevel.USER,
                Permissions = [Permissions.ChatMessagePost],
                CreatedAt = s_now,
            };
            return (await this.Store.UpsertOrganizationRoleAsync(
                organizationId,
                role,
                AuditLogEntry.Create(organizationId, null, AuditAction.CustomRoleUpserted, s_now), null).ConfigureAwait(false)).Saved!;
        }
    }

    internal sealed class CountingOrganizationStore(InMemoryIdentityStore inner, List<string> log, ResumeHarness harness) : IOrganizationStore
    {
        public Task<OrganizationRecord?> GetOrganizationAsync(OrganizationId organizationId, CancellationToken ct = default)
        {
            log.Add(nameof(this.GetOrganizationAsync));
            return harness.HideOrganizationRow
                ? Task.FromResult<OrganizationRecord?>(null)
                : inner.GetOrganizationAsync(organizationId, ct);
        }

        public async Task<SessionResumeSnapshot?> LoadSessionResumeSnapshotAsync(OrganizationId organizationId, DeviceSessionId sessionId, CancellationToken ct = default)
        {
            log.Add(nameof(this.LoadSessionResumeSnapshotAsync));
            SessionResumeSnapshot? snapshot = await inner.LoadSessionResumeSnapshotAsync(organizationId, sessionId, ct).ConfigureAwait(false);
            if (snapshot is null)
            {
                return null;
            }

            if (harness.HideOrganizationRow)
            {
                snapshot = snapshot with { Organization = null };
            }

            return harness.HideMemberRow
                ? snapshot with { Member = null, Permissions = new MemberPermissionInputs { Assignments = [], Catalog = [] } }
                : snapshot;
        }

        public Task<SignInRulesWrite> SetSignInRulesAsync(OrganizationId organizationId, SignInRules rules, int expectedVersion, Func<SignInRules, AuditLogEntry> audit, CancellationToken ct = default)
            => inner.SetSignInRulesAsync(organizationId, rules, expectedVersion, audit, ct);

        public Task<OpStatus> SetChatReceiptsEnabledAsync(
            OrganizationId organizationId,
            MemberId actorId,
            bool enabled,
            DateTimeOffset nowUtc,
            CancellationToken ct = default)
            => inner.SetChatReceiptsEnabledAsync(organizationId, actorId, enabled, nowUtc, ct);

        public Task<(OpStatus Status, OrganizationProfile? Changed)> RenameOrganizationAsync(
            OrganizationId organizationId,
            MemberId actorId,
            string name,
            DateTimeOffset nowUtc,
            CancellationToken ct = default)
            => inner.RenameOrganizationAsync(organizationId, actorId, name, nowUtc, ct);

        public Task<(OpStatus Status, OrganizationProfile? Changed)> SetOrganizationLogoAsync(
            OrganizationId organizationId,
            MemberId actorId,
            StorageObjectId? logoObjectId,
            DateTimeOffset nowUtc,
            CancellationToken ct = default)
            => inner.SetOrganizationLogoAsync(organizationId, actorId, logoObjectId, nowUtc, ct);

        public Task<OrganizationRecord?> GetOrganizationBySlugAsync(string slug, CancellationToken ct = default)
        {
            log.Add(nameof(this.GetOrganizationBySlugAsync));
            return inner.GetOrganizationBySlugAsync(slug, ct);
        }

        public Task UpsertOrganizationAsync(OrganizationRecord organization, CancellationToken ct = default)
        {
            log.Add(nameof(this.UpsertOrganizationAsync));
            return inner.UpsertOrganizationAsync(organization, ct);
        }
    }

    internal sealed class CountingMemberDirectory(InMemoryIdentityStore inner, List<string> log, ResumeHarness harness) : IMemberDirectoryReader
    {
        public Task<MemberRecord?> FindMemberByEmailAsync(OrganizationId organizationId, string normalizedEmail, CancellationToken ct = default)
        {
            log.Add(nameof(this.FindMemberByEmailAsync));
            return inner.FindMemberByEmailAsync(organizationId, normalizedEmail, ct);
        }

        public Task<MemberRecord?> GetMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        {
            log.Add(nameof(this.GetMemberAsync));
            return harness.HideMemberRow
                ? Task.FromResult<MemberRecord?>(null)
                : inner.GetMemberAsync(organizationId, memberId, ct);
        }

        public Task<IReadOnlyDictionary<MemberId, StorageObjectId>> GetMemberPicturesAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
            => inner.GetMemberPicturesAsync(organizationId, memberIds, ct);

        public Task<IReadOnlyDictionary<MemberId, MemberStatus>> GetMemberStatusesAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
        {
            log.Add(nameof(this.GetMemberStatusesAsync));
            return inner.GetMemberStatusesAsync(organizationId, memberIds, ct);
        }

        public Task<IReadOnlyList<AdminMemberRow>> ListMembersForAdminAsync(OrganizationId organizationId, DateTimeOffset nowUtc, CancellationToken ct = default)
        {
            log.Add(nameof(this.ListMembersForAdminAsync));
            return inner.ListMembersForAdminAsync(organizationId, nowUtc, ct);
        }

        public Task<IReadOnlyList<MemberSearchRow>> SearchActiveMembersAsync(OrganizationId organizationId, string text, MemberSearchCursor? after, int limit, CancellationToken ct = default)
            => inner.SearchActiveMembersAsync(organizationId, text, after, limit, ct);
    }

    internal sealed class CountingDeviceSessionStore(InMemoryIdentityStore inner, List<string> log) : IDeviceSessionStore
    {
        public Task<DeviceSessionTokenMatch?> ResolveSessionByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default)
        {
            log.Add(nameof(this.ResolveSessionByTokenHashAsync));
            return inner.ResolveSessionByTokenHashAsync(tokenHash, ct);
        }

        public Task<DeviceSessionRecord?> GetDeviceSessionAsync(OrganizationId organizationId, DeviceSessionId sessionId, CancellationToken ct = default)
        {
            log.Add(nameof(this.GetDeviceSessionAsync));
            return inner.GetDeviceSessionAsync(organizationId, sessionId, ct);
        }

        public Task<PasswordSignInWrite?> CompletePasswordSignInAsync(OrganizationId organizationId, MemberRecord verifiedMember, DeviceSessionRecord newSession, AuditLogEntry auditEntry, IReadOnlyList<DeviceSessionId> openSessions, Func<DeviceSessionId, AuditLogEntry> endedAudit, CancellationToken ct = default)
        {
            log.Add(nameof(this.CompletePasswordSignInAsync));
            return inner.CompletePasswordSignInAsync(organizationId, verifiedMember, newSession, auditEntry, openSessions, endedAudit, ct);
        }

        public Task<DeviceSessionRecord?> RotateDeviceSessionTokenAsync(OrganizationId organizationId, DeviceSessionId sessionId, byte[] expectedCurrentTokenHash, byte[] newTokenHash, DateTimeOffset prevValidUntil, DateTimeOffset nowUtc, DateTimeOffset newIdleExpiresAt, CancellationToken ct = default)
        {
            log.Add(nameof(this.RotateDeviceSessionTokenAsync));
            return inner.RotateDeviceSessionTokenAsync(organizationId, sessionId, expectedCurrentTokenHash, newTokenHash, prevValidUntil, nowUtc, newIdleExpiresAt, ct);
        }

        public Task<bool> TouchDeviceSessionForReissueAsync(OrganizationId organizationId, DeviceSessionId sessionId, byte[] currentTokenHash, DateTimeOffset nowUtc, DateTimeOffset newIdleExpiresAt, AuditLogEntry auditEntry, CancellationToken ct = default)
        {
            log.Add(nameof(this.TouchDeviceSessionForReissueAsync));
            return inner.TouchDeviceSessionForReissueAsync(organizationId, sessionId, currentTokenHash, nowUtc, newIdleExpiresAt, auditEntry, ct);
        }

        public Task TouchDeviceSessionAsync(OrganizationId organizationId, DeviceSessionId sessionId, DateTimeOffset nowUtc, DateTimeOffset newIdleExpiresAt, CancellationToken ct = default)
        {
            log.Add(nameof(this.TouchDeviceSessionAsync));
            return inner.TouchDeviceSessionAsync(organizationId, sessionId, nowUtc, newIdleExpiresAt, ct);
        }

        public Task<IReadOnlyList<DeviceSessionId>> RenewOpenSessionsAsync(OrganizationId organizationId, IReadOnlyList<DeviceSessionId> sessionIds, DateTimeOffset nowUtc, DateTimeOffset newIdleExpiresAt, DateTimeOffset renewIfExpiringBefore, CancellationToken ct = default)
        {
            log.Add(nameof(this.RenewOpenSessionsAsync));
            return inner.RenewOpenSessionsAsync(organizationId, sessionIds, nowUtc, newIdleExpiresAt, renewIfExpiringBefore, ct);
        }

        public Task<bool> RevokeDeviceSessionAsync(OrganizationId organizationId, DeviceSessionId sessionId, MemberId? requiredOwnerMemberId, SessionRevokeReason reason, DateTimeOffset nowUtc, AuditLogEntry auditEntry, CancellationToken ct = default)
        {
            log.Add(nameof(this.RevokeDeviceSessionAsync));
            return inner.RevokeDeviceSessionAsync(organizationId, sessionId, requiredOwnerMemberId, reason, nowUtc, auditEntry, ct);
        }

        public Task<IReadOnlyList<DeviceSessionRecord>> ListActiveDeviceSessionsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
        {
            log.Add(nameof(this.ListActiveDeviceSessionsAsync));
            return inner.ListActiveDeviceSessionsAsync(organizationId, memberId, nowUtc, limit, ct);
        }

        public Task<IReadOnlyList<DeviceSessionId>> RevokeAllMemberSessionsAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, DateTimeOffset nowUtc, AuditLogEntry auditEntry, CancellationToken ct = default)
        {
            log.Add(nameof(this.RevokeAllMemberSessionsAsync));
            return inner.RevokeAllMemberSessionsAsync(organizationId, memberId, reason, nowUtc, auditEntry, ct);
        }

        public Task<IReadOnlyList<DeviceSessionId>?> ChangeOwnPasswordAsync(OrganizationId organizationId, MemberRecord verifiedMember, string newPasswordHash, DeviceSessionId? keptSessionId, SessionRevokeReason reason, DateTimeOffset nowUtc, AuditLogEntry auditEntry, CancellationToken ct = default)
        {
            log.Add(nameof(this.ChangeOwnPasswordAsync));
            return inner.ChangeOwnPasswordAsync(organizationId, verifiedMember, newPasswordHash, keptSessionId, reason, nowUtc, auditEntry, ct);
        }
    }

    /// <summary>Forwards to the in-memory store and appends every call to the shared ordered log.</summary>
    internal sealed class LoggedRoleStore(InMemoryIdentityStore inner, List<string> log) : IOrganizationRoleStore, IMemberRoleBatchStore
    {
        public Task EnsureSystemRolesSeededAsync(OrganizationId organizationId, IReadOnlyList<OrganizationRoleDefinition> systemRoles, CancellationToken ct = default)
        {
            log.Add(nameof(this.EnsureSystemRolesSeededAsync));
            return inner.EnsureSystemRolesSeededAsync(organizationId, systemRoles, ct);
        }

        public Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(OrganizationId organizationId, CancellationToken ct = default)
        {
            log.Add(nameof(this.ListOrganizationRolesAsync));
            return inner.ListOrganizationRolesAsync(organizationId, ct);
        }

        public Task<MemberPermissionInputs> LoadMemberPermissionInputsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        {
            log.Add(nameof(this.LoadMemberPermissionInputsAsync));
            return inner.LoadMemberPermissionInputsAsync(organizationId, memberId, ct);
        }

        public Task<IReadOnlyList<MemberId>> ListMembersByRolesAsync(OrganizationId organizationId, IReadOnlyList<RoleId> roleIds, DateTimeOffset nowUtc, CancellationToken ct = default)
        {
            log.Add(nameof(this.ListMembersByRolesAsync));
            return inner.ListMembersByRolesAsync(organizationId, roleIds, nowUtc, ct);
        }

        public Task<RoleUpsertOutcome> UpsertOrganizationRoleAsync(OrganizationId organizationId, OrganizationRoleDefinition role, AuditLogEntry auditEntry, RoleCatalogStamp? decidedOn, CancellationToken ct = default)
        {
            log.Add(nameof(this.UpsertOrganizationRoleAsync));
            return inner.UpsertOrganizationRoleAsync(organizationId, role, auditEntry, decidedOn, ct);
        }

        public Task<RoleDeleteOutcome> DeleteCustomOrganizationRoleAsync(OrganizationId organizationId, RoleId roleId, string slug, long revision, DateTimeOffset nowUtc, AuditLogEntry auditEntry, RoleCatalogStamp? decidedOn, CancellationToken ct = default)
        {
            log.Add(nameof(this.DeleteCustomOrganizationRoleAsync));
            return inner.DeleteCustomOrganizationRoleAsync(organizationId, roleId, slug, revision, nowUtc, auditEntry, decidedOn, ct);
        }

        public Task<SetMemberRolesOutcome> SetMemberRolesAsync(OrganizationId organizationId, MemberId targetMemberId, IReadOnlyList<MemberRoleAssignment> roleAssignments, bool keepsPermanentOwnerRole, DateTimeOffset nowUtc, AuditLogEntry auditEntry, IReadOnlyList<MemberRoleGrant>? basedOn, RoleCatalogStamp? decidedOn, CancellationToken ct = default)
        {
            log.Add(nameof(this.SetMemberRolesAsync));
            return inner.SetMemberRolesAsync(organizationId, targetMemberId, roleAssignments, keepsPermanentOwnerRole, nowUtc, auditEntry, basedOn, decidedOn, ct);
        }

        public Task<IReadOnlyList<MemberPermissionRefresh>> RefreshMemberRoleSummariesAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, bool keepSummaryWithoutAssignments, DateTimeOffset nowUtc, CancellationToken ct = default)
        {
            log.Add(nameof(this.RefreshMemberRoleSummariesAsync));
            return inner.RefreshMemberRoleSummariesAsync(organizationId, memberIds, keepSummaryWithoutAssignments, nowUtc, ct);
        }
    }

    internal sealed class RecordingSessionControl : ISessionRealtimeControl
    {
        public List<(OrganizationId OrganizationId, MemberId MemberId, DeviceSessionId SessionId, SessionRevokeReason Reason)> Disconnected { get; } = [];

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            this.Disconnected.Add((organizationId, memberId, sessionId, reason));
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    internal sealed class RecordingPushRegistry : IPushDeviceRegistry
    {
        public List<(OrganizationId OrganizationId, Guid SessionId)> InvalidatedSessions { get; } = [];

        public Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default)
            => Task.FromResult(device);

        public Task<int> InvalidateDevicesForSessionAsync(OrganizationId organizationId, Guid deviceSessionId, CancellationToken ct = default)
        {
            this.InvalidatedSessions.Add((organizationId, deviceSessionId));
            return Task.FromResult(1);
        }

        public Task<int> InvalidateDevicesForSessionsAsync(OrganizationId organizationId, IReadOnlyCollection<DeviceSessionId> deviceSessionIds, CancellationToken ct = default)
        {
            foreach (DeviceSessionId id in deviceSessionIds)
            {
                this.InvalidatedSessions.Add((organizationId, id.Value));
            }

            return Task.FromResult(deviceSessionIds.Count);
        }

        public Task<int> InvalidateDevicesForMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<bool> InvalidateOwnedDeviceAsync(OrganizationId organizationId, MemberId memberId, Guid deviceId, CancellationToken ct = default)
            => Task.FromResult(false);

        public Task<int> TrimActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, int maxActive, CancellationToken ct = default)
            => Task.FromResult(0);
    }
}
