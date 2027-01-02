// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;

namespace Nx.UI.ViewModels.Workspace.Composer.Dialogs;

/// <summary>Composer-tool dialog that searches organization members and posts a contact card for the chosen one.</summary>
public sealed partial class SendContactDialogViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly Func<bool> _isComposerVisible;
    private readonly Action _closeMobileTools;
    private readonly Func<Func<string, Task>> _bindPost;
    private Func<string, Task>? _post;

    /// <summary>Creates the dialog over the host callbacks.</summary>
    public SendContactDialogViewModel(
        IMemberDirectoryWorkspaceSession directory,
        LocalizationService localization,
        Func<bool> isComposerVisible,
        Action closeMobileTools,
        Func<Func<string, Task>> bindPost,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(isComposerVisible);
        ArgumentNullException.ThrowIfNull(closeMobileTools);
        ArgumentNullException.ThrowIfNull(bindPost);
        _loc = localization;
        _isComposerVisible = isComposerVisible;
        _closeMobileTools = closeMobileTools;
        _bindPost = bindPost;
        this.Search = new MemberSearch(directory, localization, time ?? TimeProvider.System, this.ShowCandidates);
    }

    /// <summary>The colleague search behind the list.</summary>
    public MemberSearch Search { get; }

    /// <summary>Search text inside the dialog.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>True while the dialog is shown.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Members that can be sent as a contact card.</summary>
    public ObservableRangeList<DirectoryMemberItemViewModel> Candidates { get; } = [];

    /// <summary>Shows the dialog and lists the first colleagues.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task OpenAsync()
    {
        if (!_isComposerVisible())
        {
            return Task.CompletedTask;
        }

        _closeMobileTools();
        this.Search.Close();
        this.SearchQuery = string.Empty;
        _post = _bindPost();
        this.IsOpen = true;
        return this.Search.OpenAsync();
    }

    /// <summary>Hides the dialog.</summary>
    [RelayCommand]
    private void Close()
    {
        this.IsOpen = false;
        this.Search.Close();
    }

    partial void OnSearchQueryChanged(string value) => this.Search.SetQuery(value);

    private void ShowCandidates()
    {
        IReadOnlyList<ConversationMemberItem> found = this.Search.Results;
        List<DirectoryMemberItemViewModel> candidates = new(found.Count);
        for (int i = 0; i < found.Count; i++)
        {
            ConversationMemberItem m = found[i];
            candidates.Add(new DirectoryMemberItemViewModel(
                m.MemberId,
                m.DisplayName,
                MemberSecondLine.Of(m, _loc),
                m.AvatarColorIndex,
                this.SendCardAsync));
        }

        this.Candidates.ReplaceAll(candidates);
    }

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
        this.Search.Close();
        if (chosen is null || _post is not { } post)
        {
            return;
        }

        string cardBody = string.IsNullOrWhiteSpace(chosen.Subtitle)
            ? $"{_loc.ContactCardPrefix} {chosen.DisplayName}"
            : $"{_loc.ContactCardPrefix} {chosen.DisplayName} · {chosen.Subtitle}";
        await post(cardBody).ConfigureAwait(true);
    }
}
