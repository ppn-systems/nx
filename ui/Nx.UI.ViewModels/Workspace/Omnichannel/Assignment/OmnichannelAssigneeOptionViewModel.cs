// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;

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
        string secondLine,
        int colorIndex,
        bool isSelected,
        Func<Guid, Task> onToggle)
    {
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.SecondLine = secondLine;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = colorIndex;
        this.IsSelected = isSelected;
        _onToggle = onToggle;
        this.SelectCommand = new AsyncRelayCommand(() => _onToggle(this.MemberId));
    }

    /// <summary>Colleague member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Colleague display name.</summary>
    public string DisplayName { get; }

    /// <summary>Text under the name.</summary>
    public string SecondLine { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>True when this colleague is currently assigned to the active conversation.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Toggles assignment of this colleague on the active omnichannel conversation.</summary>
    public IAsyncRelayCommand SelectCommand { get; }
}
