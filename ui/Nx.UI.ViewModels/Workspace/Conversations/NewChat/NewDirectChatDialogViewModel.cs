// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Conversations.NewChat;

/// <summary>New 1-1 Direct Chat colleague picker with friend-request actions.</summary>
public sealed partial class NewDirectChatDialogViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<ServerAccountDescriptor> _account;
    private readonly Func<Guid, Func<bool>, Task<bool>> _startDirectChat;
    private readonly Func<Guid, (ContactRelationshipKind Kind, Guid? RequestId)> _getRelationship;
    private readonly Func<Guid, string, Task> _sendFriendRequest;
    private readonly Func<Task> _refreshContacts;
    /// <summary>Initializes a new <see cref="NewDirectChatDialogViewModel"/>.</summary>
    /// <param name="session">Workspace session used for the directory and friend-request responses.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="account">Returns the signed-in account descriptor.</param>
    /// <param name="startDirectChat">Opens or creates the 1-1 conversation with a member; false when the server does
    /// not open it. The second argument says whether the member still wants to be taken there.</param>
    /// <param name="getRelationship">Returns the contact relationship with a member.</param>
    /// <param name="sendFriendRequest">Sends a friend request with the given greeting.</param>
    /// <param name="refreshContacts">Reloads the contacts snapshot.</param>
    /// <param name="time">Clock of the search delay; the system clock when null.</param>
    public NewDirectChatDialogViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<ServerAccountDescriptor> account,
        Func<Guid, Func<bool>, Task<bool>> startDirectChat,
        Func<Guid, (ContactRelationshipKind Kind, Guid? RequestId)> getRelationship,
        Func<Guid, string, Task> sendFriendRequest,
        Func<Task> refreshContacts,
        TimeProvider? time = null)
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
        this.Notice = new ActionNotice(localization);
        this.Search = new MemberSearch(session.MemberDirectory, localization, time ?? TimeProvider.System, this.Refresh);
    }

    /// <summary>Why the chat was not opened or a friend request was not sent, answered or cancelled.</summary>
    public ActionNotice Notice { get; }

    /// <summary>The colleague search behind the list.</summary>
    public MemberSearch Search { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the New 1-1 Direct Chat colleague picker dialog is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Search filter inside the dialog.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Optional greeting message input used for friend requests sent from the dialog.</summary>
    [ObservableProperty]
    public partial string Greeting { get; set; } = string.Empty;

    /// <summary>Colleagues matching <see cref="SearchQuery"/>.</summary>
    public ObservableRangeList<DirectoryMemberItemViewModel> Colleagues { get; } = [];

    /// <summary>True when a listed colleague can be sent a friend request, which is what the greeting goes with.</summary>
    [ObservableProperty]
    public partial bool HasSomeoneToAdd { get; set; }

    /// <summary>Rebuilds the visible colleague rows from the search results and current relationships.</summary>
    public void Refresh()
    {
        IReadOnlyList<ConversationMemberItem> found = this.Search.Results;
        List<DirectoryMemberItemViewModel> rows = new(found.Count);
        for (int i = 0; i < found.Count; i++)
        {
            ConversationMemberItem member = found[i];
            (ContactRelationshipKind relationship, Guid? requestId) = _getRelationship(member.MemberId);
            rows.Add(new DirectoryMemberItemViewModel(
                member.MemberId,
                member.DisplayName,
                MemberSecondLine.Of(member, _loc),
                member.AvatarColorIndex,
                this.StartChatAsync,
                relationship,
                requestId,
                _loc,
                id => _sendFriendRequest(id, this.Greeting),
                reqId => this.ChangeRequestAsync(() => _session.Contacts.RespondFriendRequestAsync(reqId, true)),
                reqId => this.ChangeRequestAsync(() => _session.Contacts.CancelFriendRequestAsync(reqId))));
        }

        this.Colleagues.ReplaceAll(rows);
        this.HasSomeoneToAdd = rows.Exists(static row => row.CanAddFriend);
    }

    private async Task StartChatAsync(Guid memberId)
    {
        int turn = this.Notice.Turn;
        _ = await this.Notice
            .RunAsync(async () => await _startDirectChat(memberId, () => turn == this.Notice.Turn).ConfigureAwait(true)
                ? OpStatus.Ok
                : OpStatus.Fault)
            .ConfigureAwait(true);
    }

    private async Task ChangeRequestAsync(Func<Task<OpStatus>> change)
    {
        if (await this.Notice.RunAsync(change).ConfigureAwait(true))
        {
            _ = await SessionCallGuard
                .RunAsync(
                    async () =>
                    {
                        await _refreshContacts().ConfigureAwait(true);
                        return true;
                    },
                    false)
                .ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task OpenAsync()
    {
        this.Search.Close();
        this.SearchQuery = string.Empty;
        this.Greeting = _loc.Format(nameof(LocalizationService.ContactsDefaultGreetingFormat), _account().DisplayName);
        this.Notice.Clear();
        this.IsOpen = true;
        return this.Search.OpenAsync();
    }

    [RelayCommand]
    private void Close()
    {
        this.Notice.Clear();
        this.IsOpen = false;
        this.Search.Close();
    }

    partial void OnSearchQueryChanged(string value) => this.Search.SetQuery(value);
}
