// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>
/// Multi-select colleague option displayed in the omnichannel agent assignment picker.
/// </summary>
public sealed partial class OmnichannelAssigneeOptionViewModel : ObservableObject
{
    private readonly Func<Guid, Task> _onToggle;

    /// <summary>Initializes a new <see cref="OmnichannelAssigneeOptionViewModel"/>.</summary>
    public OmnichannelAssigneeOptionViewModel(
        Guid memberId,
        string displayName,
        string roleLabel,
        int colorIndex,
        bool isOnline,
        bool isSelected,
        bool isSelf,
        Func<Guid, Task> onToggle)
    {
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.RoleLabel = roleLabel;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = colorIndex;
        this.IsOnline = isOnline;
        this.IsSelected = isSelected;
        this.IsSelf = isSelf;
        _onToggle = onToggle;
        this.SelectCommand = new AsyncRelayCommand(() => _onToggle(this.MemberId));
    }

    /// <summary>Colleague member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Colleague display name.</summary>
    public string DisplayName { get; }

    /// <summary>Colleague role label.</summary>
    public string RoleLabel { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>True when the colleague is currently online.</summary>
    public bool IsOnline { get; }

    /// <summary>True when this colleague is currently assigned to the active conversation.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>True when this option represents the signed-in agent.</summary>
    public bool IsSelf { get; }

    /// <summary>Toggles assignment of this colleague on the active omnichannel conversation.</summary>
    public IAsyncRelayCommand SelectCommand { get; }
}
