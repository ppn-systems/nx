// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using NSubstitute;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Sessions;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

/// <summary>What a sign-in does when the store refuses its write because the member changed.</summary>
public sealed class SignInRefusedWriteTests
{
    private const string Password = "Test-Password-123!";

    private readonly InMemoryIdentityStore _store = new();
    private readonly IDeviceSessionStore _sessions = Substitute.For<IDeviceSessionStore>();

    [Fact]
    public async Task RefusedOnce_IsJudgedAgainAndSucceeds()
    {
        _ = this.Write().Returns(
            static _ => Task.FromResult<PasswordSignInWrite?>(null),
            static call => Task.FromResult<PasswordSignInWrite?>(new PasswordSignInWrite(call.ArgAt<DeviceSessionRecord>(2), [])));

        SignInWithPasswordOutcome outcome = await this.SignInAsync().ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        _ = await _sessions.Received(2).CompletePasswordSignInAsync(
            Arg.Any<OrganizationId>(), Arg.Any<MemberRecord>(), Arg.Any<DeviceSessionRecord>(), Arg.Any<AuditLogEntry>(), Arg.Any<IReadOnlyList<DeviceSessionId>>(), Arg.Any<Func<DeviceSessionId, AuditLogEntry>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task RefusedEveryTime_AsksTheCallerToTryLaterAndGivesNoToken()
    {
        _ = this.Write().Returns(Task.FromResult<PasswordSignInWrite?>(null));

        SignInWithPasswordOutcome outcome = await this.SignInAsync().ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.RateLimited, outcome.Failure);
        Assert.True(string.IsNullOrEmpty(outcome.SessionToken));
    }

    [Fact]
    public async Task Refused_KeepsTheFailedAttemptCounters()
    {
        _ = this.Write().Returns(Task.FromResult<PasswordSignInWrite?>(null));
        IdentitySessionService identity = await this.SeedAsync().ConfigureAwait(true);
        for (int i = 1; i < ConnectionAuthThrottle.MaxFailedAttemptsPerAccount; i++)
        {
            _ = await SignInAsync(identity, "wrong-password").ConfigureAwait(true);
        }

        _ = await SignInAsync(identity, Password).ConfigureAwait(true);
        SignInWithPasswordOutcome nextFailure = await SignInAsync(identity, "wrong-password").ConfigureAwait(true);

        // One more wrong password reaches both limits only if the refused sign-in cleared neither counter.
        Assert.True(nextFailure.ShouldDisconnect);
        Assert.Contains(_store.AuditEntriesSnapshot(), static entry => entry.Action == AuditAction.SignInLockedOut);
    }

    private Task<PasswordSignInWrite?> Write()
        => _sessions.CompletePasswordSignInAsync(
            Arg.Any<OrganizationId>(), Arg.Any<MemberRecord>(), Arg.Any<DeviceSessionRecord>(), Arg.Any<AuditLogEntry>(), Arg.Any<IReadOnlyList<DeviceSessionId>>(), Arg.Any<Func<DeviceSessionId, AuditLogEntry>>(), Arg.Any<CancellationToken>());

    private async Task<SignInWithPasswordOutcome> SignInAsync()
        => await SignInAsync(await this.SeedAsync().ConfigureAwait(false), Password).ConfigureAwait(false);

    private static Task<SignInWithPasswordOutcome> SignInAsync(IdentitySessionService identity, string password)
        => identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1,
            OrganizationSlug = "refused",
            Email = "member@x.vn",
            Password = password,
            DeviceId = Guid.NewGuid(),
        });

    private async Task<IdentitySessionService> SeedAsync()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        await _store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = "refused",
            Name = "refused",
            Status = OrganizationStatus.Active,
            CreatedAt = time.GetUtcNow(),
        }).ConfigureAwait(false);
        await _store.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = "member@x.vn",
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = time.GetUtcNow(),
            },
            [],
            AuditLogEntry.Create(organization, member, AuditAction.MemberProvisioned, time.GetUtcNow(), targetMemberId: member)).ConfigureAwait(false);

        ISessionRealtimeControl realtime = Substitute.For<ISessionRealtimeControl>();
        IdentitySessionService identity = new(
            _store,
            _store,
            _sessions,
            new ConnectionAuthThrottle(),
            new MemberPermissionResolver(_store, _store, _store, realtime, time),
            realtime,
            time,
            NullLogger<IdentitySessionService>.Instance,
            new InMemoryPushDeviceRegistry(),
            _store);

        return identity;
    }
}
