// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Rooms.Members;

/// <summary>Members sub-pane of the details drawer: entries, count label, role changes and removals.</summary>
public sealed partial class RoomMembersViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid> _selfMemberId;
    private readonly Func<bool> _canManage;
    private readonly Func<Guid, Task> _openProfile;
    private readonly Func<Guid, byte[]?> _tryGetAvatar;
    private readonly Action<Guid, Action<byte[]>> _requestAvatar;
    private readonly Action<IReadOnlyList<ConversationMemberItem>> _storeMembers;

    // The room the rows were read for.
    private Guid _readFor;

    /// <summary>Creates the members sub-pane over the active-room context and the host callbacks.</summary>
    public RoomMembersViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Func<Guid> selfMemberId,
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
        ArgumentNullException.ThrowIfNull(canManage);
        ArgumentNullException.ThrowIfNull(openProfile);
        ArgumentNullException.ThrowIfNull(tryGetAvatar);
        ArgumentNullException.ThrowIfNull(requestAvatar);
        ArgumentNullException.ThrowIfNull(storeMembers);
        _session = session;
        _loc = localization;
        _room = room;
        _selfMemberId = selfMemberId;
        _canManage = canManage;
        _openProfile = openProfile;
        _tryGetAvatar = tryGetAvatar;
        _requestAvatar = requestAvatar;
        _storeMembers = storeMembers;
        this.Notice = new ActionNotice(localization);
    }

    /// <summary>Raised with the room's id and size after its members were read for the count.</summary>
    public event Action<Guid, int>? Counted;

    /// <summary>Why a role change or a removal was not done.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Room members rendered in the <c>&lt; Members</c> sub-pane.</summary>
    public ObservableRangeList<RoomMemberEntryViewModel> Entries { get; } = [];

    /// <summary>Formatted member count label (<c>N members</c>).</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    /// <summary>The one row of the narrow layout: what it opens and how many are in it.</summary>
    [ObservableProperty]
    public partial string RowText { get; set; } = string.Empty;

    /// <summary>Sets the count label from the room's member count and the loaded member list size.</summary>
    public void ShowCount(int roomMemberCount, int loadedMemberCount)
        => this.ShowTotal(Math.Max(roomMemberCount, loadedMemberCount));

    private void ShowTotal(int count)
    {
        this.CountText = _loc.FormatMemberCount(count);
        this.RowText = _loc.Format("MembersRowFormat", count);
    }

    /// <summary>
    /// Draws the rows on screen again, after a name or a preference changed. An empty list clears them. Nothing is drawn
    /// unless the rows were read for the open room: until its own members arrive, the list given may be another room's.
    /// </summary>
    public void Rebuild(IReadOnlyList<ConversationMemberItem> members, bool callerIsAdmin)
    {
        ArgumentNullException.ThrowIfNull(members);
        if (members.Count > 0 && _readFor != _room.ActiveRoomId)
        {
            return;
        }

        this.ShowRows(_room.ActiveRoomId, members, callerIsAdmin);
    }

    /// <summary>Shows the members read for <paramref name="roomId"/>; what a row does is done in that room.</summary>
    public void ShowRows(Guid roomId, IReadOnlyList<ConversationMemberItem> members, bool callerIsAdmin)
    {
        ArgumentNullException.ThrowIfNull(members);
        _readFor = members.Count == 0 ? Guid.Empty : roomId;

        // A unit's group is filled and led from the admin portal: the server refuses removing and role changes there.
        callerIsAdmin &= _room.ActiveRoom is not { ManagedUnitKind: not OrganizationUnitKind.None };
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
            RoomMemberEntryViewModel entry = new(
                m.MemberId,
                m.DisplayName,
                m.Role,
                badge,
                isSelf,
                callerIsAdmin,
                _openProfile,
                (id, role) => this.SetRoleAsync(roomId, id, role),
                id => this.RemoveAsync(roomId, id));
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

    /// <summary>
    /// Reloads the active room's members, stores them in the host and rebuilds the entries. Null, with nothing changed,
    /// when the server did not answer or another room was opened meanwhile.
    /// </summary>
    public async Task<IReadOnlyList<ConversationMemberItem>?> ReloadAsync(CancellationToken ct = default)
    {
        Guid roomId = _room.ActiveRoomId;
        (bool answered, IReadOnlyList<ConversationMemberItem> members) = _session is IRoomMembersWorkspaceSession memberships
            ? await memberships.ReloadMembersAsync(roomId, ct).ConfigureAwait(true)
            : (true, await _session.LoadMembersAsync(roomId, ct).ConfigureAwait(true));

        // Another room is on screen by now: its list stays. A stored copy does not replace what is on screen either.
        if (!answered || _room.ActiveRoomId != roomId)
        {
            return null;
        }

        _storeMembers(members);
        this.ShowRows(roomId, members, _canManage());
        return members;
    }

    /// <summary>Reloads the members and refreshes the count from the loaded list; false when nothing changed.</summary>
    public async Task<bool> ReloadAndCountAsync(CancellationToken ct = default)
    {
        Guid roomId = _room.ActiveRoomId;
        if (await this.ReloadAsync(ct).ConfigureAwait(true) is not { } members)
        {
            return false;
        }

        this.ShowTotal(members.Count);
        this.Counted?.Invoke(roomId, members.Count);
        return true;
    }

    private async Task SetRoleAsync(Guid roomId, Guid targetMemberId, RoomMemberRole role)
    {
        if (roomId == Guid.Empty)
        {
            return;
        }

        if (await this.Notice.RunAsync(() => _session.SetRoomMemberRoleAsync(roomId, targetMemberId, role)).ConfigureAwait(true)
            && _room.ActiveRoomId == roomId)
        {
            // The change is stored: a list that cannot be read again is not a refused change.
            _ = await SessionCallGuard.RunAsync(() => this.ReloadAsync(), null).ConfigureAwait(true);
        }
    }

    private async Task RemoveAsync(Guid roomId, Guid targetMemberId)
    {
        if (roomId == Guid.Empty)
        {
            return;
        }

        if (await this.Notice.RunAsync(() => _session.RemoveRoomMemberAsync(roomId, targetMemberId)).ConfigureAwait(true)
            && _room.ActiveRoomId == roomId)
        {
            _ = await SessionCallGuard
                .RunAsync(
                    async () =>
                    {
                        _ = await this.ReloadAndCountAsync().ConfigureAwait(true);
                        return true;
                    },
                    false)
                .ConfigureAwait(true);
        }
    }
}
