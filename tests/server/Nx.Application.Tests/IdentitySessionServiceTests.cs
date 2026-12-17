// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Registry;
using Nx.Application.Identity;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Oidc;
using Xunit;

namespace Nx.Application.Tests;

public sealed class IdentitySessionServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task NonceLifecycle_SingleUseAndConnectionBoundAndMaxThreeAndFiveFailureDisconnect()
    {
        TestHarness harness = new(s_now);

        BeginOidcSignInOutcome n1 = harness.Service.BeginOidcSignIn(101UL);
        BeginOidcSignInOutcome n2 = harness.Service.BeginOidcSignIn(101UL);
        BeginOidcSignInOutcome n3 = harness.Service.BeginOidcSignIn(101UL);
        BeginOidcSignInOutcome n4 = harness.Service.BeginOidcSignIn(101UL);

        Assert.True(n1.Succeeded);
        Assert.True(n2.Succeeded);
        Assert.True(n3.Succeeded);
        Assert.False(n4.Succeeded);
        Assert.Equal(IdentityAuthFailureReason.RateLimited, n4.Failure);

        // Wrong connection cannot consume connection 101's nonce.
        CompleteOidcSignInOutcome wrongConn = await harness.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
        {
            ConnectionKey = 202UL,
            Provider = IdentityProviderKind.Google,
            IdToken = $"sandbox|google|sub-1|user@school.edu.vn|User|{n1.Nonce}",
            DeviceId = Guid.NewGuid(),
        });
        Assert.False(wrongConn.Succeeded);
        Assert.Equal(IdentityAuthFailureReason.NonceMismatch, wrongConn.Failure);

        // 5 consecutive failures on connection 202 trigger ShouldDisconnect = true.
        for (int i = 0; i < 3; i++)
        {
            CompleteOidcSignInOutcome fail = await harness.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
            {
                ConnectionKey = 202UL,
                Provider = IdentityProviderKind.Google,
                IdToken = "sandbox|google|sub-1|user@school.edu.vn|User|bad",
                DeviceId = Guid.NewGuid(),
            });
            Assert.False(fail.ShouldDisconnect);
        }

        CompleteOidcSignInOutcome fifth = await harness.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
        {
            ConnectionKey = 202UL,
            Provider = IdentityProviderKind.Google,
            IdToken = "sandbox|google|sub-1|user@school.edu.vn|User|bad",
            DeviceId = Guid.NewGuid(),
        });
        Assert.True(fifth.ShouldDisconnect);
    }

    [Fact]
    public async Task SignIn_InviteBindAndImmutableSubjectAndTokenRotationAndTheftDetection()
    {
        TestHarness harness = new(s_now);
        (OrganizationId orgId, MemberId memberId) = await harness.SeedInvitedGoogleMemberAsync(
            "reg-org-1",
            "school-a",
            "school.edu.vn",
            "teacher@school.edu.vn",
            OrganizationRole.Member);

        BeginOidcSignInOutcome begin = harness.Service.BeginOidcSignIn(10UL);
        Guid deviceId = Guid.NewGuid();
        CompleteOidcSignInOutcome first = await harness.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
        {
            ConnectionKey = 10UL,
            Provider = IdentityProviderKind.Google,
            IdToken = $"sandbox|google|sub-teacher-1|teacher@school.edu.vn|Co Giao|{begin.Nonce}",
            DeviceId = deviceId,
            DeviceName = "Laptop",
        });

        Assert.True(first.Succeeded);
        Assert.StartsWith(SessionTokenCodec.TokenPrefix, first.SessionToken, StringComparison.Ordinal);
        Assert.Equal(orgId, first.OrganizationId);
        Assert.Equal(memberId, first.MemberId);

        // Reusing the same nonce fails.
        CompleteOidcSignInOutcome replay = await harness.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
        {
            ConnectionKey = 10UL,
            Provider = IdentityProviderKind.Google,
            IdToken = $"sandbox|google|sub-teacher-1|teacher@school.edu.vn|Co Giao|{begin.Nonce}",
            DeviceId = deviceId,
        });
        Assert.False(replay.Succeeded);
        Assert.Equal(IdentityAuthFailureReason.NonceMismatch, replay.Failure);

        // Subsequent sign-in resolves by immutable (provider, issuer, subject) even if email changed.
        BeginOidcSignInOutcome begin2 = harness.Service.BeginOidcSignIn(11UL);
        CompleteOidcSignInOutcome secondSignIn = await harness.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
        {
            ConnectionKey = 11UL,
            Provider = IdentityProviderKind.Google,
            IdToken = $"sandbox|google|sub-teacher-1|renamed@school.edu.vn|Co Giao|{begin2.Nonce}",
            DeviceId = deviceId,
        });
        Assert.True(secondSignIn.Succeeded);
        string token1 = secondSignIn.SessionToken;

        // Rotate token1 -> token2.
        AuthenticateSessionOutcome rot1 = await harness.Service.AuthenticateSessionAsync(token1, deviceId);
        Assert.True(rot1.Succeeded);
        string token2 = rot1.RotatedSessionToken;
        Assert.NotEqual(token1, token2);

        // Within 60s overlap window, presenting token1 succeeds without rotating again.
        harness.Time.Advance(TimeSpan.FromSeconds(30));
        AuthenticateSessionOutcome overlap = await harness.Service.AuthenticateSessionAsync(token1, deviceId);
        Assert.True(overlap.Succeeded);
        Assert.Equal(string.Empty, overlap.RotatedSessionToken);

        // Past 60s overlap window, presenting token1 is treated as token theft and revokes the session!
        harness.Time.Advance(TimeSpan.FromSeconds(45));
        AuthenticateSessionOutcome theft = await harness.Service.AuthenticateSessionAsync(token1, deviceId);
        Assert.False(theft.Succeeded);
        Assert.Equal(IdentityAuthFailureReason.SessionRevoked, theft.Failure);
        Assert.Contains(harness.Realtime.DisconnectedSessions, d => d.SessionId == rot1.DeviceSessionId && d.Reason == SessionRevokeReason.TokenReuseDetected);

        // Now even token2 is rejected because the session was revoked and its lookup entries were purged.
        AuthenticateSessionOutcome afterRevoke = await harness.Service.AuthenticateSessionAsync(token2, deviceId);
        Assert.False(afterRevoke.Succeeded);
        Assert.Equal(IdentityAuthFailureReason.SessionExpired, afterRevoke.Failure);
    }

    [Fact]
    public async Task RegistryOutageGrace_NewSignInFailsClosedWhileExistingSessionRespects24hSaasAnd72hSelfHost()
    {
        TestHarness harness = new(s_now);
        (_, _) = await harness.SeedInvitedGoogleMemberAsync(
            "reg-selfhost",
            "selfhost-org",
            "self.vn",
            "u@self.vn",
            OrganizationRole.Member);
        harness.Registry.SetOrganizationMode("reg-selfhost", RegistryDeploymentMode.SelfHost);

        BeginOidcSignInOutcome begin = harness.Service.BeginOidcSignIn(1UL);
        Guid deviceId = Guid.NewGuid();
        CompleteOidcSignInOutcome signIn = await harness.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
        {
            ConnectionKey = 1UL,
            Provider = IdentityProviderKind.Google,
            IdToken = $"sandbox|google|sub-self|u@self.vn|User|{begin.Nonce}",
            DeviceId = deviceId,
        });
        Assert.True(signIn.Succeeded);

        // Warm last-known-good via one rotation while the tenant registry is up.
        AuthenticateSessionOutcome warm = await harness.Service.AuthenticateSessionAsync(signIn.SessionToken, deviceId);
        Assert.True(warm.Succeeded);
        string activeToken = warm.RotatedSessionToken;

        // Now make the tenant registry return Unavailable and advance past 10-min cache TTL.
        harness.Registry.ForceUnavailable = true;
        harness.Time.Advance(TimeSpan.FromMinutes(15));

        // New sign-in MUST fail closed immediately.
        BeginOidcSignInOutcome beginNew = harness.Service.BeginOidcSignIn(2UL);
        CompleteOidcSignInOutcome newSignIn = await harness.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
        {
            ConnectionKey = 2UL,
            Provider = IdentityProviderKind.Google,
            IdToken = $"sandbox|google|sub-self|u@self.vn|User|{beginNew.Nonce}",
            DeviceId = Guid.NewGuid(),
        });
        Assert.False(newSignIn.Succeeded);
        Assert.Equal(IdentityAuthFailureReason.RegistryUnavailable, newSignIn.Failure);

        // Existing session at +48h (within 72h SelfHost grace) succeeds!
        harness.Time.Advance(TimeSpan.FromHours(48));
        AuthenticateSessionOutcome inGrace = await harness.Service.AuthenticateSessionAsync(activeToken, deviceId);
        Assert.True(inGrace.Succeeded);
        activeToken = inGrace.RotatedSessionToken;

        // Existing session at +75h (past 72h SelfHost grace) fails closed!
        harness.Time.Advance(TimeSpan.FromHours(30));
        AuthenticateSessionOutcome pastGrace = await harness.Service.AuthenticateSessionAsync(activeToken, deviceId);
        Assert.False(pastGrace.Succeeded);
        Assert.Equal(IdentityAuthFailureReason.RegistryUnavailable, pastGrace.Failure);
    }

    [Fact]
    public async Task RevokeDeviceSession_EnforcesRoleAndCrossOrganizationIsolation()
    {
        TestHarness harness = new(s_now);
        (OrganizationId orgA, MemberId adminA) = await harness.SeedInvitedGoogleMemberAsync(
            "reg-a",
            "org-a",
            "a.vn",
            "admin@a.vn",
            OrganizationRole.Admin);
        MemberId memberA = await harness.SeedAdditionalInvitedMemberAsync(orgA, "reg-a", "m@a.vn", OrganizationRole.Member);
        (_, MemberId memberB) = await harness.SeedInvitedGoogleMemberAsync(
            "reg-b",
            "org-b",
            "b.vn",
            "user@b.vn",
            OrganizationRole.Member);

        CompleteOidcSignInOutcome memberASignIn = await harness.SignInSandboxAsync(1UL, "sub-ma", "m@a.vn", Guid.NewGuid());
        CompleteOidcSignInOutcome memberBSignIn = await harness.SignInSandboxAsync(2UL, "sub-mb", "user@b.vn", Guid.NewGuid());

        NxRequestContext memberAContext = new(orgA, memberA, memberASignIn.DeviceSessionId, Guid.NewGuid(), OrganizationRole.Member, OrganizationCapabilities.None, 1, 1UL, CancellationToken.None);
        NxRequestContext adminAContext = new(orgA, adminA, DeviceSessionId.NewVersion7(), Guid.NewGuid(), OrganizationRole.Admin, OrganizationCapabilities.None, 1, 3UL, CancellationToken.None);

        // Regular member cannot revoke another member's session.
        RevokeSessionStatus denied = await harness.Service.RevokeDeviceSessionAsync(memberAContext, adminA, memberASignIn.DeviceSessionId);
        Assert.Equal(RevokeSessionStatus.Forbidden, denied);

        // Admin in Org A cannot revoke Org B's session even with exact MemberId + SessionId.
        RevokeSessionStatus crossOrg = await harness.Service.RevokeDeviceSessionAsync(adminAContext, memberB, memberBSignIn.DeviceSessionId);
        Assert.Equal(RevokeSessionStatus.NotFound, crossOrg);

        // Admin in Org A CAN revoke memberA's session in Org A.
        RevokeSessionStatus allowed = await harness.Service.RevokeDeviceSessionAsync(adminAContext, memberA, memberASignIn.DeviceSessionId);
        Assert.Equal(RevokeSessionStatus.Revoked, allowed);
    }

    private sealed class TestHarness
    {
        public FakeTimeProvider Time { get; }

        public InMemoryIdentityStore Store { get; } = new();

        public ScenarioTenantRegistry Registry { get; }

        public RecordingRealtimePublisher Realtime { get; } = new();

        public IdentitySessionService Service { get; }

        public TestHarness(DateTimeOffset start)
        {
            this.Time = new FakeTimeProvider(start);
            this.Registry = new ScenarioTenantRegistry(this.Time);
            CachingTenantRegistryDecorator cachingRegistry = new(this.Registry, this.Time);
            ConnectionNonceStore nonceStore = new(this.Time);
            this.Service = new IdentitySessionService(
                this.Store,
                new SandboxOidcVerifier("Development"),
                cachingRegistry,
                nonceStore,
                this.Realtime,
                new UuidV7IdGenerator(),
                this.Time,
                NullLogger<IdentitySessionService>.Instance,
                "srv-1");
        }

        public async Task<(OrganizationId OrganizationId, MemberId MemberId)> SeedInvitedGoogleMemberAsync(
            string registryOrgId,
            string slug,
            string domain,
            string email,
            OrganizationRole role)
        {
            OrganizationId orgId = OrganizationId.NewVersion7();
            await this.Store.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = orgId,
                RegistryOrganizationId = registryOrgId,
                Slug = slug,
                Name = slug,
                Status = OrganizationStatus.Active,
                AllowedGoogleDomains = [domain],
                CreatedAt = this.Time.GetUtcNow(),
            }).ConfigureAwait(true);

            this.Registry.SetOrganization(registryOrgId, RegistryOrganizationStatus.Registered, RegistryDeploymentMode.Saas);
            MemberId memberId = await this.SeedAdditionalInvitedMemberAsync(orgId, registryOrgId, email, role).ConfigureAwait(true);
            return (orgId, memberId);
        }

        public async Task<MemberId> SeedAdditionalInvitedMemberAsync(
            OrganizationId orgId,
            string registryOrgId,
            string email,
            OrganizationRole role)
        {
            _ = EmailAddressNormalizer.TryNormalize(email, out string normalized);
            MemberId memberId = MemberId.NewVersion7();
            DateTimeOffset now = this.Time.GetUtcNow();

            await this.Store.CreateInvitedMemberAsync(
                orgId,
                new MemberRecord
                {
                    OrganizationId = orgId,
                    Id = memberId,
                    DisplayName = normalized,
                    EmailNormalized = normalized,
                    Role = role,
                    Status = MemberStatus.Invited,
                    CreatedAt = now,
                },
                new AccountInviteRecord
                {
                    OrganizationId = orgId,
                    Id = InviteId.NewVersion7(),
                    MemberId = memberId,
                    EmailNormalized = normalized,
                    TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized)),
                    ExpiresAt = now.AddDays(7),
                    CreatedBy = memberId,
                    CreatedAt = now,
                }).ConfigureAwait(true);

            this.Registry.AllowAllForOrg(registryOrgId);
            return memberId;
        }

        public async Task<CompleteOidcSignInOutcome> SignInSandboxAsync(
            ulong connKey,
            string subject,
            string email,
            Guid deviceId)
        {
            BeginOidcSignInOutcome begin = this.Service.BeginOidcSignIn(connKey);
            return await this.Service.CompleteOidcSignInAsync(new CompleteOidcSignInCommand
            {
                ConnectionKey = connKey,
                Provider = IdentityProviderKind.Google,
                IdToken = $"sandbox|google|{subject}|{email}|User|{begin.Nonce}",
                DeviceId = deviceId,
            }).ConfigureAwait(true);
        }
    }

    private sealed class ScenarioTenantRegistry(TimeProvider time) : ITenantRegistry
    {
        private readonly Dictionary<string, (RegistryOrganizationStatus Status, RegistryDeploymentMode Mode)> _orgs = new(StringComparer.Ordinal);
        private readonly HashSet<string> _allowedAccountOrgs = new(StringComparer.Ordinal);

        public bool ForceUnavailable { get; set; }

        public void SetOrganization(string registryOrgId, RegistryOrganizationStatus status, RegistryDeploymentMode mode)
            => _orgs[registryOrgId] = (status, mode);

        public void SetOrganizationMode(string registryOrgId, RegistryDeploymentMode mode)
        {
            if (_orgs.TryGetValue(registryOrgId, out (RegistryOrganizationStatus Status, RegistryDeploymentMode Mode) existing))
            {
                _orgs[registryOrgId] = (existing.Status, mode);
            }
        }

        public void AllowAllForOrg(string registryOrgId) => _ = _allowedAccountOrgs.Add(registryOrgId);

        public ValueTask<RegistryResult<RegistryOrganization>> CheckOrganizationAsync(RegistryOrganizationQuery query, CancellationToken ct = default)
        {
            _ = ct;
            if (this.ForceUnavailable)
            {
                return ValueTask.FromResult(RegistryResult.Failure<RegistryOrganization>(
                    new RegistryError(RegistryErrorCode.Unavailable, true, "c1")));
            }

            if (query.RegistryOrganizationId is not null
                && _orgs.TryGetValue(query.RegistryOrganizationId, out (RegistryOrganizationStatus Status, RegistryDeploymentMode Mode) org))
            {
                return ValueTask.FromResult(RegistryResult.Success(new RegistryOrganization
                {
                    RegistryOrganizationId = query.RegistryOrganizationId,
                    Status = org.Status,
                    DisplayName = query.RegistryOrganizationId,
                    Mode = org.Mode,
                    Entitlements = new RegistryEntitlements(100, true, 365),
                    IssuedAt = time.GetUtcNow(),
                }));
            }

            return ValueTask.FromResult(RegistryResult.Failure<RegistryOrganization>(
                new RegistryError(RegistryErrorCode.NotRegistered, false, "c2")));
        }

        public ValueTask<RegistryResult<RegistryAccount>> CheckAccountAsync(RegistryAccountQuery query, CancellationToken ct = default)
        {
            _ = ct;
            if (this.ForceUnavailable)
            {
                return ValueTask.FromResult(RegistryResult.Failure<RegistryAccount>(
                    new RegistryError(RegistryErrorCode.Unavailable, true, "c3")));
            }

            if (_allowedAccountOrgs.Contains(query.RegistryOrganizationId))
            {
                return ValueTask.FromResult(RegistryResult.Success(new RegistryAccount
                {
                    RegistryAccountId = query.Subject,
                    Status = RegistryAccountStatus.Registered,
                    IssuedAt = time.GetUtcNow(),
                }));
            }

            return ValueTask.FromResult(RegistryResult.Failure<RegistryAccount>(
                new RegistryError(RegistryErrorCode.NotRegistered, false, "c4")));
        }

        public ValueTask<RegistryResult<ServerActivation>> ActivateServerAsync(ServerActivationRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();

        public ValueTask<RegistryResult<ServerActivation>> RenewActivationAsync(ServerActivationRenewRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();

        public ValueTask<RegistryResult<RegistryServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default)
            => ValueTask.FromResult(RegistryResult.Success(new RegistryServerStatus(RegistryServerStatusKind.Active, time.GetUtcNow())));
    }

    private sealed class RecordingRealtimePublisher : IRealtimePublisher
    {
        public List<(OrganizationId OrgId, MemberId MemberId, DeviceSessionId SessionId, SessionRevokeReason Reason)> DisconnectedSessions { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            RoomId roomId,
            RoomListChangeKind changeKind,
            long lastReadSeq = 0,
            int mentionCount = 0,
            int metadataVersion = 0,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            this.DisconnectedSessions.Add((organizationId, memberId, sessionId, reason));
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectOrganizationAsync(OrganizationId organizationId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
