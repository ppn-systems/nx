// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Storage;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession
{
    private readonly Dictionary<Guid, MemberProfileModel> _profiles = [];
    private readonly Dictionary<Guid, byte[]> _objectBytes = [];
    private readonly HashSet<Guid> _locallyCachedImageObjects = [];
    private readonly Dictionary<Guid, List<RoomBoardEntryItem>> _boardItems = [];
    private bool _managementSeeded;

    /// <inheritdoc />
    public Task<(OpStatus Status, MemberProfileModel? Profile)> GetMemberProfileAsync(
        Guid? targetMemberId = null,
        CancellationToken ct = default)
    {
        _ = ct;
        this.EnsureManagementSeeded();

        Guid id = targetMemberId is { } target && target != Guid.Empty ? target : _meId;
        if (_profiles.TryGetValue(id, out MemberProfileModel? profile))
        {
            return Task.FromResult<(OpStatus, MemberProfileModel?)>((OpStatus.Ok, this.AttachProfileBytes(profile)));
        }

        return Task.FromResult<(OpStatus, MemberProfileModel?)>((OpStatus.NotFound, null));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, MemberProfileModel? Profile)> ReadOwnProfileAsync(CancellationToken ct = default)
    {
        _ = ct;
        this.EnsureManagementSeeded();

        return Task.FromResult<(OpStatus, MemberProfileModel?)>(
            (OpStatus.Ok, _profiles[_meId] with { AvatarBytes = null, CoverBytes = null }));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, MemberProfileModel? Profile)> UpdateOwnProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default)
    {
        _ = ct;
        this.EnsureManagementSeeded();

        string trimmedName = (displayName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return Task.FromResult<(OpStatus, MemberProfileModel?)>((OpStatus.Invalid, null));
        }

        MemberProfileModel current = _profiles[_meId];
        MemberProfileModel updated = current with
        {
            DisplayName = trimmedName,
            BioDescription = (bioDescription ?? string.Empty).Trim(),
            Gender = gender,
            BirthDay = birthDay,
            BirthMonth = birthMonth,
            BirthYear = birthYear,
            PhoneNumber = (phoneNumber ?? string.Empty).Trim(),
            AvatarObjectId = avatarObjectId,
            CoverObjectId = coverObjectId,
        };

        _profiles[_meId] = updated;
        this.Account = this.Account with { DisplayName = trimmedName };
        return Task.FromResult<(OpStatus, MemberProfileModel?)>((OpStatus.Ok, this.AttachProfileBytes(updated)));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadProfileImageAsync(
        StorageObjectPurpose purpose,
        PickedMediaFile file,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        _ = purpose;
        _ = ct;

        Guid objectId = this.StageShowcaseObject(file.Data);
        return Task.FromResult((OpStatus.Ok, objectId));
    }

    /// <inheritdoc />
    public Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        _ = ct;

        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        List<ConversationMemberItem> list = _members.TryGetValue(roomId, out List<ConversationMemberItem>? existing)
            ? existing
            : [];
        _members[roomId] = list;

        IReadOnlyList<ConversationMemberItem> directory = this.GetDirectorySnapshot();
        int addedCount = 0;
        for (int i = 0; i < memberIds.Count; i++)
        {
            Guid targetId = memberIds[i];
            if (list.Exists(m => m.MemberId == targetId))
            {
                continue;
            }

            ConversationMemberItem? dirEntry = null;
            for (int j = 0; j < directory.Count; j++)
            {
                if (directory[j].MemberId == targetId)
                {
                    dirEntry = directory[j];
                    break;
                }
            }

            if (dirEntry is not null)
            {
                list.Add(dirEntry with { Role = RoomMemberRole.Member, RoleLabel = "Thành viên" });
                addedCount++;
            }
        }

        if (addedCount > 0)
        {
            _rooms[roomId] = room with { MemberCount = list.Count };
        }

        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> RemoveRoomMemberAsync(
        Guid roomId,
        Guid targetMemberId,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room)
            || !_members.TryGetValue(roomId, out List<ConversationMemberItem>? list))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        int removed = list.RemoveAll(m => m.MemberId == targetMemberId);
        if (removed > 0)
        {
            _rooms[roomId] = room with { MemberCount = list.Count };
            return Task.FromResult(OpStatus.Ok);
        }

        return Task.FromResult(OpStatus.NotFound);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetRoomMemberRoleAsync(
        Guid roomId,
        Guid targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_members.TryGetValue(roomId, out List<ConversationMemberItem>? list))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].MemberId == targetMemberId)
            {
                list[i] = list[i] with
                {
                    Role = role,
                    RoleLabel = role == RoomMemberRole.Moderator ? "Quản trị viên" : "Thành viên",
                };
                return Task.FromResult(OpStatus.Ok);
            }
        }

        return Task.FromResult(OpStatus.NotFound);
    }

    /// <inheritdoc />
    public Task<OpStatus> UpdateRoomProfileAsync(
        Guid roomId,
        string name,
        string topic,
        Guid avatarObjectId,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        string trimmedName = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return Task.FromResult(OpStatus.Invalid);
        }

        Guid effectiveAvatar = avatarObjectId != Guid.Empty ? avatarObjectId : room.AvatarObjectId;
        _rooms[roomId] = room with
        {
            Title = trimmedName,
            Topic = (topic ?? string.Empty).Trim(),
            AvatarObjectId = effectiveAvatar,
            AvatarBytes = effectiveAvatar != Guid.Empty && _objectBytes.TryGetValue(effectiveAvatar, out byte[]? bytes)
                ? bytes
                : room.AvatarBytes,
        };

        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadRoomAvatarAsync(
        Guid roomId,
        PickedMediaFile file,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        _ = roomId;
        _ = ct;

        Guid objectId = this.StageShowcaseObject(file.Data);
        return Task.FromResult((OpStatus.Ok, objectId));
    }

    /// <inheritdoc />
    public Task<OpStatus> UpdateRoomManagementAsync(
        Guid roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        _rooms[roomId] = room with
        {
            MemberPermissions = memberPermissions,
            HighlightAdminMessages = highlightAdminMessages,
            AllowNewMemberHistory = allowNewMemberHistory,
            DisappearingSeconds = disappearingSeconds,
        };

        return Task.FromResult(OpStatus.Ok);
    }

    /// <summary>Changes a room as another device or the admin portal would, and tells the workspace.</summary>
    public void ChangeRoomElsewhere(Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        ConversationRoomItem room = change(_rooms[roomId]);
        _rooms[roomId] = room;
        this.RoomPreferencesChanged?.Invoke([room]);
    }

    /// <summary>Gives or takes the right to manage the members of rooms one leads.</summary>
    public void SetCanManageRoomMembers(bool canManage)
    {
        HashSet<string> nodes = [.. this.Account.EffectivePermissions];
        _ = canManage ? nodes.Add("chat.room.manage_members") : nodes.Remove("chat.room.manage_members");
        this.Account = this.Account with { EffectivePermissions = nodes };
        this.OrganizationProfileChanged?.Invoke();
    }

    /// <inheritdoc />
    public Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(_rooms.Remove(roomId) ? OpStatus.Ok : OpStatus.NotFound);
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(_rooms.Remove(roomId) ? OpStatus.Ok : OpStatus.NotFound);
    }

    /// <inheritdoc />
    /// <remarks>Raised only by <see cref="ChangeRoomElsewhere"/>: the offline showcase has a single local writer.</remarks>
    public event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged;

    /// <inheritdoc />
    /// <remarks>Never raised: the offline showcase has a single local writer.</remarks>
    public event Action<Guid, bool>? RoomRemoved
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default)
        => Task.FromResult(OpStatus.Ok);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default)
    {
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        _rooms[roomId] = room with { IsSharingBlocked = isBlocked };
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        DateTimeOffset? mutedUntil = MuteTimestampCodec.FromWireUnixMs(mutedUntilUnixMs);

        _rooms[roomId] = room with
        {
            IsPinned = isPinned,
            IsMuted = mutedUntilUnixMs != 0,
            MutedUntilUtc = mutedUntil,
            IsHidden = isHidden,
        };

        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> ClearRoomHistoryAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        _ = ct;
        if (!_messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        _ = list.RemoveAll(m => m.RoomSeq <= upToRoomSeq);
        if (_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            _rooms[roomId] = room with
            {
                LastMessagePreview = string.Empty,
                LastMessageSenderPrefix = string.Empty,
                UnreadCount = 0,
                MentionCount = 0,
            };
        }

        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> ClearRoomHistoryForEveryoneAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
        => this.ClearRoomHistoryAsync(roomId, upToRoomSeq, ct);

    /// <inheritdoc />
    public Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        _ = ct;
        bool removed = _messages.TryGetValue(roomId, out List<ChatMessageItem>? list) && list.RemoveAll(m => m.MessageId == messageId) > 0;
        return Task.FromResult(removed ? OpStatus.Ok : OpStatus.NotFound);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetMessagePinnedAsync(
        Guid roomId,
        Guid messageId,
        bool isPinned,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].MessageId == messageId)
            {
                list[i] = list[i] with { IsPinned = isPinned };
                if (_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
                {
                    _rooms[roomId] = room with
                    {
                        PinnedMessageId = isPinned ? messageId : null,
                        PinnedMessagePreview = isPinned ? list[i].Body : null,
                    };
                }

                return Task.FromResult(OpStatus.Ok);
            }
        }

        return Task.FromResult(OpStatus.NotFound);
    }

    /// <inheritdoc />
    public Task<MessageSearchPage> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid? senderMemberId = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int limit = 30,
        MessageSearchCursor? before = null,
        CancellationToken ct = default)
    {
        _ = ct;
        List<ChatMessageItem> source = [];
        if (roomId == Guid.Empty)
        {
            foreach (List<ChatMessageItem> roomMessages in _messages.Values)
            {
                source.AddRange(roomMessages);
            }
        }
        else if (_messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            source.AddRange(list);
        }

        List<ChatMessageItem> matches = [];
        foreach (ChatMessageItem msg in source.OrderByDescending(static m => m.CreatedAtUtc).ThenByDescending(static m => m.MessageId))
        {
            if (msg.IsSystem || msg.IsRecalled)
            {
                continue;
            }

            if (before is { } cursor
                && (msg.CreatedAtUtc > cursor.CreatedAtUtc
                    || (msg.CreatedAtUtc == cursor.CreatedAtUtc && msg.MessageId.CompareTo(cursor.MessageId) >= 0)))
            {
                continue;
            }

            if (senderMemberId is { } s && s != Guid.Empty && msg.SenderId != s)
            {
                continue;
            }

            if (fromUtc is { } from && msg.CreatedAtUtc < from)
            {
                continue;
            }

            if (toUtc is { } to && msg.CreatedAtUtc > to)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(query)
                && !VietnameseTextFolder.ContainsFolded(msg.Body, query)
                && (roomId == Guid.Empty || !VietnameseTextFolder.ContainsFolded(msg.Attachment?.FileName ?? string.Empty, query)))
            {
                continue;
            }

            matches.Add(msg);
            if (matches.Count >= Math.Clamp(limit, 1, 100))
            {
                break;
            }
        }

        return Task.FromResult(new MessageSearchPage(OpStatus.Ok, matches));
    }

    /// <inheritdoc />
    public Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
    {
        _ = ct;
        List<ChatMessageItem> older = _messages.TryGetValue(roomId, out List<ChatMessageItem>? list)
            ? [.. list.Where(m => m.RoomSeq > 0 && m.RoomSeq < beforeRoomSeq).OrderBy(static m => m.RoomSeq)]
            : [];
        return Task.FromResult(new RoomHistoryPage(OpStatus.Ok, older.Count > limit, [.. older.TakeLast(limit)]));
    }

    /// <inheritdoc />
    public async Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default)
    {
        ChatMessageItem? target = _messages.TryGetValue(roomId, out List<ChatMessageItem>? list)
            ? list.Find(m => m.MessageId == messageId && m.RoomSeq > 0)
            : null;
        if (target is null)
        {
            return new RoomHistoryPage(OpStatus.Ok, false, []);
        }

        long before = target.RoomSeq + Math.Max(1, limit / 2);
        RoomHistoryPage page = await this.LoadRoomHistoryAsync(roomId, before, limit, ct).ConfigureAwait(false);
        return page with { BeforeRoomSeq = before };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadMutualGroupsAsync(
        Guid peerMemberId,
        CancellationToken ct = default)
    {
        _ = ct;
        List<ConversationRoomItem> mutual = [];
        foreach (ConversationRoomItem room in _rooms.Values)
        {
            if (room.Kind == ConversationKind.Direct || room.Section != WorkspaceSection.InternalChat)
            {
                continue;
            }

            if (_members.TryGetValue(room.RoomId, out List<ConversationMemberItem>? list)
                && list.Exists(m => m.MemberId == peerMemberId))
            {
                mutual.Add(room);
            }
        }

        return Task.FromResult<IReadOnlyList<ConversationRoomItem>>(mutual);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RoomBoardEntryItem>> LoadRoomBoardItemsAsync(
        Guid roomId,
        CancellationToken ct = default)
    {
        _ = ct;
        this.EnsureManagementSeeded();
        return Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>(
            _boardItems.TryGetValue(roomId, out List<RoomBoardEntryItem>? list) ? [.. list] : []);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, RoomBoardEntryItem? Item)> UpsertRoomBoardItemAsync(
        Guid itemId,
        Guid roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct = default)
    {
        _ = ct;
        this.EnsureManagementSeeded();

        string trimmedTitle = (title ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedTitle))
        {
            return Task.FromResult<(OpStatus, RoomBoardEntryItem?)>((OpStatus.Invalid, null));
        }

        if (!_boardItems.TryGetValue(roomId, out List<RoomBoardEntryItem>? list))
        {
            list = [];
            _boardItems[roomId] = list;
        }

        RoomBoardEntryItem? stored = list.Find(x => x.ItemId == itemId);
        if (itemId != Guid.Empty && stored is null)
        {
            return Task.FromResult<(OpStatus, RoomBoardEntryItem?)>((OpStatus.NotFound, null));
        }

        bool keepsTime = stored is { Kind: RoomBoardItemKind.Reminder } && stored.DueAtUtc == dueAtUtc;
        if (kind == RoomBoardItemKind.Reminder && !keepsTime && !(dueAtUtc > _time.GetUtcNow()))
        {
            return Task.FromResult<(OpStatus, RoomBoardEntryItem?)>((OpStatus.Invalid, null));
        }

        Guid effectiveId = stored?.ItemId ?? Guid.CreateVersion7();
        RoomBoardEntryItem entry = new()
        {
            ItemId = effectiveId,
            RoomId = roomId,
            AuthorId = stored?.AuthorId ?? _meId,
            AuthorName = stored?.AuthorName ?? this.Account.DisplayName,
            Kind = kind,
            Title = trimmedTitle,
            Content = (content ?? string.Empty).Trim(),
            DueAtUtc = kind == RoomBoardItemKind.Reminder ? dueAtUtc : null,
            IsPinned = isPinned,
            UpdatedAtUtc = _time.GetUtcNow(),
        };

        int idx = list.FindIndex(x => x.ItemId == effectiveId);
        if (idx >= 0)
        {
            list[idx] = entry;
        }
        else
        {
            list.Insert(0, entry);
        }

        return Task.FromResult<(OpStatus, RoomBoardEntryItem?)>((OpStatus.Ok, entry));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteRoomBoardItemAsync(Guid roomId, Guid itemId, CancellationToken ct = default)
    {
        _ = ct;
        if (_boardItems.TryGetValue(roomId, out List<RoomBoardEntryItem>? list))
        {
            _ = list.RemoveAll(x => x.ItemId == itemId);
            return Task.FromResult(OpStatus.Ok);
        }

        return Task.FromResult(OpStatus.NotFound);
    }

    /// <inheritdoc />
    public Task<ChatMessageItem> RepeatAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default)
        => this.SendAttachmentMessageAsync(roomId, clientMessageId, file, captionBody, quoteReply, mentionIds, mentionAll, ct);

    /// <inheritdoc />
    public Task<ChatMessageItem> SendAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        PickedMediaFile file,
        string captionBody,
        QuoteReplyPreview? quoteReply,
        IReadOnlyList<Guid> mentionIds,
        bool mentionAll,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        _ = ct;

        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            throw new InvalidOperationException("Room not found in showcase session.");
        }

        Guid objectId = this.StageShowcaseObject(file.Data);
        bool isImage = file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        if (isImage)
        {
            // Sent images are "on this device" (mirrors the real client's upload write-through to the media cache).
            _ = _locallyCachedImageObjects.Add(objectId);
        }

        string body = string.IsNullOrWhiteSpace(captionBody) ? file.FileName : captionBody.Trim();
        ChatAttachmentPreview attachment = ChatAttachmentPreview.Create(
            objectId,
            file.FileName,
            file.ContentType,
            file.Data.LongLength,
            isImage ? file.Data : null,
            file.ImageWidth,
            file.ImageHeight);

        ChatMessageItem msg = this.AppendOutgoingMessage(
            room,
            clientMessageId,
            body,
            isInternalNote: false,
            quoteReply,
            attachment,
            previewText: file.FileName);

        return Task.FromResult(msg with { MentionedMemberIds = [.. mentionIds], MentionAll = mentionAll });
    }

    /// <inheritdoc />
    public Task<ChatMessageItem> ForwardAttachmentMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        ChatAttachmentPreview attachment,
        string captionBody,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        _ = ct;

        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            throw new InvalidOperationException("Room not found in showcase session.");
        }

        string body = string.IsNullOrWhiteSpace(captionBody) ? attachment.FileName : captionBody.Trim();
        ChatAttachmentPreview clone = ChatAttachmentPreview.Create(
            clientMessageId,
            attachment.FileName,
            attachment.ContentType,
            attachment.SizeBytes,
            attachment.ImageBytes,
            attachment.ImageWidth,
            attachment.ImageHeight);
        if (_objectBytes.TryGetValue(attachment.ObjectId, out byte[]? bytes))
        {
            _objectBytes[clientMessageId] = bytes;
        }

        ChatMessageItem msg = this.AppendOutgoingMessage(
            room,
            clientMessageId,
            body,
            isInternalNote: false,
            quoteReply: null,
            clone,
            previewText: attachment.FileName);

        return Task.FromResult(msg);
    }

    /// <inheritdoc />
    public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(_objectBytes.GetValueOrDefault(objectId));
    }

    /// <inheritdoc />
    public bool IsObjectCachedLocally(Guid objectId) => _locallyCachedImageObjects.Contains(objectId);

    /// <inheritdoc />
    public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(_locallyCachedImageObjects.Contains(objectId) ? _objectBytes.GetValueOrDefault(objectId) : null);
    }

    private void EnsureManagementSeeded()
    {
        if (_managementSeeded)
        {
            return;
        }

        _managementSeeded = true;
        DateTimeOffset now = _time.GetUtcNow();

        _profiles[_meId] = new MemberProfileModel
        {
            MemberId = _meId,
            DisplayName = this.Account.DisplayName,
            Email = this.Account.Email,
            PhoneNumber = "+84 900 123 456",
            BioDescription = "https://ppnsystems.vn",
            Gender = MemberGender.Male,
            BirthDay = 5,
            BirthMonth = 7,
            BirthYear = 2006,
        };

        _profiles[_minhAnhId] = new MemberProfileModel
        {
            MemberId = _minhAnhId,
            DisplayName = "Nguyễn Minh Anh",
            Email = "minhanh@ppnsystems.vn",
            PhoneNumber = "+84 900 222 333",
            BioDescription = "Product & Engineering",
            Gender = MemberGender.Female,
            BirthDay = 14,
            BirthMonth = 9,
            BirthYear = 1997,
        };

        _profiles[_quocBaoId] = new MemberProfileModel
        {
            MemberId = _quocBaoId,
            DisplayName = "Trần Quốc Bảo",
            Email = "quocbao@ppnsystems.vn",
            PhoneNumber = "+84 900 444 555",
            BioDescription = "Backend & Infrastructure",
            Gender = MemberGender.Male,
            BirthDay = 20,
            BirthMonth = 3,
            BirthYear = 1995,
        };

        _profiles[_thaoVyId] = new MemberProfileModel
        {
            MemberId = _thaoVyId,
            DisplayName = "Lê Thảo Vy",
            Email = "thaovy@ppnsystems.vn",
            BioDescription = "Customer Success",
            Gender = MemberGender.Female,
        };

        _profiles[_hoangNamId] = new MemberProfileModel
        {
            MemberId = _hoangNamId,
            DisplayName = "Phạm Hoàng Nam",
            Email = "hoangnam@ppnsystems.vn",
            BioDescription = "QA & Operations",
            Gender = MemberGender.Male,
        };

        _profiles[_anhTuanId] = new MemberProfileModel
        {
            MemberId = _anhTuanId,
            DisplayName = "Anh Tuấn Lê",
            Email = "anhtuan.le@ppnsystems.vn",
            BioDescription = "Điều phối vận hành khu vực",
            Gender = MemberGender.Male,
        };

        _profiles[_buiTruongId] = new MemberProfileModel
        {
            MemberId = _buiTruongId,
            DisplayName = "Bùi Trường",
            Email = "truong.bui@ppnsystems.vn",
            BioDescription = "Chăm sóc khách hàng doanh nghiệp",
            Gender = MemberGender.Male,
        };

        _profiles[_vuongBaoId] = new MemberProfileModel
        {
            MemberId = _vuongBaoId,
            DisplayName = "Vương Bảo",
            Email = "vuongbao@ppnsystems.vn",
            BioDescription = "Phát triển kinh doanh",
            Gender = MemberGender.Male,
        };

        _profiles[_thaoHienId] = new MemberProfileModel
        {
            MemberId = _thaoHienId,
            DisplayName = "Thảo Hiền",
            Email = "thaohien@ppnsystems.vn",
            BioDescription = "Đào tạo & Nhân sự",
            Gender = MemberGender.Female,
        };

        _profiles[_doThiToiId] = new MemberProfileModel
        {
            MemberId = _doThiToiId,
            DisplayName = "Đỗ Thị Tới",
            Email = "thitoi.do@ppnsystems.vn",
            BioDescription = "Vận hành nội bộ",
            Gender = MemberGender.Female,
        };

        _profiles[_thanhHungId] = new MemberProfileModel
        {
            MemberId = _thanhHungId,
            DisplayName = "Thanh Hùng",
            Email = "thanhhung@ppnsystems.vn",
            BioDescription = "Kế hoạch & Tài chính",
            Gender = MemberGender.Male,
        };

        foreach (ConversationRoomItem room in _rooms.Values)
        {
            if (room.Kind == ConversationKind.Direct)
            {
                if (room.PeerMemberId == Guid.Empty)
                {
                    Guid peerId = string.Equals(room.Title, "Nguyễn Minh Anh", StringComparison.Ordinal)
                        ? _minhAnhId
                        : _quocBaoId;
                    _rooms[room.RoomId] = room with { PeerMemberId = peerId };
                }
            }
            else if (room.Section == WorkspaceSection.InternalChat)
            {
                _rooms[room.RoomId] = room with { MyRole = RoomMemberRole.Owner };
                _boardItems[room.RoomId] =
                [
                    new RoomBoardEntryItem
                    {
                        ItemId = Guid.CreateVersion7(),
                        RoomId = room.RoomId,
                        AuthorId = _meId,
                        AuthorName = this.Account.DisplayName,
                        Kind = RoomBoardItemKind.Reminder,
                        Title = "Họp đồng bộ tiến độ tuần",
                        Content = "Thứ Sáu 09:00",
                        DueAtUtc = now.AddDays(2),
                        IsPinned = true,
                        UpdatedAtUtc = now,
                    },
                    new RoomBoardEntryItem
                    {
                        ItemId = Guid.CreateVersion7(),
                        RoomId = room.RoomId,
                        AuthorId = _minhAnhId,
                        AuthorName = "Nguyễn Minh Anh",
                        Kind = RoomBoardItemKind.Note,
                        Title = "Quy ước bàn giao",
                        Content = "Đính kèm biên bản kiểm thử trước khi phát hành.",
                        IsPinned = false,
                        UpdatedAtUtc = now.AddHours(-3),
                    },
                ];
            }
        }
    }

    private MemberProfileModel AttachProfileBytes(MemberProfileModel profile)
        => profile with
        {
            AvatarBytes = profile.AvatarObjectId != Guid.Empty && _objectBytes.TryGetValue(profile.AvatarObjectId, out byte[]? av) ? av : null,
            CoverBytes = profile.CoverObjectId != Guid.Empty && _objectBytes.TryGetValue(profile.CoverObjectId, out byte[]? cv) ? cv : null,
        };

    private Guid StageShowcaseObject(byte[] data)
    {
        Guid objectId = Guid.CreateVersion7();
        _objectBytes[objectId] = data;
        return objectId;
    }

    private IReadOnlyList<ConversationMemberItem> GetDirectorySnapshot()
        => this.BuildShowcaseDirectory();
}
