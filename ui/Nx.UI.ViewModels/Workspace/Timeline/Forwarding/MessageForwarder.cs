// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Timeline.Forwarding;

/// <summary>
/// Opens the share dialog and sends a message on to the chosen rooms. What goes out is the message as the client
/// holds it at that moment: one that is recalled, removed, expired or no longer held is not sent.
/// </summary>
internal sealed class MessageForwarder : IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly ActiveRoomViewModel _room;
    private readonly ConversationLabelManagerViewModel _labelManager;
    private readonly TimeProvider _time;
    private readonly Action<Guid, ChatMessageItem> _append;
    private readonly LocalizationService _loc;
    private readonly ActionNotice _notice;
    private readonly IUIDispatcher _dispatcher;
    private readonly ComposerSender.TakenRooms _taken;
    private ITimer? _expiry;

    public MessageForwarder(
        IWorkspaceSession session,
        RoomStateCache cache,
        ActiveRoomViewModel room,
        ConversationLabelManagerViewModel labelManager,
        LocalizationService loc,
        TimeProvider time,
        Action<Guid, ChatMessageItem> append,
        ActionNotice notice,
        IUIDispatcher dispatcher)
    {
        _session = session;
        _cache = cache;
        _room = room;
        _labelManager = labelManager;
        _time = time;
        _append = append;
        _loc = loc;
        _notice = notice;
        _dispatcher = dispatcher;
        _taken = new ComposerSender.TakenRooms(session, cache);
        this.Dialog = new ShareMessageDialogViewModel(loc, this.ForwardAsync);
    }

    public ShareMessageDialogViewModel Dialog { get; }

    /// <summary>Opens the share dialog for <paramref name="message"/> unless its room blocks sharing.</summary>
    public void Open(ChatMessageItem message)
    {
        if (!IsOffered(message, _room.IsRoomSharingBlocked(message.RoomId), this.IsPlaceholder(message)))
        {
            return;
        }

        List<ConversationLabelItem> labels = new(_labelManager.Items.Count);
        for (int i = 0; i < _labelManager.Items.Count; i++)
        {
            ConversationLabelOptionViewModel item = _labelManager.Items[i];
            labels.Add(new ConversationLabelItem
            {
                LabelId = item.LabelId,
                Name = item.Name,
                ColorIndex = (byte)item.ColorIndex,
                SortOrder = item.SortOrder,
                RoomIds = item.RoomIds,
            });
        }

        this.Dialog.Open(message, _cache.Rooms, labels);
        this.Refresh();
    }

    /// <summary>
    /// Looks at the message of the open dialog again: the preview follows an edit, and the dialog closes with a notice
    /// when the message can no longer be sent.
    /// </summary>
    public void Refresh()
    {
        _expiry?.Dispose();
        _expiry = null;
        if (!this.Dialog.IsOpen || this.Dialog.Source is not { } opened)
        {
            return;
        }

        if (this.Current(opened) is not { } current)
        {
            // A send on its way says for itself what stopped it.
            bool sharing = this.Dialog.IsSharing;
            this.Dialog.Dismiss();
            if (!sharing)
            {
                _notice.Show(_loc.ForwardSourceGoneNotice);
            }

            return;
        }

        this.Dialog.ShowPreview(current);

        // No push says that a disappearing message ended.
        if (this.EndOf(current, opened) is { } end)
        {
            TimeSpan due = end - _time.GetUtcNow();
            due = due < TimeSpan.Zero ? TimeSpan.Zero : due > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : due;
            _expiry = _time.CreateTimer(_ => _dispatcher.Post(this.Refresh), null, due, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        _taken.Detach();
        _expiry?.Dispose();
        _expiry = null;
    }

    /// <summary>
    /// The one rule for offering to send a message on, for the row's button and for <see cref="Open"/>. A poll is its
    /// room's: the text alone would be a question nobody can answer. A placeholder is a connector's word for what is
    /// missing, and a file does not go along from a customer conversation.
    /// </summary>
    internal static bool IsOffered(ChatMessageItem message, bool sharingBlocked, bool isPlaceholder)
        => !sharingBlocked && message.Poll is null && message.ChannelPoll is null && !isPlaceholder
            // Nothing is left to send of a message that was only the file an administrator removed.
            && (message.RemovedFile == RemovedFileKind.None || !string.IsNullOrWhiteSpace(message.Body));

    private bool IsPlaceholder(ChatMessageItem message)
        => MessageBodyDisplay.IsPlaceholder(message.Body, _cache.FindRoom(message.RoomId)?.ExternalChannel);

    // The message as the client holds it now; null when it must not be sent on. A row that is not held can be a removed
    // one or one of a room whose rows were dropped, and that cannot be told apart.
    private ChatMessageItem? Current(ChatMessageItem opened)
    {
        if (_cache.FindRoom(opened.RoomId) is null
            || !_cache.TryGetRoomMessages(opened.RoomId, out List<ChatMessageItem>? rows)
            || rows?.Find(m => m.MessageId == opened.MessageId) is not { IsRecalled: false } row)
        {
            return null;
        }

        return this.EndOf(row, opened) is { } end && end <= _time.GetUtcNow() ? null : row;
    }

    private DateTimeOffset? EndOf(ChatMessageItem row, ChatMessageItem opened)
    {
        if ((row.ExpiresAtUtc ?? opened.ExpiresAtUtc) is { } told)
        {
            return told;
        }

        // A row this device made carries no end: the room's setting gives it, as for the room list's preview. One
        // sent before the setting cannot be told apart, so it is refused until a load brings the server's row.
        return row.DeliveryState == MessageDeliveryState.Sent
            && _cache.FindRoom(row.RoomId) is { DisappearingSeconds: > 0 } room
                ? row.CreatedAtUtc.AddSeconds(room.DisappearingSeconds)
                : null;
    }

    private async Task ForwardAsync(
        ChatMessageItem sourceMessage,
        IReadOnlyList<Guid> targetRoomIds,
        string descriptionText)
    {
        // Checked before anything goes out: no customer gets an internal note, a colleague's card, a placeholder or a text
        // the platform cannot take, and nothing is sent that is too long for any of the targets.
        string description = ComposerLimits.SentForm(descriptionText);
        if (this.Refusal(sourceMessage, targetRoomIds, description) is { } refusal)
        {
            this.Dialog.KeepOpen();
            _notice.Show(refusal);
            return;
        }

        // Noted for every target before the first send: one can be taken away, and given back, before its turn.
        ComposerSender.TakenRooms.Since[] since = [.. targetRoomIds.Select(_taken.Now)];
        bool started = false;
        for (int i = 0; i < targetRoomIds.Count; i++)
        {
            if (_taken.Has(since[i], isHeld: false))
            {
                continue;
            }

            // Asked before every target: each send is an await, and the message can change during it.
            if (_room.IsRoomSharingBlocked(sourceMessage.RoomId))
            {
                _notice.Show(_loc.SharingBlockedBanner);
                return;
            }

            if (this.Current(sourceMessage) is not { } current)
            {
                _notice.Show(_loc.Get(started ? nameof(LocalizationService.ForwardStoppedNotice) : nameof(LocalizationService.ForwardSourceGoneNotice)));
                return;
            }

            // With a target that already has the message, "not forwarded" would be untrue.
            if (started && this.IsPlaceholder(current))
            {
                _notice.Show(_loc.ForwardStoppedNotice);
                return;
            }

            // Asked again before each target: an edit during an earlier send changes what would go out.
            if (this.Refusal(sourceMessage, [targetRoomIds[i]], description) is { } stopped)
            {
                _notice.Show(stopped);
                return;
            }

            started = true;
            ChatAttachmentPreview? attachment = current.Attachment is { ObjectId: var objectId } && objectId != Guid.Empty
                ? current.Attachment
                : null;
            bool sourceIsInternal = _cache.FindRoom(current.RoomId) is { ExternalChannel: null };
            string caption = current.Body ?? string.Empty;
            Guid targetRoomId = targetRoomIds[i];
            bool targetIsInternal = _cache.FindRoom(targetRoomId) is { ExternalChannel: null };
            bool held = false;
            if (attachment is not null && sourceIsInternal && targetIsInternal)
            {
                held = await this.SendAsync(new OutgoingMessage(targetRoomId, Guid.CreateVersion7(), caption) { Forwarded = attachment }, held, since[i]).ConfigureAwait(true);
            }
            else
            {
                // Omnichannel objects are not forwardable files (the server rejects them): keep the text-only fallback.
                string forwardedBody = ForwardedText(current);
                if (forwardedBody.Length > 0)
                {
                    held = await this.SendAsync(new OutgoingMessage(targetRoomId, Guid.CreateVersion7(), forwardedBody), held, since[i]).ConfigureAwait(true);
                }
            }

            if (description.Length > 0)
            {
                _ = await this.SendAsync(new OutgoingMessage(targetRoomId, Guid.CreateVersion7(), description), held, since[i]).ConfigureAwait(true);
            }
        }
    }

    // A target that is no longer in the cache cannot be told apart from a customer.
    private bool CountsAsCustomer(Guid roomId)
        => _cache.FindRoom(roomId) is not { Section: WorkspaceSection.InternalChat };

    // What a message without a forwardable file says: its text, or else the name of its file.
    private static string ForwardedText(ChatMessageItem message)
        => ComposerLimits.SentForm(!string.IsNullOrWhiteSpace(message.Body)
            ? message.Body
            : message.Attachment is { ObjectId: var objectId, FileName: var name } && objectId != Guid.Empty ? name : null);

    // The notice that says why these targets must not get this; null when nothing stands against it.
    private string? Refusal(ChatMessageItem opened, IReadOnlyList<Guid> targetRoomIds, string description)
    {
        if (this.Current(opened) is { } now && this.IsPlaceholder(now))
        {
            return _loc.ForwardPlaceholderStopped;
        }

        int? customerLimit = null;
        bool toInternal = false;
        for (int i = 0; i < targetRoomIds.Count; i++)
        {
            if (!this.CountsAsCustomer(targetRoomIds[i]))
            {
                toInternal = true;
                continue;
            }

            int limit = _cache.FindRoom(targetRoomIds[i]) is { ExternalChannel: { } channel }
                ? ComposerLimits.CustomerTextLimit(channel, isInternalNote: false)
                : ComposerLimits.SmallestCustomerTextLimit;
            customerLimit = Math.Min(limit, customerLimit ?? limit);
        }

        if (customerLimit is { } most)
        {
            if (this.CustomerRefusalKey(opened, description) is { } key)
            {
                return _loc.Get(key);
            }

            if (description.Length > most || (this.Current(opened) is { } current && ForwardedText(current).Length > most))
            {
                return _loc.Format(nameof(LocalizationService.TextLimitExceededFormat), most);
            }
        }

        return toInternal && !ComposerLimits.ChatBodyFits(description) ? _loc.ForwardTextTooLongNotice : null;
    }

    // Why a customer must not get this; null when nothing stands against it.
    private string? CustomerRefusalKey(ChatMessageItem opened, string descriptionText)
    {
        ChatMessageItem? current = this.Current(opened);
        if (current is { IsInternalNote: true })
        {
            return nameof(LocalizationService.InternalNoteForwardStopped);
        }

        if (_loc.StartsWithInAnyLanguage(current?.Body, nameof(LocalizationService.ContactCardPrefix)))
        {
            return nameof(LocalizationService.ContactCardForwardStopped);
        }

        return QuickReplyPlaceholders.Find(descriptionText).Length > 0 || QuickReplyPlaceholders.Find(current?.Body).Length > 0
            ? nameof(LocalizationService.QuickReplyPlaceholderForwardStopped)
            : null;
    }

    // A message that follows one held on this device is held unsent too. True when this one is held.
    private async Task<bool> SendAsync(OutgoingMessage message, bool hold, ComposerSender.TakenRooms.Since since)
    {
        // Neither sent to a target that was taken away, nor its answer put back into it.
        if (_taken.Has(since, isHeld: false))
        {
            return hold;
        }

        ChatMessageItem result = hold
            ? message.Unsent(_session, _time, MessageDeliveryState.Failed) with { IsRefusalTransient = true }
            : await message.SendAsync(_session, _time).ConfigureAwait(true);
        if (_taken.Has(since, isHeld: false))
        {
            return hold;
        }

        ChatMessageItem? row = _cache.Settle(message, result);
        if (row is null)
        {
            return hold;
        }

        _append(message.RoomId, row);
        return hold || row.IsKept;
    }
}
