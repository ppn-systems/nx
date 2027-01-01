// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Sessions;
using Nx.Handlers.Session;
using Nx.Host.Sessions;
using Nx.Host.Tests.Realtime;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Host.Tests.Sessions;

/// <summary>An open connection keeps its device session alive and ends with it.</summary>
public sealed class OpenSessionPassTests
{
    private static readonly DateTimeOffset s_start = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_start);
    private readonly InMemoryIdentityStore _store = new();
    private readonly RealtimeTestKit _kit = new();

    private OpenSessionPass Pass(IDeviceSessionStore? store = null)
        => new(_store, store ?? _store, new OpenSessionConnections(_kit.Registry), _time, NullLogger.Instance);

    private async Task<DeviceSessionRecord> SignInAsync(OrganizationId organization)
    {
        MemberId member = RealtimeIds.NewMember();
        await _store.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Test",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
            },
            [],
            this.Audit(organization, member)).ConfigureAwait(false);
        DeviceSessionRecord session = DeviceSessionRecord.CreateNew(
            organization, member, Guid.NewGuid(), "device", Guid.NewGuid().ToByteArray(), _time.GetUtcNow(), SignInRules.Default);
        MemberRecord stored = (await _store.GetMemberAsync(organization, member).ConfigureAwait(false))!;
        return (await _store.CompletePasswordSignInAsync(organization, stored, session, this.Audit(organization, member), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false))!.Session;
    }

    private AuditLogEntry Audit(OrganizationId organization, MemberId member)
        => AuditLogEntry.Create(organization, member, AuditAction.SessionRevoked, _time.GetUtcNow(), targetMemberId: member);

    private TestConnection Connect(DeviceSessionRecord session)
        => _kit.ConnectDevice(session.OrganizationId, session.MemberId, session.Id);

    private async Task<DeviceSessionRecord> ReadAsync(DeviceSessionRecord session)
        => (await _store.GetDeviceSessionAsync(session.OrganizationId, session.Id).ConfigureAwait(false))!;

    private async Task RunDailyAsync(int days)
    {
        OpenSessionPass pass = this.Pass();
        for (int day = 0; day < days; day++)
        {
            _time.Advance(TimeSpan.FromDays(1));
            await pass.RunOnceAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task OpenConnection_PastIdleLifetime_KeepsItsSession_AndIsClosedAtTheAbsoluteLifetime()
    {
        DeviceSessionRecord session = await this.SignInAsync(RealtimeIds.NewOrganization()).ConfigureAwait(true);
        TestConnection connection = this.Connect(session);

        await this.RunDailyAsync(45).ConfigureAwait(true);

        Assert.False((await this.ReadAsync(session).ConfigureAwait(true)).IsExpiredAt(_time.GetUtcNow(), SignInRules.Default));
        Assert.Empty(connection.Disconnects);

        await this.RunDailyAsync(44).ConfigureAwait(true);
        Assert.Empty(connection.Disconnects);
        Assert.Equal(session.AbsoluteExpiresAt, (await this.ReadAsync(session).ConfigureAwait(true)).IdleExpiresAt);

        await this.RunDailyAsync(1).ConfigureAwait(true);

        _ = Assert.Single(connection.Disconnects);
        Assert.False(_kit.Registry.TryGetPrincipal(connection.Id, out _));
        Assert.Empty(connection.Received);
    }

    [Fact]
    public async Task RevokedOrRemovedSession_ClosesAllItsConnections_AndNoOther()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        DeviceSessionRecord revoked = await this.SignInAsync(organization).ConfigureAwait(true);
        DeviceSessionRecord kept = await this.SignInAsync(organization).ConfigureAwait(true);
        TestConnection first = this.Connect(revoked);
        TestConnection second = this.Connect(revoked);
        TestConnection removed = _kit.Connect(organization, RealtimeIds.NewMember());
        TestConnection alive = this.Connect(kept);
        _ = await _store.RevokeDeviceSessionAsync(
            organization, revoked.Id, null, SessionRevokeReason.AdminRevoked, _time.GetUtcNow(), this.Audit(organization, revoked.MemberId)).ConfigureAwait(true);

        await this.Pass().RunOnceAsync().ConfigureAwait(true);

        _ = Assert.Single(first.Disconnects);
        _ = Assert.Single(second.Disconnects);
        _ = Assert.Single(removed.Disconnects);
        Assert.Empty(alive.Disconnects);
    }

    [Fact]
    public async Task RecentlyMovedExpiry_IsNotWritten()
    {
        DeviceSessionRecord session = await this.SignInAsync(RealtimeIds.NewOrganization()).ConfigureAwait(true);
        _ = this.Connect(session);
        _time.Advance(TimeSpan.FromHours(23));

        await this.Pass().RunOnceAsync().ConfigureAwait(true);

        DeviceSessionRecord row = await this.ReadAsync(session).ConfigureAwait(true);
        Assert.Equal((s_start, session.IdleExpiresAt), (row.LastSeenAt, row.IdleExpiresAt));
    }

    [Fact]
    public async Task OneStoreCallPerOrganization_EachSessionOnce_AndAFailureStaysInItsOrganization()
    {
        OrganizationId failing = RealtimeIds.NewOrganization();
        OrganizationId working = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        DeviceSessionId twice = DeviceSessionId.NewVersion7();
        TestConnection untouched = _kit.Connect(failing, RealtimeIds.NewMember());
        TestConnection closed = _kit.ConnectDevice(working, member, twice);
        _ = _kit.ConnectDevice(working, member, twice);
        _ = _kit.Connect(working, RealtimeIds.NewMember());
        IDeviceSessionStore store = Substitute.For<IDeviceSessionStore>();
        List<(OrganizationId Organization, int Sessions)> calls = [];
        _ = store.RenewOpenSessionsAsync(default, null!, default, default, default, default).ReturnsForAnyArgs(call =>
        {
            calls.Add((call.Arg<OrganizationId>(), call.Arg<IReadOnlyList<DeviceSessionId>>().Count));
            return call.Arg<OrganizationId>() == failing
                ? Task.FromException<IReadOnlyList<DeviceSessionId>>(new InvalidOperationException("down"))
                : Task.FromResult<IReadOnlyList<DeviceSessionId>>([]);
        });

        await this.Pass(store).RunOnceAsync().ConfigureAwait(true);

        Assert.Equal(
            new[] { (failing, 1), (working, 2) }.OrderBy(static c => c.Item2),
            calls.OrderBy(static c => c.Sessions));
        Assert.Empty(untouched.Disconnects);
        _ = Assert.Single(closed.Disconnects);
    }

    [Fact]
    public async Task ConnectionThatSignedInAgainDuringThePass_IsNotClosed()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        TestConnection connection = _kit.Connect(organization, RealtimeIds.NewMember());
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? old));
        DeviceSessionId next = DeviceSessionId.NewVersion7();
        IDeviceSessionStore store = Substitute.For<IDeviceSessionStore>();
        _ = store.RenewOpenSessionsAsync(default, null!, default, default, default, default).ReturnsForAnyArgs(_ =>
        {
            _kit.Registry.ClearPrincipal(connection.Id);
            _kit.Registry.BindPrincipal(connection.Connection, old! with { DeviceSessionId = next });
            return Task.FromResult<IReadOnlyList<DeviceSessionId>>([]);
        });

        await this.Pass(store).RunOnceAsync().ConfigureAwait(true);

        Assert.Empty(connection.Disconnects);
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? current));
        Assert.Equal(next, current!.DeviceSessionId);
    }

    [Fact]
    public async Task ConnectionSigningInWhileThePassWaitsForItsGate_IsNotClosed()
    {
        TestConnection connection = _kit.Connect(RealtimeIds.NewOrganization(), RealtimeIds.NewMember());
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? old));
        Assert.True(_kit.Registry.TryGetAuthGate(connection.Id, out SemaphoreSlim? gate));
        DeviceSessionId next = DeviceSessionId.NewVersion7();
        IDeviceSessionStore store = Substitute.For<IDeviceSessionStore>();
        _ = store.RenewOpenSessionsAsync(default, null!, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<DeviceSessionId>>([]));

        // A sign-in holds the gate while it replaces the principal.
        await gate!.WaitAsync().ConfigureAwait(true);
        Task run = this.Pass(store).RunOnceAsync();
        Assert.False(run.IsCompleted);
        Assert.Empty(connection.Disconnects);
        _kit.Registry.ClearPrincipal(connection.Id);
        _kit.Registry.BindPrincipal(connection.Connection, old! with { DeviceSessionId = next });
        _ = gate.Release();
        await run.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Empty(connection.Disconnects);
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? current));
        Assert.Equal(next, current!.DeviceSessionId);
    }

    [Fact]
    public void ClearingThePrincipalOfAnEndedSession_LeavesAConnectionSignedInToAnother()
    {
        TestConnection connection = _kit.Connect(RealtimeIds.NewOrganization(), RealtimeIds.NewMember());
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));

        Assert.False(_kit.Registry.TryClearPrincipal(connection.Id, DeviceSessionId.NewVersion7()));
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out _));
        Assert.True(_kit.Registry.TryClearPrincipal(connection.Id, principal!.DeviceSessionId));
        Assert.False(_kit.Registry.TryGetPrincipal(connection.Id, out _));
    }

    [Fact]
    public async Task Worker_RunsThePassOncePerInterval()
    {
        DeviceSessionRecord session = await this.SignInAsync(RealtimeIds.NewOrganization()).ConfigureAwait(true);
        TestConnection connection = this.Connect(session);
        _ = await _store.RevokeDeviceSessionAsync(
            session.OrganizationId, session.Id, null, SessionRevokeReason.AdminRevoked, _time.GetUtcNow(), this.Audit(session.OrganizationId, session.MemberId)).ConfigureAwait(true);
        TaskCompletionSource disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Connection.When(static c => c.Disconnect(Arg.Any<string>())).Do(_ => disconnected.TrySetResult());
        using CancellationTokenSource cts = new();

        Task run = new OpenSessionWorker(this.Pass(), _time).RunAsync(cts.Token);
        _time.Advance(OpenSessionPass.Interval - TimeSpan.FromSeconds(1));
        Assert.False(disconnected.Task.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));

        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
    }
}
