// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>Message Details dialog: sender, room, time, delivery status and body of one message.</summary>
public sealed partial class MessageDetailsDialogViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly Func<Guid, string> _roomTitleOf;
    private readonly Func<ChatMessageItem, string>? _seenByTextOf;
    private readonly Func<Guid, ChannelKind?>? _externalChannelOf;

    /// <summary>Creates the dialog over the localization service, a room-title resolver and an optional seen-by resolver for large rooms.</summary>
    public MessageDetailsDialogViewModel(
        LocalizationService localization,
        Func<Guid, string> roomTitleOf,
        Func<ChatMessageItem, string>? seenByTextOf = null,
        Func<Guid, ChannelKind?>? externalChannelOf = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(roomTitleOf);
        _loc = localization;
        _roomTitleOf = roomTitleOf;
        _seenByTextOf = seenByTextOf;
        _externalChannelOf = externalChannelOf;
    }

    /// <summary>True when the dialog overlay is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Sender display name.</summary>
    [ObservableProperty]
    public partial string SenderName { get; set; } = string.Empty;

    /// <summary>Conversation title.</summary>
    [ObservableProperty]
    public partial string RoomTitle { get; set; } = string.Empty;

    /// <summary>Formatted timestamp.</summary>
    [ObservableProperty]
    public partial string SentAt { get; set; } = string.Empty;

    /// <summary>Localized delivery status; empty for a message somebody else sent that did not fail.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; set; } = string.Empty;

    /// <summary>True when there is a delivery status to show.</summary>
    public bool HasStatus => this.Status.Length > 0;

    /// <summary>True when the message, or a part of it, was not sent; a send whose outcome is not known is not one.</summary>
    [ObservableProperty]
    public partial bool IsFailed { get; set; }

    /// <summary>Why the message was not sent, in the words of the timeline; empty when there is no reason.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailureReason))]
    public partial string FailureReason { get; set; } = string.Empty;

    /// <summary>True when there is a reason to show.</summary>
    public bool HasFailureReason => this.FailureReason.Length > 0;

    /// <summary>"Seen by N" for a message of the caller in a large room; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSeenByText))]
    public partial string SeenByText { get; set; } = string.Empty;

    /// <summary>True when there is a reader count to show.</summary>
    public bool HasSeenByText => this.SeenByText.Length > 0;

    /// <summary>Message body preview.</summary>
    [ObservableProperty]
    public partial string Body { get; set; } = string.Empty;

    private Guid _messageId;
    private Guid _clientMessageId;
    private Guid _roomId;
    private long _roomSeq;

    internal void CloseIfShowing(IReadOnlySet<Guid> ended)
    {
        if (this.IsOpen && ended.Contains(_messageId))
        {
            this.Withdraw();
        }
    }

    // A message that left the member's view. A cleared history names it by its number, and its row may no longer be held.
    internal void CloseIfHidden(Guid roomId, long upToSeq, IReadOnlySet<Guid> messageIds)
    {
        if (this.IsOpen && roomId == _roomId && (messageIds.Contains(_messageId) || (_roomSeq > 0 && _roomSeq <= upToSeq)))
        {
            this.Withdraw();
        }
    }

    private void Withdraw()
    {
        this.IsOpen = false;
        this.SenderName = string.Empty;
        this.RoomTitle = string.Empty;
        this.SentAt = string.Empty;
        this.Status = string.Empty;
        this.FailureReason = string.Empty;
        this.IsFailed = false;
        this.SeenByText = string.Empty;
        this.Body = string.Empty;
    }

    /// <summary>Fills the dialog from <paramref name="message"/> and shows it.</summary>
    public void Show(ChatMessageItem message)
    {
        ArgumentNullException.ThrowIfNull(message);
        this.Fill(message);
        this.IsOpen = true;
    }

    // The rows of the open room after they changed. A message held on this device comes back under the server's id.
    internal void Follow(IReadOnlyList<ChatMessageItem> messages)
    {
        if (!this.IsOpen)
        {
            return;
        }

        for (int i = messages.Count - 1; i >= 0; i--)
        {
            ChatMessageItem message = messages[i];
            if (message.MessageId == _messageId || (_clientMessageId != Guid.Empty && message.ClientMessageId == _clientMessageId))
            {
                this.Fill(message);
                return;
            }
        }
    }

    private void Fill(ChatMessageItem message)
    {
        _messageId = message.MessageId;
        _clientMessageId = message.ClientMessageId;
        _roomId = message.RoomId;
        _roomSeq = message.RoomSeq;
        this.SenderName = message.SenderName;
        this.RoomTitle = _roomTitleOf(message.RoomId);
        this.SentAt = message.CreatedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        // A colleague's reply that failed says so under the message, so it says so here too.
        if (message.IsMine || message.FailureReason != MessageFailureReason.None)
        {
            TimelineLabels labels = TimelineLabels.Create(_loc);
            this.Status = DeliveryStateText.Label(message, labels);
            this.FailureReason = DeliveryStateText.Reason(message, labels);
        }
        else
        {
            this.Status = string.Empty;
            this.FailureReason = string.Empty;
        }

        this.IsFailed = message.DeliveryState is MessageDeliveryState.Failed or MessageDeliveryState.PartiallySent
            && message.FailureReason != MessageFailureReason.OutcomeUnknown;
        this.SeenByText = _seenByTextOf?.Invoke(message) ?? string.Empty;
        string shownBody = MessageBodyDisplay.Resolve(message.Body, _externalChannelOf?.Invoke(message.RoomId), _loc);
        this.Body = message.IsRecalled
            ? _loc.Get("MessageRecalledTombstone")
            : (!string.IsNullOrWhiteSpace(shownBody) ? shownBody
                : message.Attachment?.FileName ?? RoomPreviewText.RemovedFileNotice(message.RemovedFile, _loc));
    }

    /// <summary>Hides the dialog.</summary>
    [RelayCommand]
    private void Close() => this.IsOpen = false;
}
