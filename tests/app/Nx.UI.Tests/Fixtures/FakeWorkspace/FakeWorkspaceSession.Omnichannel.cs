// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private readonly List<ConversationLabelItem> _omnichannelLabels = [];
    private FakeWorkspaceInboxClient? _inbox;
    private FakeTags? _tagCalls;
    private FakeQuickReplies? _quickReplyCalls;

#pragma warning disable CS0067
#pragma warning restore CS0067

    /// <inheritdoc />
    public IInboxClient InboxClient => _inbox ??= new FakeWorkspaceInboxClient(_rooms, _messages, _omnichannelLabels);

    /// <inheritdoc />
    public IChannelFriendRequestClient FriendRequestClient { get; } = new FakeWorkspaceFriendRequestClient();

    /// <inheritdoc />
    public IGroupParticipantClient GroupParticipantClient { get; } = new FakeWorkspaceGroupParticipantClient();

    /// <inheritdoc />
    public IConversationHistoryClient ConversationHistoryClient { get; } = new FakeWorkspaceHistoryClient();

    /// <inheritdoc />
    public IAgentAvailabilityClient AgentAvailabilityClient { get; } = new FakeWorkspaceAvailabilityClient();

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
    public IQuickReplyWorkspaceSession QuickReplies => _quickReplyCalls ??= new FakeQuickReplies(this);

    private sealed class FakeQuickReplies(FakeWorkspaceSession session) : IQuickReplyWorkspaceSession
    {
        // Never raised: the fake has a single local writer.
        public event Action<IReadOnlyList<QuickReplyTemplate>>? QuickRepliesChanged
        {
            add { }
            remove { }
        }

        public Task<LoadQuickRepliesResult> LoadQuickRepliesAsync(CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [.. session._quickReplies]));
        }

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
                return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Invalid, [.. session._quickReplies]));
            }

            int existingIndex = id == Guid.Empty
                ? session._quickReplies.FindIndex(q => string.Equals(q.Shortcut, normalizedShortcut, StringComparison.OrdinalIgnoreCase))
                : session._quickReplies.FindIndex(q => q.Id == id);
            QuickReplyTemplate updated = new(
                existingIndex >= 0 ? session._quickReplies[existingIndex].Id : Guid.CreateVersion7(),
                existingIndex >= 0 ? session._quickReplies[existingIndex].Scope : scope,
                normalizedShortcut,
                trimmedTitle,
                trimmedContent);
            if (existingIndex >= 0)
            {
                session._quickReplies[existingIndex] = updated;
            }
            else
            {
                session._quickReplies.Add(updated);
            }

            return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Ok, [.. session._quickReplies]));
        }

        public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
            Guid id,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public IConversationLabelWorkspaceSession Tags => _tagCalls ??= new FakeTags(this);

    private sealed class FakeTags(FakeWorkspaceSession session) : IConversationLabelWorkspaceSession
    {
        public event Action<IReadOnlyList<ConversationLabelItem>>? LabelsChanged;

        public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult<IReadOnlyList<ConversationLabelItem>>([.. session._omnichannelLabels]);
        }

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
            for (int i = 0; i < session._omnichannelLabels.Count; i++)
            {
                if (session._omnichannelLabels[i].LabelId != targetId
                    && string.Equals(session._omnichannelLabels[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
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

            int existingIndex = session._omnichannelLabels.FindIndex(l => l.LabelId == targetId);
            if (existingIndex >= 0)
            {
                session._omnichannelLabels[existingIndex] = item;
            }
            else
            {
                session._omnichannelLabels.Add(item);
            }

            this.LabelsChanged?.Invoke([.. session._omnichannelLabels]);
            return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Ok, item));
        }

        public Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<OpStatus> SetRoomLabelsAsync(
            Guid roomId,
            IReadOnlyList<Guid> labelIds,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(labelIds);
            _ = ct;

            HashSet<Guid> targetSet = [.. labelIds];
            for (int i = 0; i < session._omnichannelLabels.Count; i++)
            {
                ConversationLabelItem current = session._omnichannelLabels[i];
                bool shouldHave = targetSet.Contains(current.LabelId);
                List<Guid> updated = [.. current.RoomIds];
                if (shouldHave && !updated.Contains(roomId))
                {
                    updated.Add(roomId);
                    session._omnichannelLabels[i] = current with { RoomIds = updated };
                }
                else if (!shouldHave && updated.Remove(roomId))
                {
                    session._omnichannelLabels[i] = current with { RoomIds = updated };
                }
            }

            this.LabelsChanged?.Invoke([.. session._omnichannelLabels]);
            return Task.FromResult(OpStatus.Ok);
        }
    }

    private void SeedOmnichannelLabels()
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

    private FakeChannelAccounts? _channelAccountsCalls;

    /// <inheritdoc />
    public IChannelAccountWorkspaceSession ChannelAccounts => _channelAccountsCalls ??= new FakeChannelAccounts();

    private sealed class FakeChannelAccounts : IChannelAccountWorkspaceSession
    {
        /// <inheritdoc />
        /// <remarks>Always false: the fake holds every omnichannel permission node.</remarks>
        public bool IsChannelAccountManager(Guid channelAccountId) => false;

        /// <inheritdoc />
        public bool HasNoChannelAccount => false;

        /// <inheritdoc />
        /// <remarks>Never raised: the fake has no channel accounts.</remarks>
        public event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]);

        /// <inheritdoc />
        public string? FindChannelAccountName(Guid channelAccountId)
            => channelAccountId == FakeWorkspaceData.SeedChannelAccountId ? "PPN Systems" : null;
    }

    private FakeCustomerContacts? _customerContactsCalls;

    /// <inheritdoc />
    public ICustomerContactWorkspaceSession CustomerContacts => _customerContactsCalls ??= new FakeCustomerContacts(this);

    private sealed class FakeCustomerContacts(FakeWorkspaceSession session) : ICustomerContactWorkspaceSession
    {
        /// <inheritdoc />
        public Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
            Guid roomId,
            string customerName,
            string customerPhone,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyList<PhoneDuplicateItem>> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default)
        {
            _ = ct;
            List<ConversationRoomItem> customers =
            [
                .. session._rooms.Values.Where(static r => r.Section == WorkspaceSection.Omnichannel && !r.IsGroup && r.ChannelContactId != Guid.Empty),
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
        public Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<(OpStatus Status, string Phone)> LoadCustomerPhoneAsync(Guid roomId, CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult(
                session._rooms.TryGetValue(roomId, out ConversationRoomItem? room)
                    ? (OpStatus.Ok, room.CustomerHandle)
                    : (OpStatus.NotFound, string.Empty));
        }
    }

    private FakeCustomerConversations? _customerConversationsCalls;

    /// <inheritdoc />
    public ICustomerConversationWorkspaceSession CustomerConversations => this.Conversations;

    private FakeCustomerConversations Conversations => _customerConversationsCalls ??= new FakeCustomerConversations();

    private sealed class FakeCustomerConversations : ICustomerConversationWorkspaceSession
    {
        /// <inheritdoc />
        public event Action<ConversationRoomItem>? OmnichannelConversationChanged;

        public void RaiseChanged(ConversationRoomItem room) => this.OmnichannelConversationChanged?.Invoke(room);

        // The fake has no catch-up, so there is nothing to subscribe to.
        /// <inheritdoc />
        public event Action<Guid>? OmnichannelMessagesCaughtUp
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public event Action<Guid>? OmnichannelConversationGone
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public Task<OpStatus> SetOmnichannelManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<(OpStatus Status, ConversationRoomItem? Room)> MakeOmnichannelConversationKnownAsync(Guid roomId, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
            Guid roomId,
            IReadOnlyList<Guid> assigneeMemberIds,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
