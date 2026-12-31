// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;

/// <summary>
/// Assigned colleague chip displayed in the omnichannel details drawer with an individual remove action.
/// </summary>
public sealed partial class OmnichannelAssignedAgentItemViewModel : ObservableObject
{
    private readonly Func<Guid, Task> _onRemove;
    private readonly Action<Guid?>? _onAsking;

    /// <summary>Initializes a new <see cref="OmnichannelAssignedAgentItemViewModel"/>.</summary>
    public OmnichannelAssignedAgentItemViewModel(
        Guid memberId,
        string displayName,
        int colorIndex,
        Func<Guid, Task> onRemove,
        Action<Guid?>? onAsking = null,
        bool isAsking = false,
        string question = "")
    {
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = colorIndex;
        _onRemove = onRemove;
        _onAsking = onAsking;
        this.IsAsking = isAsking;
        this.Question = question;
        this.RemoveCommand = new AsyncRelayCommand(() => _onRemove(this.MemberId));
    }

    /// <summary>Assigned colleague member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Assigned colleague display name.</summary>
    public string DisplayName { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>The question asked before this colleague is removed.</summary>
    public string Question { get; }

    /// <summary>True while the member is asked whether to remove this colleague.</summary>
    [ObservableProperty]
    public partial bool IsAsking { get; set; }

    /// <summary>Asks before the colleague is removed; sends nothing.</summary>
    [RelayCommand]
    private void AskRemove()
    {
        this.IsAsking = true;
        _onAsking?.Invoke(this.MemberId);
    }

    /// <summary>Answers the question with no.</summary>
    [RelayCommand]
    private void Keep()
    {
        this.IsAsking = false;
        _onAsking?.Invoke(null);
    }

    /// <summary>Removes this colleague from the active omnichannel conversation's assignees.</summary>
    public IAsyncRelayCommand RemoveCommand { get; }
}
