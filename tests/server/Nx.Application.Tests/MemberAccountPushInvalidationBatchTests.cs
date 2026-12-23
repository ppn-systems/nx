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
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Application.Push;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Push;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class MemberAccountPushInvalidationBatchTests
{
    private readonly InMemoryPushDeviceRegistry _inner = new();
    private readonly CountingPushRegistry _registry;
    private readonly PushDeviceService _push;

    public MemberAccountPushInvalidationBatchTests()
    {
        _registry = new CountingPushRegistry(_inner);
        _push = new PushDeviceService(_registry);
    }

    [Fact]
    public async Task ChangeOwnPassword_RevokeOthers_InvalidatesAllOtherSessionDevicesInOneBatchedCall()
    {
        Harness h = await this.ArrangeAsync(sessions: 3);

        (OpStatus status, _) = await h.ChangeAsync(revokeOthers: true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, _registry.BatchCalls);
        Assert.Equal(0, _registry.PerSessionCalls);
        HashSet<DeviceSessionId> argument = [.. _registry.BatchArguments[0]];
        Assert.Equal(2, _registry.BatchArguments[0].Count);
        Assert.True(argument.SetEquals([h.Sessions[1].DeviceSessionId, h.Sessions[2].DeviceSessionId]));
    }

    [Fact]
    public async Task ChangeOwnPassword_RevokeOthers_KeepsCurrentSessionDevice()
    {
        Harness h = await this.ArrangeAsync(sessions: 3);

        (OpStatus status, _) = await h.ChangeAsync(revokeOthers: true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.DoesNotContain(h.Sessions[0].DeviceSessionId, _registry.BatchArguments[0]);
        PushDeviceRecord remaining = Assert.Single(_inner.Active(h.Sessions[0].OrganizationId, h.Sessions[0].MemberId));
        Assert.Equal("token-0", remaining.Token);
        Assert.Equal(3, _inner.Rows.Count);
    }

    [Fact]
    public async Task ChangeOwnPassword_NoOtherSessions_DoesNotCallRegistry()
    {
        Harness h = await this.ArrangeAsync(sessions: 1);

        (OpStatus status, _) = await h.ChangeAsync(revokeOthers: true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(0, _registry.BatchCalls);
        Assert.Equal(0, _registry.PerSessionCalls);
    }

    [Fact]
    public async Task ChangeOwnPassword_WithoutRevokeOtherSessions_DoesNotCallRegistry()
    {
        Harness h = await this.ArrangeAsync(sessions: 3);

        (OpStatus status, _) = await h.ChangeAsync(revokeOthers: false);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(0, _registry.BatchCalls);
        Assert.Equal(0, _registry.PerSessionCalls);
        Assert.Equal(3, _inner.Active(h.Sessions[0].OrganizationId, h.Sessions[0].MemberId).Count);
    }

    [Fact]
    public async Task InMemoryRegistry_BatchInvalidation_IsOrganizationScopedAndEmptyIsNoOp()
    {
        InMemoryPushDeviceRegistry registry = new();
        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        MemberId memberA = MemberId.NewVersion7();
        MemberId memberB = MemberId.NewVersion7();
        DeviceSessionId shared = DeviceSessionId.NewVersion7();
        _ = await registry.UpsertDeviceAsync(NewDevice(organizationA, memberA, "a", shared));
        _ = await registry.UpsertDeviceAsync(NewDevice(organizationB, memberB, "b", shared));

        Assert.Equal(0, await registry.InvalidateDevicesForSessionsAsync(organizationA, []));
        Assert.Equal(0, await registry.InvalidateDevicesForSessionsAsync(organizationA, [DeviceSessionId.NewVersion7()]));
        _ = Assert.Single(registry.Active(organizationA, memberA));

        Assert.Equal(1, await registry.InvalidateDevicesForSessionsAsync(organizationA, [shared]));

        Assert.Empty(registry.Active(organizationA, memberA));
        _ = Assert.Single(registry.Active(organizationB, memberB));
        Assert.Equal(2, registry.Rows.Count);
    }

    private static PushDeviceRecord NewDevice(OrganizationId organization, MemberId member, string token, DeviceSessionId session) => new()
    {
        Id = Guid.CreateVersion7(),
        OrganizationId = organization,
        MemberId = member,
        Provider = PushProvider.Fcm,
        Platform = PushPlatform.Android,
        Token = token,
        AppId = "com.nx.chat",
        DeviceSessionId = session.Value,
    };

    private async Task<Harness> ArrangeAsync(int sessions)
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        InMemoryIdentityStore store = new();
        IRealtimePublisher realtime = Substitute.For<IRealtimePublisher>();
        MemberAccountService accounts = new(store, store, store, store, realtime, time, new InMemoryStorageObjectStore(), _registry, store);
        IdentitySessionService identity = new(
            store,
            store,
            store,
            new ConnectionAuthThrottle(),
            new MemberPermissionResolver(store, store, store, realtime, time),
            realtime,
            time,
            NullLogger<IdentitySessionService>.Instance,
            _registry, store);
        _ = await new ServerBootstrapService(store, store, store, store, time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "push-organization",
            OrganizationName = "Push Organization",
            OwnerEmail = "owner@push.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Test-Password-123!",
        }).ConfigureAwait(true);

        List<SignInWithPasswordOutcome> outcomes = [];
        for (int i = 0; i < sessions; i++)
        {
            outcomes.Add(await identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
            {
                ConnectionKey = (ulong)(i + 1),
                OrganizationSlug = "push-organization",
                Email = "owner@push.vn",
                Password = "Test-Password-123!",
                DeviceId = Guid.NewGuid(),
                DeviceName = "Test",
            }).ConfigureAwait(true));
        }

        EffectivePermissionSet ownerPermissions = EffectivePermissionSet.FromDefinitions(
            [.. SystemRoleCatalog.CreateSystemRoles(outcomes[0].OrganizationId, time.GetUtcNow()).Where(r => r.Slug == SystemRoleCatalog.OwnerSlug)]);
        for (int i = 0; i < outcomes.Count; i++)
        {
            RequestContext ctx = Context(outcomes[i], ownerPermissions);
            _ = await _push.RegisterAsync(ctx, new RegisterPushDeviceCommand
            {
                Provider = PushProvider.Fcm,
                Platform = PushPlatform.Android,
                Token = "token-" + i,
                AppId = "com.nx.chat",
            }).ConfigureAwait(true);
        }

        return new Harness(accounts, outcomes, Context(outcomes[0], ownerPermissions));
    }

    private static RequestContext Context(SignInWithPasswordOutcome outcome, EffectivePermissionSet permissions) => new(
        outcome.OrganizationId,
        outcome.MemberId,
        outcome.DeviceSessionId,
        Guid.NewGuid(),
        OrganizationRole.Member,
        OrganizationCapabilities.None,
        permissions,
        1,
        1UL,
        CancellationToken.None);

    private sealed class Harness(MemberAccountService accounts, IReadOnlyList<SignInWithPasswordOutcome> sessions, RequestContext current)
    {
        public IReadOnlyList<SignInWithPasswordOutcome> Sessions { get; } = sessions;

        public Task<PasswordWriteOutcome> ChangeAsync(bool revokeOthers)
            => accounts.ChangeOwnPasswordAsync(
                current,
                new ChangeOwnPasswordCommand
                {
                    CurrentPassword = "Test-Password-123!",
                    NewPassword = "New-Password-456!",
                    RevokeOtherSessions = revokeOthers,
                });
    }

    private sealed class CountingPushRegistry(InMemoryPushDeviceRegistry inner) : IPushDeviceRegistry
    {
        public int BatchCalls { get; private set; }

        public int PerSessionCalls { get; private set; }

        public List<IReadOnlyList<DeviceSessionId>> BatchArguments { get; } = [];

        public Task<PushDeviceRecord> UpsertDeviceAsync(PushDeviceRecord device, CancellationToken ct = default)
            => inner.UpsertDeviceAsync(device, ct);

        public Task<int> InvalidateDevicesForSessionAsync(OrganizationId organizationId, Guid deviceSessionId, CancellationToken ct = default)
        {
            this.PerSessionCalls++;
            return inner.InvalidateDevicesForSessionAsync(organizationId, deviceSessionId, ct);
        }

        public Task<int> InvalidateDevicesForSessionsAsync(OrganizationId organizationId, IReadOnlyCollection<DeviceSessionId> deviceSessionIds, CancellationToken ct = default)
        {
            this.BatchCalls++;
            this.BatchArguments.Add([.. deviceSessionIds]);
            return inner.InvalidateDevicesForSessionsAsync(organizationId, deviceSessionIds, ct);
        }

        public Task<int> InvalidateDevicesForMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => inner.InvalidateDevicesForMemberAsync(organizationId, memberId, ct);

        public Task<bool> InvalidateOwnedDeviceAsync(OrganizationId organizationId, MemberId memberId, Guid deviceId, CancellationToken ct = default)
            => inner.InvalidateOwnedDeviceAsync(organizationId, memberId, deviceId, ct);

        public Task<int> TrimActiveDevicesAsync(OrganizationId organizationId, MemberId memberId, int maxActive, CancellationToken ct = default)
            => inner.TrimActiveDevicesAsync(organizationId, memberId, maxActive, ct);
    }
}
