// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.SessionEvents;

/// <summary>What the session pushes about rooms, their messages and their member names, applied to the cache and the views.</summary>
internal sealed class RoomSessionEvents : IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly IUIDispatcher _dispatcher;
    private readonly RoomStateCache _cache;
    private readonly ActiveRoomViewModel _room;
    private readonly MessageTimelineViewModel _timeline;
    private readonly MessageComposerViewModel _composer;
    private readonly ConversationListViewModel _list;
    private readonly RoomCloser _closer;
    private readonly ContactConversations _contacts;
    private readonly Func<ConversationMemberItem, ConversationMemberItem>? _memberName;
    private readonly RoomMembersRefresh _members;
    private bool _disposed;

    public RoomSessionEvents(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        RoomStateCache cache,
        ActiveRoomViewModel room,
        MessageTimelineViewModel timeline,
        MessageComposerViewModel composer,
        ConversationListViewModel list,
        RoomCloser closer,
        ContactConversations contacts)
    {
        _session = session;
        _dispatcher = dispatcher;
        _cache = cache;
        _room = room;
        _timeline = timeline;
        _composer = composer;
        _list = list;
        _closer = closer;
        _contacts = contacts;
        _members = new RoomMembersRefresh(room, this.ReloadOpenMembersAsync);
        room.RoomMembers.Counted += this.OnMembersCounted;

        if (session is IRoomMembersWorkspaceSession memberships)
        {
            memberships.RoomMembersChanged += this.OnSessionRoomMembersChanged;
        }

        if (session is IMemberNameWorkspaceSession names)
        {
            _memberName = names.WithMemberName;
            names.MemberNamesChanged += this.OnSessionMemberNamesChanged;
        }

        if (session is IRoomHistoryWorkspaceSession history)
        {
            history.HistoryRemoved += this.OnSessionHistoryRemoved;
        }

        if (session is ISessionConnectionWorkspaceSession connection)
        {
            connection.ConnectionStateChanged += this.OnSessionConnectionStateChanged;
        }

        _session.MessageReceived += this.OnSessionMessageReceived;
        _session.RoomReadStateUpdated += this.OnSessionRoomReadStateUpdated;
        // Made after the mute coordinator, so preferences are already merged when the rooms are applied.
        _session.RoomPreferencesChanged += this.OnSessionRoomsSynced;
        _session.RoomRemoved += this.OnSessionRoomRemoved;
        _session.OrganizationAdminChanged += this.OnSessionOrganizationAdminChanged;
    }

    public void Dispose()
    {
        _disposed = true;
        _members.Dispose();
        _room.RoomMembers.Counted -= this.OnMembersCounted;
        if (_session is IRoomMembersWorkspaceSession memberships)
        {
            memberships.RoomMembersChanged -= this.OnSessionRoomMembersChanged;
        }

        if (_session is ISessionConnectionWorkspaceSession connection)
        {
            connection.ConnectionStateChanged -= this.OnSessionConnectionStateChanged;
        }

        _session.MessageReceived -= this.OnSessionMessageReceived;
        _session.RoomReadStateUpdated -= this.OnSessionRoomReadStateUpdated;
        _session.RoomPreferencesChanged -= this.OnSessionRoomsSynced;
        _session.RoomRemoved -= this.OnSessionRoomRemoved;
        _session.OrganizationAdminChanged -= this.OnSessionOrganizationAdminChanged;
        if (_session is IRoomHistoryWorkspaceSession history)
        {
            history.HistoryRemoved -= this.OnSessionHistoryRemoved;
        }

        if (_session is IMemberNameWorkspaceSession names)
        {
            names.MemberNamesChanged -= this.OnSessionMemberNamesChanged;
        }
    }

    private void OnSessionMessageReceived(ChatMessageItem message)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _timeline.Intake.AppendOrReplaceMessage(message.RoomId, message);
            // Also of a room that is not open or not loaded, and of the member's own recall: the server pushes it back.
            if (message.IsRecalled)
            {
                _timeline.RemoveFromSearches(new MessageRemoval(message.RoomId, new HashSet<Guid> { message.MessageId }));
            }

            if (message.IsDueReminder && message.RoomId == _room.ActiveRoomId)
            {
                _ = _room.Board.ReloadStoredAsync(message.RoomId);
            }

            if (message.IsFromCustomer)
            {
                _room.GroupParticipants.NoteSender(message.RoomId, message.SenderId);
            }

            // A room event says that somebody else changed who is in the room or who leads it.
            if (message.IsSystem)
            {
                _members.Request(message.RoomId);
            }
        });

    private void OnSessionRoomMembersChanged(Guid roomId)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _members.Request(roomId);
            }
        });

    // What was pushed while the connection was away is lost, also a new member of the open group.
    private void OnSessionConnectionStateChanged(WorkspaceConnectionState state)
        => _dispatcher.Post(() =>
        {
            if (!_disposed && state == WorkspaceConnectionState.Connected)
            {
                _room.GroupParticipants.ReadAgain();
            }
        });

    // The header and the sidebar record follow every read of the members that counted them.
    private void OnMembersCounted(Guid roomId, int count)
    {
        if (_disposed || _cache.FindRoom(roomId) is not { } room || room.MemberCount == count)
        {
            return;
        }

        room = room with { MemberCount = count };
        _cache.UpdateRoom(room);
        _room.ShowPinnedAndSubtitle(room);
        _list.RefreshConversationList();
    }

    // The mention list follows the new list, and the rows do when it changes a picture or who leads the room.
    private async Task ReloadOpenMembersAsync(Guid roomId)
    {
        // Taken now: the cache changes its member list in place.
        HashSet<Guid> leaders = Leaders(_cache.ActiveMembers);
        HashSet<(Guid, Guid)> pictures = Pictures(_cache.ActiveMembers);
        if (!await _room.RoomMembers.ReloadAndCountAsync().ConfigureAwait(true)
            || _disposed
            || _cache.FindRoom(roomId) is not { } room)
        {
            return;
        }

        IReadOnlyList<ConversationMemberItem> after = _cache.ActiveMembers;
        _composer.Autocomplete.RefreshMembers();
        bool ledByOthers = room.HighlightAdminMessages && !leaders.SetEquals(Leaders(after));
        if ((ledByOthers || !pictures.SetEquals(Pictures(after))) && _cache.HasLoadedMessages(roomId))
        {
            _timeline.RebuildTimeline(room);
        }

        static HashSet<Guid> Leaders(IReadOnlyList<ConversationMemberItem> members)
            => [.. members.Where(static m => m.Role is RoomMemberRole.Owner or RoomMemberRole.Moderator).Select(static m => m.MemberId)];

        static HashSet<(Guid, Guid)> Pictures(IReadOnlyList<ConversationMemberItem> members)
            => [.. members.Where(static m => m.AvatarObjectId != Guid.Empty).Select(static m => (m.MemberId, m.AvatarObjectId))];
    }

    private void OnSessionRoomReadStateUpdated(Guid roomId, long lastReadSeq, int mentionCount)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _timeline.ReadMarker.UpdateRoomReadStateLocal(roomId, lastReadSeq, mentionCount);
            }
        });

    private void OnSessionRoomsSynced(IReadOnlyList<ConversationRoomItem> fresh)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            IReadOnlyList<(ConversationRoomItem? Before, ConversationRoomItem After)> changed = _cache.ApplySyncedRooms(fresh);
            if (changed.Count == 0)
            {
                return;
            }

            _contacts.SyncStrangerFlags();
            for (int i = 0; i < changed.Count; i++)
            {
                (ConversationRoomItem? before, ConversationRoomItem after) = changed[i];
                if (before is not null && after.RoomId == _room.ActiveRoomId && _cache.FindRoom(after.RoomId) is { } open)
                {
                    _room.ShowRoomChange(before, open);
                    if (before.HighlightAdminMessages != open.HighlightAdminMessages && _cache.HasLoadedMessages(open.RoomId))
                    {
                        _timeline.RebuildTimeline(open);
                    }
                }
            }

            _list.RefreshConversationList();
        });

    private void OnSessionHistoryRemoved(RoomHistoryRemoval removal)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _timeline.DropHidden(removal.RoomId, removal.UpToSeq, removal.MessageIds);
            if (removal.Room is { } facts && _cache.ApplyHistoryFacts(facts))
            {
                _list.RefreshConversationList();
            }
        });

    private void OnSessionRoomRemoved(Guid roomId, bool byThisDevice)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _closer.DropRemoved(roomId, byThisDevice);
            }
        });

    private void OnSessionOrganizationAdminChanged(bool isOrganizationAdmin)
    {
        _ = isOrganizationAdmin;
        _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _room.RoomActions.SharingBlocked.Refresh();
            }
        });
    }

    private void OnSessionMemberNamesChanged()
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            this.ApplyNamesToOpenMembers();
            IReadOnlyList<Guid> changed = _cache.ApplyMemberNames();
            ConversationRoomItem? open = _cache.FindRoom(_room.ActiveRoomId);

            // Whatever replaced the list since the name was learnt has named its rows already, but not the header.
            if (open is not null)
            {
                _room.ShowTitle(open);
            }

            if (changed.Count == 0)
            {
                return;
            }

            if (open is not null && changed.Contains(open.RoomId))
            {
                _timeline.RebuildTimeline(open);
                _timeline.SharedMedia.Rebuild(open.RoomId);
            }

            _list.RefreshConversationList();
        });

    // The member list that is open follows an erasure.
    private void ApplyNamesToOpenMembers()
    {
        if (_memberName is not { } name)
        {
            return;
        }

        IReadOnlyList<ConversationMemberItem> held = _cache.ActiveMembers;
        ConversationMemberItem[] named = [.. held.Select(name)];
        if (named.Where((member, i) => !ReferenceEquals(member, held[i])).Any())
        {
            _cache.SetActiveMembers(named);
            _room.RoomMembers.Rebuild(named, _room.CanManageActiveRoom);
        }
    }
}
