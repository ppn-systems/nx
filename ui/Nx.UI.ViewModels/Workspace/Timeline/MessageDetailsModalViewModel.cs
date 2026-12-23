// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>Message Details modal: sender, room, time, delivery status and body of one message.</summary>
public sealed partial class MessageDetailsModalViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly Func<Guid, string> _roomTitleOf;
    private readonly Func<ChatMessageItem, string>? _seenByTextOf;
    private readonly Func<Guid, ChannelKind?>? _externalChannelOf;

    /// <summary>Creates the modal over the localization service, a room-title resolver and an optional seen-by resolver for large rooms.</summary>
    public MessageDetailsModalViewModel(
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

    /// <summary>True when the modal overlay is visible.</summary>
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

    /// <summary>Localized delivery status.</summary>
    [ObservableProperty]
    public partial string Status { get; set; } = string.Empty;

    /// <summary>"Seen by N" for a message of the caller in a large room; empty otherwise.</summary>
    [ObservableProperty]
    public partial string SeenByText { get; set; } = string.Empty;

    /// <summary>Message body preview.</summary>
    [ObservableProperty]
    public partial string Body { get; set; } = string.Empty;

    private Guid _messageId;

    internal void CloseIfShowing(IReadOnlySet<Guid> ended)
    {
        if (this.IsOpen && ended.Contains(_messageId))
        {
            this.IsOpen = false;
            this.Body = string.Empty;
        }
    }

    /// <summary>Fills the modal from <paramref name="message"/> and shows it.</summary>
    public void Show(ChatMessageItem message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _messageId = message.MessageId;
        this.SenderName = message.SenderName;
        this.RoomTitle = _roomTitleOf(message.RoomId);
        this.SentAt = message.CreatedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        this.Status = message switch
        {
            // An unknown outcome is neither delivered nor failed.
            { DeliveryState: MessageDeliveryState.Failed or MessageDeliveryState.PartiallySent, FailureReason: MessageFailureReason.OutcomeUnknown }
                => _loc.Get("DeliveryPillNotConfirmedLabel"),
            { DeliveryState: MessageDeliveryState.Seen } => _loc.MessageStatusSeen,
            _ => _loc.MessageStatusDelivered,
        };
        this.SeenByText = _seenByTextOf?.Invoke(message) ?? string.Empty;
        string shownBody = MessageBodyDisplay.Resolve(message.Body, _externalChannelOf?.Invoke(message.RoomId), _loc);
        this.Body = message.IsRecalled
            ? _loc.Get("MessageRecalledTombstone")
            : (!string.IsNullOrWhiteSpace(shownBody) ? shownBody : (message.Attachment?.FileName ?? string.Empty));
        this.IsOpen = true;
    }

    /// <summary>Hides the modal.</summary>
    [RelayCommand]
    private void Close() => this.IsOpen = false;
}
