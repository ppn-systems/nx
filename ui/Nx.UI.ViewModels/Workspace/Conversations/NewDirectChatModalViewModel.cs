// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>New 1-1 Direct Chat colleague picker with friend-request actions.</summary>
public sealed partial class NewDirectChatModalViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<ServerAccountDescriptor> _account;
    private readonly Func<Guid, Task> _startDirectChat;
    private readonly Func<Guid, (ContactRelationshipKind Kind, Guid? RequestId)> _getRelationship;
    private readonly Func<Guid, string, Task> _sendFriendRequest;
    private readonly Func<Task> _refreshContacts;
    private readonly List<ConversationMemberItem> _allColleagues = [];

    /// <summary>Initializes a new <see cref="NewDirectChatModalViewModel"/>.</summary>
    /// <param name="session">Workspace session used for the directory and friend-request responses.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="account">Returns the signed-in account descriptor.</param>
    /// <param name="startDirectChat">Opens or creates the 1-1 conversation with a member.</param>
    /// <param name="getRelationship">Returns the contact relationship with a member.</param>
    /// <param name="sendFriendRequest">Sends a friend request with the given greeting.</param>
    /// <param name="refreshContacts">Reloads the contacts snapshot.</param>
    public NewDirectChatModalViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<ServerAccountDescriptor> account,
        Func<Guid, Task> startDirectChat,
        Func<Guid, (ContactRelationshipKind Kind, Guid? RequestId)> getRelationship,
        Func<Guid, string, Task> sendFriendRequest,
        Func<Task> refreshContacts)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(startDirectChat);
        ArgumentNullException.ThrowIfNull(getRelationship);
        ArgumentNullException.ThrowIfNull(sendFriendRequest);
        ArgumentNullException.ThrowIfNull(refreshContacts);
        _session = session;
        _loc = localization;
        _account = account;
        _startDirectChat = startDirectChat;
        _getRelationship = getRelationship;
        _sendFriendRequest = sendFriendRequest;
        _refreshContacts = refreshContacts;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the New 1-1 Direct Chat colleague picker modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Search filter inside the modal.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Optional greeting message input used for friend requests sent from the modal.</summary>
    [ObservableProperty]
    public partial string Greeting { get; set; } = string.Empty;

    /// <summary>True when no colleagues match <see cref="SearchQuery"/>.</summary>
    [ObservableProperty]
    public partial bool HasNoColleagues { get; set; }

    /// <summary>Colleagues matching <see cref="SearchQuery"/>.</summary>
    public ObservableRangeList<DirectoryMemberItemViewModel> Colleagues { get; } = [];

    /// <summary>Rebuilds the visible colleague rows from the loaded directory, filter and current relationships.</summary>
    public void Refresh()
    {
        List<DirectoryMemberItemViewModel> filtered = MemberDirectoryPicker.FilterColleagues(
            _allColleagues,
            this.SearchQuery,
            _startDirectChat,
            _getRelationship,
            _loc,
            id => _sendFriendRequest(id, this.Greeting),
            async reqId =>
            {
                if (await _session.RespondFriendRequestAsync(reqId, true).ConfigureAwait(true) == OpStatus.Ok)
                {
                    await _refreshContacts().ConfigureAwait(true);
                }
            },
            async reqId =>
            {
                if (await _session.CancelFriendRequestAsync(reqId).ConfigureAwait(true) == OpStatus.Ok)
                {
                    await _refreshContacts().ConfigureAwait(true);
                }
            });

        this.Colleagues.ReplaceAll(filtered);
        this.HasNoColleagues = filtered.Count == 0;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenAsync(CancellationToken ct)
    {
        this.SearchQuery = string.Empty;
        this.Greeting = _loc.Format("ContactsDefaultGreetingFormat", _account().DisplayName);
        this.IsOpen = true;

        List<ConversationMemberItem> loaded = await MemberDirectoryPicker
            .LoadColleaguesAsync(_session, _account().MemberId, ct)
            .ConfigureAwait(true);

        _allColleagues.Clear();
        _allColleagues.AddRange(loaded);

        this.Refresh();
    }

    [RelayCommand]
    private void Close() => this.IsOpen = false;

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        this.Refresh();
    }
}
