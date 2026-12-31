// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.SessionEvents;

/// <summary>What the session pushes about one customer conversation, applied to the cache and the views.</summary>
internal sealed class OmnichannelSessionEvents : IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly IUIDispatcher _dispatcher;
    private readonly RoomStateCache _cache;
    private readonly ActiveRoomViewModel _room;
    private readonly CustomerInfoViewModel _customerInfo;
    private readonly ConversationListViewModel _list;
    private readonly RoomCloser _closer;
    private readonly RoomOpener _opener;
    private readonly Action _listInvalidated;
    private readonly Action<ConversationRoomItem> _pushed;
    private readonly Action<Guid> _gone;
    private bool _disposed;

    public OmnichannelSessionEvents(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        RoomStateCache cache,
        ActiveRoomViewModel room,
        CustomerInfoViewModel customerInfo,
        ConversationListViewModel list,
        RoomCloser closer,
        RoomOpener opener,
        Action listInvalidated,
        Action<ConversationRoomItem> pushed,
        Action<Guid> gone)
    {
        _session = session;
        _dispatcher = dispatcher;
        _cache = cache;
        _room = room;
        _customerInfo = customerInfo;
        _list = list;
        _closer = closer;
        _opener = opener;
        _listInvalidated = listInvalidated;
        _pushed = pushed;
        _gone = gone;

        _session.OmnichannelConversationChanged += this.OnSessionOmnichannelConversationChanged;
        _session.OmnichannelMessagesCaughtUp += this.OnSessionOmnichannelMessagesCaughtUp;
        _session.OmnichannelConversationGone += this.OnSessionOmnichannelConversationGone;
        if (session is IMemberNameWorkspaceSession names)
        {
            names.MemberNamesChanged += this.OnSessionMemberNamesChanged;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _session.OmnichannelConversationChanged -= this.OnSessionOmnichannelConversationChanged;
        _session.OmnichannelMessagesCaughtUp -= this.OnSessionOmnichannelMessagesCaughtUp;
        _session.OmnichannelConversationGone -= this.OnSessionOmnichannelConversationGone;
        if (_session is IMemberNameWorkspaceSession names)
        {
            names.MemberNamesChanged -= this.OnSessionMemberNamesChanged;
        }
    }

    private void OnSessionMemberNamesChanged()
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _customerInfo.OmnichannelAssignment.RefreshNames();
            }
        });

    private void OnSessionOmnichannelConversationChanged(ConversationRoomItem room)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _customerInfo.NoteConversationPush(room.RoomId);
            _customerInfo.PhoneDuplicates.FollowPushed(room);
            room = _opener.AsWatched(room);
            _cache.UpsertRoom(room);
            _pushed(room);
            _listInvalidated();
            if (room.RoomId == _room.ActiveRoomId)
            {
                _room.ApplyMarkers(room);
                _customerInfo.FollowPushedCustomer(room);
                if (!_customerInfo.IsEditingCustomerInfo)
                {
                    _room.ShowTitle(room);
                    _customerInfo.DetailsCustomerHandle = room.CustomerHandle;
                }

                _customerInfo.OmnichannelAssignment.Apply(room);
            }
        });

    private void OnSessionOmnichannelMessagesCaughtUp(Guid roomId)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _ = _opener.ShowCaughtUpAsync(roomId);
            }
        });

    private void OnSessionOmnichannelConversationGone(Guid roomId)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _closer.ForgetReadRefusal(roomId);
            _cache.RemoveRoom(roomId);
            _gone(roomId);
            if (_room.ActiveRoomId == roomId)
            {
                _closer.CloseGone(roomId);
            }
            else
            {
                _list.RefreshConversationList();
            }
        });
}
