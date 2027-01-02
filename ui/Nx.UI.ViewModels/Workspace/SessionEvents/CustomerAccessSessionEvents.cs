// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.SessionEvents;

/// <summary>Takes customer conversations off the screen when the right to read them is lost, and loads them when it is back.</summary>
internal sealed class CustomerAccessSessionEvents : IDisposable
{
    private readonly ICustomerAccessWorkspaceSession _access;
    private readonly IUIDispatcher _dispatcher;
    private readonly RoomStateCache _cache;
    private readonly ActiveRoomViewModel _room;
    private readonly MessageTimelineViewModel _timeline;
    private readonly ConversationListViewModel _list;
    private readonly CustomerInfoViewModel _customerInfo;
    private readonly RoomCloser _closer;
    private readonly Func<Task> _load;
    private readonly Action<bool> _changed;
    private bool _disposed;

    public CustomerAccessSessionEvents(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        RoomStateCache cache,
        ActiveRoomViewModel room,
        MessageTimelineViewModel timeline,
        ConversationListViewModel list,
        CustomerInfoViewModel customerInfo,
        RoomCloser closer,
        Func<Task> load,
        Action<bool> changed)
    {
        _access = session;
        _dispatcher = dispatcher;
        _cache = cache;
        _room = room;
        _timeline = timeline;
        _list = list;
        _customerInfo = customerInfo;
        _closer = closer;
        _load = load;
        _changed = changed;
        _access.CustomerAccessChanged += this.OnCustomerAccessChanged;
    }

    public void Dispose()
    {
        _disposed = true;
        _access.CustomerAccessChanged -= this.OnCustomerAccessChanged;
    }

    private void OnCustomerAccessChanged(bool withheld)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _changed(withheld);
            if (withheld)
            {
                this.RemoveCustomerConversations();
                // Also with nothing to remove: an inbox that was not loaded has nothing left to say.
                _list.RefreshEmptyState();
            }
            else
            {
                _ = _load();
            }
        });

    private void RemoveCustomerConversations()
    {
        HashSet<Guid> gone = [.. _cache.Rooms.Where(static r => r.Section == WorkspaceSection.Omnichannel).Select(static r => r.RoomId)];
        if (gone.Count == 0)
        {
            return;
        }

        foreach (Guid roomId in gone)
        {
            _timeline.ReadMarker.ForgetRefusal(roomId);
            _cache.RemoveRoom(roomId);
        }

        // Dialogs and results that name a customer. The photo viewer follows the list on its own.
        _timeline.ShareDialog.Dismiss();
        if (_list.MessageSearch.Results.Any(hit => gone.Contains(hit.RoomId)))
        {
            _list.MessageSearch.Reset();
        }

        if (gone.Contains(_room.ActiveRoomId))
        {
            _timeline.MessageDetails.CloseCommand.Execute(null);
            _customerInfo.OmnichannelMerge.CancelMergeCustomersCommand.Execute(null);
            _customerInfo.ChannelFriendRequestDialog.CloseCommand.Execute(null);
            _customerInfo.ChannelToolsDialog.CloseCommand.Execute(null);
            _customerInfo.ChannelGroupHubDialog.CloseCommand.Execute(null);
            // Refreshes the list too.
            _closer.CloseGone(_room.ActiveRoomId);
        }
        else
        {
            _list.RefreshConversationList();
        }
    }
}
