// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Members sub-pane of the details drawer: entries, count label, role changes and removals.</summary>
public sealed partial class RoomMembersViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid> _selfMemberId;
    private readonly Func<bool> _showSelfOnlineStatus;
    private readonly Func<bool> _canManage;
    private readonly Func<Guid, Task> _openProfile;
    private readonly Func<Guid, byte[]?> _tryGetAvatar;
    private readonly Action<Guid, Action<byte[]>> _requestAvatar;
    private readonly Action<IReadOnlyList<ConversationMemberItem>> _storeMembers;

    /// <summary>Creates the members sub-pane over the active-room context and the host callbacks.</summary>
    public RoomMembersViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Func<Guid> selfMemberId,
        Func<bool> showSelfOnlineStatus,
        Func<bool> canManage,
        Func<Guid, Task> openProfile,
        Func<Guid, byte[]?> tryGetAvatar,
        Action<Guid, Action<byte[]>> requestAvatar,
        Action<IReadOnlyList<ConversationMemberItem>> storeMembers)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(selfMemberId);
        ArgumentNullException.ThrowIfNull(showSelfOnlineStatus);
        ArgumentNullException.ThrowIfNull(canManage);
        ArgumentNullException.ThrowIfNull(openProfile);
        ArgumentNullException.ThrowIfNull(tryGetAvatar);
        ArgumentNullException.ThrowIfNull(requestAvatar);
        ArgumentNullException.ThrowIfNull(storeMembers);
        _session = session;
        _loc = localization;
        _room = room;
        _selfMemberId = selfMemberId;
        _showSelfOnlineStatus = showSelfOnlineStatus;
        _canManage = canManage;
        _openProfile = openProfile;
        _tryGetAvatar = tryGetAvatar;
        _requestAvatar = requestAvatar;
        _storeMembers = storeMembers;
        this.Notice = new ActionNotice(localization);
    }

    /// <summary>Why a role change or a removal was not done.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Room members rendered in the <c>&lt; Members</c> sub-pane.</summary>
    public ObservableRangeList<RoomMemberEntryViewModel> Entries { get; } = [];

    /// <summary>Formatted member count label (<c>N members</c>).</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    /// <summary>Sets the count label from the room's member count and the loaded member list size.</summary>
    public void ShowCount(int roomMemberCount, int loadedMemberCount)
        => this.CountText = _loc.FormatMemberCount(Math.Max(roomMemberCount, loadedMemberCount));

    /// <summary>Rebuilds the member entries from <paramref name="members"/>.</summary>
    public void Rebuild(IReadOnlyList<ConversationMemberItem> members, bool callerIsAdmin)
    {
        ArgumentNullException.ThrowIfNull(members);
        List<RoomMemberEntryViewModel> entries = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            ConversationMemberItem m = members[i];
            string badge = m.Role switch
            {
                RoomMemberRole.Owner => _loc.RoleOwnerLabel,
                RoomMemberRole.Moderator => _loc.RoleModeratorLabel,
                RoomMemberRole.Member or _ => string.Empty,
            };

            bool isSelf = m.MemberId == _selfMemberId();
            bool isOnline = isSelf ? _showSelfOnlineStatus() && m.IsOnline : m.IsOnline;
            RoomMemberEntryViewModel entry = new(
                m.MemberId,
                m.DisplayName,
                m.Role,
                badge,
                isOnline,
                isSelf,
                callerIsAdmin,
                _openProfile,
                this.SetRoleAsync,
                this.RemoveAsync);
            if (m.AvatarObjectId != Guid.Empty)
            {
                entry.AvatarBytes = _tryGetAvatar(m.AvatarObjectId);
                if (entry.AvatarBytes is null)
                {
                    _requestAvatar(m.AvatarObjectId, b => entry.AvatarBytes = b);
                }
            }

            entries.Add(entry);
        }

        this.Entries.ReplaceAll(entries);
    }

    /// <summary>Reloads the active room's members, stores them in the host and rebuilds the entries.</summary>
    public async Task<IReadOnlyList<ConversationMemberItem>> ReloadAsync(CancellationToken ct = default)
    {
        IReadOnlyList<ConversationMemberItem> members = await _session.LoadMembersAsync(_room.ActiveRoomId, ct).ConfigureAwait(true);
        _storeMembers(members);
        this.Rebuild(members, _canManage());
        return members;
    }

    /// <summary>Reloads the members and refreshes the count label from the loaded list.</summary>
    public async Task ReloadAndCountAsync(CancellationToken ct = default)
    {
        IReadOnlyList<ConversationMemberItem> members = await this.ReloadAsync(ct).ConfigureAwait(true);
        this.CountText = _loc.FormatMemberCount(members.Count);
    }

    private async Task SetRoleAsync(Guid targetMemberId, RoomMemberRole role)
    {
        Guid roomId = _room.ActiveRoomId;
        if (roomId == Guid.Empty)
        {
            return;
        }

        if (await this.Notice.RunAsync(() => _session.SetRoomMemberRoleAsync(roomId, targetMemberId, role)).ConfigureAwait(true)
            && _room.ActiveRoomId == roomId)
        {
            // The change is stored: a list that cannot be read again is not a refused change.
            _ = await SaveCall.RunAsync(() => this.ReloadAsync(), []).ConfigureAwait(true);
        }
    }

    private async Task RemoveAsync(Guid targetMemberId)
    {
        Guid roomId = _room.ActiveRoomId;
        if (roomId == Guid.Empty)
        {
            return;
        }

        if (await this.Notice.RunAsync(() => _session.RemoveRoomMemberAsync(roomId, targetMemberId)).ConfigureAwait(true)
            && _room.ActiveRoomId == roomId)
        {
            _ = await SaveCall
                .RunAsync(
                    async () =>
                    {
                        await this.ReloadAndCountAsync().ConfigureAwait(true);
                        return true;
                    },
                    false)
                .ConfigureAwait(true);
        }
    }
}
