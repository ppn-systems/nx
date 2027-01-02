// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Friends;
using Nx.Abstractions.Persistence.Chat.Labels;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Labels;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Server.TestDoubles.Identity;

namespace Nx.Server.TestDoubles.Chat;

public sealed partial class InMemoryChatStore :
    IRoomStore,
    IRoomAccessStore,
    IRoomTimelineStore,
    IConversationLabelStore,
    IRoomModerationStore,
    IRoomPreferenceStore,
    IMessagePinStore,
    IMessageMutationStore,
    IMessageReactionStore,
    IMessageSearchStore,
    IRoomBoardStore,
    IDirectMessagePolicyStore,
    IFriendshipStore,
    IRoomInvitationStore,
    IRoomOverseeStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly Dictionary<(OrganizationId OrganizationId, RoomId RoomId), RoomRecord> _rooms = [];
    private readonly Dictionary<(OrganizationId OrganizationId, RoomId RoomId, MemberId MemberId), RoomMemberRecord> _members = [];
    private readonly Dictionary<(OrganizationId OrganizationId, RoomId RoomId), List<MessageRecord>> _messages = [];
    private readonly Dictionary<(OrganizationId OrganizationId, MemberId MemberId, LabelId LabelId), ConversationLabelRecord> _labels = [];
    private readonly List<NotificationOutboxEntry> _outbox = [];

    // The double needs a clock because PostgreSQL evaluates expiry with now(); tests pass the same FakeTimeProvider they give the services.
    private readonly TimeProvider _time;

    // PostgreSQL holds members and organizations in the same database as rooms; the double reads them from these.
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IOrganizationStore _organizations;

    /// <summary>Initializes a new <see cref="InMemoryChatStore"/>.</summary>
    /// <param name="time">Pass the same clock the services under test use; expiry visibility is evaluated with it.</param>
    /// <param name="identity">The members and organizations the services under test use.</param>
    public InMemoryChatStore(TimeProvider time, InMemoryIdentityStore identity)
        : this(time, identity, identity)
    {
    }

    /// <summary>Initializes a new <see cref="InMemoryChatStore"/> whose member reads a test can observe.</summary>
    /// <param name="time">Pass the same clock the services under test use.</param>
    /// <param name="memberDirectory">The members the guard read sees.</param>
    /// <param name="organizations">The organizations the guard read takes the chat-receipt setting from.</param>
    public InMemoryChatStore(TimeProvider time, IMemberDirectoryReader memberDirectory, IOrganizationStore organizations)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(organizations);
        _time = time;
        _memberDirectory = memberDirectory;
        _organizations = organizations;
    }

    /// <summary>Mirrors the SQL visibility rule: <c>seq &gt; cleared_before_seq</c> and not expired.</summary>
    private static bool IsVisible(MessageRecord m, long clearedBeforeSeq, DateTimeOffset nowUtc) =>
        m.RoomSeq > clearedBeforeSeq && (m.ExpiresAt is not { } expiry || expiry > nowUtc);

    public void SeedRoom(RoomRecord room, params RoomMemberRecord[] members)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(members);
        lock (_gate)
        {
            _rooms[(room.OrganizationId, room.Id)] = room;
            if (!_messages.ContainsKey((room.OrganizationId, room.Id)))
            {
                _messages[(room.OrganizationId, room.Id)] = [];
            }

            for (int i = 0; i < members.Length; i++)
            {
                RoomMemberRecord member = members[i];
                _members[(member.OrganizationId, member.RoomId, member.MemberId)] = member;
            }
        }
    }

    private readonly Dictionary<(OrganizationId OrganizationId, RoomId RoomId), (MemberId Low, MemberId High)> _directPairs = [];

    /// <summary>Resolves the other member of a direct room (double-only state; records no longer carry the pair).</summary>
    /// <returns><see langword="true"/> when the room is a known direct room.</returns>
    public bool TryGetDirectPeer(OrganizationId organizationId, RoomId roomId, MemberId caller, out MemberId peer)
    {
        lock (_gate)
        {
            if (_directPairs.TryGetValue((organizationId, roomId), out (MemberId Low, MemberId High) pair))
            {
                peer = pair.Low == caller ? pair.High : pair.Low;
                return true;
            }
        }

        peer = default;
        return false;
    }

    public Task<RoomRecord?> GetRoomAsync(OrganizationId organizationId, RoomId roomId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _rooms.TryGetValue((organizationId, roomId), out RoomRecord? room);
            return Task.FromResult(room);
        }
    }

    public Task<RoomMemberRecord?> GetRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member);
            return Task.FromResult(member);
        }
    }

    public Task<RoomMemberRecord?> GetLiveRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member);
            return Task.FromResult(this.IsDeletedRoomLocked(organizationId, roomId) ? null : member);
        }
    }

    public async Task<(RoomMemberRecord? Member, bool FileCleared)> GetLiveRoomMemberForFileAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        RoomMemberRecord? member = await this.GetLiveRoomMemberAsync(organizationId, roomId, memberId, ct).ConfigureAwait(false);
        return (member, member is not null
            && await this.IsFileClearedForMemberAsync(organizationId, roomId, memberId, objectId, ct).ConfigureAwait(false));
    }

    // A deleted room does not exist for its former members: the same predicate as the PostgreSQL statements. Call under _gate.
    private bool IsDeletedRoomLocked(OrganizationId organizationId, RoomId roomId)
        => _rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) && room.ArchivedAt is not null;

    public Task<RoomWithMembership?> GetRoomWithMembershipAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room))
            {
                return Task.FromResult<RoomWithMembership?>(null);
            }

            _ = _members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member);
            return Task.FromResult<RoomWithMembership?>(new RoomWithMembership(room, member));
        }
    }

    public Task<bool> IsFileClearedForMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member)
                || !_messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? messages))
            {
                return Task.FromResult(false);
            }

            List<MessageRecord> holding = [.. messages.Where(m => m.AttachmentObjectId == objectId)];
            return Task.FromResult(holding.Count > 0 && holding.TrueForAll(m => m.RoomSeq <= member.ClearedBeforeSeq));
        }
    }

    public async Task<RoomActorRead> GetRoomActorAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        MemberRecord? caller = await _memberDirectory.GetMemberAsync(organizationId, memberId, ct).ConfigureAwait(false);
        if (caller is null || caller.Status != MemberStatus.Active)
        {
            return new RoomActorRead(caller?.Status, caller?.DisplayName ?? string.Empty, null, false);
        }

        RoomWithMembership? room = await this.GetRoomWithMembershipAsync(organizationId, roomId, memberId, ct).ConfigureAwait(false);
        OrganizationRecord? organization = await _organizations.GetOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        return new RoomActorRead(caller.Status, caller.DisplayName, room, organization is { ChatReceiptsEnabled: true });
    }

    public Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomMemberRecord> list =
            [
                .. _members.Values.Where(m => m.OrganizationId == organizationId && m.RoomId == roomId),
            ];
            return Task.FromResult<IReadOnlyList<RoomMemberRecord>>(list);
        }
    }

    public async Task<IReadOnlyList<RoomReadCursor>> ListRoomReadCursorsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        IReadOnlyList<RoomMemberRecord> members = await this.ListRoomMembersAsync(organizationId, roomId, ct).ConfigureAwait(false);
        return [.. members.Select(static m => new RoomReadCursor(m.MemberId, m.LastReadSeq))];
    }

    public async Task<IReadOnlyList<RoomId>> ListActiveMemberRoomIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        MemberRecord? member = await _memberDirectory.GetMemberAsync(organizationId, memberId, ct).ConfigureAwait(false);
        if (member is null || member.Status != MemberStatus.Active)
        {
            return [];
        }

        lock (_gate)
        {
            return
            [
                .. _members.Values
                    .Where(m => m.OrganizationId == organizationId && m.MemberId == memberId && !this.IsDeletedRoomLocked(organizationId, m.RoomId))
                    .Select(static m => m.RoomId),
            ];
        }
    }

    public Task<(RoomRecord Room, bool Created)> OpenOrCreateDirectRoomAsync(
        OrganizationId organizationId,
        RoomId candidateRoomId,
        MemberId callerId,
        MemberId directLow,
        MemberId directHigh,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;

        lock (_gate)
        {
            RoomRecord? existing = _rooms.Values.FirstOrDefault(r =>
                r.OrganizationId == organizationId
                && r.Kind == RoomKind.Direct
                && _directPairs.TryGetValue((organizationId, r.Id), out (MemberId Low, MemberId High) pair)
                && pair.Low == directLow
                && pair.High == directHigh);

            if (existing is not null)
            {
                return Task.FromResult((existing, false));
            }

            RoomRecord created = new()
            {
                OrganizationId = organizationId,
                Id = candidateRoomId,
                Kind = RoomKind.Direct,
                LastSeq = 0,
                MetadataVersion = 1,
                MemberCount = 2,
                PostPolicy = RoomPostPolicy.AllMembers,
                CreatedBy = callerId,
                CreatedAt = nowUtc,
            };

            _rooms[(organizationId, created.Id)] = created;
            _directPairs[(organizationId, created.Id)] = (directLow, directHigh);
            _messages[(organizationId, created.Id)] = [];
            _members[(organizationId, created.Id, directLow)] = new RoomMemberRecord
            {
                OrganizationId = organizationId,
                RoomId = created.Id,
                MemberId = directLow,
                Role = RoomMemberRole.Member,
                JoinedAt = nowUtc,
                JoinedSeq = 0,
            };
            _members[(organizationId, created.Id, directHigh)] = new RoomMemberRecord
            {
                OrganizationId = organizationId,
                RoomId = created.Id,
                MemberId = directHigh,
                Role = RoomMemberRole.Member,
                JoinedAt = nowUtc,
                JoinedSeq = 0,
            };

            return Task.FromResult((created, true));
        }
    }

    public Task<RoomRecord> CreateChannelAsync(
        OrganizationId organizationId,
        RoomRecord room,
        IReadOnlyList<RoomMemberRecord> initialMembers,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(initialMembers);
        _ = ct;
        lock (_gate)
        {
            _rooms[(organizationId, room.Id)] = room;
            _messages[(organizationId, room.Id)] = [];
            for (int i = 0; i < initialMembers.Count; i++)
            {
                RoomMemberRecord member = initialMembers[i];
                _members[(organizationId, room.Id, member.MemberId)] = member;
            }

            return Task.FromResult(room);
        }
    }

    /// <summary>Mirrors the SQL insert: without history for new members, a new row starts cleared up to the room's last sequence.</summary>
    // Mirrors room.history_floor_seq: it only rises, and every new membership row reads above it.
    private readonly Dictionary<(OrganizationId, RoomId), long> _historyFloors = [];

    private long ClearedOnJoin(RoomRecord room)
        => Math.Max(_historyFloors.GetValueOrDefault((room.OrganizationId, room.Id)), room.AllowNewMemberHistory ? 0 : room.LastSeq);

    public Task<IReadOnlyList<PublicChannelRecord>> ListPublicChannelsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        string nameQuery,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            IEnumerable<RoomRecord> channels = _rooms.Values
                .Where(r => r.OrganizationId == organizationId && r.Kind == RoomKind.PublicChannel)
                .OrderBy(static r => Fold(r.Name), StringComparer.Ordinal)
                .ThenBy(static r => r.Id.Value);
            if (!afterRoomId.IsEmpty)
            {
                // The cursor is found among all public channels, closed ones included; any other id gives nothing.
                channels = channels.SkipWhile(r => r.Id != afterRoomId).Skip(1);
            }

            IReadOnlyList<PublicChannelRecord> page =
            [
                .. channels
                    .Where(r => r.ArchivedAt is null && r.ClosedAt is null && Fold(r.Name).Contains(Fold(nameQuery), StringComparison.Ordinal))
                    .Take(limit)
                    .Select(r => new PublicChannelRecord(
                        r.Id,
                        r.Name ?? string.Empty,
                        r.Topic ?? string.Empty,
                        r.MemberCount,
                        _members.ContainsKey((organizationId, r.Id, callerId)))),
            ];
            return Task.FromResult(page);
        }
    }

    public Task<(bool Joined, RoomInvitationId SettledInvitationId)> JoinPublicChannelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room))
            {
                return Task.FromResult((false, RoomInvitationId.Empty));
            }

            if (room.ClosedAt is not null || room.ArchivedAt is not null || _members.ContainsKey((organizationId, roomId, memberId)))
            {
                return Task.FromResult((false, RoomInvitationId.Empty));
            }

            _members[(organizationId, roomId, memberId)] = new RoomMemberRecord
            {
                OrganizationId = organizationId,
                RoomId = roomId,
                MemberId = memberId,
                Role = RoomMemberRole.Member,
                JoinedAt = nowUtc,
                JoinedSeq = room.LastSeq,
                ClearedBeforeSeq = this.ClearedOnJoin(room),
            };
            _rooms[(organizationId, roomId)] = room with { MemberCount = room.MemberCount + 1 };
            RoomInvitationId settled = this.ClosePendingInvitation(organizationId, roomId, memberId, RoomInvitationStatus.Accepted);
            return Task.FromResult((true, settled));
        }
    }

    public Task<(IReadOnlyList<MemberId> Added, IReadOnlyList<ClosedRoomInvitation> Settled)> AddRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ClosedAt is not null || room.ArchivedAt is not null)
            {
                return Task.FromResult<(IReadOnlyList<MemberId>, IReadOnlyList<ClosedRoomInvitation>)>(([], []));
            }

            List<MemberId> added = [];
            for (int i = 0; i < memberIds.Count; i++)
            {
                MemberId memberId = memberIds[i];
                if (_members.ContainsKey((organizationId, roomId, memberId)))
                {
                    continue;
                }

                _members[(organizationId, roomId, memberId)] = new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = roomId,
                    MemberId = memberId,
                    Role = RoomMemberRole.Member,
                    JoinedAt = nowUtc,
                    JoinedSeq = room.LastSeq,
                    ClearedBeforeSeq = this.ClearedOnJoin(room),
                };
                added.Add(memberId);
            }

            if (added.Count > 0)
            {
                _rooms[(organizationId, roomId)] = room with { MemberCount = room.MemberCount + added.Count };
            }

            List<ClosedRoomInvitation> settled = [];
            foreach (MemberId memberId in added)
            {
                RoomInvitationId invitationId = this.ClosePendingInvitation(organizationId, roomId, memberId, RoomInvitationStatus.Accepted);
                if (!invitationId.IsEmpty)
                {
                    settled.Add(new ClosedRoomInvitation(memberId, invitationId));
                }
            }

            return Task.FromResult<(IReadOnlyList<MemberId>, IReadOnlyList<ClosedRoomInvitation>)>((added, settled));
        }
    }

    public Task<(bool Removed, RoomInvitationId CancelledInvitationId)> LeaveRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_members.Remove((organizationId, roomId, memberId)))
            {
                return Task.FromResult((false, RoomInvitationId.Empty));
            }

            if (_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room))
            {
                _rooms[(organizationId, roomId)] = room with { MemberCount = Math.Max(0, room.MemberCount - 1) };
            }

            return Task.FromResult((true, this.ClosePendingInvitation(organizationId, roomId, memberId, RoomInvitationStatus.Cancelled)));
        }
    }

    public Task<ChatStoreAppendResult> AppendMessageAsync(
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = ct;
        lock (_gate)
        {
            if (request.ClientMessageId is { } clientMsgId)
            {
                foreach (KeyValuePair<(OrganizationId OrganizationId, RoomId RoomId), List<MessageRecord>> kv in _messages)
                {
                    if (kv.Key.OrganizationId != organizationId)
                    {
                        continue;
                    }

                    MessageRecord? existing = kv.Value.FirstOrDefault(m =>
                        m.SenderId == request.SenderId && m.ClientMessageId == clientMsgId);
                    if (existing is not null)
                    {
                        return Task.FromResult(new ChatStoreAppendResult
                        {
                            Status = ChatStoreAppendStatus.Duplicate,
                            Message = this.WithPoll(existing, request.SenderId),
                        });
                    }
                }
            }

            if (!_rooms.TryGetValue((organizationId, request.RoomId), out RoomRecord? room))
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.RoomNotFound });
            }

            if (room.ArchivedAt is not null || room.ClosedAt is not null)
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.RoomArchived });
            }

            if (!_members.TryGetValue((organizationId, request.RoomId, request.SenderId), out RoomMemberRecord? senderMembership))
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.NotMember });
            }

            if (request.Kind == MessageKind.User
                && !RoomAuthorizer.CanPostUnderRoomPolicy(room.Kind, room.PostPolicy, room.MemberPermissions, senderMembership.Role))
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.PostForbidden });
            }

            if (request.Poll is { ClosesAt: { } end } && end <= request.NowUtc)
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.PollEndInPast });
            }

            DateTimeOffset? expiresAt = request.ExpiresAtUtc
                ?? (request.Kind == MessageKind.User
                    ? ChatDomainPolicy.ComputeExpiresAt(room.DisappearingSeconds, request.NowUtc)
                    : null);

            List<MessageRecord> roomMessages = _messages[(organizationId, request.RoomId)];
            MemberId? replyTargetSenderId = null;
            if (request.ReplyToMessageId is { } replyToId)
            {
                MessageRecord? target = roomMessages.FirstOrDefault(m => m.Id == replyToId && m.Kind == MessageKind.User);
                if (target is null)
                {
                    return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.InvalidReplyTarget });
                }

                replyTargetSenderId = target.SenderId;
            }

            long nextSeq = room.LastSeq + 1;
            _rooms[(organizationId, request.RoomId)] = room with { LastSeq = nextSeq };

            List<MemberId> appliedMentions = [];
            HashSet<MemberId> mentionedSet = [];
            for (int i = 0; i < request.MentionIds.Count; i++)
            {
                MemberId mentionedId = request.MentionIds[i];
                if (mentionedId == request.SenderId
                    || !_members.TryGetValue((organizationId, request.RoomId, mentionedId), out RoomMemberRecord? targetMember)
                    || !mentionedSet.Add(mentionedId))
                {
                    continue;
                }

                appliedMentions.Add(mentionedId);
                _members[(organizationId, request.RoomId, mentionedId)] = targetMember with
                {
                    MentionCount = targetMember.MentionCount + 1,
                };
            }

            MessageRecord committed = new()
            {
                OrganizationId = organizationId,
                Id = request.CandidateMessageId,
                RoomId = request.RoomId,
                RoomSeq = nextSeq,
                ModSeq = nextSeq,
                SenderId = request.SenderId,
                ClientMessageId = request.ClientMessageId,
                Kind = request.Kind,
                ReplyToMessageId = request.ReplyToMessageId,
                QuotedSenderId = replyTargetSenderId,
                Body = request.Body,
                MentionIds = appliedMentions,
                MentionAll = request.MentionAll,
                CreatedAt = request.NowUtc,
                ExpiresAt = expiresAt,
                AttachmentObjectId = request.AttachmentObjectId,
                AttachmentFileName = request.AttachmentFileName,
                AttachmentContentType = request.AttachmentContentType,
                AttachmentSizeBytes = request.AttachmentSizeBytes,
                AttachmentWidth = request.AttachmentWidth,
                AttachmentHeight = request.AttachmentHeight,
            };

            roomMessages.Add(committed);
            if (request.Poll is { } draft)
            {
                _polls[(organizationId, committed.Id)] = new StoredPoll
                {
                    RoomId = committed.RoomId,
                    Options = draft.Options,
                    Multiple = draft.Multiple,
                    Anonymous = draft.Anonymous,
                    ClosesAt = draft.ClosesAt,
                };
            }

            foreach (RoomMemberRecord member in _members.Values
                .Where(m => m.OrganizationId == organizationId && m.RoomId == request.RoomId)
                .ToArray())
            {
                if (member.MemberId == request.SenderId)
                {
                    continue;
                }

                if (member.MutedUntil is { } mutedUntil && mutedUntil > request.NowUtc)
                {
                    continue;
                }

                NotificationReason? reason = NotificationPolicy.EvaluateReason(
                    room.Kind,
                    member,
                    mentionedSet.Contains(member.MemberId),
                    request.MentionAll,
                    replyTargetSenderId == member.MemberId);

                if (reason is not null)
                {
                    _outbox.Add(new NotificationOutboxEntry
                    {
                        OrganizationId = organizationId,
                        Id = Guid.CreateVersion7(),
                        MemberId = member.MemberId,
                        RoomId = request.RoomId,
                        RoomSeq = nextSeq,
                        Reason = reason.Value,
                    });
                }
            }

            return Task.FromResult(new ChatStoreAppendResult
            {
                Status = ChatStoreAppendStatus.Appended,
                Message = this.WithPoll(committed, viewer: null),
            });
        }
    }

    /// <summary>Mirrors <c>MentionCountSqlColumns.CountedMentions</c>. The caller holds the gate.</summary>
    private int CountOwnMentions(OrganizationId organizationId, List<MessageRecord> messages, RoomMemberRecord member, DateTimeOffset nowUtc) =>
        messages.Count(m =>
            m.RoomSeq > Math.Max(member.LastReadSeq, member.ClearedBeforeSeq)
            && m.RecalledAt is null
            && IsVisible(m, 0L, nowUtc)
            && !_hiddenMessages.Contains((organizationId, member.MemberId, m.Id))
            && m.MentionIds.Contains(member.MemberId));

    public Task<(long LastReadSeq, int MentionCount)?> MarkRoomReadAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room)
                || !_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member))
            {
                return Task.FromResult<(long LastReadSeq, int MentionCount)?>(null);
            }

            long clamped = Math.Max(member.LastReadSeq, Math.Min(upToRoomSeq, room.LastSeq));
            List<MessageRecord> roomMessages = _messages[(organizationId, roomId)];
            int remainingMentions = this.CountOwnMentions(
                organizationId, roomMessages, member with { LastReadSeq = clamped }, _time.GetUtcNow());

            _members[(organizationId, roomId, memberId)] = member with
            {
                LastReadSeq = clamped,
                MentionCount = remainingMentions,
            };

            return Task.FromResult<(long LastReadSeq, int MentionCount)?>((clamped, remainingMentions));
        }
    }

    public Task<bool> SetRoomNotifyLevelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        NotifyLevel level,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (this.IsDeletedRoomLocked(organizationId, roomId)
                || !_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member))
            {
                return Task.FromResult(false);
            }

            _members[(organizationId, roomId, memberId)] = member with { NotifyLevel = level };
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<RoomSummaryRecord>> SyncRoomsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomSummaryRecord> summaries = [];
            foreach (RoomMemberRecord membership in _members.Values
                .Where(m => m.OrganizationId == organizationId && m.MemberId == memberId))
            {
                RoomRecord room = _rooms[(organizationId, membership.RoomId)];
                if (room.ArchivedAt is not null)
                {
                    continue;
                }

                List<MessageRecord> msgs = _messages[(organizationId, membership.RoomId)];
                DateTimeOffset nowUtc = _time.GetUtcNow();
                long unreadFloor = Math.Max(membership.LastReadSeq, membership.ClearedBeforeSeq);
                int unreadCapped = Math.Min(
                    100,
                    msgs.Count(m =>
                        m.RoomSeq > unreadFloor
                        && IsVisible(m, 0L, nowUtc)
                        && m.Kind == MessageKind.User
                        && !_hiddenMessages.Contains((organizationId, memberId, m.Id))
                        && m.RecalledAt is null
                        && m.SenderId != memberId));

                int allMentionsCapped = Math.Min(
                    100,
                    msgs.Count(m =>
                        m.RoomSeq > unreadFloor
                        && IsVisible(m, 0L, nowUtc)
                        && m.MentionAll
                        && !_hiddenMessages.Contains((organizationId, memberId, m.Id))
                        && m.RecalledAt is null
                        && m.SenderId != memberId));

                MemberId? peerId = room.Kind == RoomKind.Direct
                    ? (this.TryGetDirectPeer(organizationId, room.Id, memberId, out MemberId directPeer) ? directPeer : null)
                    : null;

                MessageRecord? latestPinned = msgs
                    .Where(m => m.PinnedAt is not null && m.RecalledAt is null && IsVisible(m, membership.ClearedBeforeSeq, nowUtc))
                    .OrderByDescending(static m => m.PinnedAt)
                    .ThenByDescending(static m => m.RoomSeq)
                    .FirstOrDefault();

                MessageRecord? latest = msgs
                    .Where(m => m.Kind == MessageKind.User && IsVisible(m, membership.ClearedBeforeSeq, nowUtc))
                    .MaxBy(static m => m.RoomSeq);
                bool hasAttachment = latest is { RecalledAt: null, AttachmentObjectId: not null };

                summaries.Add(new RoomSummaryRecord
                {
                    LastMessageSeq = latest?.RoomSeq ?? 0L,
                    LastMessageSenderId = latest?.SenderId,
                    LastMessagePreview = latest is { RecalledAt: null } ? latest.Body ?? string.Empty : string.Empty,
                    LastMessageAttachment = hasAttachment
                        ? RoomPreviewRules.KindOfAttachment(latest!.AttachmentContentType, latest.AttachmentFileName)
                        : latest is { RecalledAt: null, RemovedFile: RemovedFileKind.Picture } ? LastMessageAttachmentKind.RemovedPicture
                        : latest is { RecalledAt: null, RemovedFile: RemovedFileKind.File } ? LastMessageAttachmentKind.RemovedFile
                        : LastMessageAttachmentKind.None,
                    IsLastMessageRecalled = latest?.RecalledAt is not null,
                    LastActivityAt = latest?.CreatedAt ?? membership.JoinedAt,
                    LastMessageExpiresAt = latest?.ExpiresAt,
                    RoomId = room.Id,
                    Kind = room.Kind,
                    Name = room.Name ?? string.Empty,
                    Topic = room.Topic ?? string.Empty,
                    PeerMemberId = peerId,
                    LastSeq = room.LastSeq,
                    MemberCount = room.MemberCount,
                    MyRole = membership.Role,
                    LastReadSeq = membership.LastReadSeq,
                    MentionCount = membership.MentionCount,
                    UnreadCountCapped = unreadCapped,
                    AllMentionCountCapped = allMentionsCapped,
                    AvatarObjectId = room.AvatarObjectId,
                    IsPinned = membership.IsPinned,
                    MutedUntilUnixMs = membership.MutedUntil is null
                        ? 0L
                        : (membership.MutedUntil.Value >= DateTimeOffset.MaxValue.AddDays(-1) ? -1L : membership.MutedUntil.Value.ToUnixTimeMilliseconds()),
                    IsHidden = membership.IsHidden,
                    MemberPermissions = room.MemberPermissions,
                    HighlightAdminMessages = room.HighlightAdminMessages,
                    AllowNewMemberHistory = room.AllowNewMemberHistory,
                    DisappearingSeconds = room.DisappearingSeconds,
                    PinnedMessageId = latestPinned?.Id,
                    PinnedMessagePreview = latestPinned?.Body ?? string.Empty,
                    ManagedUnitKind = OrganizationUnitRules.KindFromManagedSource(room.ManagedSource),
                    NotifyLevel = membership.NotifyLevel,
                    IsSharingBlocked = room.IsSharingBlocked,
                    IsClosed = room.ClosedAt is not null,
                });
            }

            summaries.Sort(static (a, b) =>
            {
                int pinCmp = b.IsPinned.CompareTo(a.IsPinned);
                if (pinCmp != 0)
                {
                    return pinCmp;
                }

                int activityCmp = b.LastActivityAt.CompareTo(a.LastActivityAt);
                return activityCmp != 0 ? activityCmp : a.RoomId.Value.CompareTo(b.RoomId.Value);
            });

            return Task.FromResult<IReadOnlyList<RoomSummaryRecord>>(summaries);
        }
    }

    public Task<RoomDelta> SyncRoomDeltaAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long sinceModSeq,
        int limit,
        long lowestHeldSeq = 0,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            long clearedUpTo = _members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? membership)
                ? membership.ClearedBeforeSeq
                : 0;
            List<MessageRecord> all = _messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs) && membership is not null
                ? [.. msgs.Where(m => IsVisible(m, clearedUpTo, _time.GetUtcNow()) && !_hiddenMessages.Contains((organizationId, memberId, m.Id)))]
                : [];

            Guid[] hidden = lowestHeldSeq > 0 && msgs is not null && membership is not null
                ? [.. msgs.Where(m => m.RoomSeq >= lowestHeldSeq && m.RoomSeq > clearedUpTo && _hiddenMessages.Contains((organizationId, memberId, m.Id))).Select(static m => m.Id.Value)]
                : [];

            List<MessageRecord> delta =
            [
                .. all.Where(m => m.ModSeq > sinceModSeq).OrderBy(static m => m.ModSeq).Take(limit + 1),
            ];

            bool limited = delta.Count > limit || hidden.Length > SyncRoomReply.MaxHiddenMessageIds;
            IReadOnlyList<MessageRecord> result = limited
                ? [.. all.OrderByDescending(static m => m.RoomSeq).Take(limit).Reverse()]
                : delta;

            return Task.FromResult(new RoomDelta(limited, this.AttachReactions(organizationId, roomId, memberId, result), clearedUpTo, hidden.Length > SyncRoomReply.MaxHiddenMessageIds ? [] : hidden));
        }
    }

    public Task<(bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryBeforeAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<MessageRecord> all = _messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs)
                && _members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? membership)
                    ? [.. msgs.Where(m => IsVisible(m, membership.ClearedBeforeSeq, _time.GetUtcNow()))]
                    : [];

            List<MessageRecord> page =
            [
                .. all.Where(m => m.RoomSeq < beforeRoomSeq).OrderByDescending(static m => m.RoomSeq).Take(limit + 1),
            ];

            bool hasMore = page.Count > limit;
            if (hasMore)
            {
                page.RemoveAt(page.Count - 1);
            }

            page.Reverse();
            return Task.FromResult<(bool HasMore, IReadOnlyList<MessageRecord> Messages)>((hasMore, this.AttachReactions(organizationId, roomId, memberId, page)));
        }
    }

    public async Task<(long BeforeRoomSeq, bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryAroundAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        MessageId messageId,
        int lead,
        int limit,
        CancellationToken ct = default)
    {
        long before;
        lock (_gate)
        {
            MessageRecord? target = _messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs)
                && _members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? membership)
                    ? msgs.Find(m => m.Id == messageId && IsVisible(m, membership.ClearedBeforeSeq, _time.GetUtcNow()) && !_hiddenMessages.Contains((organizationId, memberId, m.Id)))
                    : null;
            if (target is null)
            {
                return (0, false, []);
            }

            before = target.RoomSeq + lead;
        }

        (bool hasMore, IReadOnlyList<MessageRecord> page) = await this.GetRoomHistoryBeforeAsync(organizationId, roomId, memberId, before, limit, ct).ConfigureAwait(false);
        return (before, hasMore, page);
    }

    /// <summary>Test-only inspector of the outbox rows of one organization; not a port member.</summary>
    public IReadOnlyList<NotificationOutboxEntry> OutboxOf(OrganizationId organizationId)
    {
        lock (_gate)
        {
            return [.. _outbox.Where(e => e.OrganizationId == organizationId)];
        }
    }

    public Task<IReadOnlyList<ConversationLabelRecord>> ListMemberLabelsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<ConversationLabelRecord> list =
            [
                .. _labels.Values
                    .Where(l => l.OrganizationId == organizationId && l.MemberId == memberId)
                    .OrderBy(static l => l.SortOrder)
                    .ThenBy(static l => l.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static l => l.Id.Value)
                    .Select(l => l with { RoomIds = [.. l.RoomIds.Where(roomId => !this.IsDeletedRoomLocked(organizationId, roomId))] }),
            ];
            return Task.FromResult<IReadOnlyList<ConversationLabelRecord>>(list);
        }
    }

    public Task<(OpStatus Status, ConversationLabelRecord? Label)> UpsertMemberLabelAsync(
        ConversationLabelRecord label,
        bool isCreate,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(label);
        _ = ct;

        lock (_gate)
        {
            List<ConversationLabelRecord> existing =
            [
                .. _labels.Values.Where(l => l.OrganizationId == label.OrganizationId && l.MemberId == label.MemberId),
            ];

            if (isCreate)
            {
                if (existing.Count >= ChatDomainPolicy.MaxLabelsPerMember)
                {
                    return Task.FromResult<(OpStatus, ConversationLabelRecord?)>((OpStatus.Conflict, null));
                }
            }
            else if (!_labels.ContainsKey((label.OrganizationId, label.MemberId, label.Id)))
            {
                return Task.FromResult<(OpStatus, ConversationLabelRecord?)>((OpStatus.NotFound, null));
            }

            bool duplicateName = existing.Any(l =>
                l.Id != label.Id
                && string.Equals(l.Name, label.Name, StringComparison.OrdinalIgnoreCase));
            if (duplicateName)
            {
                return Task.FromResult<(OpStatus, ConversationLabelRecord?)>((OpStatus.Conflict, null));
            }

            List<RoomId> validRooms =
            [
                .. label.RoomIds.Where(roomId => !this.IsDeletedRoomLocked(label.OrganizationId, roomId)
                    && _members.ContainsKey((label.OrganizationId, roomId, label.MemberId))),
            ];

            ConversationLabelRecord saved = label with { RoomIds = validRooms };
            _labels[(label.OrganizationId, label.MemberId, label.Id)] = saved;
            return Task.FromResult<(OpStatus, ConversationLabelRecord?)>((OpStatus.Ok, saved));
        }
    }

    public Task<OpStatus> DeleteMemberLabelAsync(
        OrganizationId organizationId,
        MemberId memberId,
        LabelId labelId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            return Task.FromResult(_labels.Remove((organizationId, memberId, labelId))
                ? OpStatus.Ok
                : OpStatus.NotFound);
        }
    }

    public Task<OpStatus> SetRoomMemberLabelsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        IReadOnlyList<LabelId> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        _ = ct;

        lock (_gate)
        {
            if (this.IsDeletedRoomLocked(organizationId, roomId) || !_members.ContainsKey((organizationId, roomId, memberId)))
            {
                return Task.FromResult(OpStatus.NotFound);
            }

            HashSet<LabelId> targetSet = [.. labelIds];
            List<LabelId> keys =
            [
                .. _labels.Values
                    .Where(l => l.OrganizationId == organizationId && l.MemberId == memberId)
                    .Select(static l => l.Id),
            ];

            foreach (LabelId id in keys)
            {
                ConversationLabelRecord current = _labels[(organizationId, memberId, id)];
                bool shouldHave = targetSet.Contains(id);
                bool currentlyHas = current.RoomIds.Contains(roomId);
                if (shouldHave == currentlyHas)
                {
                    continue;
                }

                List<RoomId> updatedRooms = shouldHave
                    ? [.. current.RoomIds, roomId]
                    : [.. current.RoomIds.Where(r => r != roomId)];
                _labels[(organizationId, memberId, id)] = current with { RoomIds = updatedRooms };
            }

            return Task.FromResult(OpStatus.Ok);
        }
    }
}
