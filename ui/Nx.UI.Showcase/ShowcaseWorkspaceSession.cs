// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.Storage.LocalStore;

namespace Nx.UI.Showcase;

/// <summary>
/// Rich offline showcase <see cref="IWorkspaceSession"/> demonstrating Internal Chat (DM, public/private channels,
/// inline quote-replies, reactions, audited Oversee mode) and Omnichannel Inbox (Zalo personal + Facebook Messenger).
/// </summary>
public sealed partial class ShowcaseWorkspaceSession : IWorkspaceSession
{
    private const int FirstPageSize = 200;
    private readonly TimeProvider _time;
    private readonly Dictionary<Guid, ConversationRoomItem> _rooms = [];
    private readonly Dictionary<Guid, List<ChatMessageItem>> _messages = [];
    private readonly Dictionary<Guid, List<ConversationMemberItem>> _members = [];
    private readonly List<QuickReplyTemplate> _quickReplies = [];
    private readonly List<(Guid RoomId, bool IsTyping)> _typingHistory = [];
    private ShowcaseRoomPresence? _presence;
    private readonly List<(Guid RoomId, long UpToRoomSeq)> _markedReadHistory = [];
    private readonly List<ConversationLabelItem> _labels = [];
    private readonly InMemoryLocalWorkspaceStore _localStore = new();
    private string _showcasePassword = string.Empty;

    private readonly Guid _meId = Guid.Parse("01930000-0000-7000-8000-000000000100");
    private readonly Guid _minhAnhId = Guid.Parse("01930000-0000-7000-8000-000000000101");
    private readonly Guid _quocBaoId = Guid.Parse("01930000-0000-7000-8000-000000000102");
    private readonly Guid _thaoVyId = Guid.Parse("01930000-0000-7000-8000-000000000103");
    private readonly Guid _hoangNamId = Guid.Parse("01930000-0000-7000-8000-000000000104");

    /// <summary>Initializes a new <see cref="ShowcaseWorkspaceSession"/>.</summary>
    public ShowcaseWorkspaceSession(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        DateTimeOffset now = _time.GetUtcNow();

        Guid organizationId = Guid.Parse("01930000-0000-7000-8000-000000000001");
        PinnedServerEndpoint server = new()
        {
            HostKey = "chat.ppnsystems.vn:443",
            WebSocketUrl = "wss://chat.ppnsystems.vn/ws/",
            ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
        };

        this.Account = new ServerAccountDescriptor
        {
            ScopeKey = ServerScopeKey.Compute(server.HostKey, organizationId, _meId),
            Server = server,
            OrganizationId = organizationId,
            OrganizationName = "PPN Systems",
            OrganizationSlug = "ppn-systems",
            MemberId = _meId,
            DisplayName = "Nguyễn Văn Đạt",
            Email = "dat.nguyen@ppnsystems.vn",
            EffectivePermissions = new HashSet<string> { "compliance.oversee.read", "chat.channel.join_public", "chat.channel.create_public" },
        };

        this.SeedShowcaseData(now);
    }

    /// <inheritdoc />
    public ServerAccountDescriptor Account { get; private set; }

    /// <summary>Sets the server-computed organization Admin/Owner flag on the showcase account.</summary>
    public void SetOrganizationAdmin(bool isOrganizationAdmin)
    {
        if (this.Account.IsOrganizationAdmin == isOrganizationAdmin)
        {
            return;
        }

        this.Account = this.Account with { IsOrganizationAdmin = isOrganizationAdmin };
        this.OrganizationAdminChanged?.Invoke(isOrganizationAdmin);
    }

    /// <inheritdoc />
    public event Action<bool>? OrganizationAdminChanged;

    /// <summary>Recorded typing indicator calls for verification in tests.</summary>
    public IReadOnlyList<(Guid RoomId, bool IsTyping)> TypingHistory => _typingHistory;

    /// <inheritdoc />
    public IRoomPresenceSource Presence => this.ShowcasePresence;

    /// <summary>In-memory presence source tests and the showcase can drive directly.</summary>
    public ShowcaseRoomPresence ShowcasePresence => _presence ??= new ShowcaseRoomPresence((roomId, isTyping) => _typingHistory.Add((roomId, isTyping)));

    /// <summary>Recorded read-receipt calls for verification in tests.</summary>
    public IReadOnlyList<(Guid RoomId, long UpToRoomSeq)> MarkReadHistory => _markedReadHistory;

    /// <inheritdoc />
    public event Action<ChatMessageItem>? MessageReceived;

    /// <inheritdoc />
    public event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? LabelsChanged;

    /// <summary>Simulates a new incoming message from another participant on the active session.</summary>
    public ChatMessageItem SimulateIncomingMessage(Guid roomId, string senderName, string body, bool mentionsMe = false)
    {
        ArgumentNullException.ThrowIfNull(senderName);
        ArgumentNullException.ThrowIfNull(body);

        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            throw new InvalidOperationException("Room not found in showcase session.");
        }

        long nextSeq = room.LastSeq + 1;
        DateTimeOffset now = _time.GetUtcNow();
        ChatMessageItem msg = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = nextSeq,
            SenderId = _minhAnhId,
            SenderName = senderName,
            SenderColorIndex = 1,
            IsMine = false,
            IsFromCustomer = room.Section == WorkspaceSection.Omnichannel,
            MentionsMe = mentionsMe,
            Body = body,
            CreatedAtUtc = now,
        };

        _messages[roomId].Add(msg);
        _rooms[roomId] = room with
        {
            LastSeq = nextSeq,
            UnreadCount = room.UnreadCount + 1,
            MentionCount = mentionsMe ? room.MentionCount + 1 : room.MentionCount,
            LastMessageSenderPrefix = senderName + ": ",
            LastMessagePreview = body,
            LastActivityAtUtc = now,
        };

        this.MessageReceived?.Invoke(msg);
        return msg;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        _ = ct;
        List<ConversationRoomItem> list = [.. _rooms.Values];
        list.Sort(static (a, b) =>
        {
            int pinCmp = b.IsPinned.CompareTo(a.IsPinned);
            return pinCmp != 0 ? pinCmp : b.LastActivityAtUtc.CompareTo(a.LastActivityAtUtc);
        });
        return Task.FromResult<IReadOnlyList<ConversationRoomItem>>(list);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default)
    {
        this.MessageLoadCount++;
        return this.NewestPageAsync(roomId, ct);
    }

    private Task<IReadOnlyList<ChatMessageItem>> NewestPageAsync(Guid roomId, CancellationToken ct)
    {
        _ = ct;
        if (_messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            // As the server does: the newest page, the rest on demand.
            return Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. list.TakeLast(FirstPageSize)]);
        }

        return Task.FromResult<IReadOnlyList<ChatMessageItem>>([]);
    }

    /// <inheritdoc />
    public bool LastMessageLoadFailed(Guid roomId) => false;

    /// <inheritdoc />
    public IReadOnlyList<ChatMessageItem>? SyncedChanges(Guid roomId) => [];

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        _ = ct;
        if (_members.TryGetValue(roomId, out List<ConversationMemberItem>? list))
        {
            return Task.FromResult<IReadOnlyList<ConversationMemberItem>>([.. list]);
        }

        return Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]);
    }

    /// <inheritdoc />
    public Task<LoadQuickRepliesResult> LoadQuickRepliesAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [.. _quickReplies]));
    }

    /// <inheritdoc />
    public Task<ChatMessageItem> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        IReadOnlyList<ChannelMentionWire> channelMentions,
        CancellationToken ct = default)
    {
        _ = ct;
        _ = channelMentions;

        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            throw new InvalidOperationException("Room not found in showcase session.");
        }

        if (room.Kind == ConversationKind.Direct
            && room.PeerMemberId != Guid.Empty
            && !_friends.ContainsKey(room.PeerMemberId)
            && _blockedStrangerPeers.Contains(room.PeerMemberId))
        {
            return Task.FromResult(new ChatMessageItem
            {
                MessageId = clientMessageId,
                RoomId = roomId,
                RoomSeq = room.LastSeq,
                ClientMessageId = clientMessageId,
                SenderId = _meId,
                SenderName = this.Account.DisplayName,
                SenderColorIndex = 0,
                IsMine = true,
                Body = body,
                QuoteReply = quoteReply,
                DeliveryState = MessageDeliveryState.Failed,
                CreatedAtUtc = _time.GetUtcNow(),
            });
        }

        ChatMessageItem msg = this.AppendOutgoingMessage(
            room,
            clientMessageId,
            body,
            isInternalNote,
            quoteReply,
            attachment: null,
            previewText: body);

        return Task.FromResult(msg with { MentionedMemberIds = [.. mentionIds], MentionAll = mentionAll });
    }

    private ChatMessageItem AppendOutgoingMessage(
        ConversationRoomItem room,
        Guid clientMessageId,
        string body,
        bool isInternalNote,
        QuoteReplyPreview? quoteReply,
        ChatAttachmentPreview? attachment,
        string previewText)
    {
        long nextSeq = room.LastSeq + 1;
        DateTimeOffset now = _time.GetUtcNow();
        ChatMessageItem msg = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = room.RoomId,
            RoomSeq = nextSeq,
            ClientMessageId = clientMessageId,
            SenderId = _meId,
            SenderName = this.Account.DisplayName,
            SenderColorIndex = 0,
            IsMine = true,
            IsInternalNote = isInternalNote,
            Body = body,
            QuoteReply = quoteReply,
            Attachment = attachment,
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = now,
        };

        _messages[room.RoomId].Add(msg);
        _rooms[room.RoomId] = room with
        {
            LastSeq = nextSeq,
            LastReadSeq = nextSeq,
            LastMessageSenderPrefix = isInternalNote ? "Ghi chú: " : "Bạn: ",
            LastMessagePreview = previewText,
            LastActivityAtUtc = now,
        };

        return msg;
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleReactionAsync(
        Guid roomId,
        Guid messageId,
        string emoji,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.NotFound, []));
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].MessageId != messageId)
            {
                continue;
            }

            List<ReactionSummaryItem> updated = [.. list[i].Reactions];
            int idx = updated.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
            if (idx >= 0)
            {
                ReactionSummaryItem existing = updated[idx];
                if (existing.ReactedByMe)
                {
                    if (existing.Count <= 1)
                    {
                        updated.RemoveAt(idx);
                    }
                    else
                    {
                        updated[idx] = existing with { Count = existing.Count - 1, ReactedByMe = false };
                    }
                }
                else
                {
                    updated[idx] = existing with { Count = existing.Count + 1, ReactedByMe = true };
                }
            }
            else
            {
                updated.Add(new ReactionSummaryItem(emoji, 1, true));
            }

            list[i] = list[i] with { Reactions = updated };
            return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Ok, updated));
        }

        return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.NotFound, []));
    }

    /// <inheritdoc />
    public Task<OpStatus> MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        _ = ct;
        _markedReadHistory.Add((roomId, upToRoomSeq));
        if (_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            long newLastRead = Math.Max(room.LastReadSeq, Math.Min(upToRoomSeq, room.LastSeq));
            _rooms[roomId] = room with
            {
                LastReadSeq = newLastRead,
                UnreadCount = 0,
                MentionCount = 0,
            };
            this.RoomReadStateUpdated?.Invoke(roomId, newLastRead, 0);
        }

        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
    {
        _ = ct;
        _typingHistory.Add((roomId, isTyping));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ConversationRoomItem?> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate = true,
        IReadOnlyList<Guid>? initialMemberIds = null,
        CancellationToken ct = default)
    {
        _ = ct;
        Guid roomId = Guid.CreateVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        List<ConversationMemberItem> groupMembers =
        [
            new ConversationMemberItem
            {
                MemberId = _meId,
                DisplayName = this.Account.DisplayName,
                Role = RoomMemberRole.Owner,
                RoleLabel = "Chủ phòng",
                AvatarColorIndex = 0,
            },
        ];

        if (initialMemberIds is { Count: > 0 })
        {
            for (int i = 0; i < initialMemberIds.Count; i++)
            {
                Guid targetId = initialMemberIds[i];
                if (targetId == _meId || groupMembers.Exists(m => m.MemberId == targetId))
                {
                    continue;
                }

                ConversationMemberItem? directoryEntry = this.FindDirectoryMember(targetId);
                if (directoryEntry is not null)
                {
                    groupMembers.Add(directoryEntry with { Role = RoomMemberRole.Member, RoleLabel = "Thành viên" });
                }
            }
        }

        ConversationRoomItem room = new()
        {
            RoomId = roomId,
            Section = WorkspaceSection.InternalChat,
            Kind = isPrivate ? ConversationKind.PrivateChannel : ConversationKind.PublicChannel,
            Title = name,
            Topic = topic,
            AvatarColorIndex = AvatarPalette.FromId(roomId),
            MemberCount = groupMembers.Count,
            MyRole = RoomMemberRole.Owner,
            LastSeq = 1,
            LastReadSeq = 1,
            LastMessagePreview = "Nhóm đã được khởi tạo.",
            LastActivityAtUtc = now,
        };

        _rooms[roomId] = room;
        _messages[roomId] =
        [
            new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = roomId,
                RoomSeq = 1,
                SenderId = _meId,
                SenderName = this.Account.DisplayName,
                IsSystem = true,
                Body = "Nhóm đã được khởi tạo.",
                CreatedAtUtc = now,
            },
        ];
        _members[roomId] = groupMembers;

        return Task.FromResult<ConversationRoomItem?>(room);
    }

    private ConversationMemberItem? FindDirectoryMember(Guid memberId)
    {
        foreach (List<ConversationMemberItem> list in _members.Values)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].MemberId == memberId)
                {
                    return list[i];
                }
            }
        }

        // A colleague the search offers may not be in any room yet.
        return this.BuildShowcaseDirectory().FirstOrDefault(m => m.MemberId == memberId);
    }

    /// <inheritdoc />
    public bool IsPasswordChangeRequired { get; private set; }

    /// <inheritdoc />
    public event Action? PasswordChangeRequirementEnded;

    /// <summary>Gives the account a temporary password, for a test of the screen that holds it.</summary>
    /// <param name="temporaryPassword">The password a change has to name as the current one.</param>
    public void RequirePasswordChange(string temporaryPassword)
    {
        _showcasePassword = temporaryPassword;
        this.IsPasswordChangeRequired = true;
    }

    /// <summary>True if the most recent showcase password change requested revoking other sessions.</summary>
    public bool LastPasswordChangeRevokedOthers { get; private set; }

    /// <inheritdoc />
    public Task<(OpStatus Status, int MinPasswordLength)> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
    {
        _ = ct;
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
        {
            return Task.FromResult((OpStatus.Invalid, 8));
        }

        if (string.IsNullOrEmpty(currentPassword)
            || (!string.IsNullOrEmpty(_showcasePassword)
                && !string.Equals(currentPassword, _showcasePassword, StringComparison.Ordinal)))
        {
            return Task.FromResult((OpStatus.Forbidden, 0));
        }

        _showcasePassword = newPassword;
        this.LastPasswordChangeRevokedOthers = revokeOtherSessions;
        if (this.IsPasswordChangeRequired)
        {
            this.IsPasswordChangeRequired = false;
            this.PasswordChangeRequirementEnded?.Invoke();
        }

        return Task.FromResult((OpStatus.Ok, 0));
    }

    /// <inheritdoc />
    public Task<MemberSearchPage> SearchOrganizationMembersAsync(
        string query,
        MemberSearchCursor? after = null,
        CancellationToken ct = default)
    {
        _ = ct;
        FoldedQuery folded = FoldedQuery.Create(query);
        List<ConversationMemberItem> matches =
        [
            .. this.BuildShowcaseDirectory()
                .Where(m => m.MemberId != this.Account.MemberId && (folded.Matches(m.DisplayName) || folded.Matches(m.RoleLabel)))
                .OrderBy(static m => VietnameseTextFolder.Fold(m.DisplayName), StringComparer.Ordinal)
                .ThenBy(static m => m.MemberId),
        ];

        // Every match fits one page of seed data.
        _ = after;
        return Task.FromResult(new MemberSearchPage(OpStatus.Ok, matches, null));
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> ResolveMemberNamesAsync(
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyDictionary<Guid, string>>(this.BuildShowcaseDirectory()
            .Where(m => memberIds.Contains(m.MemberId))
            .ToDictionary(static m => m.MemberId, static m => m.DisplayName));
    }

    /// <inheritdoc />
    public Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default)
    {
        _ = ct;
        foreach (ConversationRoomItem existing in _rooms.Values)
        {
            if (existing.Section == WorkspaceSection.InternalChat
                && existing.Kind == ConversationKind.Direct
                && (existing.PeerMemberId == peerMemberId || existing.RoomId == peerMemberId))
            {
                return Task.FromResult<ConversationRoomItem?>(existing);
            }
        }

        IReadOnlyList<ConversationMemberItem> directory = this.BuildShowcaseDirectory();
        string title = "Đồng nghiệp";
        for (int i = 0; i < directory.Count; i++)
        {
            if (directory[i].MemberId == peerMemberId)
            {
                title = directory[i].DisplayName;
                break;
            }
        }

        ConversationRoomItem created = new()
        {
            RoomId = Guid.CreateVersion7(),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            PeerMemberId = peerMemberId,
            IsStranger = !_friends.ContainsKey(peerMemberId),
            Title = title,
            AvatarColorIndex = AvatarPalette.FromId(peerMemberId),
            LastSeq = 0,
            LastReadSeq = 0,
            MemberCount = 2,
            LastMessagePreview = string.Empty,
            LastActivityAtUtc = _time.GetUtcNow(),
        };

        _rooms[created.RoomId] = created;
        _messages[created.RoomId] = [];
        _members[created.RoomId] =
        [
            new() { MemberId = _meId, DisplayName = this.Account.DisplayName, RoleLabel = "Member", AvatarColorIndex = 0 },
            new() { MemberId = peerMemberId, DisplayName = title, RoleLabel = "Member", AvatarColorIndex = created.AvatarColorIndex },
        ];

        return Task.FromResult<ConversationRoomItem?>(created);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<ConversationLabelItem>>([.. _labels]);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
    {
        _ = ct;
        string trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 40)
        {
            return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Invalid, null));
        }

        Guid targetId = labelId == Guid.Empty ? Guid.CreateVersion7() : labelId;
        for (int i = 0; i < _labels.Count; i++)
        {
            if (_labels[i].LabelId != targetId
                && string.Equals(_labels[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Conflict, null));
            }
        }

        ConversationLabelItem item = new()
        {
            LabelId = targetId,
            Name = trimmed,
            ColorIndex = Math.Min(colorIndex, (byte)7),
            SortOrder = Math.Max(0, sortOrder),
            RoomIds = [.. roomIds],
        };

        int existingIndex = _labels.FindIndex(l => l.LabelId == targetId);
        if (existingIndex >= 0)
        {
            _labels[existingIndex] = item;
        }
        else
        {
            _labels.Add(item);
        }

        this.LabelsChanged?.Invoke([.. _labels]);
        return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Ok, item));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default)
    {
        _ = ct;
        int removed = _labels.RemoveAll(l => l.LabelId == labelId);
        if (removed == 0)
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        this.LabelsChanged?.Invoke([.. _labels]);
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
    {
        _ = ct;
        HashSet<Guid> targetSet = [.. labelIds];
        for (int i = 0; i < _labels.Count; i++)
        {
            ConversationLabelItem current = _labels[i];
            bool shouldHave = targetSet.Contains(current.LabelId);
            List<Guid> updated = [.. current.RoomIds];
            if (shouldHave && !updated.Contains(roomId))
            {
                updated.Add(roomId);
                _labels[i] = current with { RoomIds = updated };
            }
            else if (!shouldHave && updated.Remove(roomId))
            {
                _labels[i] = current with { RoomIds = updated };
            }
        }

        this.LabelsChanged?.Invoke([.. _labels]);
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadCachedRoomsAsync(CancellationToken ct = default)
        => this.LoadRoomsAsync(ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadCachedMessagesAsync(Guid roomId, CancellationToken ct = default)
        => this.NewestPageAsync(roomId, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadCachedMembersAsync(Guid roomId, CancellationToken ct = default)
        => this.LoadMembersAsync(roomId, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadCachedLabelsAsync(CancellationToken ct = default)
        => this.LoadLabelsAsync(ct);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default)
        => _localStore.LoadDraftsAsync(ct);

    /// <inheritdoc />
    public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default)
        => _localStore.SaveDraftAsync(roomId, draft, ct);

    /// <inheritdoc />
    public bool IsRoomKindKnown(Guid roomId) => true;

    /// <inheritdoc />
    public Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default)
        => _localStore.LoadKeptMessagesAsync(ct);

    /// <inheritdoc />
    public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default)
        => _localStore.SaveKeptMessageAsync(kept, ct);

    /// <inheritdoc />
    public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default)
        => _localStore.RemoveKeptMessageAsync(roomId, clientMessageId, ct);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default)
        => _localStore.LoadSavedAttachmentPathsAsync(ct);

    /// <inheritdoc />
    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default)
        => _localStore.SetSavedAttachmentPathAsync(messageId, localPath, ct);

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _localStore.DisposeAsync();

    private void SeedShowcaseData(DateTimeOffset now)
    {
        ShowcaseSeedCatalog.Populate(
            now,
            _meId,
            _minhAnhId,
            _quocBaoId,
            _thaoVyId,
            _hoangNamId,
            _rooms,
            _messages,
            _members,
            _quickReplies);

        List<Guid> internalRoomIds = [];
        foreach (ConversationRoomItem item in _rooms.Values)
        {
            if (item.Section == WorkspaceSection.InternalChat)
            {
                internalRoomIds.Add(item.RoomId);
            }
        }

        this.SeedShowcaseContacts(now);
        this.SeedShowcaseOmnichannelLabels();
        _labels.Clear();
        _labels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009001"),
            Name = "Communicate",
            ColorIndex = 0,
            SortOrder = 0,
            RoomIds = internalRoomIds.Count > 0 ? [internalRoomIds[0]] : [],
        });
        _labels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009002"),
            Name = "Student",
            ColorIndex = 1,
            SortOrder = 1,
            RoomIds = internalRoomIds.Count > 1 ? [internalRoomIds[1]] : [],
        });
        _labels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009003"),
            Name = "Agency",
            ColorIndex = 2,
            SortOrder = 2,
            RoomIds = internalRoomIds.Count > 2 ? [internalRoomIds[2]] : [],
        });
        _labels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009004"),
            Name = "Work",
            ColorIndex = 3,
            SortOrder = 3,
            RoomIds = internalRoomIds.Count > 3 ? [internalRoomIds[3]] : [],
        });
    }
}

/// <summary>In-memory <see cref="IRoomPresenceSource"/> whose events and read states are driven by the caller.</summary>
public sealed class ShowcaseRoomPresence(Action<Guid, bool>? onSent = null) : IRoomPresenceSource
{
    /// <inheritdoc />
    public event Action<Guid, Guid, bool>? TypingChanged;

    /// <inheritdoc />
    public event Action<Guid, Guid, long>? ReadReceived;

    /// <summary>Summary returned by <see cref="LoadReadStatesAsync"/>.</summary>
    public RoomReadReceiptSummary Summary { get; set; } = RoomReadReceiptSummary.Disabled;

    /// <summary>Number of <see cref="LoadReadStatesAsync"/> calls so far.</summary>
    public int LoadCount { get; private set; }

    /// <summary>Typing states the local member sent, in order.</summary>
    public List<(Guid RoomId, bool IsTyping)> Sent { get; } = [];

    /// <summary>Raises <see cref="TypingChanged"/>.</summary>
    public void RaiseTyping(Guid roomId, Guid memberId, bool isTyping) => this.TypingChanged?.Invoke(roomId, memberId, isTyping);

    /// <summary>Raises <see cref="ReadReceived"/>.</summary>
    public void RaiseRead(Guid roomId, Guid memberId, long lastReadSeq) => this.ReadReceived?.Invoke(roomId, memberId, lastReadSeq);

    /// <inheritdoc />
    public Task<RoomReadReceiptSummary> LoadReadStatesAsync(Guid roomId, CancellationToken ct)
    {
        _ = roomId;
        _ = ct;
        this.LoadCount++;
        return Task.FromResult(this.Summary);
    }

    /// <inheritdoc />
    public Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
    {
        _ = ct;
        this.Sent.Add((roomId, isTyping));
        onSent?.Invoke(roomId, isTyping);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
