// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Nx.UI.Core.Messages;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.Forwarding;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>The row actions of the live timeline.</summary>
internal sealed class MessageRowActions(
    MessageTimelineViewModel timeline,
    MessageOperations operations,
    AttachmentActions attachments,
    MessageForwarder forwarder,
    Func<Guid, Task>? openMemberProfile) : IMessageRowActions
{
    // Per message and option, for the room on screen.
    private readonly Dictionary<(Guid MessageId, int Option), PollVoterList> _pollVoters = [];

    private readonly Dictionary<Guid, PollVoteState> _pollVotes = [];

    // Kept across rooms: a read on its way stays on its way.
    private readonly Dictionary<Guid, ChannelPollReadState> _channelPollReads = [];

    // Kept across rooms too: marks stay on this device until they are sent.
    private readonly Dictionary<Guid, ChannelPollActState> _channelPollActs = [];

    public bool CanCopyText => operations.CanCopyText;

    public bool CanOpenSenderProfile => openMemberProfile is not null;

    public bool CanShowInFolder => attachments.CanShowInFolder;

    public bool IsHandoffBlocked(MessageEntryViewModel row) => attachments.IsHandoffBlocked(row.Model.Rights.RoomId) || attachments.HasEnded(row.AttachmentObjectId);

    public Task SendAgainAsync(MessageEntryViewModel row) => operations.SendAgainAsync(row.Message.ClientMessageId);

    public void RemoveUnsent(MessageEntryViewModel row) => operations.RemoveUnsent(row.Model.Rights.RoomId, row.Message.ClientMessageId);

    public void Reply(MessageEntryViewModel row)
        => timeline.StartQuoteReply(
            row.MessageId,
            row.Message.SenderId,
            row.SenderName,
            row.QuotableText);

    public void JumpToQuote(MessageEntryViewModel row) => timeline.JumpToReferencedMessage(row.Model.Quote?.TargetMessageId ?? Guid.Empty);

    public Task ToggleReactionAsync(MessageEntryViewModel row, string emoji)
        => operations.ToggleReactionAsync(row.Model.Rights.RoomId, row.MessageId, emoji);

    public Task<bool> VotePollAsync(MessageEntryViewModel row, int optionMask)
        => operations.VotePollAsync(row.Model.Rights.RoomId, row.MessageId, optionMask);

    public ChannelPollReadState ChannelPollRead(MessageEntryViewModel row)
    {
        if (!_channelPollReads.TryGetValue(row.MessageId, out ChannelPollReadState? state))
        {
            state = new ChannelPollReadState();
            _channelPollReads.Add(row.MessageId, state);
        }

        return state;
    }

    public Task RefreshChannelPollAsync(MessageEntryViewModel row)
        => operations.RefreshChannelPollAsync(row.Model.Rights.RoomId, row.MessageId, this.ChannelPollRead(row), row.Message.ChannelPoll?.Version ?? 0);

    public ChannelPollActState ChannelPollAct(MessageEntryViewModel row)
    {
        if (!_channelPollActs.TryGetValue(row.MessageId, out ChannelPollActState? state))
        {
            state = new ChannelPollActState();
            _channelPollActs.Add(row.MessageId, state);
        }

        return state;
    }

    public Task VoteChannelPollAsync(MessageEntryViewModel row, IReadOnlyList<int> positions)
        => operations.VoteChannelPollAsync(row.Model.Rights.RoomId, row.MessageId, this.ChannelPollAct(row), row.Message.ChannelPoll?.Version ?? 0, positions);

    public void AskEndChannelPoll(MessageEntryViewModel row)
        => timeline.AskEndChannelPoll(row.Model.Rights.RoomId, row.MessageId, this.ChannelPollAct(row), row.Message.ChannelPoll?.Version ?? 0);

    public Task AddChannelPollOptionAsync(MessageEntryViewModel row, string optionText)
        => operations.AddChannelPollOptionAsync(row.Model.Rights.RoomId, row.MessageId, optionText);

    public Task ShareChannelPollAsync(MessageEntryViewModel row)
        => operations.ShareChannelPollAsync(row.Model.Rights.RoomId, row.MessageId);

    public void AskClosePoll(MessageEntryViewModel row) => timeline.AskClosePoll(row.Model.Rights.RoomId, row.MessageId);

    public PollVoteState PollVote(MessageEntryViewModel row)
    {
        if (!_pollVotes.TryGetValue(row.MessageId, out PollVoteState? state))
        {
            state = new PollVoteState();
            _pollVotes.Add(row.MessageId, state);
        }

        return state;
    }

    public void ShowPollVoters(MessageEntryViewModel row) => timeline.ShowPollVoters(row);

    public Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?> ListPollVotersAsync(MessageEntryViewModel row, int optionIndex, Guid afterMemberId)
        => operations.ListPollVotersAsync(row.Model.Rights.RoomId, row.MessageId, optionIndex, afterMemberId);

    public PollVoterList PollVoters(MessageEntryViewModel row, int optionIndex)
    {
        if (!_pollVoters.TryGetValue((row.MessageId, optionIndex), out PollVoterList? voters))
        {
            voters = new PollVoterList();
            _pollVoters.Add((row.MessageId, optionIndex), voters);
        }

        return voters;
    }

    // Another room is shown: its lists start closed.
    internal void DropPollVoters()
    {
        _pollVoters.Clear();
        _pollVotes.Clear();
    }

    public Task TogglePinAsync(MessageEntryViewModel row) => operations.TogglePinAsync(row.MessageId, !row.IsPinned);

    public async Task DownloadAsync(MessageEntryViewModel row)
        => Remember(row, await attachments.SaveAsync(row.MessageId, row.AttachmentObjectId, row.AttachmentFileName, row.AttachmentImageBytes, row.AttachmentSizeBytes).ConfigureAwait(true));

    public async Task OpenFolderAsync(MessageEntryViewModel row)
        => Remember(row, await attachments.RevealAsync(row.MessageId, row.AttachmentObjectId, row.AttachmentFileName, row.AttachmentImageBytes, row.AttachmentSizeBytes, row.LocalSavedPath).ConfigureAwait(true));

    public async Task OpenAsync(MessageEntryViewModel row)
        => Remember(row, await attachments.OpenAsync(row.MessageId, row.AttachmentObjectId, row.AttachmentFileName, row.AttachmentImageBytes, row.AttachmentSizeBytes, row.LocalSavedPath).ConfigureAwait(true));

    public Task OpenSenderProfileAsync(MessageEntryViewModel row) => openMemberProfile?.Invoke(row.Message.SenderId) ?? Task.CompletedTask;

    public void OpenCustomerDetails() => timeline.RequestCustomerDetails();

    public void Share(MessageEntryViewModel row) => forwarder.Open(row.Message);

    public Task CopyTextAsync(MessageEntryViewModel row) => operations.CopyTextAsync(row.Message.Body);

    public void ToggleStar(MessageEntryViewModel row) => operations.ToggleStar(row.MessageId);

    public void ViewDetails(MessageEntryViewModel row) => timeline.MessageDetails.Show(row.Message);

    public void DeleteForMe(MessageEntryViewModel row) => operations.DeleteForMe(row.MessageId);

    public void OpenImagePreview(MessageEntryViewModel row) => timeline.OpenPhotoViewer(row.MessageId);

    public void BeginEdit(MessageEntryViewModel row) => timeline.MessageActions.BeginEdit(row.Message);

    public void BeginRecall(MessageEntryViewModel row) => timeline.MessageActions.BeginRecall(row.MessageId);

    public Task LoadPreviewAsync(MessageEntryViewModel row) => timeline.LoadPreviewAsync(row.Model.Rights.RoomId, row.MessageId);

    public void PictureOnScreen(MessageEntryViewModel row, bool onScreen)
        => timeline.PictureOnScreen(row.Model.Rights.RoomId, row.MessageId, onScreen);

    private static void Remember(MessageEntryViewModel row, string? savedPath)
    {
        if (!string.IsNullOrWhiteSpace(savedPath) && row.Card is { } card)
        {
            card.LocalSavedPath = savedPath;
        }
    }
}
