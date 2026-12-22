// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Conversations;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>Composer-tool modal that lists organization members and posts a contact card for the chosen one.</summary>
public sealed partial class SendContactModalViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<bool> _isComposerVisible;
    private readonly Action _closeMobileTools;
    private readonly Func<string, Task> _postMessage;

    /// <summary>Creates the modal over the host callbacks.</summary>
    public SendContactModalViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<bool> isComposerVisible,
        Action closeMobileTools,
        Func<string, Task> postMessage)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(isComposerVisible);
        ArgumentNullException.ThrowIfNull(closeMobileTools);
        ArgumentNullException.ThrowIfNull(postMessage);
        _session = session;
        _loc = localization;
        _isComposerVisible = isComposerVisible;
        _closeMobileTools = closeMobileTools;
        _postMessage = postMessage;
    }

    /// <summary>True while the modal is shown.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Members that can be sent as a contact card.</summary>
    public ObservableRangeList<DirectoryMemberItemViewModel> Candidates { get; } = [];

    /// <summary>Loads the organization directory and shows the modal.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenAsync(CancellationToken ct)
    {
        if (!_isComposerVisible())
        {
            return;
        }

        _closeMobileTools();

        IReadOnlyList<ConversationMemberItem> directory = await _session.LoadOrganizationDirectoryAsync(ct).ConfigureAwait(true);
        List<DirectoryMemberItemViewModel> candidates = new(directory.Count);
        for (int i = 0; i < directory.Count; i++)
        {
            ConversationMemberItem m = directory[i];
            candidates.Add(new DirectoryMemberItemViewModel(
                m.MemberId,
                m.DisplayName,
                m.RoleLabel,
                m.AvatarColorIndex,
                m.IsOnline,
                this.SendCardAsync));
        }

        this.Candidates.ReplaceAll(candidates);
        this.IsOpen = true;
    }

    /// <summary>Hides the modal.</summary>
    [RelayCommand]
    private void Close() => this.IsOpen = false;

    private async Task SendCardAsync(Guid memberId)
    {
        DirectoryMemberItemViewModel? chosen = null;
        for (int i = 0; i < this.Candidates.Count; i++)
        {
            if (this.Candidates[i].MemberId == memberId)
            {
                chosen = this.Candidates[i];
                break;
            }
        }

        this.IsOpen = false;
        if (chosen is null)
        {
            return;
        }

        string cardBody = string.IsNullOrWhiteSpace(chosen.Subtitle)
            ? $"{_loc.ContactCardPrefix} {chosen.DisplayName}"
            : $"{_loc.ContactCardPrefix} {chosen.DisplayName} ({chosen.Subtitle})";
        await _postMessage(cardBody).ConfigureAwait(true);
    }
}
