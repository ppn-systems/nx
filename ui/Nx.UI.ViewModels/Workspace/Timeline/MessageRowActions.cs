// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;

using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>The row actions of the live timeline.</summary>
internal sealed class MessageRowActions(
    MessageTimelineViewModel timeline,
    AttachmentActions attachments,
    MessageForwarder forwarder,
    Func<Guid, Task>? openMemberProfile) : IMessageRowActions
{
    public bool CanCopyText => timeline.CanCopyText;

    public bool CanOpenSenderProfile => openMemberProfile is not null;

    public bool CanShowInFolder => attachments.CanShowInFolder;

    public bool IsHandoffBlocked(MessageEntryViewModel row) => attachments.IsHandoffBlocked(row.Model.Rights.RoomId);

    public Task SendAgainAsync(MessageEntryViewModel row) => timeline.SendAgainAsync(row.Message.ClientMessageId);

    public void RemoveUnsent(MessageEntryViewModel row) => timeline.RemoveUnsent(row.Model.Rights.RoomId, row.Message.ClientMessageId);

    public void Reply(MessageEntryViewModel row)
        => timeline.StartQuoteReply(
            row.MessageId,
            row.Message.SenderId,
            row.SenderName,
            row.IsRecalled ? row.Model.Labels.RecalledShort : row.Model.Content.ShownBody);

    public void JumpToQuote(MessageEntryViewModel row) => timeline.JumpToMessage(row.Model.Quote?.TargetMessageId ?? Guid.Empty);

    public Task ToggleReactionAsync(MessageEntryViewModel row, string emoji)
        => timeline.ToggleReactionCoreAsync(row.Model.Rights.RoomId, row.MessageId, emoji);

    public Task TogglePinAsync(MessageEntryViewModel row) => timeline.TogglePinMessageCoreAsync(row.MessageId, !row.IsPinned);

    public async Task DownloadAsync(MessageEntryViewModel row)
        => Remember(row, await attachments.SaveAsync(row.MessageId, row.AttachmentObjectId, row.AttachmentFileName, row.AttachmentImageBytes, row.AttachmentSizeBytes).ConfigureAwait(true));

    public async Task OpenFolderAsync(MessageEntryViewModel row)
        => Remember(row, await attachments.RevealAsync(row.MessageId, row.AttachmentObjectId, row.AttachmentFileName, row.AttachmentImageBytes, row.AttachmentSizeBytes, row.LocalSavedPath).ConfigureAwait(true));

    public async Task OpenAsync(MessageEntryViewModel row)
        => Remember(row, await attachments.OpenAsync(row.MessageId, row.AttachmentObjectId, row.AttachmentFileName, row.AttachmentImageBytes, row.AttachmentSizeBytes, row.LocalSavedPath).ConfigureAwait(true));

    public Task OpenSenderProfileAsync(MessageEntryViewModel row) => openMemberProfile?.Invoke(row.Message.SenderId) ?? Task.CompletedTask;

    public void Share(MessageEntryViewModel row) => forwarder.Open(row.Message);

    public Task CopyTextAsync(MessageEntryViewModel row) => timeline.CopyMessageTextCoreAsync(row.Message.Body);

    public void ToggleStar(MessageEntryViewModel row) => timeline.ToggleStarMessageCore(row.MessageId);

    public void ViewDetails(MessageEntryViewModel row) => timeline.MessageDetails.Show(row.Message);

    public void DeleteForMe(MessageEntryViewModel row) => timeline.DeleteMessageForMeCore(row.MessageId);

    public void OpenImagePreview(MessageEntryViewModel row) => timeline.OpenPhotoViewer(row.MessageId);

    public void BeginEdit(MessageEntryViewModel row) => timeline.MessageActions.BeginEdit(row.Message);

    public void BeginRecall(MessageEntryViewModel row) => timeline.MessageActions.BeginRecall(row.MessageId);

    public void MarkPreviewLoaded(MessageEntryViewModel row) => timeline.MarkPreviewLoaded(row.MessageId);

    private static void Remember(MessageEntryViewModel row, string? savedPath)
    {
        if (!string.IsNullOrWhiteSpace(savedPath) && row.Card is { } card)
        {
            card.LocalSavedPath = savedPath;
        }
    }
}
