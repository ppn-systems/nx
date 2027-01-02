// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>What a member does to one message: pin, star, react, copy, send again, remove unsent, delete for me.</summary>
internal sealed class MessageOperations(
    IWorkspaceSession session,
    RoomStateCache cache,
    ActiveRoomViewModel activeRoom,
    LocalizationService loc,
    TimeProvider time,
    ActionNotice actionBanner,
    Func<string, Task>? clipboardTextWriter,
    RoomPhotoViewerAdapter photoViewer,
    RoomSharedMediaViewModel sharedMedia,
    TimelineRowIntake intake,
    Action<ConversationRoomItem> rebuild,
    Action listInvalidated,
    Action<MessageRemoval> removeFromSearches) : IDisposable
{
    private bool _disposed;

    /// <inheritdoc />
    public void Dispose() => _disposed = true;

    /// <summary>Pins or unpins a message of the open room.</summary>
    internal async Task TogglePinAsync(Guid messageId, bool isPinned)
    {
        ConversationRoomItem? room = cache.FindRoom(activeRoom.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        Guid roomId = room.RoomId;
        if (!await actionBanner.RunAsync(() => session.MessageActions.SetMessagePinnedAsync(roomId, messageId, isPinned)).ConfigureAwait(true))
        {
            return;
        }

        // The member may have opened another room meanwhile: the header is that room's.
        room = cache.FindRoom(roomId);
        if (room is null)
        {
            return;
        }

        bool open = activeRoom.ActiveRoomId == roomId;
        if (cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) && messages is not null)
        {
            string? pinnedBody = null;
            for (int i = 0; i < messages.Count; i++)
            {
                if (messages[i].MessageId == messageId)
                {
                    messages[i] = messages[i] with { IsPinned = isPinned };
                    pinnedBody = MessageBodyDisplay.Resolve(messages[i].Body, room.ExternalChannel, loc);
                    break;
                }
            }

            if (isPinned && pinnedBody is not null)
            {
                if (open)
                {
                    activeRoom.HasPinnedBanner = true;
                    activeRoom.PinnedBannerMessageId = messageId;
                    activeRoom.PinnedBannerText = pinnedBody;
                }

                cache.UpdateRoom(room with { PinnedMessageId = messageId, PinnedMessagePreview = pinnedBody });
            }
            else if (!isPinned && (room.PinnedMessageId == messageId || (open && activeRoom.PinnedBannerMessageId == messageId)))
            {
                if (open)
                {
                    activeRoom.HasPinnedBanner = false;
                    activeRoom.PinnedBannerMessageId = Guid.Empty;
                    activeRoom.PinnedBannerText = string.Empty;
                }

                cache.UpdateRoom(room with { PinnedMessageId = null, PinnedMessagePreview = null });
            }

            rebuild(room);
        }
    }

    /// <summary>Sends the member's choice. The card changes when the server's state arrives.</summary>
    // The one request a platform poll ever makes. The new state comes through the session's event.
    internal async Task RefreshChannelPollAsync(Guid roomId, Guid messageId, ChannelPollReadState state, int version)
    {
        if (state.IsReading)
        {
            return;
        }

        state.Start();
        ChannelPollReadNotice notice = ChannelPollReadNotice.Failed;
        try
        {
            ChannelPollRefresh answer = await session.ChannelPolls.RefreshChannelPollAsync(roomId, messageId).ConfigureAwait(true);
            if (answer.Status == OpStatus.RateLimited || (answer.Status == OpStatus.Ok && answer.Finished is null))
            {
                notice = ChannelPollReadNotice.TooSoon;
            }
            else if (answer.Finished is { } finished && await finished.ConfigureAwait(true))
            {
                notice = ChannelPollReadNotice.None;
            }
        }
        finally
        {
            state.Finish(notice, version);
        }
    }

    /// <summary>Sends the whole choice of a platform poll once; the card says what came of it.</summary>
    internal async Task VoteChannelPollAsync(Guid roomId, Guid messageId, ChannelPollActState state, int version, IReadOnlyList<int> positions)
    {
        if (state.IsBusy)
        {
            return;
        }

        state.Start();
        ChannelPollActResult result = ChannelPollActResult.Unknown;
        try
        {
            result = await session.ChannelPolls.VoteChannelPollAsync(roomId, messageId, version, positions).ConfigureAwait(true);
        }
        finally
        {
            state.Finish(result, version);
        }
    }

    /// <summary>Adds an option to a platform poll.</summary>
    internal Task AddChannelPollOptionAsync(Guid roomId, Guid messageId, string optionText)
        => actionBanner.RunAsync(async () =>
        {
            ChannelToolResult res = await session.ChannelTools.RunOperationAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, messageId, ChannelWorkspaceOperationKind.AddPollOptions, string.Empty, string.Empty, string.Empty, 0, 0, false, Guid.Empty, [optionText])).ConfigureAwait(true);
            return res.Status;
        });

    /// <summary>Shares a platform poll to the group.</summary>
    internal Task ShareChannelPollAsync(Guid roomId, Guid messageId)
        => actionBanner.RunAsync(async () =>
        {
            ChannelToolResult res = await session.ChannelTools.RunOperationAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, messageId, ChannelWorkspaceOperationKind.SharePoll, string.Empty, string.Empty, string.Empty, 0, 0, false, Guid.Empty, [])).ConfigureAwait(true);
            return res.Status;
        });

    /// <summary>Ends a platform poll once.</summary>
    internal async Task EndChannelPollAsync(Guid roomId, Guid messageId, ChannelPollActState state, int version)
    {
        if (state.IsBusy)
        {
            return;
        }

        state.Start();
        ChannelPollActResult result = ChannelPollActResult.Unknown;
        try
        {
            result = await session.ChannelPolls.EndChannelPollAsync(roomId, messageId).ConfigureAwait(true);
        }
        finally
        {
            state.Finish(result, version);
        }
    }

    internal Task<bool> VotePollAsync(Guid roomId, Guid messageId, int optionMask)
        => this.ChangePollAsync(roomId, messageId, () => session.Polls.VotePollAsync(roomId, messageId, optionMask));

    /// <summary>Closes a poll. The question that asked says why one was refused, so no banner does.</summary>
    internal async Task<OpStatus> ClosePollAsync(Guid roomId, Guid messageId)
    {
        OpStatus status = await session.Polls.ClosePollAsync(roomId, messageId).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            await this.RefreshPollsAsync(roomId, [messageId]).ConfigureAwait(true);
        }

        return status;
    }

    /// <summary>A page of who voted; <see langword="null"/> when it could not be read, which the banner says.</summary>
    internal async Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?> ListPollVotersAsync(Guid roomId, Guid messageId, int option, Guid afterMemberId)
    {
        (bool done, (OpStatus Status, IReadOnlyList<PollVoterItem> Voters, bool HasMore) answer) = await actionBanner
            .RunAsync(() => session.Polls.ListPollVotersAsync(roomId, messageId, option, afterMemberId), static a => a.Status)
            .ConfigureAwait(true);
        return done ? (answer.Voters, answer.HasMore) : null;
    }

    private async Task<bool> ChangePollAsync(Guid roomId, Guid messageId, Func<Task<OpStatus>> change)
    {
        if (!await actionBanner.RunAsync(change).ConfigureAwait(true))
        {
            // The state on screen was behind: a poll closed or recalled meanwhile.
            await this.RefreshPollsAsync(roomId, [messageId]).ConfigureAwait(true);
            return false;
        }

        return true;
    }

    /// <summary>Asks again for the state of polls; a failure leaves what is shown until the next ask.</summary>
    internal async Task RefreshPollsAsync(Guid roomId, IReadOnlyList<Guid> messageIds)
    {
        try
        {
            await session.Polls.RefreshPollsAsync(roomId, messageIds).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Offline or too many requests.
        }
    }

    /// <summary>Adds or takes back the member's reaction.</summary>
    internal async Task ToggleReactionAsync(Guid roomId, Guid messageId, string emoji)
    {
        (bool done, (OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions) answer) = await actionBanner
            .RunAsync(() => session.Reactions.ToggleReactionAsync(roomId, messageId, emoji), static a => a.Status)
            .ConfigureAwait(true);
        if (!done)
        {
            return;
        }

        cache.UpdateMessageReactions(roomId, messageId, answer.Reactions);

        ConversationRoomItem? room = cache.FindRoom(roomId);
        if (room is not null && activeRoom.ActiveRoomId == roomId)
        {
            rebuild(room);
        }
    }

    /// <summary>False when the platform gives no clipboard.</summary>
    internal bool CanCopyText => clipboardTextWriter is not null;

    /// <summary>Copies a text of the open room unless the room blocks sharing.</summary>
    internal Task CopyTextAsync(string text)
    {
        if (clipboardTextWriter is null || string.IsNullOrWhiteSpace(text) || activeRoom.IsRoomSharingBlocked(activeRoom.ActiveRoomId))
        {
            return Task.CompletedTask;
        }

        return clipboardTextWriter(text);
    }

    /// <summary>Stars or unstars a message on this device.</summary>
    internal void ToggleStar(Guid messageId)
    {
        _ = cache.ToggleMessageStarred(messageId);
        ConversationRoomItem? room = cache.FindRoom(activeRoom.ActiveRoomId);
        if (room is not null)
        {
            rebuild(room);
        }
    }

    /// <summary>Sends a message held on this device again, under the client message id it already has.</summary>
    internal async Task SendAgainAsync(Guid clientMessageId)
    {
        // Until the session knows what kind of room it is, a repeat could take the wrong route: the row stays.
        if (!session.IsRoomKindKnown(cache.KeptRoomOf(clientMessageId))
            || !cache.TryBeginSendAgain(clientMessageId, out OutgoingMessage? message)
            || message is null)
        {
            return;
        }

        this.ShowRoomRows(message.RoomId);
        ChatMessageItem result = await message.SendAsync(session, time, repeat: true).ConfigureAwait(true);

        // Nothing is left to do when the server's copy arrived meanwhile or the room was removed. A room that is
        // only missing from a list for the moment still has its row settled.
        if (_disposed || !cache.IsKept(clientMessageId))
        {
            return;
        }

        if (result is { DeliveryState: MessageDeliveryState.Failed, IsRefusalTransient: false }
            && cache.FindRoom(message.RoomId) is { IsStranger: true }
            && activeRoom.ActiveRoomId == message.RoomId)
        {
            activeRoom.MarkStrangerMessageBlocked();
        }

        if (cache.Settle(message, result) is { } row)
        {
            intake.AppendOrReplaceMessage(message.RoomId, row);
        }
    }

    /// <summary>Removes a message held on this device.</summary>
    internal void RemoveUnsent(Guid roomId, Guid clientMessageId)
    {
        if (cache.IsKept(clientMessageId) && cache.RemoveMessageLocal(roomId, clientMessageId, loc))
        {
            this.ShowRoomRows(roomId);
            listInvalidated();
        }
    }

    private void ShowRoomRows(Guid roomId)
    {
        if (activeRoom.ActiveRoomId == roomId && cache.FindRoom(roomId) is { } room)
        {
            rebuild(room);
        }
    }

    /// <summary>Removes a message from the member's own view of the open room.</summary>
    internal void DeleteForMe(Guid messageId)
        => _ = this.DeleteForMeAsync(messageId);

    private async Task DeleteForMeAsync(Guid messageId)
    {
        ConversationRoomItem? room = cache.FindRoom(activeRoom.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        Guid roomId = room.RoomId;
        if (!await actionBanner.RunAsync(() => session.MessageActions.HideMessageForMeAsync(roomId, messageId)).ConfigureAwait(true))
        {
            return;
        }

        removeFromSearches(new MessageRemoval(roomId, new HashSet<Guid> { messageId }));

        // Also when no rows of the room are held: an action of the viewer can still hold the picture.
        photoViewer.Withdraw(roomId, messageId);
        if (cache.RemoveMessageLocal(roomId, messageId, loc))
        {
            if (activeRoom.ActiveRoomId == roomId && cache.FindRoom(roomId) is { } open)
            {
                rebuild(open);
                sharedMedia.Rebuild(roomId);
            }

            listInvalidated();
        }
    }
}
