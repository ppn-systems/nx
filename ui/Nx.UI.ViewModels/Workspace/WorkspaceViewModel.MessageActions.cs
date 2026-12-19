// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private Guid _messageActionRoomId;

    /// <summary>True while the edit dialog is open.</summary>
    [ObservableProperty]
    public partial bool IsEditMessageOpen { get; set; }

    /// <summary>True while the recall confirmation is open.</summary>
    [ObservableProperty]
    public partial bool IsRecallConfirmOpen { get; set; }

    /// <summary>Editable text of the message being edited.</summary>
    [ObservableProperty]
    public partial string EditMessageDraft { get; set; } = string.Empty;

    /// <summary>Localized failure notice of the last edit or recall; empty when none.</summary>
    [ObservableProperty]
    public partial string MessageActionError { get; set; } = string.Empty;

    /// <summary>Id of the message targeted by the open dialog.</summary>
    public Guid MessageActionTargetId { get; private set; }

    /// <summary>Opens the edit dialog seeded with the message's current text.</summary>
    private void BeginEditMessage(ChatMessageItem message)
    {
        this.MessageActionError = string.Empty;
        _messageActionRoomId = this.ActiveRoomId;
        this.MessageActionTargetId = message.MessageId;
        this.EditMessageDraft = message.Body;
        this.IsEditMessageOpen = true;
    }

    /// <summary>Opens the recall confirmation (never shows the message text).</summary>
    private void BeginRecallMessage(Guid messageId)
    {
        this.MessageActionError = string.Empty;
        _messageActionRoomId = this.ActiveRoomId;
        this.MessageActionTargetId = messageId;
        this.IsRecallConfirmOpen = true;
    }

    /// <summary>Closes both dialogs without sending anything.</summary>
    [RelayCommand]
    private void CancelMessageAction()
    {
        this.IsEditMessageOpen = false;
        this.IsRecallConfirmOpen = false;
        this.MessageActionTargetId = Guid.Empty;
    }

    /// <summary>Sends the edited text. The row itself converges through the room timeline push.</summary>
    [RelayCommand]
    private async Task SaveEditedMessageAsync()
    {
        Guid roomId = _messageActionRoomId;
        Guid messageId = this.MessageActionTargetId;
        string body = this.EditMessageDraft;
        if (roomId == Guid.Empty || messageId == Guid.Empty || string.IsNullOrWhiteSpace(body))
        {
            return;
        }

        OpStatus status = await _session.EditMessageAsync(roomId, messageId, body.Trim()).ConfigureAwait(true);
        this.CompleteMessageAction(status);
    }

    /// <summary>Confirms the recall. The row itself converges through the room timeline push.</summary>
    [RelayCommand]
    private async Task ConfirmRecallMessageAsync()
    {
        Guid roomId = _messageActionRoomId;
        Guid messageId = this.MessageActionTargetId;
        if (roomId == Guid.Empty || messageId == Guid.Empty)
        {
            return;
        }

        OpStatus status = await _session.RecallMessageAsync(roomId, messageId).ConfigureAwait(true);
        this.CompleteMessageAction(status);
    }

    private void CompleteMessageAction(OpStatus status)
    {
        if (status == OpStatus.Ok)
        {
            this.MessageActionError = string.Empty;
            this.CancelMessageAction();
            return;
        }

        this.MessageActionError = _loc.Get("MessageActionFailed");
    }
}
