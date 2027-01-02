// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell;

/// <summary>Actions the profile dialog runs against the active workspace.</summary>
internal static class ProfileDialogFactory
{
    /// <summary>Sends a friend request from the profile dialog and refreshes the contact list when it succeeded.</summary>
    /// <param name="workspace">The active workspace, or <see langword="null"/> when none is attached.</param>
    /// <param name="loc">Localization used for the default greeting.</param>
    /// <param name="memberId">Member the request is addressed to.</param>
    /// <returns>What the server answered; a call that got no answer throws.</returns>
    public static async Task<OpStatus> AddFriendAsync(WorkspaceViewModel? workspace, LocalizationService loc, Guid memberId)
    {
        if (workspace is not { } ws)
        {
            return OpStatus.Unavailable;
        }

        string greeting = loc.Format(nameof(LocalizationService.ContactsDefaultGreetingFormat), ws.Account.DisplayName);
        (OpStatus status, _, _) = await ws.Session.Contacts.SendFriendRequestAsync(memberId, greeting, "profile").ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            // The request is stored: a list that cannot be read again is not a refused request.
            _ = await SessionCallGuard
                .RunAsync(
                    async () =>
                    {
                        await ws.Contacts.RefreshAsync().ConfigureAwait(true);
                        return true;
                    },
                    false)
                .ConfigureAwait(true);
        }

        return status;
    }
}
