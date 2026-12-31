// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Common;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// Sends from the composer: takes the input out, shows it in the room's timeline, hands it to the session, puts the
/// answer on the same row and gives back what was not stored.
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
    private readonly LocalizationService _loc;
    private readonly RoomSendOrder _order = new();

    // What the list showed for a room at the last press at which this device held no message of it.
    private readonly Dictionary<Guid, ConversationRoomItem> _previews = [];
    private readonly TakenRooms _taken;
    private bool _closed;

    public ComposerSender(
        MessageComposerViewModel composer,
        IWorkspaceSession session,
        RoomStateCache cache,
        TimeProvider time,
        ActiveRoomViewModel room,
        WorkspacePreferenceState preferences,
        ComposerDrafts drafts,
        LocalizationService loc,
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
        _loc = loc;
        _messageSent = messageSent;
        _sendCompleted = sendCompleted;
        _taken = new TakenRooms(session, cache);
    }

    /// <summary>
    /// Sends what the composer holds (or saves it as an internal note) and clears the draft. The messages are in the
    /// conversation, and held on this device, before the first of them leaves.
    /// </summary>
    public Task SendComposerAsync()
    {
        // CanSendMessage includes the length, for the platform of this conversation.
        if (!_composer.CanSendMessage)
        {
            return Task.CompletedTask;
        }

        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null || room.IsOverseeReadOnly)
        {
            return Task.CompletedTask;
        }

        List<PendingAttachmentItemViewModel> queued = [.. _composer.Attachments.PendingAttachments];
        string typed = _composer.ComposerText;
        string normalizedBody = VietnameseTextFolder.NormalizeForSend(_composer.ComposerText);
        if (string.IsNullOrEmpty(normalizedBody) && queued.Count == 0)
        {
            return Task.CompletedTask;
        }

        if (_preferences.Current.EnableEmojiShortcuts)
        {
            normalizedBody = ComposerLimits.PreferIfFits(EmojiShortcutExpander.Expand(normalizedBody), normalizedBody, _room.IsOmnichannelRoom, _composer.IsInternalNoteMode, room.ExternalChannel);
        }

        if (_composer.StopSendWithPlaceholders(normalizedBody))
        {
            return Task.CompletedTask;
        }

        Guid clientMsgId = Guid.CreateVersion7();
        bool isNote = _composer.IsInternalNoteMode;
        // A note cannot carry a quote; the quote stays in the composer for the reply to the customer.
        QuoteReplyPreview? quote = isNote ? null : _composer.ActiveQuoteReply;
        ComposerMentionTracker.MentionResolution mentions = _composer.Autocomplete.ResolveMentions(normalizedBody);
        IReadOnlyList<ChannelMentionWire> channelMentions = _composer.IsChannelMentionComposerState ? _composer.Autocomplete.ResolveChannelMentions(normalizedBody) : [];

        List<OutgoingMessage> messages = [];
        if (queued.Count == 0)
        {
            messages.Add(new OutgoingMessage(room.RoomId, clientMsgId, normalizedBody)
            {
                Quote = quote,
                IsInternalNote = isNote,
                MentionIds = mentions.MemberIds,
                MentionAll = mentions.MentionAll,
                ChannelMentions = channelMentions,
            });
        }

        for (int i = 0; i < queued.Count; i++)
        {
            PendingAttachmentItemViewModel item = queued[i];
            Guid itemClientId = i == 0 ? clientMsgId : Guid.CreateVersion7();
            string itemBody = i == 0 ? normalizedBody : string.Empty;
            messages.Add(new OutgoingMessage(room.RoomId, itemClientId, item.File is null && itemBody.Length == 0 ? item.FileName : itemBody)
            {
                Quote = i == 0 ? quote : null,
                IsInternalNote = isNote,
                MentionIds = i == 0 ? mentions.MemberIds : [],
                MentionAll = i == 0 && mentions.MentionAll,
                File = item.File,
                Preview = item.Preview,
            });
        }

        _composer.ComposerText = string.Empty;
        _composer.Attachments.ClearPendingAttachment();
        if (!isNote)
        {
            _composer.ActiveQuoteReply = null;
        }

        _composer.Panels.CloseAll();
        _composer.Autocomplete.Clear();

        int forgetCount = _drafts.ForgetCount(room.RoomId);
        this.RememberPreview(room);
        TakenRooms.Since since = _taken.Now(room.RoomId);
        for (int i = 0; i < messages.Count; i++)
        {
            this.ShowSending(messages[i]);
        }

        // After the messages are held: the store writes in this order, so the text is on disk at every moment.
        _drafts.Discard(room.RoomId);
        _sendCompleted();

        return _order.RunAsync(room.RoomId, async held =>
        {
            for (int i = 0; i < messages.Count && !_closed; i++)
            {
                OutgoingMessage message = messages[i];

                // What was waiting to leave when its room was taken away is not sent.
                if (this.IsTakenAway(message, since))
                {
                    continue;
                }

                // Once one is held on this device, the following ones are held unsent too, so that they stay in order.
                ChatMessageItem sent = held is { } reason
                    ? message.Unsent(_session, _time, MessageDeliveryState.Failed) with { IsRefusalTransient = true, FailureReason = reason }
                    : await message.SendAsync(_session, _time).ConfigureAwait(true);

                if (!_closed && held is null && !isNote && !this.IsTakenAway(message, since) && this.TryRestoreLateReply(room.RoomId, sent, i == 0 ? typed : string.Empty, message.Quote, queued.Count == 0 ? [] : queued.GetRange(i, queued.Count - i)))
                {
                    this.Withdraw(room.RoomId, messages.GetRange(i, messages.Count - i), sent);
                    break;
                }

                // The notice belongs to the refusing room: another one may be open by now.
                if (queued.Count == 0 && sent.DeliveryState == MessageDeliveryState.Failed && !sent.IsRefusalTransient && room.IsStranger && _room.ActiveRoomId == room.RoomId)
                {
                    _room.MarkStrangerMessageBlocked();
                }

                held = this.Settle(message, sent, forgetCount, since, held);
            }

            return held;
        });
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
        this.RememberPreview(room);
        TakenRooms.Since since = _taken.Now(room.RoomId);
        this.ShowSending(message);
        if (_room.ActiveRoomId == roomId)
        {
            _sendCompleted();
        }

        await _order.RunAsync(room.RoomId, async held =>
        {
            if (_closed || this.IsTakenAway(message, since))
            {
                return held;
            }

            ChatMessageItem sent = held is { } reason
                ? message.Unsent(_session, _time, MessageDeliveryState.Failed) with { IsRefusalTransient = true, FailureReason = reason }
                : await message.SendAsync(_session, _time).ConfigureAwait(true);
            return this.Settle(message, sent, forgetCount, since, held);
        }).ConfigureAwait(true);

        return true;
    }

    /// <summary>
    /// The workspace closes (sign-out, another server): nothing more is sent. What has no answer stays held on this
    /// device and comes back as not confirmed.
    /// </summary>
    public void Close()
    {
        _closed = true;
        _taken.Detach();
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

    // A message the workspace no longer holds in a room that is off the list went with it. A cleared history drops
    // the held messages too, but its room stays.
    private bool IsTakenAway(OutgoingMessage message, TakenRooms.Since since)
        => _taken.Has(since, isHeld: _cache.IsKept(message.ClientMessageId));

    // The row of a message before its answer, held on this device from here on.
    private void ShowSending(OutgoingMessage message)
    {
        if (_cache.Settle(message, message.Unsent(_session, _time, MessageDeliveryState.Sending)) is { } row)
        {
            _messageSent(message.RoomId, row);
        }
    }

    // Puts the answer of a send into its room's timeline. Says why the following messages of that room are held, or
    // null when they are not.
    private MessageFailureReason? Settle(OutgoingMessage message, ChatMessageItem result, int forgetCount, TakenRooms.Since since, MessageFailureReason? held)
    {
        if (_closed)
        {
            // Only the copy of a stored message goes; no screen is left to tell.
            if (result.DeliveryState == MessageDeliveryState.Sent)
            {
                try
                {
                    _ = _cache.Settle(message, result);
                }
                catch (ObjectDisposedException)
                {
                    // The store is closed already: the copy stays and comes back as not confirmed.
                }
            }

            return held;
        }

        // A room the member left or deleted meanwhile keeps nothing.
        if (_drafts.ForgetCount(message.RoomId) != forgetCount)
        {
            return held;
        }

        if (this.IsTakenAway(message, since))
        {
            return held;
        }

        if (_cache.Settle(message, result) is not { } row)
        {
            this.AddSentPicture(message, result);
            return held;
        }

        _messageSent(message.RoomId, row);

        // The files held behind one refused for a full organization say why, as that one does.
        MessageFailureReason reason = result.FailureReason == MessageFailureReason.StorageFull ? result.FailureReason : held ?? MessageFailureReason.None;
        return row.IsKept ? reason : held;
    }

    // The server's row came before the answer: only the picture this device has just sent is added to it, so that
    // it is not fetched.
    private void AddSentPicture(OutgoingMessage message, ChatMessageItem result)
    {
        if (result.Attachment is { ImageBytes: { } bytes } sent
            && _cache.TryGetRoomMessages(message.RoomId, out List<ChatMessageItem>? rows)
            && rows!.Find(m => !m.IsKept && m.ClientMessageId == message.ClientMessageId) is { Attachment: { ImageBytes: null } held } row)
        {
            _messageSent(message.RoomId, row with { Attachment = held with { ImageBytes = bytes, ImageWidth = sent.ImageWidth, ImageHeight = sent.ImageHeight } });
        }
    }

    private void RememberPreview(ConversationRoomItem room)
    {
        if (!_cache.HasKept(room.RoomId))
        {
            _previews[room.RoomId] = room;
        }
    }

    // Takes out the rows of messages that stored nothing and are back in the composer, with their copies on this
    // device. The list shows again what the room holds: its newest row, or what it showed before anything unsent.
    private void Withdraw(Guid roomId, List<OutgoingMessage> messages, ChatMessageItem refusal)
    {
        for (int i = 0; i < messages.Count; i++)
        {
            _ = _cache.RemoveMessageLocal(roomId, messages[i].ClientMessageId, _loc);
        }

        if (_previews.TryGetValue(roomId, out ConversationRoomItem? before)
            && _cache.FindRoom(roomId) is { } now
            && now.LastSeq == before.LastSeq
            && !_cache.HasKept(roomId))
        {
            _cache.UpdateRoom(now with
            {
                LastMessageSeq = before.LastMessageSeq,
                LastMessageExpiresAtUtc = before.LastMessageExpiresAtUtc,
                LastMessageSenderId = before.LastMessageSenderId,
                IsLastMessageSenderErased = before.IsLastMessageSenderErased,
                LastMessageSenderPrefix = before.LastMessageSenderPrefix,
                LastMessagePreview = before.LastMessagePreview,
                IsLastMessageFileRemoved = before.IsLastMessageFileRemoved,
                LastActivityAtUtc = before.LastActivityAtUtc,
            });
        }

        _messageSent(roomId, refusal with { IsWithdrawn = true });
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

    /// <summary>
    /// Which rooms were taken away from the member since a send or a forward began, also those that are back: the one
    /// rule of both, so that neither sends to such a room nor puts an answer back into it.
    /// </summary>
    internal sealed class TakenRooms
    {
        private readonly IWorkspaceSession _session;
        private readonly RoomStateCache _cache;

        // Written on the threads of the pushes.
        private readonly ConcurrentDictionary<Guid, int> _removals = new();
        private int _losses;

        public TakenRooms(IWorkspaceSession session, RoomStateCache cache)
        {
            _session = session;
            _cache = cache;
            _session.RoomRemoved += this.OnRoomRemoved;
            _session.OmnichannelConversationGone += this.OnRemoved;
            if (_session is ICustomerAccessWorkspaceSession access)
            {
                access.CustomerAccessChanged += this.OnCustomerAccessChanged;
            }
        }

        public void Detach()
        {
            _session.RoomRemoved -= this.OnRoomRemoved;
            _session.OmnichannelConversationGone -= this.OnRemoved;
            if (_session is ICustomerAccessWorkspaceSession access)
            {
                access.CustomerAccessChanged -= this.OnCustomerAccessChanged;
            }
        }

        /// <summary>What <see cref="Has"/> compares with later.</summary>
        public Since Now(Guid roomId)
            => new(
                roomId,
                _removals.GetValueOrDefault(roomId),
                _cache.FindRoom(roomId) is { Section: WorkspaceSection.Omnichannel } ? Volatile.Read(ref _losses) : null);

        /// <summary>
        /// Whether the room was taken away since <paramref name="since"/>. <paramref name="isHeld"/> says that the
        /// workspace still holds the message concerned: its room is then only missing from a list for the moment.
        /// </summary>
        public bool Has(Since since, bool isHeld)
            => _removals.GetValueOrDefault(since.RoomId) != since.Removals
                || (since.Losses is { } seen && seen != Volatile.Read(ref _losses))
                || (!isHeld && _cache.FindRoom(since.RoomId) is null);

        private void OnRoomRemoved(Guid roomId, bool byThisDevice) => this.OnRemoved(roomId);

        private void OnRemoved(Guid roomId) => _ = _removals.AddOrUpdate(roomId, 1, static (_, count) => count + 1);

        private void OnCustomerAccessChanged(bool withheld)
        {
            if (withheld)
            {
                _ = Interlocked.Increment(ref _losses);
            }
        }

        public readonly record struct Since(Guid RoomId, int Removals, int? Losses);
    }
}
