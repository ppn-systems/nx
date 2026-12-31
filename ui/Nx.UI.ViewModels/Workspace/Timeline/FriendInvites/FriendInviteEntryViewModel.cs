// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Omnichannel;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;

/// <summary>
/// The row of a received friend request. The same object stands for its message across rebuilds, so that the focus
/// stays on the button that was pressed.
/// </summary>
public sealed partial class FriendInviteEntryViewModel : TimelineEntryViewModel, ITimelineMessageRow
{
    private readonly Action<FriendInviteEntryViewModel, ChannelFriendInviteAnswer> _answer;

    internal FriendInviteEntryViewModel(Guid messageId, Guid roomId, FriendInviteCard card, ChannelFriendInviteItem invite, Action<FriendInviteEntryViewModel, ChannelFriendInviteAnswer> answer)
    {
        this.MessageId = messageId;
        this.RoomId = roomId;
        this.RowKey = messageId;
        this.Card = card;
        this.Invite = invite;
        _answer = answer;
    }

    /// <inheritdoc />
    public Guid MessageId { get; }

    internal Guid RoomId { get; }

    internal ChannelFriendInviteItem Invite { get; set; }

    /// <summary>What the row shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial FriendInviteCard Card { get; set; }

    /// <summary>What a screen reader reads the row as: its line.</summary>
    public string AccessibleName => this.Card.Line;

    /// <inheritdoc />
    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    [RelayCommand]
    private void Accept() => this.Press(ChannelFriendInviteAnswer.Accept);

    [RelayCommand]
    private void Decline() => this.Press(ChannelFriendInviteAnswer.Decline);

    [RelayCommand]
    private void Close() => this.Press(ChannelFriendInviteAnswer.Close);

    private void Press(ChannelFriendInviteAnswer answer)
    {
        if (this.Card.CanPress)
        {
            _answer(this, answer);
        }
    }
}
