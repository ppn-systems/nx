// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession
{
    private readonly List<ConversationLabelItem> _omnichannelLabels = [];
    private FakeWorkspaceInboxClient? _inbox;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? OmnichannelLabelsChanged;

    /// <inheritdoc />
    public event Action<ConversationRoomItem>? OmnichannelConversationChanged;

#pragma warning disable CS0067
    /// <inheritdoc />
    public event Action<Guid>? OmnichannelConversationGone
    {
        add { }
        remove { }
    }

    // The offline showcase has no catch-up, so there is nothing to subscribe to.
    /// <inheritdoc />
    public event Action<Guid>? OmnichannelMessagesCaughtUp
    {
        add { }
        remove { }
    }
#pragma warning restore CS0067

    /// <inheritdoc />
    public IInboxClient InboxClient => _inbox ??= new FakeWorkspaceInboxClient(_rooms, _messages, _omnichannelLabels);

    /// <inheritdoc />
    /// <remarks>Always null: the offline showcase simulates no friend requests, so the entry stays hidden.</remarks>
    public IChannelFriendRequestClient? FriendRequestClient => null;

    /// <inheritdoc />
    /// <remarks>Always null: the offline showcase has no group participants, so the section stays hidden.</remarks>
    public IGroupParticipantClient? GroupParticipantClient => null;

    /// <inheritdoc />
    /// <remarks>Always null: the offline showcase has no provider history, so the strip stays hidden.</remarks>
    public IConversationHistoryClient? ConversationHistoryClient => null;

    /// <inheritdoc />
    /// <remarks>Always null: the offline showcase has no agent availability service, so the feature stays hidden.</remarks>
    public IAgentAvailabilityClient? AgentAvailabilityClient => null;

    /// <inheritdoc />
    /// <remarks>Always false: the offline showcase holds every omnichannel permission node.</remarks>
    public bool IsChannelAccountManager(Guid channelAccountId) => false;

    /// <inheritdoc />
    public Task<OpStatus> SetOmnichannelManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct = default)
        => Task.FromResult(OpStatus.Forbidden);

    /// <inheritdoc />
    /// <remarks>Never raised: the offline showcase has no channel accounts.</remarks>
    public event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]);

    /// <inheritdoc />
    /// <remarks>Never raised: the offline showcase has a single local writer.</remarks>
    public event Action<IReadOnlyList<QuickReplyTemplate>>? QuickRepliesChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<OmnichannelPermissionSet>? OmnichannelPermissionsChanged;

    /// <inheritdoc />
    public OmnichannelPermissionSet OmnichannelPermissions { get; private set; } = FakeWorkspaceData.AllPermissions;

    /// <summary>Gives the member these rights to customer conversations, as an admin would while the app is open.</summary>
    public void SetOmnichannelPermissions(OmnichannelPermissionSet permissions)
    {
        this.OmnichannelPermissions = permissions;
        this.OmnichannelPermissionsChanged?.Invoke(permissions);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, string Phone)> LoadOmnichannelContactAsync(Guid roomId, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(
            _rooms.TryGetValue(roomId, out ConversationRoomItem? room)
                ? (OpStatus.Ok, room.CustomerHandle)
                : (OpStatus.NotFound, string.Empty));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PhoneDuplicateItem>> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default)
    {
        _ = ct;
        List<ConversationRoomItem> customers =
        [
            .. _rooms.Values.Where(static r => r.Section == WorkspaceSection.Omnichannel && !r.IsGroup && r.ChannelContactId != Guid.Empty),
        ];
        string phone = customers.Find(r => r.ChannelContactId == contactId)?.CustomerHandle ?? string.Empty;
        return Task.FromResult<IReadOnlyList<PhoneDuplicateItem>>(
        [
            .. customers
                .Where(r => r.ChannelContactId != contactId && phone.Length > 0 && r.CustomerHandle == phone)
                .OrderByDescending(static r => r.LastActivityAtUtc)
                .DistinctBy(static r => r.ChannelContactId)
                .Select(static r => new PhoneDuplicateItem(r.ChannelContactId, r.Title, r.RoomId, r.ChannelAccountId, r.ExternalChannel!.Value)),
        ]);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationRoomItem? Room)> MakeOmnichannelConversationKnownAsync(Guid roomId, CancellationToken ct = default)
    {
        return _rooms.TryGetValue(roomId, out ConversationRoomItem? room) && room.Section == WorkspaceSection.Omnichannel
            ? Task.FromResult<(OpStatus, ConversationRoomItem?)>((OpStatus.Ok, room))
            : Task.FromResult<(OpStatus, ConversationRoomItem?)>((OpStatus.NotFound, null));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);
        _ = ct;

        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return Task.FromResult<(OpStatus, IReadOnlyList<Guid>, string)>((OpStatus.NotFound, [], string.Empty));
        }

        IReadOnlyList<ConversationMemberItem> directory = this.GetDirectorySnapshot();
        List<Guid> resolvedIds = [];
        List<string> resolvedNames = [];
        HashSet<Guid> seen = [];

        if (!_members.TryGetValue(roomId, out List<ConversationMemberItem>? roomMembers))
        {
            roomMembers = [];
            _members[roomId] = roomMembers;
        }

        for (int i = 0; i < assigneeMemberIds.Count; i++)
        {
            Guid memberId = assigneeMemberIds[i];
            if (memberId == Guid.Empty || !seen.Add(memberId))
            {
                continue;
            }

            ConversationMemberItem? resolved = this.ResolveMemberForAssignment(memberId, directory);
            if (resolved is null)
            {
                continue;
            }

            resolvedIds.Add(resolved.MemberId);
            resolvedNames.Add(resolved.DisplayName);

            bool alreadyInRoom = false;
            for (int m = 0; m < roomMembers.Count; m++)
            {
                if (roomMembers[m].MemberId == resolved.MemberId)
                {
                    alreadyInRoom = true;
                    break;
                }
            }

            if (!alreadyInRoom)
            {
                roomMembers.Add(resolved with { Role = RoomMemberRole.Member });
            }
        }

        string summary = string.Join(", ", resolvedNames);
        _rooms[roomId] = room with
        {
            AssigneeMemberIds = resolvedIds,
            AssigneeName = summary,
        };

        return Task.FromResult<(OpStatus, IReadOnlyList<Guid>, string)>((OpStatus.Ok, resolvedIds, summary));
    }

    /// <inheritdoc />
    public Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerPhone,
        CancellationToken ct = default)
    {
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        string trimmedName = (customerName ?? string.Empty).Trim();
        if (trimmedName.Length == 0 && room.ContactName.Length > 0)
        {
            return Task.FromResult(OpStatus.Invalid);
        }

        string trimmedHandle = (customerPhone ?? string.Empty).Trim();
        _rooms[roomId] = room with
        {
            Title = trimmedName.Length > 0 ? trimmedName : room.Title,
            ContactName = trimmedName,
            CustomerHandle = trimmedHandle,
        };
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public string? FindChannelAccountName(Guid channelAccountId)
        => channelAccountId == FakeWorkspaceData.ShowcaseChannelAccountId ? "PPN Systems" : null;

    /// <inheritdoc />
    public Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
    {
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? survivor))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        if (sourceContactIds is not { Count: > 0 })
        {
            return Task.FromResult(OpStatus.Invalid);
        }

        // The conversations of the merged customers move to the one that stays, as the server moves them.
        foreach (ConversationRoomItem moved in _rooms.Values.Where(r => sourceContactIds.Contains(r.ChannelContactId)).ToList())
        {
            _rooms[moved.RoomId] = moved with { ChannelContactId = survivor.ChannelContactId };
            this.OmnichannelConversationChanged?.Invoke(_rooms[moved.RoomId]);
        }

        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        Guid id,
        QuickReplyScope scope,
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default)
    {
        _ = ct;
        string normalizedShortcut = NormalizeQuickReplyShortcut(shortcut);
        string trimmedTitle = (title ?? string.Empty).Trim();
        string trimmedContent = (content ?? string.Empty).Trim();

        if (normalizedShortcut.Length <= 1 || string.IsNullOrEmpty(trimmedTitle) || string.IsNullOrEmpty(trimmedContent))
        {
            return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Invalid, [.. _quickReplies]));
        }

        int existingIndex = id == Guid.Empty
            ? _quickReplies.FindIndex(q => string.Equals(q.Shortcut, normalizedShortcut, StringComparison.OrdinalIgnoreCase))
            : _quickReplies.FindIndex(q => q.Id == id);
        QuickReplyTemplate updated = new(
            existingIndex >= 0 ? _quickReplies[existingIndex].Id : Guid.CreateVersion7(),
            existingIndex >= 0 ? _quickReplies[existingIndex].Scope : scope,
            normalizedShortcut,
            trimmedTitle,
            trimmedContent);
        if (existingIndex >= 0)
        {
            _quickReplies[existingIndex] = updated;
        }
        else
        {
            _quickReplies.Add(updated);
        }

        return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Ok, [.. _quickReplies]));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        Guid id,
        CancellationToken ct = default)
    {
        _ = ct;
        int removed = _quickReplies.RemoveAll(q => q.Id == id);
        return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>(
            (removed == 0 ? OpStatus.NotFound : OpStatus.Ok, [.. _quickReplies]));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<ConversationLabelItem>>([.. _omnichannelLabels]);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelLabelAsync(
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
        for (int i = 0; i < _omnichannelLabels.Count; i++)
        {
            if (_omnichannelLabels[i].LabelId != targetId
                && string.Equals(_omnichannelLabels[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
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

        int existingIndex = _omnichannelLabels.FindIndex(l => l.LabelId == targetId);
        if (existingIndex >= 0)
        {
            _omnichannelLabels[existingIndex] = item;
        }
        else
        {
            _omnichannelLabels.Add(item);
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Ok, item));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default)
    {
        _ = ct;
        int removed = _omnichannelLabels.RemoveAll(l => l.LabelId == labelId);
        if (removed == 0)
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetOmnichannelRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        _ = ct;

        HashSet<Guid> targetSet = [.. labelIds];
        for (int i = 0; i < _omnichannelLabels.Count; i++)
        {
            ConversationLabelItem current = _omnichannelLabels[i];
            bool shouldHave = targetSet.Contains(current.LabelId);
            List<Guid> updated = [.. current.RoomIds];
            if (shouldHave && !updated.Contains(roomId))
            {
                updated.Add(roomId);
                _omnichannelLabels[i] = current with { RoomIds = updated };
            }
            else if (!shouldHave && updated.Remove(roomId))
            {
                _omnichannelLabels[i] = current with { RoomIds = updated };
            }
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult(OpStatus.Ok);
    }

    private ConversationMemberItem? ResolveMemberForAssignment(Guid memberId, IReadOnlyList<ConversationMemberItem> directory)
    {
        if (memberId == _meId)
        {
            return new ConversationMemberItem
            {
                MemberId = _meId,
                DisplayName = this.Account.DisplayName,
                RoleLabel = "Quản trị viên",
                AvatarColorIndex = AvatarPalette.FromId(_meId),
            };
        }

        for (int i = 0; i < directory.Count; i++)
        {
            if (directory[i].MemberId == memberId)
            {
                return directory[i];
            }
        }

        return null;
    }

    private void SeedShowcaseOmnichannelLabels()
    {
        Guid omniZaloId = Guid.Parse("01930000-0000-7000-8000-000000002001");
        Guid omniFbId = Guid.Parse("01930000-0000-7000-8000-000000002002");

        _omnichannelLabels.Clear();
        _omnichannelLabels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009101"),
            Name = "VIP",
            ColorIndex = 4,
            SortOrder = 0,
            RoomIds = _rooms.ContainsKey(omniZaloId) ? [omniZaloId] : [],
        });
        _omnichannelLabels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009102"),
            Name = "Báo giá",
            ColorIndex = 3,
            SortOrder = 1,
            RoomIds = _rooms.ContainsKey(omniZaloId) ? [omniZaloId] : [],
        });
        _omnichannelLabels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009103"),
            Name = "Doanh nghiệp",
            ColorIndex = 2,
            SortOrder = 2,
            RoomIds = _rooms.ContainsKey(omniZaloId) ? [omniZaloId] : [],
        });
        _omnichannelLabels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009104"),
            Name = "Tư vấn dịch vụ",
            ColorIndex = 5,
            SortOrder = 3,
            RoomIds = _rooms.ContainsKey(omniFbId) ? [omniFbId] : [],
        });
        _omnichannelLabels.Add(new ConversationLabelItem
        {
            LabelId = Guid.Parse("01930000-0000-7000-8000-000000009105"),
            Name = "Khiếu nại",
            ColorIndex = 0,
            SortOrder = 4,
            RoomIds = [],
        });
    }

    private static string NormalizeQuickReplyShortcut(string? shortcut)
    {
        string trimmed = (shortcut ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        return trimmed.ToLowerInvariant();
    }
}
