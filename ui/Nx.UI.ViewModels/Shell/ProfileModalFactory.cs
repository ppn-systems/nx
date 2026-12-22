// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>Actions the profile modal runs against the active workspace.</summary>
internal static class ProfileModalFactory
{
    /// <summary>Sends a friend request from the profile modal and refreshes the contact list when it succeeded.</summary>
    /// <param name="workspace">The active workspace, or <see langword="null"/> when none is attached.</param>
    /// <param name="loc">Localization used for the default greeting.</param>
    /// <param name="memberId">Member the request is addressed to.</param>
    /// <returns>A task that completes when the request and refresh finished.</returns>
    public static async Task AddFriendAsync(WorkspaceViewModel? workspace, LocalizationService loc, Guid memberId)
    {
        if (workspace is { } ws)
        {
            string greeting = loc.Format("ContactsDefaultGreetingFormat", ws.Account.DisplayName);
            if (await ws.Session.SendFriendRequestAsync(memberId, greeting, "profile").ConfigureAwait(true) is (OpStatus.Ok, _, _))
            {
                await ws.Contacts.RefreshAsync().ConfigureAwait(true);
            }
        }
    }
}
