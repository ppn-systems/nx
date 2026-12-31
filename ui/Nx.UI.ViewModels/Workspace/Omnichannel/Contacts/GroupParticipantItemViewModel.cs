// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;

/// <summary>Read-only row of one person who has written in a group conversation. Held in memory only.</summary>
public sealed class GroupParticipantItemViewModel
{
    /// <summary>Initializes a new <see cref="GroupParticipantItemViewModel"/>; the provider id only seeds the avatar colour.</summary>
    public GroupParticipantItemViewModel(GroupParticipantItem model)
    {
        ArgumentNullException.ThrowIfNull(model);
        this.DisplayName = model.DisplayName;
        this.Initials = VietnameseTextFolder.ExtractInitials(model.DisplayName);
        this.ColorIndex = AvatarPalette.NormalizeIndex(StableHash(model.ProviderUserId));
    }

    /// <summary>Participant display name.</summary>
    public string DisplayName { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    private static int StableHash(string? key)
    {
        int sum = 0;
        if (key is not null)
        {
            foreach (char c in key)
            {
                sum = unchecked((sum * 31) + c);
            }
        }

        return sum;
    }
}
