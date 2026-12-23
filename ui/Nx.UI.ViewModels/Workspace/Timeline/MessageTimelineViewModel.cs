// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// The message timeline of the open room: rows and their projection, media hydration, scroll state,
/// jumps, the message actions, and the surfaces opened from a message.
/// </summary>
public sealed partial class MessageTimelineViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly WorkspacePreferenceState _preferences;
    private readonly IOmnichannelActions _omnichannel;
    private readonly ActionNotice _actionBanner;
    private readonly Func<string, Task>? _clipboardTextWriter;
    private readonly AttachmentActions _attachments;
    private readonly MessageForwarder _forwarder;
    private readonly MessageRowActions _rowActions;
    private readonly NewMessageCounter _arrivals = new();
    private TimelineLabels? _rowLabels;
    private CultureInfo? _rowLabelsCulture;
    private Guid _entriesRoomId;
    private readonly Action<Guid, string, string>? _onIncomingNotificationCandidate;
    private bool _disposed;
    private Guid _seenRoomId;
    private (Guid RoomId, long UpToSeq) _marking;

    internal MessageTimelineViewModel(
        IWorkspaceSession session,
        RoomStateCache cache,
        IUIDispatcher dispatcher,
        LocalizationService loc,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        WorkspacePreferenceState preferences,
        IOmnichannelActions omnichannel,
        ConversationLabelManagerViewModel labels,
        AttachmentActions attachments,
        Func<string, Task>? clipboardTextWriter,
        Func<byte[], Task>? clipboardImageWriter,
        Func<Guid, Task>? onOpenMemberProfile,
        Action<Guid, string, string>? onIncomingNotificationCandidate,
        Func<Guid, Task> selectRoom,
        Action<string> openExternalUri,
        ActionNotice actionBanner)
    {
        _session = session;
        _cache = cache;
        _dispatcher = dispatcher;
        _loc = loc;
        _time = time;
        _navigation = navigation;
        _room = room;
        _preferences = preferences;
        _omnichannel = omnichannel;
        _actionBanner = actionBanner;

        // The error line takes height from the list: a reader at the newest message keeps seeing it.
        omnichannel.ErrorShown += () =>
        {
            if (this.IsAtBottom)
            {
                this.RequestScrollToBottom();
            }
        };
        _attachments = attachments;
        _clipboardTextWriter = clipboardTextWriter;
        _onIncomingNotificationCandidate = onIncomingNotificationCandidate;
        _forwarder = new MessageForwarder(_session, _cache, _room, labels, _loc, _time, this.AppendOrReplaceMessage, actionBanner, dispatcher);
        _rowActions = new MessageRowActions(this, _attachments, _forwarder, onOpenMemberProfile);
        _arrivals.PropertyChanged += this.OnArrivalsChanged;
        _navigation.PropertyChanged += (_, _) => this.NoticeWhatIsSeen();
        _room.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId))
            {
                this.NoticeWhatIsSeen();
            }
        };

        this.History = new ConversationHistoryViewModel(
            _session.ConversationHistoryClient,
            _loc,
            _time,
            roomId => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? cached) ? OldestSequencedSeq(cached) : null,
            this.ApplyOlderHistory);
        this.SharedMedia = new RoomSharedMediaViewModel(_loc, _time, this.ServerRows, this.JumpToMessage, async (objectId, fileName) => await _attachments.DownloadObjectAsync(objectId, fileName, this.SizeOf(a => a.ObjectId == objectId)).ConfigureAwait(true) != AttachmentDownloadOutcome.Failed, this.OpenPhotoViewer, openExternalUri, () => _room.IsActiveRoomSharingBlocked,
            new SharedMediaItemActions(
                _loc,
                copyText: clipboardTextWriter is null ? null : this.CopyMessageTextCoreAsync,
                copyImage: clipboardImageWriter is null ? null : id => _photoViewer!.CopyPhotoAsync(id),
                forward: id => _photoViewer!.ShareMessage(id),
                saveToDevice: (messageId, objectId, fileName, bytes) => _attachments.RevealAsync(messageId, objectId, fileName, bytes, this.SizeOf(a => a.ObjectId == objectId), _cache.TryGetSavedAttachmentPath(messageId, out string? saved) ? saved : null),
                deleteForMe: this.DeleteMessageForMeCore),
            onBulkDownloadFailed: count => actionBanner.Show(_loc.Format("AttachmentBulkFailedFormat", count)),
            bulkDownload: (roomId, objectId, fileName) => _attachments.DownloadObjectAsync(objectId, fileName, this.SizeIn(roomId, a => a.ObjectId == objectId), roomId),
            onBulkDownloadSaved: _attachments.TellSaved);
        this.MessageDetails = new MessageDetailsModalViewModel(_loc, roomId => _cache.FindRoom(roomId)?.Title ?? _room.ActiveRoomTitle, _room.Presence.SeenByDetailText, roomId => _cache.FindRoom(roomId)?.ExternalChannel);
        this.InChatSearch = new RoomInChatSearchViewModel(_session, _loc, _time, _room, new MessageJumpCoordinator(_room, selectRoom, this.TryJumpToMessage, this.LoadMessageWindowAsync));
        _room.DetailsDrawer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DetailsDrawerViewModel.SubPane))
            {
                this.SharedMedia.ClearSelection();
            }
        };
        _photoViewer = new RoomPhotoViewerAdapter(
            _session,
            _loc,
            _time,
            _room,
            _attachments.FilePicker,
            clipboardImageWriter,
            this.ServerRows,
            this.ApplyPhotoReactions,
            _forwarder.Open,
            actionBanner,
            _room.IsRoomSharingBlocked,
            roomId => _cache.FindRoom(roomId) is null,
            _dispatcher);
        this.PhotoViewer = _photoViewer.Viewer;
        room.TimelineInvalidated += this.RebuildTimeline;
        room.AvatarLoaded += this.ShowWelcomeAvatar;
    }

    /// <summary>Raised when a quote reply to a message was asked for: message, sender, author name and body.</summary>
    public event Action<Guid, Guid, string, string>? QuoteReplyRequested;

    /// <summary>Raised when a change here moves a sidebar row.</summary>
    public event Action? ListInvalidated;

    /// <summary>Asks the view to scroll to the bottom.</summary>
    internal void RequestScrollToBottom() => this.ScrollToBottomRequested?.Invoke();

    /// <summary>Re-reads the localized texts.</summary>
    internal void NotifyLocaleChanged() => this.OnPropertyChanged(nameof(this.FloatingNewMessagesText));

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        this.History.Dispose();
        _photoViewer.Dispose();
        _forwarder.Dispose();
    }

    // -1 when the message is no longer held: no local file then counts as whole.
    private long SizeOf(Func<ChatAttachmentPreview, bool> match) => this.SizeIn(_room.ActiveRoomId, match);

    private long SizeIn(Guid roomId, Func<ChatAttachmentPreview, bool> match)
        => this.ServerRows(roomId)?.Find(m => m.Attachment is { } attachment && match(attachment))?.Attachment!.SizeBytes ?? -1;

    internal void StartQuoteReply(Guid messageId, Guid senderId, string authorName, string body)
        => this.QuoteReplyRequested?.Invoke(messageId, senderId, authorName, body);

    /// <summary>Edit and recall dialogs of the message menu.</summary>
    public MessageActionsViewModel MessageActions => field ??= new MessageActionsViewModel(_session, _session, _loc, () => _room.ActiveRoomId, id => _cache.FindRoom(id) is { ExternalChannel: not null });

    internal async Task TogglePinMessageCoreAsync(Guid messageId, bool isPinned)
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        Guid roomId = room.RoomId;
        if (!await _actionBanner.RunAsync(() => _session.SetMessagePinnedAsync(roomId, messageId, isPinned)).ConfigureAwait(true))
        {
            return;
        }

        // The member may have opened another room meanwhile: the header is that room's.
        room = _cache.FindRoom(roomId);
        if (room is null)
        {
            return;
        }

        bool open = _room.ActiveRoomId == roomId;
        if (_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) && messages is not null)
        {
            string? pinnedBody = null;
            for (int i = 0; i < messages.Count; i++)
            {
                if (messages[i].MessageId == messageId)
                {
                    messages[i] = messages[i] with { IsPinned = isPinned };
                    pinnedBody = MessageBodyDisplay.Resolve(messages[i].Body, room.ExternalChannel, _loc);
                    break;
                }
            }

            if (isPinned && pinnedBody is not null)
            {
                if (open)
                {
                    _room.HasPinnedBanner = true;
                    _room.PinnedBannerMessageId = messageId;
                    _room.PinnedBannerText = pinnedBody;
                }

                _cache.UpdateRoom(room with { PinnedMessageId = messageId, PinnedMessagePreview = pinnedBody });
            }
            else if (!isPinned && (room.PinnedMessageId == messageId || (open && _room.PinnedBannerMessageId == messageId)))
            {
                if (open)
                {
                    _room.HasPinnedBanner = false;
                    _room.PinnedBannerMessageId = Guid.Empty;
                    _room.PinnedBannerText = string.Empty;
                }

                _cache.UpdateRoom(room with { PinnedMessageId = null, PinnedMessagePreview = null });
            }

            this.RebuildTimeline(room);
        }
    }

    private HashSet<Guid> GetAdminSenderIdSet()
    {
        HashSet<Guid> admins = [];
        for (int i = 0; i < _cache.ActiveMembers.Count; i++)
        {
            if (_cache.ActiveMembers[i].Role is RoomMemberRole.Owner or RoomMemberRole.Moderator)
            {
                _ = admins.Add(_cache.ActiveMembers[i].MemberId);
            }
        }

        return admins;
    }

    private MessageMediaHydrator? _mediaHydrator;

    private bool _mediaRebuildPending;

    /// <summary>Scrolls to the bottom of the timeline and clears the floating pill.</summary>
    [RelayCommand]
    private async Task ScrollToBottomAsync()
    {
        _arrivals.UpdateScroll(true);
        this.ScrollToBottomRequested?.Invoke();

        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is not null)
        {
            await this.MarkRoomReadIfNeededAsync(room).ConfigureAwait(true);
        }
    }

    /// <summary>Jumps to the pinned message in the active timeline.</summary>
    [RelayCommand]
    private void JumpToPinnedMessage()
    {
        if (_room.PinnedBannerMessageId != Guid.Empty)
        {
            this.JumpToMessage(_room.PinnedBannerMessageId);
        }
    }

    /// <summary>Updates scroll bottom state from the View's <c>ScrollChanged</c> handler.</summary>
    public void UpdateScrollAtBottom(bool isAtBottom) => _arrivals.UpdateScroll(isAtBottom);

    internal void RebuildTimeline(ConversationRoomItem room)
    {
        _photoViewer.Refresh();
        _forwarder.Refresh();

        if (!_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            this.TimelineEntries.Clear();
            return;
        }

        bool isSameRoom = _entriesRoomId == room.RoomId;
        List<TimelineEntryViewModel> entries = TimelineEntryProjector.Project(
            room,
            _room.Presence.ApplySeen(room, messages),
            this.CreateProjectionContext(room),
            isSameRoom ? this.TimelineEntries : []);

        if (isSameRoom)
        {
            this.TimelineEntries.UpdateTo(entries, static entry => entry.RowKey);
        }
        else
        {
            _entriesRoomId = room.RoomId;
            this.TimelineEntries.ReplaceAll(entries);
        }

        _mediaHydrator ??= new MessageMediaHydrator(_session, _dispatcher);
        _mediaHydrator.Hydrate(room.RoomId, messages, _preferences.Current.AutoPreloadMediaOnSync, this.OnMessageMediaBytesReady);
    }

    private TimelineProjectionContext CreateProjectionContext(ConversationRoomItem room)
    {
        if (_rowLabels is null || !Equals(_rowLabelsCulture, _loc.ActiveCulture))
        {
            _rowLabelsCulture = _loc.ActiveCulture;
            _rowLabels = TimelineLabels.Create(_loc);
        }

        return new TimelineProjectionContext
        {
            NowUtc = _time.GetUtcNow(),
            Loc = _loc,
            Labels = _rowLabels,
            Actions = _rowActions,
            AutoPreloadMedia = _preferences.Current.AutoPreloadMediaOnSync,
            ManuallyLoadedAttachments = _cache.ManuallyLoadedAttachments,
            AdminSenderIds = this.GetAdminSenderIdSet(),
            MentionDirectory = MentionSpanResolver.BuildDirectory(_cache.ActiveMembers, _session.Account.MemberId, _session.Account.DisplayName),
            StarredMessageIds = _cache.StarredMessages,
            RecallAuthority = new RecallAuthority(_omnichannel.Permissions.CanHandle, _omnichannel.Permissions.CanAssign),
            RoomAvatarBytes = room.AvatarBytes ?? _room.ActiveRoomAvatarBytes,
            OpenInviteMembers = () => _room.AddMembersModal.OpenCommand.Execute(null),
            SavedPathOf = messageId => _cache.TryGetSavedAttachmentPath(messageId, out string? saved) ? saved : null,
            SeenByLabelOf = _room.Presence.SeenByLabel,
            IsCachedLocally = _session.IsObjectCachedLocally,
            DownloadObjectBytes = id => _session.DownloadObjectBytesAsync(id),
            VideoPlayback = _attachments.VideoPlayback,
        };
    }

    private void OnMessageMediaBytesReady(Guid roomId, Guid messageId, byte[] bytes, bool loadedFromDisk)
    {
        if (_disposed || !_cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return;
        }

        bool updated = false;
        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            if (msg.MessageId == messageId && msg.Attachment is { } att)
            {
                messages[i] = msg with { Attachment = att with { ImageBytes = bytes } };
                updated = true;
                break;
            }
        }

        if (!updated)
        {
            return;
        }

        if (loadedFromDisk)
        {
            // Cached images always show, even when auto-preload is off; network downloads never override the preference.
            _cache.MarkAttachmentLoaded(messageId);
        }

        if (roomId != _room.ActiveRoomId || _mediaRebuildPending)
        {
            return;
        }

        _mediaRebuildPending = true;
        _dispatcher.Post(() =>
        {
            _mediaRebuildPending = false;
            if (_disposed)
            {
                return;
            }

            ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
            if (room is not null)
            {
                this.RebuildTimeline(room);
            }
        });
    }

    internal void MarkPreviewLoaded(Guid messageId) => _cache.MarkAttachmentLoaded(messageId);

    internal bool CanCopyText => _clipboardTextWriter is not null;

    internal Task CopyMessageTextCoreAsync(string text)
    {
        if (_clipboardTextWriter is null || string.IsNullOrWhiteSpace(text) || _room.IsRoomSharingBlocked(_room.ActiveRoomId))
        {
            return Task.CompletedTask;
        }

        return _clipboardTextWriter(text);
    }

    internal void ToggleStarMessageCore(Guid messageId)
    {
        _ = _cache.ToggleMessageStarred(messageId);
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is not null)
        {
            this.RebuildTimeline(room);
        }
    }

    // Shared media and the photo viewer act on messages the server has; a message held on this device is not one.
    private List<ChatMessageItem>? ServerRows(Guid roomId)
        => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) && messages is not null
            ? messages.FindAll(static m => !m.IsKept)
            : null;

    /// <summary>Sends a message held on this device again, under the client message id it already has.</summary>
    internal async Task SendAgainAsync(Guid clientMessageId)
    {
        // Until the session knows what kind of room it is, a repeat could take the wrong route: the row stays.
        if (!_session.IsRoomKindKnown(_cache.KeptRoomOf(clientMessageId))
            || !_cache.TryBeginSendAgain(clientMessageId, out OutgoingMessage? message)
            || message is null)
        {
            return;
        }

        this.ShowRoomRows(message.RoomId);
        ChatMessageItem result = await message.SendAsync(_session, _time, repeat: true).ConfigureAwait(true);

        // Nothing is left to do when the server's copy arrived meanwhile or the room was removed. A room that is
        // only missing from a list for the moment still has its row settled.
        if (_disposed || !_cache.IsKept(clientMessageId))
        {
            return;
        }

        if (result is { DeliveryState: MessageDeliveryState.Failed, IsRefusalTransient: false }
            && _cache.FindRoom(message.RoomId) is { IsStranger: true }
            && _room.ActiveRoomId == message.RoomId)
        {
            _room.MarkStrangerMessageBlocked();
        }

        if (_cache.Settle(message, result) is { } row)
        {
            this.AppendOrReplaceMessage(message.RoomId, row);
        }
    }

    /// <summary>Removes a message held on this device.</summary>
    internal void RemoveUnsent(Guid roomId, Guid clientMessageId)
    {
        if (_cache.IsKept(clientMessageId) && _cache.RemoveMessageLocal(roomId, clientMessageId, _loc))
        {
            this.ShowRoomRows(roomId);
            this.ListInvalidated?.Invoke();
        }
    }

    private void ShowRoomRows(Guid roomId)
    {
        if (_room.ActiveRoomId == roomId && _cache.FindRoom(roomId) is { } room)
        {
            this.RebuildTimeline(room);
        }
    }

    internal void DeleteMessageForMeCore(Guid messageId)
        => _ = this.DeleteMessageForMeAsync(messageId);

    private async Task DeleteMessageForMeAsync(Guid messageId)
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        Guid roomId = room.RoomId;
        if (!await _actionBanner.RunAsync(() => _session.HideMessageForMeAsync(roomId, messageId)).ConfigureAwait(true))
        {
            return;
        }

        // Also when no rows of the room are held: an action of the viewer can still hold the picture.
        _photoViewer.Withdraw(roomId, messageId);
        if (_cache.RemoveMessageLocal(roomId, messageId, _loc))
        {
            if (_room.ActiveRoomId == roomId && _cache.FindRoom(roomId) is { } open)
            {
                this.RebuildTimeline(open);
                this.SharedMedia.Rebuild(roomId);
            }

            this.ListInvalidated?.Invoke();
        }
    }

    internal void JumpToMessage(Guid targetMessageId) => _ = this.TryJumpToMessage(targetMessageId);

    internal bool TryJumpToMessage(Guid targetMessageId)
    {
        MessageEntryViewModel? msg = targetMessageId == Guid.Empty
            ? null
            : this.TimelineEntries.OfType<MessageEntryViewModel>().FirstOrDefault(m => m.MessageId == targetMessageId);
        if (msg is null)
        {
            return false;
        }

        if (_navigation.IsCompactLayout)
        {
            _navigation.IsMobileDetailsOpen = false;
        }

        msg.IsHighlighted = true;
        this.ScrollToEntryRequested?.Invoke(msg);
        return true;
    }

    internal async Task<bool> LoadMessageWindowAsync(Guid roomId, long roomSeq)
    {
        IReadOnlyList<ChatMessageItem> window = await _session.LoadMessageWindowAsync(roomId, roomSeq).ConfigureAwait(true);
        if (window.Count == 0 || _cache.FindRoom(roomId) is not { } room || !_cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? current))
        {
            return false;
        }

        _cache.SetRoomMessages(roomId, [.. (current ?? []).UnionBy(window, static m => m.MessageId).OrderBy(static m => m.RoomSeq)]);
        this.RebuildTimeline(room);
        return true;
    }

    internal async Task ToggleReactionCoreAsync(Guid roomId, Guid messageId, string emoji)
    {
        (bool done, (OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions) answer) = await _actionBanner
            .RunAsync(() => _session.ToggleReactionAsync(roomId, messageId, emoji), static a => a.Status)
            .ConfigureAwait(true);
        if (!done)
        {
            return;
        }

        _cache.UpdateMessageReactions(roomId, messageId, answer.Reactions);

        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is not null && _room.ActiveRoomId == roomId)
        {
            this.RebuildTimeline(room);
        }
    }

    // The smallest non-zero RoomSeq of the cached rows (zero is the unsequenced own-send sentinel); negative after an earlier older-history load.
    private static long? OldestSequencedSeq(List<ChatMessageItem>? cached)
    {
        long? oldest = null;
        if (cached is not null)
        {
            for (int i = 0; i < cached.Count; i++)
            {
                long seq = cached[i].RoomSeq;
                if (seq != 0 && (oldest is null || seq < oldest))
                {
                    oldest = seq;
                }
            }
        }

        return oldest;
    }

    private Guid FirstCachedMessageId(Guid roomId)
        => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? cached) && cached is { Count: > 0 } ? cached[0].MessageId : Guid.Empty;

    // Older history was inserted above the reader: rebuild and keep the message that was first in view.
    private void ShowPrependedRows(Guid roomId, Guid previousFirstMessageId)
    {
        if (_room.ActiveRoomId != roomId || _cache.FindRoom(roomId) is not { } room)
        {
            return;
        }

        this.RebuildTimeline(room);
        MessageEntryViewModel? anchor = previousFirstMessageId == Guid.Empty
            ? null
            : this.TimelineEntries.OfType<MessageEntryViewModel>().FirstOrDefault(m => m.MessageId == previousFirstMessageId);
        if (anchor is not null)
        {
            this.ScrollToEntryRequested?.Invoke(anchor);
        }
    }

    /// <summary>Prepends loaded older history to the cache and keeps the reader where they were.</summary>
    internal void ApplyOlderHistory(Guid roomId, IReadOnlyList<ChatMessageItem> older)
    {
        Guid previousFirst = this.FirstCachedMessageId(roomId);
        if (_cache.PrependOlderMessages(roomId, older))
        {
            this.ShowPrependedRows(roomId, previousFirst);
        }
    }

    internal void AppendOrReplaceMessage(Guid roomId, ChatMessageItem message)
    {
        Guid previousFirst = message.RoomSeq < 0 ? this.FirstCachedMessageId(roomId) : Guid.Empty;
        bool replacesCachedRow = message.RoomSeq < 0
            && _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? existing)
            && existing is not null
            && existing.Exists(m => m.MessageId == message.MessageId);
        (bool isNewMessage, string roomTitle, bool isSuppressed) = _cache.AppendOrReplaceMessage(
            roomId,
            message,
            this.IsSeen(roomId) ? roomId : Guid.Empty,
            this.IsAtBottom,
            _loc);

        _photoViewer.Refresh();
        _forwarder.Refresh();
        this.ListInvalidated?.Invoke();

        if (isNewMessage && !message.IsMine && !isSuppressed)
        {
            _onIncomingNotificationCandidate?.Invoke(roomId, roomTitle, message.SenderName);
        }

        if (message.RoomSeq < 0)
        {
            if (replacesCachedRow)
            {
                // An edit, recall or reaction of an older row: show it in place, never move the reader.
                if (_room.ActiveRoomId == roomId && _cache.FindRoom(roomId) is { } active)
                {
                    this.RebuildTimeline(active);
                }
            }
            else
            {
                this.ShowPrependedRows(roomId, previousFirst);
            }

            return;
        }

        if (_room.ActiveRoomId == roomId)
        {
            ConversationRoomItem? updatedRoom = _cache.FindRoom(roomId);
            if (updatedRoom is not null)
            {
                this.RebuildTimeline(updatedRoom);
                if (_arrivals.Arrive(message.IsMine))
                {
                    this.ScrollToBottomRequested?.Invoke();
                }
            }
        }
    }

    /// <summary>
    /// The one rule of what the member can see, and so of what counts as read: the room is open, its timeline is
    /// on screen (a phone showing the list or the details is not) and at its end.
    /// </summary>
    private bool IsSeen(Guid roomId)
        => roomId == _room.ActiveRoomId
            && this.IsAtBottom
            && _navigation.ActiveSection is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel
            && (!_navigation.IsCompactLayout || (_navigation.IsMobileConversationOpen && !_navigation.IsMobileDetailsOpen));

    /// <summary>
    /// Shows the open room with its messages loaded again. The reader stays where they are; new messages below
    /// them are counted as pushed ones are.
    /// </summary>
    internal void ShowReloadedMessages(
        ConversationRoomItem room,
        IReadOnlyList<ChatMessageItem> held,
        IReadOnlyList<ChatMessageItem> loaded,
        bool fromLocalStore,
        bool loadFailed)
    {
        // A reader at the end needs only the page; one reading further up keeps what is above it.
        int arrived = _cache.ApplyReloadedMessages(room.RoomId, held, loaded, fromLocalStore || !this.IsAtBottom, fromLocalStore, loadFailed);
        if (!loadFailed && !fromLocalStore)
        {
            _photoViewer.PageLoaded(room.RoomId, loaded);
        }

        this.RebuildTimeline(room);
        for (int i = 0; i < arrived; i++)
        {
            _ = _arrivals.Arrive(isMine: false);
        }

        if (this.IsAtBottom)
        {
            this.RequestScrollToBottom();
        }
    }

    internal void UpdateRoomReadStateLocal(Guid roomId, long lastReadSeq, int mentionCount)
    {
        if (_cache.UpdateRoomReadState(roomId, lastReadSeq, mentionCount))
        {
            this.ListInvalidated?.Invoke();
        }
    }

    private void ApplyPhotoReactions(Guid roomId, Guid messageId, IReadOnlyList<ReactionSummaryItem> updated)
    {
        _cache.UpdateMessageReactions(roomId, messageId, updated);
        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is not null && _room.ActiveRoomId == roomId)
        {
            this.RebuildTimeline(room);
        }
    }

    private readonly RoomPhotoViewerAdapter _photoViewer;

    /// <summary>Opens the Photo Viewer focused on the image attached to <paramref name="targetMessageId"/>.</summary>
    public void OpenPhotoViewer(Guid targetMessageId) => _photoViewer.Open(targetMessageId);

    internal void RefreshPhotoViewerSharing() => _photoViewer.RefreshSharingBlocked();

    internal Guid PhotoViewerRoomId => _photoViewer.ViewerRoomId;

    // Also for the share dialog: every way a room or its rows go ends at one of these callers.
    internal void RefreshPhotoViewer()
    {
        _photoViewer.Refresh();
        _forwarder.Refresh();
    }

    internal void PhotoViewerPageLoaded(Guid roomId, IReadOnlyList<ChatMessageItem> page) => _photoViewer.PageLoaded(roomId, page);

    internal void WithdrawPhotos(Guid roomId) => _photoViewer.WithdrawAll(roomId);

    /// <summary>Raised when the View should scroll the timeline to the bottom.</summary>
    public event Action? ScrollToBottomRequested;

    /// <summary>Raised when the View should scroll a specific timeline entry into view.</summary>
    public event Action<TimelineEntryViewModel>? ScrollToEntryRequested;

    /// <summary>Multi-destination message forwarding / share modal controller.</summary>
    public ShareMessageModalViewModel ShareModal => _forwarder.Modal;

    /// <summary>Gets the older-history strip state of the active conversation.</summary>
    public ConversationHistoryViewModel History { get; }

    /// <summary>Shared photos, videos, files and links of the active room.</summary>
    public RoomSharedMediaViewModel SharedMedia { get; }

    /// <summary>Message Details modal.</summary>
    public MessageDetailsModalViewModel MessageDetails { get; }

    /// <summary>In-chat search of the details drawer.</summary>
    public RoomInChatSearchViewModel InChatSearch { get; }

    /// <summary>Dark Zalo-style Photo Viewer controller for inspecting conversation images.</summary>
    public PhotoViewerViewModel PhotoViewer { get; }

    /// <summary>Chronological timeline rows (separators, system events, message bubbles).</summary>
    public ObservableRangeList<TimelineEntryViewModel> TimelineEntries { get; } = [];

    /// <summary>True when the timeline viewport is near the bottom.</summary>
    public bool IsAtBottom
    {
        get => _arrivals.IsAtBottom;
        set => _arrivals.IsAtBottom = value;
    }

    /// <summary>Number of new incoming messages received while the user is scrolled up.</summary>
    public int FloatingNewMessageCount
    {
        get => _arrivals.Count;
        set => _arrivals.Count = value;
    }

    /// <summary>True when there are unread messages queued below the viewport.</summary>
    public bool HasFloatingNewMessages => this.FloatingNewMessageCount > 0;

    /// <summary>Localized floating pill text for new messages below the viewport.</summary>
    public string FloatingNewMessagesText => _loc.FormatNewMessagesPill(this.FloatingNewMessageCount);

    internal async Task MarkRoomReadIfNeededAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        if (!this.IsSeen(room.RoomId) || (room.UnreadCount <= 0 && room.MentionCount <= 0))
        {
            return;
        }

        (Guid, long) mark = (room.RoomId, room.LastSeq);
        if (_marking == mark)
        {
            return;
        }

        _marking = mark;
        OpStatus status;
        try
        {
            status = await SaveCall
                .RunAsync(() => _session.MarkReadAsync(room.RoomId, room.LastSeq, ct), OpStatus.Unavailable)
                .ConfigureAwait(true);
        }
        finally
        {
            _marking = default;
        }

        // Without the server's Ok the room stays unread; the next focus or sync asks again.
        if (status == OpStatus.Ok)
        {
            this.UpdateRoomReadStateLocal(room.RoomId, room.LastSeq, 0);
        }
    }

    /// <summary>Marks the open room read if the member can see it and its messages are there.</summary>
    internal async Task MarkSeenRoomAsync(CancellationToken ct = default)
    {
        if (!_disposed && _cache.FindRoom(_room.ActiveRoomId) is { } room && _cache.HasLoadedMessages(room.RoomId))
        {
            await this.MarkRoomReadIfNeededAsync(room, ct).ConfigureAwait(true);
        }
    }

    // Every way of coming into view ends here: whatever changes IsSeen, a room that turns seen is marked.
    private void NoticeWhatIsSeen()
    {
        Guid seen = this.IsSeen(_room.ActiveRoomId) ? _room.ActiveRoomId : Guid.Empty;
        if (seen == _seenRoomId)
        {
            return;
        }

        _seenRoomId = seen;
        if (seen != Guid.Empty)
        {
            // Posted: a change of screen sets several properties, and only the outcome counts.
            _dispatcher.Post(() => _ = this.MarkSeenRoomAsync());
        }
    }

    private void OnArrivalsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NewMessageCounter.IsAtBottom))
        {
            this.OnPropertyChanged(nameof(this.IsAtBottom));
            this.NoticeWhatIsSeen();
            return;
        }

        this.OnPropertyChanged(nameof(this.FloatingNewMessageCount));
        this.OnPropertyChanged(nameof(this.HasFloatingNewMessages));
        this.OnPropertyChanged(nameof(this.FloatingNewMessagesText));
    }

    internal void ShowWelcomeAvatar(byte[] bytes)
    {
        if (this.TimelineEntries.Count > 0 && this.TimelineEntries[0] is GroupWelcomeEntryViewModel welcome)
        {
            welcome.AvatarBytes = bytes;
        }
    }
}
