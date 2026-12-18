// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Application.Omnichannel.Inbox;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Service/domain-level input caps for client-supplied strings and id lists (no containers).</summary>
public sealed class InputCapsServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat = new();
    private readonly IRealtimePublisher _realtime = Substitute.For<IRealtimePublisher>();
    private readonly ChatRoomService _service;
    private readonly ConversationLabelService _labels;

    private readonly OrganizationId _orgA = OrganizationId.NewVersion7();
    private readonly OrganizationId _orgB = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _mallory = MemberId.NewVersion7();

    public InputCapsServiceTests()
    {
        _service = ChatRoomServiceComposer.Create(_chat, _identity, _realtime, _time);
        _labels = new ConversationLabelService(_chat, _identity, _realtime, _time);
        this.SeedMember(_orgA, _alice);
        this.SeedMember(_orgB, _mallory);
    }

    // ---- Email -------------------------------------------------------------------------------------------------

    [Fact]
    public void EmailAddressNormalizer_EmailOf254Chars_IsAccepted()
    {
        string email = new string('a', 254 - 12) + "@example.com";
        Assert.True(EmailAddressNormalizer.TryNormalize(email, out string normalized));
        Assert.Equal(254, normalized.Length);
    }

    [Fact]
    public void EmailAddressNormalizer_EmailOf255Chars_IsRejected()
    {
        string email = new string('a', 255 - 12) + "@example.com";
        Assert.False(EmailAddressNormalizer.TryNormalize(email, out string normalized));
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public async Task SignInWithPasswordAsync_Email255Chars_ReturnsInvalidRequest()
    {
        InMemoryIdentityStore store = new();
        IRealtimePublisher realtime = Substitute.For<IRealtimePublisher>();
        OrganizationRbacService rbac = new(store, store, new MemberPermissionResolver(store, store, realtime, _time), realtime, _time);
        IdentitySessionService service = new(
            store,
            store,
            store,
            new MemberAccountService(store, store, store, store, realtime, _time),
            new ConnectionAuthThrottle(),
            rbac,
            realtime,
            _time,
            NullLogger<IdentitySessionService>.Instance);

        SignInWithPasswordOutcome outcome = await service.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1,
            OrganizationSlug = "org",
            Email = new string('a', 255 - 12) + "@example.com",
            Password = "Test-Password-123!",
            DeviceId = Guid.NewGuid(),
        }).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(IdentityAuthFailure.InvalidRequest, outcome.Failure);
    }

    // ---- Chat member lists -------------------------------------------------------------------------------------

    [Fact]
    public async Task CreateChannelAsync_InitialMemberIds200_IsAccepted()
    {
        List<MemberId> ids = this.SeedMembers(_orgA, 200);
        OpenRoomResult result = await _service
            .CreateChannelAsync(Ctx(_orgA, _alice), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "cap-200", InitialMemberIds = ids })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, result.Status);
    }

    [Fact]
    public async Task CreateChannelAsync_InitialMemberIds201_ReturnsInvalidAndCreatesNoRoom()
    {
        List<MemberId> ids = this.SeedMembers(_orgA, 201);
        OpenRoomResult result = await _service
            .CreateChannelAsync(Ctx(_orgA, _alice), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "cap-201", InitialMemberIds = ids })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.True(result.RoomId.IsEmpty);
    }

    [Fact]
    public async Task AddRoomMembersAsync_MemberIds200_IsAccepted()
    {
        RoomId room = await this.CreateRoomAsync(_orgA, _alice).ConfigureAwait(true);
        List<MemberId> ids = this.SeedMembers(_orgA, 200);
        Assert.Equal(OpStatus.Ok, await _service.AddRoomMembersAsync(Ctx(_orgA, _alice), room, ids).ConfigureAwait(true));
    }

    [Fact]
    public async Task AddRoomMembersAsync_MemberIds201_ReturnsInvalid()
    {
        RoomId room = await this.CreateRoomAsync(_orgA, _alice).ConfigureAwait(true);
        List<MemberId> ids = this.SeedMembers(_orgA, 201);
        Assert.Equal(OpStatus.Invalid, await _service.AddRoomMembersAsync(Ctx(_orgA, _alice), room, ids).ConfigureAwait(true));
    }

    [Fact]
    public async Task AddRoomMembersAsync_AsOtherOrganization_CapDoesNotDependOnOrLeakTheOtherTenant()
    {
        RoomId roomA = await this.CreateRoomAsync(_orgA, _alice).ConfigureAwait(true);
        RoomId roomB = await this.CreateRoomAsync(_orgB, _mallory).ConfigureAwait(true);
        List<MemberId> over = this.SeedMembers(_orgB, 201);
        List<MemberId> atLimit = this.SeedMembers(_orgB, 200);

        // Over limit inside B's own room: same Invalid as for A.
        Assert.Equal(OpStatus.Invalid, await _service.AddRoomMembersAsync(Ctx(_orgB, _mallory), roomB, over).ConfigureAwait(true));

        // At-limit call against A's room as B: unchanged denial (room invisible to B), never Ok.
        Assert.Equal(OpStatus.NotFound, await _service.AddRoomMembersAsync(Ctx(_orgB, _mallory), roomA, atLimit).ConfigureAwait(true));
    }

    // ---- Search text -------------------------------------------------------------------------------------------

    [Fact]
    public async Task SearchRoomMessagesAsync_Query200Chars_IsAccepted()
    {
        RoomId room = await this.CreateRoomAsync(_orgA, _alice).ConfigureAwait(true);
        (OpStatus status, _) = await _service
            .SearchRoomMessagesAsync(Ctx(_orgA, _alice), room, new string('a', 200), null, null, null, 20)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task SearchRoomMessagesAsync_Query200CharsPaddedWithSpaces_IsAccepted()
    {
        RoomId room = await this.CreateRoomAsync(_orgA, _alice).ConfigureAwait(true);
        string padded = "  " + new string('a', 200) + new string(' ', 98);
        (OpStatus status, _) = await _service
            .SearchRoomMessagesAsync(Ctx(_orgA, _alice), room, padded, null, null, null, 20)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task SearchRoomMessagesAsync_Query201Chars_ReturnsInvalidAndNoRows()
    {
        RoomId room = await this.CreateRoomAsync(_orgA, _alice).ConfigureAwait(true);
        (OpStatus status, IReadOnlyList<MessageRecord> rows) = await _service
            .SearchRoomMessagesAsync(Ctx(_orgA, _alice), room, new string('a', 201), null, null, null, 20)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(rows);
    }

    // ---- Labels ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task SetRoomLabelsAsync_32LabelIds_IsAccepted()
    {
        RoomId room = await this.CreateRoomAsync(_orgA, _alice).ConfigureAwait(true);
        List<LabelId> ids = await this.CreateLabelsAsync(32).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _labels.SetRoomLabelsAsync(Ctx(_orgA, _alice), room, ids).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomLabelsAsync_33LabelIds_ReturnsInvalid()
    {
        RoomId room = await this.CreateRoomAsync(_orgA, _alice).ConfigureAwait(true);
        List<LabelId> ids = [.. Enumerable.Range(0, 33).Select(static _ => LabelId.NewVersion7())];
        Assert.Equal(OpStatus.Invalid, await _labels.SetRoomLabelsAsync(Ctx(_orgA, _alice), room, ids).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertLabelAsync_RoomIds1000_IsAccepted()
    {
        List<RoomId> rooms = [.. Enumerable.Range(0, 1000).Select(static _ => RoomId.NewVersion7())];
        UpsertConversationLabelResult result = await _labels
            .UpsertLabelAsync(Ctx(_orgA, _alice), new UpsertConversationLabelCommand { Name = "big", RoomIds = rooms })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, result.Status);
    }

    [Fact]
    public async Task UpsertLabelAsync_RoomIds1001_ReturnsInvalid()
    {
        List<RoomId> rooms = [.. Enumerable.Range(0, 1001).Select(static _ => RoomId.NewVersion7())];
        UpsertConversationLabelResult result = await _labels
            .UpsertLabelAsync(Ctx(_orgA, _alice), new UpsertConversationLabelCommand { Name = "bigger", RoomIds = rooms })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Null(result.Label);
    }

    // ---- Omnichannel counts ------------------------------------------------------------------------------------

    [Fact]
    public async Task QueryAsync_States3_IsAccepted_And_States4_ReturnsInvalid()
    {
        InMemoryOmnichannelStore store = new();
        InMemoryRoutingStore routing = new(store, _time);
        InMemoryInboxQueryStore inbox = new(store);
        InMemoryIdentityStore identity = new();
        OrganizationId org = OrganizationId.NewVersion7();
        MemberId admin = MemberId.NewVersion7();
        await SeedProvisionedAsync(identity, org, admin, _time).ConfigureAwait(true);
        InboxService service = new(inbox, store, routing, identity, new RecordingOmnichannelRealtimeNotifier(), _time, NullLogger<InboxService>.Instance);
        RequestContext ctx = OmniCtx(org, admin, Permissions.OmnichannelConversationRead);

        InboxQuery three = new() { States = [ConversationState.Open, ConversationState.Pending, ConversationState.Resolved] };
        InboxQuery four = new() { States = [ConversationState.Open, ConversationState.Pending, ConversationState.Resolved, ConversationState.Open] };

        Assert.Equal(OpStatus.Ok, (await service.QueryAsync(ctx, three, 0, Guid.Empty, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.QueryAsync(ctx, four, 0, Guid.Empty, 10).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task SetSettingsAsync_WorkingDays28_IsAccepted_And_29_ReturnsInvalid()
    {
        InMemoryOmnichannelStore store = new();
        InMemoryRoutingStore routing = new(store, _time);
        InMemoryIdentityStore identity = new();
        RecordingOmnichannelRealtimeNotifier notifier = new();
        OrganizationId org = OrganizationId.NewVersion7();
        MemberId admin = MemberId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        await SeedProvisionedAsync(identity, org, admin, _time).ConfigureAwait(true);
        store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = admin,
            CreatedAt = s_now,
            UpdatedAt = s_now,
        });

        RoutingService service = RoutingServiceComposer.Create(store, routing, identity, notifier, Substitute.For<IAgentPresence>(), _time);
        RequestContext ctx = OmniCtx(org, admin, Permissions.OmnichannelChannelAccountManage, Permissions.OmnichannelConversationRead);

        SetRoutingSettingsCommand Command(int days) => new(
            new RoutingSettings
            {
                ChannelAccountId = account,
                Mode = RoutingMode.RoundRobin,
                OnlinePolicy = OnlinePolicy.IgnoreOnline,
                WorkingDays = [.. Enumerable.Range(0, days).Select(static i => new WorkingDay((byte)(i % 7), 480, 1020))],
            },
            [],
            false);

        Assert.Equal(OpStatus.Ok, await service.SetSettingsAsync(ctx, Command(28)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(ctx, Command(29)).ConfigureAwait(true));
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private async Task<RoomId> CreateRoomAsync(OrganizationId org, MemberId owner)
    {
        OpenRoomResult room = await _service
            .CreateChannelAsync(Ctx(org, owner), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = $"room-{Guid.NewGuid():N}"[..20] })
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, room.Status);
        return room.RoomId;
    }

    private async Task<List<LabelId>> CreateLabelsAsync(int count)
    {
        List<LabelId> ids = [];
        for (int i = 0; i < count; i++)
        {
            UpsertConversationLabelResult r = await _labels
                .UpsertLabelAsync(Ctx(_orgA, _alice), new UpsertConversationLabelCommand { Name = $"l{i}", RoomIds = [] })
                .ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, r.Status);
            ids.Add(r.Label!.Id);
        }

        return ids;
    }

    private List<MemberId> SeedMembers(OrganizationId org, int count)
    {
        List<MemberId> ids = new(count);
        for (int i = 0; i < count; i++)
        {
            MemberId id = MemberId.NewVersion7();
            this.SeedMember(org, id);
            ids.Add(id);
        }

        return ids;
    }

    private void SeedMember(OrganizationId org, MemberId member)
    {
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = org,
            Slug = $"slug-{org.Value:N}",
            Name = "Test Org",
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).GetAwaiter().GetResult();
        _identity.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = s_now,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = org,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).GetAwaiter().GetResult();
    }

    private static RequestContext Ctx(OrganizationId org, MemberId member)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(org, s_now);
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            org,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1,
            CancellationToken.None);
    }

    private static RequestContext OmniCtx(OrganizationId org, MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = org,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = org,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private static Task SeedProvisionedAsync(InMemoryIdentityStore identity, OrganizationId org, MemberId member, TimeProvider time)
        => identity.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = org,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = time.GetUtcNow(),
            });
}
