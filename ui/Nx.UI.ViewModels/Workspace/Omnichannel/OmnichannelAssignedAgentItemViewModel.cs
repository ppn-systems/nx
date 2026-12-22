// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>
/// Assigned colleague chip displayed in the omnichannel details drawer with an individual remove action.
/// </summary>
public sealed class OmnichannelAssignedAgentItemViewModel
{
    private readonly Func<Guid, Task> _onRemove;

    /// <summary>Initializes a new <see cref="OmnichannelAssignedAgentItemViewModel"/>.</summary>
    public OmnichannelAssignedAgentItemViewModel(
        Guid memberId,
        string displayName,
        string statusOrRoleText,
        int colorIndex,
        bool isOnline,
        Func<Guid, Task> onRemove)
    {
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.StatusOrRoleText = statusOrRoleText;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = colorIndex;
        this.IsOnline = isOnline;
        _onRemove = onRemove;
        this.RemoveCommand = new AsyncRelayCommand(() => _onRemove(this.MemberId));
    }

    /// <summary>Assigned colleague member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Assigned colleague display name.</summary>
    public string DisplayName { get; }

    /// <summary>Localized online/role subtitle.</summary>
    public string StatusOrRoleText { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>True when the colleague is currently online.</summary>
    public bool IsOnline { get; }

    /// <summary>Removes this colleague from the active omnichannel conversation's assignees.</summary>
    public IAsyncRelayCommand RemoveCommand { get; }
}
