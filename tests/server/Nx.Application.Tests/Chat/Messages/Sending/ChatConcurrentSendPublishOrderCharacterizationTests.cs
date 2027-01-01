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
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>
/// Characterizes that <see cref="RoomMessagingService"/> does not sequence its post-commit publishes:
/// when the continuation of the later commit runs first, its push is enqueued first.
/// </summary>
public sealed class ChatConcurrentSendPublishOrderCharacterizationTests
{
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();

    public ChatConcurrentSendPublishOrderCharacterizationTests() => _chatStore = new InMemoryChatStore(_time, _identityStore);

    [Fact]
    public async Task TwoSenders_SecondCommitContinuationRunsFirst_PublishesSeq6BeforeSeq5()
    {
        this.SeedMember(_alice, "Alice");
        this.SeedMember(_bob, "Bob");

        ChatTestServices setup = ChatRoomServiceComposer.Create(_chatStore, _identityStore, Substitute.For<IRealtimePublisher>(), _time);
        OpenRoomResult room = await setup
            .CreateChannelAsync(CreateContext(_organization, _alice, 1), new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "general" })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, room.Status);
        Assert.Equal(OpStatus.Ok, await setup.JoinPublicChannelAsync(CreateContext(_organization, _bob, 2), room.RoomId).ConfigureAwait(true));

        GatedTimelineStore gated = new(_chatStore, expectedCalls: 2);
        RecordingChatNotifier notifier = new();
        RoomMessagingService messaging = new(
            _chatStore,
            gated,
            notifier,
            _time,
            NullLogger.Instance,
            new InMemoryStorageObjectStore(),
            new InMemorySendPrecheckStore(_chatStore, _chatStore, _identityStore), new SilentPresenceNotifier());

        Task<SendMessageResult> sendA = messaging.SendMessageAsync(
            CreateContext(_organization, _alice, 1),
            new SendMessageCommand { RoomId = room.RoomId, ClientMessageId = Guid.CreateVersion7(), Body = "a" });
        await gated.WaitForCallAsync(0).ConfigureAwait(true);

        Task<SendMessageResult> sendB = messaging.SendMessageAsync(
            CreateContext(_organization, _bob, 2),
            new SendMessageCommand { RoomId = room.RoomId, ClientMessageId = Guid.CreateVersion7(), Body = "b" });
        await gated.WaitForCallAsync(1).ConfigureAwait(true);

        // Both inner appends have committed; release B's continuation first.
        gated.Release(1);
        SendMessageResult resultB = await sendB.ConfigureAwait(true);
        gated.Release(0);
        SendMessageResult resultA = await sendA.ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, resultA.Status);
        Assert.Equal(OpStatus.Ok, resultB.Status);
        Assert.Equal(resultA.RoomSeq + 1, resultB.RoomSeq);
        Assert.Equal([resultB.RoomSeq, resultA.RoomSeq], notifier.PublishedSeqs);
    }

    private void SeedMember(MemberId memberId, string displayName)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (_identityStore.ListOrganizationRolesAsync(_organization).GetAwaiter().GetResult().Count == 0)
        {
            _identityStore.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = _organization,
                Slug = $"slug-{_organization.Value:N}",
                Name = "Test Organization",
                Status = OrganizationStatus.Active,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
            _identityStore.EnsureSystemRolesSeededAsync(_organization, SystemRoleCatalog.CreateSystemRoles(_organization, now)).GetAwaiter().GetResult();
        }

        IReadOnlyList<OrganizationRoleDefinition> roles = _identityStore.ListOrganizationRolesAsync(_organization).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identityStore.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = memberId,
                DisplayName = displayName,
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
    }

    private static RequestContext CreateContext(OrganizationId organizationId, MemberId memberId, ulong connectionKey)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, DateTimeOffset.UtcNow);
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organizationId,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            connectionKey,
            CancellationToken.None);
    }

    /// <summary>Forwards to the in-memory store, then parks each append after its commit until released.</summary>
    private sealed class GatedTimelineStore : IRoomTimelineStore
    {
        private readonly IRoomTimelineStore _inner;
        private readonly TaskCompletionSource[] _entered;
        private readonly TaskCompletionSource[] _release;
        private int _calls = -1;

        public GatedTimelineStore(IRoomTimelineStore inner, int expectedCalls)
        {
            _inner = inner;
            _entered = [.. Enumerable.Range(0, expectedCalls).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))];
            _release = [.. Enumerable.Range(0, expectedCalls).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))];
        }

        public Task WaitForCallAsync(int index) => _entered[index].Task;

        public void Release(int index) => _release[index].SetResult();

        public async Task<ChatStoreAppendResult> AppendMessageAsync(OrganizationId organizationId, ChatStoreAppendRequest request, CancellationToken ct = default)
        {
            int index = Interlocked.Increment(ref _calls);
            ChatStoreAppendResult result = await _inner.AppendMessageAsync(organizationId, request, ct).ConfigureAwait(false);
            _entered[index].SetResult();
            await _release[index].Task.ConfigureAwait(false);
            return result;
        }

        public Task<(long LastReadSeq, int MentionCount)?> MarkRoomReadAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long upToRoomSeq, CancellationToken ct = default)
            => _inner.MarkRoomReadAsync(organizationId, roomId, memberId, upToRoomSeq, ct);

        public Task<IReadOnlyList<RoomSummaryRecord>> SyncRoomsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => _inner.SyncRoomsAsync(organizationId, memberId, ct);

        public Task<RoomDelta> SyncRoomDeltaAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long sinceModSeq, int limit, long lowestHeldSeq = 0, CancellationToken ct = default)
            => _inner.SyncRoomDeltaAsync(organizationId, roomId, memberId, sinceModSeq, limit, lowestHeldSeq, ct);

        public Task<(bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryBeforeAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long beforeRoomSeq, int limit, CancellationToken ct = default)
            => _inner.GetRoomHistoryBeforeAsync(organizationId, roomId, memberId, beforeRoomSeq, limit, ct);

        public Task<(long BeforeRoomSeq, bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryAroundAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, MessageId messageId, int lead, int limit, CancellationToken ct = default)
            => _inner.GetRoomHistoryAroundAsync(organizationId, roomId, memberId, messageId, lead, limit, ct);
    }

    private sealed class RecordingChatNotifier : IChatRealtimeNotifier
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public List<long> PublishedSeqs { get; } = [];

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        {
            lock (this.PublishedSeqs)
            {
                this.PublishedSeqs.Add(message.RoomSeq);
            }

            return Task.CompletedTask;
        }

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
