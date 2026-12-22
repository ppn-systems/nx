// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Pins the typing hot-path lookup counts and the per-organization receipts-setting cache semantics (TTL, invalidation, isolation).</summary>
public sealed class ChatReceiptsSettingCacheTests
{
    private static readonly TimeSpan s_ttl = TimeSpan.FromSeconds(30);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly IRoomStore _rooms;
    private readonly IRoomAccessStore _access;
    private readonly IMemberDirectoryReader _members;
    private readonly IOrganizationStore _organizations;
    private readonly RecordingNotifier _notifier = new();
    private readonly ChatReceiptsSettingCache _cache;
    private readonly RoomPresenceService _presence;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();

    public ChatReceiptsSettingCacheTests()
    {
        _chat = new InMemoryChatStore(_time);
        _rooms = Substitute.For<IRoomStore>();
        _access = Substitute.For<IRoomAccessStore>();
        _ = _rooms.GetRoomAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.GetRoomAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<CancellationToken>(2)));
        _ = _rooms.GetRoomMemberAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.GetRoomMemberAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<MemberId>(2), call.ArgAt<CancellationToken>(3)));
        _ = _access.GetRoomWithMembershipAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.GetRoomWithMembershipAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<MemberId>(2), call.ArgAt<CancellationToken>(3)));
        _members = Substitute.For<IMemberDirectoryReader>();
        _ = _members.GetMemberAsync(Arg.Any<OrganizationId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => _identity.GetMemberAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<MemberId>(1), call.ArgAt<CancellationToken>(2)));
        _organizations = Substitute.For<IOrganizationStore>();
        _ = _organizations.GetOrganizationAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>())
            .Returns(call => _identity.GetOrganizationAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<CancellationToken>(1)));
        _cache = new ChatReceiptsSettingCache(_organizations, _time, s_ttl);
        _presence = new RoomPresenceService(_rooms, _access, _members, _organizations, _notifier, _cache);
    }

    [Fact]
    public async Task SetTyping_FirstCall_PerformsExactlyThreeStoreLookups()
    {
        (RoomId room, MemberId caller) = this.SeedRoom();

        OpStatus status = await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await _members.Received(1).GetMemberAsync(_organization, caller, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _access.Received(1).GetRoomWithMembershipAsync(_organization, room, caller, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomMemberAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _organizations.Received(1).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SetTyping_SteadyState_PerformsExactlyTwoStoreLookupsPerKeystroke()
    {
        (RoomId room, MemberId caller) = this.SeedRoom();
        _ = await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true);

        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(OpStatus.Ok, await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true));
        }

        _ = await _members.Received(11).GetMemberAsync(_organization, caller, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _access.Received(11).GetRoomWithMembershipAsync(_organization, room, caller, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomMemberAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _organizations.Received(1).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(11, _notifier.Typings);
    }

    [Fact]
    public async Task SetTyping_ReceiptsDisabledThroughSettingsService_IsObservedImmediately()
    {
        (RoomId room, MemberId caller) = this.SeedRoom();
        OrganizationSettingsService settings = new(_identity, _time, _cache);
        RequestContext admin = OrganizationUnitHarness.ContextWithPermissions(_organization, caller, Permissions.OrganizationSettingsManage);

        Assert.Equal(OpStatus.Ok, await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true));
        Assert.Equal(1, _notifier.Typings);

        Assert.Equal(OpStatus.Ok, await settings.SetChatReceiptsEnabledAsync(admin, false).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true));
        Assert.Equal(1, _notifier.Typings);

        Assert.Equal(OpStatus.Ok, await settings.SetChatReceiptsEnabledAsync(admin, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true));
        Assert.Equal(2, _notifier.Typings);
    }

    [Fact]
    public async Task MarkRoomRead_RepeatedAdvances_ReadsSettingOnceWithinTtl()
    {
        ReceiptHarness harness = this.CreateReceiptHarness(_cache);

        await this.AdvanceAsync(harness, 5).ConfigureAwait(true);

        Assert.Equal(5, harness.Presence.Receipts);
        _ = await _organizations.Received(1).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task MarkRoomRead_AfterInvalidate_RereadsSetting()
    {
        ReceiptHarness harness = this.CreateReceiptHarness(_cache);

        await this.AdvanceAsync(harness, 1).ConfigureAwait(true);
        _cache.Invalidate(_organization);
        await this.AdvanceAsync(harness, 1).ConfigureAwait(true);

        Assert.Equal(2, harness.Presence.Receipts);
        _ = await _organizations.Received(2).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task MarkRoomRead_AfterTtlExpiry_RereadsSetting()
    {
        ReceiptHarness harness = this.CreateReceiptHarness(_cache);

        await this.AdvanceAsync(harness, 1).ConfigureAwait(true);
        _time.Advance(s_ttl + TimeSpan.FromSeconds(1));
        await this.AdvanceAsync(harness, 1).ConfigureAwait(true);

        Assert.Equal(2, harness.Presence.Receipts);
        _ = await _organizations.Received(2).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task MarkRoomRead_SettingDisabledViaService_PublishesNoReceiptAfterInvalidation()
    {
        ReceiptHarness harness = this.CreateReceiptHarness(_cache);
        OrganizationSettingsService settings = new(_identity, _time, _cache);
        RequestContext admin = OrganizationUnitHarness.ContextWithPermissions(_organization, harness.Caller, Permissions.OrganizationSettingsManage);

        await this.AdvanceAsync(harness, 1).ConfigureAwait(true);
        Assert.Equal(1, harness.Presence.Receipts);

        Assert.Equal(OpStatus.Ok, await settings.SetChatReceiptsEnabledAsync(admin, false).ConfigureAwait(true));
        await this.AdvanceAsync(harness, 1).ConfigureAwait(true);

        Assert.Equal(1, harness.Presence.Receipts);
    }

    [Fact]
    public async Task MarkRoomRead_WithoutCache_UsesSingleFallbackReadPerReceipt()
    {
        ReceiptHarness harness = this.CreateReceiptHarness(null);

        await this.AdvanceAsync(harness, 1).ConfigureAwait(true);

        Assert.Equal(1, harness.Presence.Receipts);
        _ = await _organizations.Received(1).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Invalidate_WhenSettingsWriteThrows_StillDropsTheEntry()
    {
        this.SeedOrganization(_organization, true);
        _ = _organizations.SetChatReceiptsEnabledAsync(Arg.Any<OrganizationId>(), Arg.Any<MemberId>(), Arg.Any<bool>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));
        OrganizationSettingsService settings = new(_organizations, _time, _cache);
        RequestContext admin = OrganizationUnitHarness.ContextWithPermissions(_organization, MemberId.NewVersion7(), Permissions.OrganizationSettingsManage);

        _ = await _cache.IsEnabledAsync(_organization).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => settings.SetChatReceiptsEnabledAsync(admin, false)).ConfigureAwait(true);
        _ = await _cache.IsEnabledAsync(_organization).ConfigureAwait(true);

        _ = await _organizations.Received(2).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task IsEnabled_AfterTimeToLive_ReadsStoreAgain()
    {
        this.SeedOrganization(_organization, true);

        _ = await _cache.IsEnabledAsync(_organization).ConfigureAwait(true);
        _time.Advance(s_ttl - TimeSpan.FromSeconds(1));
        _ = await _cache.IsEnabledAsync(_organization).ConfigureAwait(true);
        _ = await _organizations.Received(1).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        _time.Advance(TimeSpan.FromSeconds(2));
        _ = await _cache.IsEnabledAsync(_organization).ConfigureAwait(true);
        _ = await _organizations.Received(2).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task IsEnabled_InvalidateDuringInFlightRead_DoesNotCacheTheStaleValue()
    {
        this.SeedOrganization(_organization, true);
        _ = _organizations.GetOrganizationAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Task<OrganizationRecord?> read = _identity.GetOrganizationAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<CancellationToken>(1));
                _cache.Invalidate(call.ArgAt<OrganizationId>(0));
                return read;
            });

        Assert.True(await _cache.IsEnabledAsync(_organization).ConfigureAwait(true));
        Assert.True(await _cache.IsEnabledAsync(_organization).ConfigureAwait(true));

        _ = await _organizations.Received(2).GetOrganizationAsync(_organization, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task IsEnabled_SettingChangedWhileReadIsPending_NextReadSeesNewValue()
    {
        this.SeedOrganization(_organization, true);
        TaskCompletionSource<OrganizationRecord?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        OrganizationRecord? stale = await _identity.GetOrganizationAsync(_organization).ConfigureAwait(true);
        _ = _organizations.GetOrganizationAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => gate.Task,
                call => _identity.GetOrganizationAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<CancellationToken>(1)));

        Task<bool> pending = _cache.IsEnabledAsync(_organization).AsTask();
        _ = await _identity.SetChatReceiptsEnabledAsync(_organization, MemberId.NewVersion7(), false, _time.GetUtcNow()).ConfigureAwait(true);
        _cache.Invalidate(_organization);
        gate.SetResult(stale);

        Assert.True(await pending.ConfigureAwait(true));
        Assert.False(await _cache.IsEnabledAsync(_organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task IsEnabled_ConcurrentInvalidations_NeverLeaveAStaleEntry()
    {
        this.SeedOrganization(_organization, true);
        for (int i = 0; i < 200; i++)
        {
            bool expected = i % 2 == 0;
            _ = await _identity.SetChatReceiptsEnabledAsync(_organization, MemberId.NewVersion7(), expected, _time.GetUtcNow()).ConfigureAwait(true);
            Task<bool> read = Task.Run(() => _cache.IsEnabledAsync(_organization).AsTask());
            _cache.Invalidate(_organization);
            _ = await read.ConfigureAwait(true);
            Assert.Equal(expected, await _cache.IsEnabledAsync(_organization).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task IsEnabled_UnknownOrganization_ReturnsFalseAndIsNotCached()
    {
        OrganizationId unknown = OrganizationId.NewVersion7();

        Assert.False(await _cache.IsEnabledAsync(unknown).ConfigureAwait(true));
        Assert.False(await _cache.IsEnabledAsync(unknown).ConfigureAwait(true));

        _ = await _organizations.Received(2).GetOrganizationAsync(unknown, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task IsEnabled_TwoOrganizations_AreCachedIndependently()
    {
        OrganizationId a = OrganizationId.NewVersion7();
        OrganizationId b = OrganizationId.NewVersion7();
        this.SeedOrganization(a, true);
        this.SeedOrganization(b, false);

        Assert.True(await _cache.IsEnabledAsync(a).ConfigureAwait(true));
        Assert.False(await _cache.IsEnabledAsync(b).ConfigureAwait(true));
        _ = await _organizations.Received(1).GetOrganizationAsync(a, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _organizations.Received(1).GetOrganizationAsync(b, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        _cache.Invalidate(a);
        Assert.False(await _cache.IsEnabledAsync(b).ConfigureAwait(true));
        Assert.True(await _cache.IsEnabledAsync(a).ConfigureAwait(true));

        _ = await _organizations.Received(1).GetOrganizationAsync(b, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _organizations.Received(2).GetOrganizationAsync(a, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public void Constructor_NonPositiveTimeToLive_Throws()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ChatReceiptsSettingCache(_organizations, _time, TimeSpan.Zero));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ChatReceiptsSettingCache(_organizations, _time, TimeSpan.FromSeconds(-1)));
    }

    private ReceiptHarness CreateReceiptHarness(ChatReceiptsSettingCache? cache)
    {
        (RoomId room, MemberId caller) = this.SeedRoom();
        RecordingNotifier presence = new();
        RoomMessagingService service = new(
            _access,
            _chat,
            _members,
            Substitute.For<IChatRealtimeNotifier>(),
            _time,
            NullLogger.Instance,
            null,
            new InMemorySendPrecheckStore(_chat, _chat, _identity),
            _organizations,
            presence,
            cache);
        MemberId peer = _chat.ListRoomMembersAsync(_organization, room).GetAwaiter().GetResult()
            .First(m => m.MemberId != caller).MemberId;
        return new ReceiptHarness(service, presence, room, caller) { Peer = peer };
    }

    private async Task AdvanceAsync(ReceiptHarness harness, int count)
    {
        for (int i = 0; i < count; i++)
        {
            long seq = ++harness.NextSeq;
            _ = await _chat.AppendMessageAsync(
                _organization,
                new ChatStoreAppendRequest
                {
                    RoomId = harness.Room,
                    CandidateMessageId = MessageId.NewVersion7(),
                    SenderId = harness.Peer,
                    ClientMessageId = Guid.CreateVersion7(),
                    Kind = MessageKind.User,
                    Body = $"m{seq}",
                    MentionIds = [],
                    NowUtc = _time.GetUtcNow(),
                }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, await harness.Service.MarkRoomReadAsync(this.Context(harness.Caller), harness.Room, seq).ConfigureAwait(true));
        }
    }

    private sealed class ReceiptHarness
    {
        public ReceiptHarness(RoomMessagingService service, RecordingNotifier presence, RoomId room, MemberId caller)
        {
            this.Service = service;
            this.Presence = presence;
            this.Room = room;
            this.Caller = caller;
        }

        public RoomMessagingService Service { get; }

        public RecordingNotifier Presence { get; }

        public RoomId Room { get; }

        public MemberId Caller { get; }

        public MemberId Peer { get; set; }

        public long NextSeq { get; set; }
    }

    private void SeedOrganization(OrganizationId id, bool receiptsEnabled)
        => _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = id,
            Slug = $"slug-{id.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = _time.GetUtcNow(),
            ChatReceiptsEnabled = receiptsEnabled,
        }).GetAwaiter().GetResult();

    private (RoomId Room, MemberId Caller) SeedRoom()
    {
        DateTimeOffset now = _time.GetUtcNow();
        this.SeedOrganization(_organization, true);
        _identity.EnsureSystemRolesSeededAsync(_organization, SystemRoleCatalog.CreateSystemRoles(_organization, now)).GetAwaiter().GetResult();
        RoleId roleId = _identity.ListOrganizationRolesAsync(_organization).GetAwaiter().GetResult()
            .First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        MemberId owner = this.SeedMember(roleId);
        MemberId peer = this.SeedMember(roleId);
        RoomId room = RoomId.NewVersion7();
        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = RoomKind.PublicChannel,
                Name = "room",
                CreatedBy = owner,
                CreatedAt = now,
                MemberCount = 2,
            },
            [
                new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = owner, Role = RoomMemberRole.Owner, JoinedAt = now },
                new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = peer, Role = RoomMemberRole.Member, JoinedAt = now },
            ]);
        return (room, owner);
    }

    private MemberId SeedMember(RoleId roleId)
    {
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = memberId,
                DisplayName = "Member",
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(MemberId memberId)
    {
        OrganizationRoleDefinition[] assigned = [.. SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow())
            .Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1UL,
            CancellationToken.None);
    }

    private sealed class RecordingNotifier : IRoomPresenceNotifier
    {
        public int Typings { get; private set; }

        public int Receipts { get; private set; }

        public Task PublishTypingAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isTyping, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        {
            this.Typings++;
            return Task.CompletedTask;
        }

        public Task PublishReadReceiptAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long lastReadSeq, CancellationToken ct = default)
        {
            this.Receipts++;
            return Task.CompletedTask;
        }
    }
}
