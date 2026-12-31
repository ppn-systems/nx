// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace;

// What closes the confirmation of a dangerous action from outside, and what changes who may dissolve a group.
public sealed partial class WorkspaceViewModel
{
    private DangerConfirmViewModel Confirmation => this.Room.RoomActions.Confirmation;

    private void WireDangerConfirmation()
    {
        _cache.RoomList.Gone += this.Confirmation.CloseIfAbout;
        _session.OrganizationAdminChanged += this.OnDangerRightsChanged;
        if (_session is ISessionConnectionWorkspaceSession connection)
        {
            connection.SessionEnded += this.OnDangerSessionEnded;
        }
    }

    private void UnwireDangerConfirmation()
    {
        _session.OrganizationAdminChanged -= this.OnDangerRightsChanged;
        if (_session is ISessionConnectionWorkspaceSession connection)
        {
            connection.SessionEnded -= this.OnDangerSessionEnded;
        }

        this.Confirmation.Abandon();
    }

    // Both are raised off the UI thread.
    private void OnDangerRightsChanged(bool isOrganizationAdmin)
        => _dispatcher.Post(this.Room.RoomActions.RefreshDangerRights);

    private void OnDangerSessionEnded() => _dispatcher.Post(this.Confirmation.Abandon);
}
