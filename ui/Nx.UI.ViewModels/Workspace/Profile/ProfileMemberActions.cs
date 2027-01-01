// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;

namespace Nx.UI.ViewModels.Workspace.Profile;

/// <summary>What can be done about a colleague from their profile: a message or a friend request.</summary>
public sealed partial class ProfileMemberActions : ObservableObject
{
    private readonly ProfileDialogViewModel _dialog;
    private readonly Func<Guid, Task>? _onStartDirectChat;
    private readonly Func<Guid, ContactRelationshipKind>? _getRelationship;
    private readonly Func<Guid, Task<OpStatus>>? _onSendFriendRequest;

    internal ProfileMemberActions(
        ProfileDialogViewModel dialog,
        Func<Guid, Task>? onStartDirectChat,
        Func<Guid, ContactRelationshipKind>? getRelationship,
        Func<Guid, Task<OpStatus>>? onSendFriendRequest)
    {
        _dialog = dialog;
        _onStartDirectChat = onStartDirectChat;
        _getRelationship = getRelationship;
        _onSendFriendRequest = onSendFriendRequest;
    }

    /// <summary>True when viewing a colleague who is not yet a friend and can be sent a friend request.</summary>
    [ObservableProperty]
    public partial bool CanSendFriendRequestToMember { get; set; }

    /// <summary>Decides what is offered for the member now shown.</summary>
    internal void Offer(Guid memberId)
        => this.CanSendFriendRequestToMember = !_dialog.IsOwnProfile
            && _onSendFriendRequest is not null
            && (_getRelationship?.Invoke(memberId) ?? ContactRelationshipKind.Friend) == ContactRelationshipKind.None;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendMessageToMemberAsync()
    {
        Guid memberId = _dialog.Card.MemberId;
        if (_dialog.IsOwnProfile || memberId == Guid.Empty || _onStartDirectChat is null)
        {
            return;
        }

        _dialog.StatusBannerText = string.Empty;
        int turn = _dialog.Notice.Turn;
        bool opened = await _dialog.Notice
            .RunAsync(async () =>
            {
                await _onStartDirectChat(memberId).ConfigureAwait(true);
                return OpStatus.Ok;
            })
            .ConfigureAwait(true);
        if (opened && turn == _dialog.Notice.Turn)
        {
            _dialog.IsOpen = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendFriendRequestToMemberAsync()
    {
        Guid memberId = _dialog.Card.MemberId;
        if (_dialog.IsOwnProfile || memberId == Guid.Empty || _onSendFriendRequest is null)
        {
            return;
        }

        _dialog.StatusBannerText = string.Empty;
        int turn = _dialog.Notice.Turn;
        bool sent = await _dialog.Notice.RunAsync(() => _onSendFriendRequest(memberId)).ConfigureAwait(true);
        if (sent && turn == _dialog.Notice.Turn)
        {
            this.CanSendFriendRequestToMember = false;
            _dialog.StatusBannerText = _dialog.L.StrangerBannerOutgoingRequest;
        }
    }
}
