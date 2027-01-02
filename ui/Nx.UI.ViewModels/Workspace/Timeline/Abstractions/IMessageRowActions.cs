// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline.Abstractions;

/// <summary>What the buttons and menu of a message row do; every action receives the row it was used on.</summary>
public interface IMessageRowActions
{
    /// <summary>True when the text of a message can be copied to the clipboard.</summary>
    bool CanCopyText { get; }

    /// <summary>True when a sender profile can be opened.</summary>
    bool CanOpenSenderProfile { get; }

    /// <summary>True where there is a file manager to show an attachment in.</summary>
    bool CanShowInFolder { get; }

    /// <summary>True when nothing of the row's room may go to another app.</summary>
    bool IsHandoffBlocked(MessageEntryViewModel row);

    /// <summary>Sends a message held on this device again.</summary>
    Task SendAgainAsync(MessageEntryViewModel row);

    /// <summary>Removes a message held on this device.</summary>
    void RemoveUnsent(MessageEntryViewModel row);

    /// <summary>Starts a quote reply.</summary>
    void Reply(MessageEntryViewModel row);

    /// <summary>Jumps to the quoted message.</summary>
    void JumpToQuote(MessageEntryViewModel row);

    /// <summary>Toggles the member's reaction.</summary>
    Task ToggleReactionAsync(MessageEntryViewModel row, string emoji);

    /// <summary>Replaces the member's choice in the row's poll; false when refused or unanswered.</summary>
    Task<bool> VotePollAsync(MessageEntryViewModel row, int optionMask);

    /// <summary>Asks whether to close the row's poll.</summary>
    void AskClosePoll(MessageEntryViewModel row);

    /// <summary>What is on its way for the row's poll, the same object for every row of that message.</summary>
    PollVoteState PollVote(MessageEntryViewModel row);

    /// <summary>Opens the list of who voted in the row's poll.</summary>
    void ShowPollVoters(MessageEntryViewModel row);

    /// <summary>A page of who voted for one option; <see langword="null"/> when it could not be read.</summary>
    Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?> ListPollVotersAsync(MessageEntryViewModel row, int optionIndex, Guid afterMemberId);

    /// <summary>The names shown under one option of the row's poll, the same object for every row of that message.</summary>
    PollVoterList PollVoters(MessageEntryViewModel row, int optionIndex);

    /// <summary>Pins or unpins.</summary>
    Task TogglePinAsync(MessageEntryViewModel row);

    /// <summary>Saves the attachment where the member chooses.</summary>
    Task DownloadAsync(MessageEntryViewModel row);

    /// <summary>Saves the attachment to the downloads folder and reveals it.</summary>
    Task OpenFolderAsync(MessageEntryViewModel row);

    /// <summary>Opens the attachment in its default application.</summary>
    Task OpenAsync(MessageEntryViewModel row);

    /// <summary>Opens the sender's profile.</summary>
    Task OpenSenderProfileAsync(MessageEntryViewModel row);

    /// <summary>Shows the details of the customer of the open conversation.</summary>
    void OpenCustomerDetails();

    /// <summary>Opens the forward dialog.</summary>
    void Share(MessageEntryViewModel row);

    /// <summary>Copies the message text.</summary>
    Task CopyTextAsync(MessageEntryViewModel row);

    /// <summary>Stars or unstars.</summary>
    void ToggleStar(MessageEntryViewModel row);

    /// <summary>Opens the message details.</summary>
    void ViewDetails(MessageEntryViewModel row);

    /// <summary>Removes the message for the member.</summary>
    void DeleteForMe(MessageEntryViewModel row);

    /// <summary>Opens the photo viewer.</summary>
    void OpenImagePreview(MessageEntryViewModel row);

    /// <summary>Opens the edit dialog.</summary>
    void BeginEdit(MessageEntryViewModel row);

    /// <summary>Opens the recall confirmation.</summary>
    void BeginRecall(MessageEntryViewModel row);

    /// <summary>Loads the picture of the row and shows it; a failure is told and the row keeps asking.</summary>
    Task LoadPreviewAsync(MessageEntryViewModel row);

    /// <summary>The picture of the row came on screen, or left it.</summary>
    void PictureOnScreen(MessageEntryViewModel row, bool onScreen);

    /// <summary>What the member did with the platform poll of the row, kept while its row is built again.</summary>
    ChannelPollReadState ChannelPollRead(MessageEntryViewModel row);

    /// <summary>Asks for the results of the platform poll of the row.</summary>
    Task RefreshChannelPollAsync(MessageEntryViewModel row);

    /// <summary>What the member marked and asked for on the platform poll of the row.</summary>
    ChannelPollActState ChannelPollAct(MessageEntryViewModel row);

    /// <summary>Sends the whole choice for the platform poll of the row, once.</summary>
    Task VoteChannelPollAsync(MessageEntryViewModel row, IReadOnlyList<int> positions);

    /// <summary>Asks before the platform poll of the row is ended.</summary>
    void AskEndChannelPoll(MessageEntryViewModel row);

    /// <summary>Adds an option to the platform poll of the row.</summary>
    Task AddChannelPollOptionAsync(MessageEntryViewModel row, string optionText);

    /// <summary>Shares the platform poll of the row to the group.</summary>
    Task ShareChannelPollAsync(MessageEntryViewModel row);
}
