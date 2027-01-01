// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.Roles;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Host.Tests.Realtime;

/// <summary>A connection's permissions only move forward, however the notifications of two changes overlap.</summary>
public sealed class PermissionOrderTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    private readonly RealtimeTestKit _kit = new();
    private readonly OrganizationId _organization = RealtimeIds.NewOrganization();
    private readonly MemberId _member = RealtimeIds.NewMember();

    private SessionRealtimeControl Create()
        => new(_kit.Registry, new ConnectionGroupMembership(_kit.Hub, _kit.Groups, _kit.Registry));

    [Fact]
    public async Task SetWithALowerEpoch_ChangesNeitherPrincipalNorGroupsAndSendsNothing()
    {
        TestConnection connection = _kit.Connect(_organization, _member);
        SessionRealtimeControl control = this.Create();
        EffectivePermissionSet newer = RealtimeTestKit.Permissions(_organization, Permissions.ChatMessagePost);
        EffectivePermissionSet older = RealtimeTestKit.Permissions(_organization, Permissions.OmnichannelConversationRead);

        await control.NotifyMemberPermissionsChangedAsync(_organization, _member, newer, 5, CancellationToken.None);
        await control.NotifyMemberPermissionsChangedAsync(_organization, _member, older, 4, CancellationToken.None);

        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        Assert.Same(newer, principal!.Permissions);
        Assert.DoesNotContain(RealtimeIds.Omnichannel(_organization), _kit.Groups.AddedGroups(connection.Id));
        Assert.Equal([5], Epochs(connection));
    }

    [Fact]
    public async Task SetWithALowerEpoch_IsIgnoredByAConnectionBoundAfterTheNewerOne()
    {
        SessionRealtimeControl control = this.Create();
        EffectivePermissionSet older = RealtimeTestKit.Permissions(_organization, Permissions.OmnichannelConversationRead);
        await control.NotifyMemberPermissionsChangedAsync(
            _organization, _member, RealtimeTestKit.Permissions(_organization), 5, CancellationToken.None);
        TestConnection connection = _kit.Connect(_organization, _member);

        await control.NotifyMemberPermissionsChangedAsync(_organization, _member, older, 4, CancellationToken.None);

        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        Assert.NotSame(older, principal!.Permissions);
        Assert.Empty(connection.Received);
    }

    [Fact]
    public async Task NewerNotificationDuringAnOlderOnesGroupSync_EndsInTheNewerStateEverywhere()
    {
        TestConnection connection = _kit.Connect(_organization, _member);
        SessionRealtimeControl control = this.Create();
        (Task held, TaskCompletionSource release) = this.HoldFirstGroupAdd();
        Task older = control.NotifyMemberPermissionsChangedAsync(
            _organization,
            _member,
            RealtimeTestKit.Permissions(_organization, Permissions.OmnichannelConversationRead),
            4,
            CancellationToken.None);
        await held.WaitAsync(s_timeout);
        EffectivePermissionSet newer = RealtimeTestKit.Permissions(_organization);

        await control.NotifyMemberPermissionsChangedAsync(_organization, _member, newer, 5, CancellationToken.None);
        release.SetResult();
        await older.WaitAsync(s_timeout);

        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        Assert.Same(newer, principal!.Permissions);
        Assert.Empty(_kit.Groups.GetGroupMembers(RealtimeIds.Omnichannel(_organization)));
        Assert.Equal(5, Epochs(connection)[^1]);
    }

    [Fact]
    public async Task OlderNotificationCancelledAfterTheNewerOne_StillEndsInTheNewerState()
    {
        TestConnection connection = _kit.Connect(_organization, _member);
        SessionRealtimeControl control = this.Create();
        (Task held, TaskCompletionSource release) = this.HoldFirstGroupAdd();
        using CancellationTokenSource caller = new();
        Task older = control.NotifyMemberPermissionsChangedAsync(
            _organization,
            _member,
            RealtimeTestKit.Permissions(_organization, Permissions.OmnichannelConversationRead),
            4,
            caller.Token);
        await held.WaitAsync(s_timeout);
        await control.NotifyMemberPermissionsChangedAsync(
            _organization, _member, RealtimeTestKit.Permissions(_organization), 5, CancellationToken.None);

        // The older add lands after the newer set was applied, and the older caller goes away right after it.
        _kit.Groups.AfterAdd = _ => caller.Cancel();
        release.SetResult();
        await older.WaitAsync(s_timeout);

        Assert.Empty(_kit.Groups.GetGroupMembers(RealtimeIds.Omnichannel(_organization)));
        Assert.Equal(5, Epochs(connection)[^1]);
    }

    [Fact]
    public async Task RoleTakenFromALaterMemberWhileAnEarlierOneIsNotified_IsNotGivenBack()
    {
        TestPbkdf2Config.EnsureFastIterations();
        FakeTimeProvider time = new(s_now);
        InMemoryIdentityStore store = new();
        (OrganizationId organization, MemberId ownerId) = await new ServerBootstrapService(store, store, store, store, time)
            .BootstrapAsync(new BootstrapOrganizationCommand
            {
                OrganizationSlug = "order-organization",
                OrganizationName = "Order Organization",
                OwnerEmail = "owner@order.vn",
                OwnerDisplayName = "Owner",
                OwnerPassword = "Owner-Password-123!",
            });
        SessionRealtimeControl control = this.Create();
        MemberPermissionResolver resolver = new(store, store, store, control, time);
        OrganizationRbacService rbac = new(store, store, resolver, control, time);
        IReadOnlyList<OrganizationRoleDefinition> roles = await store.ListOrganizationRolesAsync(organization);
        RequestContext owner = new(
            organization,
            ownerId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([roles.Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)]),
            1,
            1UL,
            CancellationToken.None);
        // Small roles: the events stay under the size that is sent compressed. "desk" is of a higher tier than "base", so a
        // connection left at the older set's level is visible.
        foreach ((string slug, string permission) in new[] { ("base", Permissions.ChatMessagePost), ("desk", Permissions.OmnichannelConversationRead) })
        {
            UpsertOrganizationRoleOutcome upsert = await rbac.UpsertOrganizationRoleAsync(
                owner,
                new UpsertOrganizationRoleCommand { Slug = slug, DisplayName = slug, Priority = (short)(slug == "desk" ? 60 : 10), Permissions = [permission] });
            Assert.Equal(OpStatus.Ok, upsert.Status);
        }

        roles = await store.ListOrganizationRolesAsync(organization);
        MemberId first = await AddMemberAsync(store, organization, ownerId, "first@order.vn", roles);
        MemberId later = await AddMemberAsync(store, organization, ownerId, "later@order.vn", roles);
        TestConnection firstConnection = _kit.Connect(organization, first);
        TestConnection laterConnection = _kit.Connect(organization, later, Permissions.OmnichannelConversationRead);
        (Task held, TaskCompletionSource release) = this.HoldFirstGroupAdd();

        Task refresh = resolver.RefreshMembersPermissionsAsync(organization, [first, later]);
        await held.WaitAsync(s_timeout);
        Assert.Equal(OpStatus.Ok, await rbac.SetMemberRolesAsync(owner, later, ["base"]));
        release.SetResult();
        await refresh.WaitAsync(s_timeout);

        Assert.True(_kit.Registry.TryGetPrincipal(laterConnection.Id, out AuthenticatedPrincipal? principal));
        Assert.Equal(["base"], [.. principal!.Permissions.RoleSlugs]);
        Assert.Equal(principal.Permissions.AuthorityTier, laterConnection.Connection.Level);
        Assert.DoesNotContain(
            _kit.Groups.GetGroupMembers(RealtimeIds.Omnichannel(organization)),
            c => c.ConnectionId == laterConnection.Id);
        Assert.Equal(["base"], LastEvent(laterConnection).RoleSlugs);
        Assert.Equal(["base", "desk"], LastEvent(firstConnection).RoleSlugs.Order(StringComparer.Ordinal));
    }

    private static async Task<MemberId> AddMemberAsync(
        InMemoryIdentityStore store,
        OrganizationId organization,
        MemberId actor,
        string email,
        IReadOnlyList<OrganizationRoleDefinition> roles)
    {
        MemberId id = MemberId.NewVersion7();
        await store.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = id,
                DisplayName = email,
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [.. roles.Where(static r => r.Slug is "base" or "desk").Select(static r => new MemberRoleAssignment(r.Id, null))],
            AuditLogEntry.Create(organization, actor, AuditAction.MemberProvisioned, s_now, targetMemberId: id)).ConfigureAwait(false);
        return id;
    }

    // The first group add stays open until released; later ones pass.
    private (Task Held, TaskCompletionSource Release) HoldFirstGroupAdd()
    {
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int adds = 0;
        _kit.Groups.BeforeAdd = _ =>
        {
            if (Interlocked.Increment(ref adds) != 1)
            {
                return Task.CompletedTask;
            }

            held.SetResult();
            return release.Task;
        };
        return (held.Task, release);
    }

    private static List<int> Epochs(TestConnection connection)
        => [.. Events(connection).Select(static e => e.PermissionEpoch)];

    private static (int PermissionEpoch, string[] RoleSlugs) LastEvent(TestConnection connection) => Events(connection)[^1];

    private static List<(int PermissionEpoch, string[] RoleSlugs)> Events(TestConnection connection)
    {
        List<(int PermissionEpoch, string[] RoleSlugs)> events = [];
        foreach (SentPacket packet in connection.Received.Where(static p => p.OpCode == MemberPermissionsChangedEvent.StaticOpCode))
        {
            MemberPermissionsChangedEvent read = MemberPermissionsChangedEvent.Deserialize(packet.Bytes);
            events.Add((read.PermissionEpoch, [.. read.RoleSlugs]));
        }

        return events;
    }
}
