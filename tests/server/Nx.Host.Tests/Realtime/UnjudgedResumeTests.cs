// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Sessions;
using Nx.Handlers.Identity;
using Nx.Handlers.Session;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Host.Tests.Realtime;

/// <summary>A resume the journal cannot judge, over the real session service, so that token rotation is the real one.</summary>
// The resume handler takes the process-wide resume gate, which tests of this collection replace.
[Collection("NxHostWebSocket")]
public sealed class UnjudgedResumeTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly Guid _deviceId = Guid.NewGuid();
    private readonly List<AuthenticateSessionOutcome> _attempts = [];
    private readonly RealtimeTestKit _kit;
    private IdentitySessionService _real = null!;
    private SignInWithPasswordOutcome _signIn = null!;

    public UnjudgedResumeTests() => _kit = new RealtimeTestKit(new AuthenticationJournal(_time, maxEntries: 1));

    public async Task InitializeAsync()
    {
        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "journal-organization",
            OrganizationName = "Journal Organization",
            OwnerEmail = "owner@journal.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(false);
        ISessionRealtimeControl realtime = Substitute.For<ISessionRealtimeControl>();
        _real = new IdentitySessionService(
            _store,
            _store,
            _store,
            new ConnectionAuthThrottle(),
            new MemberPermissionResolver(_store, _store, _store, realtime, _time),
            realtime,
            _time,
            NullLogger<IdentitySessionService>.Instance,
            new InMemoryPushDeviceRegistry(),
            _store);
        _signIn = await _real.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1,
            OrganizationSlug = "journal-organization",
            Email = "owner@journal.vn",
            Password = "Owner-Password-123!",
            DeviceId = _deviceId,
            DeviceName = "Phone",
        }).ConfigureAwait(false);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task FirstAttemptUnjudged_IsAnsweredWithTheRotatedToken_WhichOutlivesTheOverlap()
    {
        (TestConnection connection, OpStatus status, string token) = await this.ResumeAsync(attempt =>
        {
            if (attempt == 1)
            {
                this.FillTheJournal();
            }

            return Task.CompletedTask;
        });

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out _));
        Assert.Equal(2, _attempts.Count);
        Assert.All(_attempts, a => Assert.Equal(token, a.RotatedSessionToken));

        _time.Advance(DeviceSessionRecord.RotationOverlapWindow + TimeSpan.FromSeconds(1));
        AuthenticateSessionOutcome later = await _real.AuthenticateSessionAsync(token, _deviceId);
        Assert.True(later.Succeeded);
        Assert.NotEmpty(later.RotatedSessionToken);
    }

    [Fact]
    public async Task UnjudgedResumeAfterALostReply_IsAnsweredWithTheCurrentToken()
    {
        AuthenticateSessionOutcome lost = await _real.AuthenticateSessionAsync(_signIn.SessionToken, _deviceId);
        _time.Advance(TimeSpan.FromSeconds(10));

        (_, OpStatus status, string token) = await this.ResumeAsync(attempt =>
        {
            if (attempt == 1)
            {
                this.FillTheJournal();
            }

            return Task.CompletedTask;
        });

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(2, _attempts.Count);
        Assert.Equal(lost.RotatedSessionToken, token);
    }

    [Fact]
    public async Task SessionRevokedBetweenTheAttempts_IsRefused()
    {
        (TestConnection connection, OpStatus status, string token) = await this.ResumeAsync(async attempt =>
        {
            if (attempt != 1)
            {
                return;
            }

            // Revoked after the first answer and before the second read; the full journal cannot tell of it.
            this.FillTheJournal();
            DateTimeOffset now = _time.GetUtcNow();
            AuditLogEntry audit = AuditLogEntry.Create(_signIn.OrganizationId, _signIn.MemberId, AuditAction.SessionRevoked, now);
            Assert.True(await _store.RevokeDeviceSessionAsync(_signIn.OrganizationId, _signIn.DeviceSessionId, null, SessionRevokeReason.AdminRevoked, now, audit).ConfigureAwait(false));
        });

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.Empty(token);
        Assert.False(_kit.Registry.TryGetPrincipal(connection.Id, out _));
        Assert.Equal(2, _attempts.Count);
        Assert.False(_attempts[1].Succeeded);
    }

    [Fact]
    public async Task BothAttemptsUnjudged_IsRateLimited_WithoutBindingOrToken()
    {
        (TestConnection connection, OpStatus status, string token) = await this.ResumeAsync(_ =>
        {
            this.FillTheJournal();
            return Task.CompletedTask;
        });

        Assert.Equal(OpStatus.RateLimited, status);
        Assert.Empty(token);
        Assert.False(_kit.Registry.TryGetPrincipal(connection.Id, out _));
        Assert.Equal(2, _attempts.Count);
    }

    // Two entries where one is kept: whatever began before them can no longer be judged.
    private void FillTheJournal()
    {
        for (int i = 0; i < 2; i++)
        {
            _kit.Registry.RecordRevocation(_signIn.OrganizationId, RealtimeIds.NewMember(), Nx.Domain.Identifiers.DeviceSessionId.NewVersion7(), SessionRevokeReason.AdminRevoked);
        }
    }

    // Resumes the signed-in token on a new connection; afterAttempt runs once the service has answered each attempt.
    private async Task<(TestConnection Connection, OpStatus Status, string Token)> ResumeAsync(Func<int, Task> afterAttempt)
    {
        IIdentitySessionService service = Substitute.For<IIdentitySessionService>();
        _ = service.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                AuthenticateSessionOutcome outcome = await _real.AuthenticateSessionAsync(call.ArgAt<string>(0), call.ArgAt<Guid>(1)).ConfigureAwait(false);
                _attempts.Add(outcome);
                await afterAttempt(_attempts.Count).ConfigureAwait(false);
                return outcome;
            });

        TestConnection connection = _kit.Connect(_signIn.OrganizationId, _signIn.MemberId);
        _kit.Registry.ClearPrincipal(connection.Id);

        (OpStatus Status, string Token) reply = default;
        IPacketSender sender = Substitute.For<IPacketSender>();
#pragma warning disable CA2012 // NSubstitute configuration, the ValueTask is never consumed.
        _ = sender.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(call =>
        {
            AuthenticateSessionReply sent = (AuthenticateSessionReply)call.Arg<IPacket>();
            reply = (sent.Status, sent.RotatedSessionToken ?? string.Empty);
            return ValueTask.CompletedTask;
        });
#pragma warning restore CA2012
        using AuthenticateSession packet = new() { SessionToken = _signIn.SessionToken, DeviceId = _deviceId };
        IPacketContext<AuthenticateSession> context = Substitute.For<IPacketContext<AuthenticateSession>>();
        _ = context.Packet.Returns(packet);
        _ = context.Connection.Returns(connection.Connection);
        _ = context.Sender.Returns(sender);

        await new IdentityHandlers(service, _kit.Registry, Substitute.For<IConnectionGroupMembership>()).HandleAuthenticateSessionAsync(context).ConfigureAwait(false);
        return (connection, reply.Status, reply.Token ?? string.Empty);
    }
}
