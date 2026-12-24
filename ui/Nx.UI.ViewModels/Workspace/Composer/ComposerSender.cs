// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// Sends from the composer: takes the input out, hands it to the session, shows the result in the room's timeline and
/// gives back what was not stored.
/// </summary>
internal sealed class ComposerSender
{
    private readonly MessageComposerViewModel _composer;
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly TimeProvider _time;
    private readonly ActiveRoomViewModel _room;
    private readonly WorkspacePreferenceState _preferences;
    private readonly ComposerDrafts _drafts;
    private readonly Action<Guid, ChatMessageItem> _messageSent;
    private readonly Action _sendCompleted;

    public ComposerSender(
        MessageComposerViewModel composer,
        IWorkspaceSession session,
        RoomStateCache cache,
        TimeProvider time,
        ActiveRoomViewModel room,
        WorkspacePreferenceState preferences,
        ComposerDrafts drafts,
        Action<Guid, ChatMessageItem> messageSent,
        Action sendCompleted)
    {
        _composer = composer;
        _session = session;
        _cache = cache;
        _time = time;
        _room = room;
        _preferences = preferences;
        _drafts = drafts;
        _messageSent = messageSent;
        _sendCompleted = sendCompleted;
    }

    /// <summary>Sends what the composer holds (or saves it as an internal note) and clears the draft.</summary>
    public async Task SendComposerAsync(CancellationToken ct)
    {
        if (!_composer.CanSendMessage || !ComposerLimits.BodyFits(_composer.ComposerText, _room.IsOmnichannelRoom, _composer.IsInternalNoteMode))
        {
            return;
        }

        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null || room.IsOverseeReadOnly)
        {
            return;
        }

        List<PendingAttachmentItemViewModel> queued = [.. _composer.Attachments.PendingAttachments];
        string typed = _composer.ComposerText;
        string normalizedBody = VietnameseTextFolder.NormalizeForSend(_composer.ComposerText);
        if (string.IsNullOrEmpty(normalizedBody) && queued.Count == 0)
        {
            return;
        }

        if (_preferences.Current.EnableEmojiShortcuts)
        {
            normalizedBody = ComposerLimits.PreferIfFits(EmojiShortcutExpander.Expand(normalizedBody), normalizedBody, _room.IsOmnichannelRoom, _composer.IsInternalNoteMode);
        }

        if (_composer.StopSendWithPlaceholders(normalizedBody))
        {
            return;
        }

        Guid clientMsgId = Guid.CreateVersion7();
        QuoteReplyPreview? quote = _composer.ActiveQuoteReply;
        bool isNote = _composer.IsInternalNoteMode;
        ComposerMentionTracker.MentionResolution mentions = _composer.Autocomplete.ResolveMentions(normalizedBody);
        IReadOnlyList<ChannelMentionWire> channelMentions = _composer.IsChannelMentionComposerState ? _composer.Autocomplete.ResolveChannelMentions(normalizedBody) : [];

        _composer.ComposerText = string.Empty;
        _composer.Attachments.ClearPendingAttachment();
        _composer.ActiveQuoteReply = null;
        _composer.Panels.CloseAll();
        _composer.Autocomplete.Clear();
        _drafts.Discard(room.RoomId);

        int forgetCount = _drafts.ForgetCount(room.RoomId);
        if (queued.Count == 0)
        {
            OutgoingMessage message = new(room.RoomId, clientMsgId, normalizedBody)
            {
                Quote = quote,
                IsInternalNote = isNote,
                MentionIds = mentions.MemberIds,
                MentionAll = mentions.MentionAll,
                ChannelMentions = channelMentions,
            };
            ChatMessageItem sent = await message.SendAsync(_session, _time, ct).ConfigureAwait(true);
            if (!isNote && this.TryRestoreLateReply(room.RoomId, sent, typed, quote, []))
            {
                return;
            }

            // The notice belongs to the refusing room: another one may be open by now.
            if (sent.DeliveryState == MessageDeliveryState.Failed && !sent.IsRefusalTransient && room.IsStranger && _room.ActiveRoomId == room.RoomId)
            {
                _room.MarkStrangerMessageBlocked();
            }

            _ = this.Show(message, sent, forgetCount);
        }
        else
        {
            // Once one is held on this device, the following ones are held unsent too, so that they stay in order.
            bool held = false;
            MessageFailureReason heldReason = default;
            for (int i = 0; i < queued.Count; i++)
            {
                PendingAttachmentItemViewModel item = queued[i];
                Guid itemClientId = i == 0 ? clientMsgId : Guid.CreateVersion7();
                string itemBody = i == 0 ? normalizedBody : string.Empty;
                OutgoingMessage message = new(room.RoomId, itemClientId, item.File is null && itemBody.Length == 0 ? item.FileName : itemBody)
                {
                    Quote = i == 0 ? quote : null,
                    IsInternalNote = isNote,
                    MentionIds = i == 0 ? mentions.MemberIds : [],
                    MentionAll = i == 0 && mentions.MentionAll,
                    File = item.File,
                    Preview = item.Preview,
                };

                ChatMessageItem sent = held
                    ? message.Unsent(_session, _time, MessageDeliveryState.Failed) with { IsRefusalTransient = true, FailureReason = heldReason }
                    : await message.SendAsync(_session, _time, ct).ConfigureAwait(true);

                if (!held && !isNote && this.TryRestoreLateReply(room.RoomId, sent, i == 0 ? typed : string.Empty, message.Quote, queued.GetRange(i, queued.Count - i)))
                {
                    return;
                }

                // The files held behind one refused for a full organization say why, as that one does.
                if (sent.FailureReason == MessageFailureReason.StorageFull)
                {
                    heldReason = sent.FailureReason;
                }

                held = this.Show(message, sent, forgetCount) || held;
            }
        }

        _sendCompleted();
    }

    /// <summary>Sends a body that did not come from the text box into the open room; the input stays as it is.</summary>
    public Task SendBodyAsync(string body) => this.SendBodyAsync(_room.ActiveRoomId, _composer.IsInternalNoteMode, body);

    /// <summary>
    /// Sends such a body (sticker, contact card, board entry) into <paramref name="roomId"/>, which need not be the open room.
    /// False when nothing was sent.
    /// </summary>
    public async Task<bool> SendBodyAsync(Guid roomId, bool isNote, string body)
    {
        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is null || room.IsOverseeReadOnly || !RoomPostingRule.MayPost(room) || this.IsRefused(room, isNote) || string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        OutgoingMessage message = new(room.RoomId, Guid.CreateVersion7(), body.Trim()) { IsInternalNote = isNote };
        int forgetCount = _drafts.ForgetCount(room.RoomId);
        ChatMessageItem sent = await message.SendAsync(_session, _time).ConfigureAwait(true);
        _ = this.Show(message, sent, forgetCount);
        if (_room.ActiveRoomId == roomId)
        {
            _sendCompleted();
        }

        return true;
    }

    /// <summary>
    /// Makes a poll in an internal room the member may post in. A request that got no answer is
    /// <see cref="OpStatus.Unavailable"/>: nothing is kept or queued.
    /// </summary>
    public async Task<OpStatus> CreatePollAsync(Guid roomId, Guid clientMessageId, NewPoll poll)
    {
        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is null || room.Section == WorkspaceSection.Omnichannel || room.IsOverseeReadOnly || !RoomPostingRule.MayPost(room) || this.IsRefused(room, isNote: false))
        {
            return OpStatus.Forbidden;
        }

        OpStatus status;
        try
        {
            status = await _session.CreatePollAsync(roomId, clientMessageId, poll).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            status = OpStatus.Unavailable;
        }

        if (status == OpStatus.Ok && _room.ActiveRoomId == roomId)
        {
            _sendCompleted();
        }

        return status;
    }

    // The composer's own rule, read from the room: it need not be the one on screen.
    private bool IsRefused(ConversationRoomItem room, bool isNote)
    {
        bool customer = room.Section == WorkspaceSection.Omnichannel;
        return !GroupConversationPolicy.AllowsSend(room)
            || (customer && !isNote && (room.IsExternalSendUnavailable || room.IsReplyWindowClosed(_time.GetUtcNow())));
    }

    // Puts the result of a send into its room's timeline. True when the message is now held on this device.
    private bool Show(OutgoingMessage message, ChatMessageItem result, int forgetCount)
    {
        // A room the member left or deleted meanwhile keeps nothing.
        if (_drafts.ForgetCount(message.RoomId) != forgetCount)
        {
            return false;
        }

        ChatMessageItem? row = _cache.Settle(message, result);
        if (row is null)
        {
            return false;
        }

        _messageSent(message.RoomId, row);
        return row.IsKept;
    }

    // A reply refused as too late was never stored, so what the agent wrote goes back into the composer instead of the
    // timeline. When the agent already started something else there, the failed message stays in the timeline instead.
    private bool TryRestoreLateReply(Guid roomId, ChatMessageItem sent, string text, QuoteReplyPreview? quote, IReadOnlyList<PendingAttachmentItemViewModel> unsent)
    {
        // The send result says it: the room's own update reaches the cache later, through the dispatcher.
        if (!sent.IsRefusedAsLate)
        {
            return false;
        }

        if (roomId != _room.ActiveRoomId)
        {
            // A draft holds no files, and without draft restore the room would not show one on return: the failed
            // message then stays in its timeline.
            return unsent.Count == 0 && _drafts.TryKeep(roomId, text, quote);
        }

        if (_composer.HasComposerContent)
        {
            return false;
        }

        _composer.ComposerText = text;
        _composer.ActiveQuoteReply = quote;
        _composer.Attachments.Restore(unsent);
        return true;
    }
}
