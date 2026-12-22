// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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
/// jumps, the message actions, attachment download and open, and the surfaces opened from a message.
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
    private readonly ConversationLabelManagerViewModel _labels;
    private readonly IFilePickerService _filePickerService;
    private readonly IVideoPlaybackService? _videoPlayback;
    private readonly Func<string, Task>? _clipboardTextWriter;
    private readonly Func<Guid, Task>? _onOpenMemberProfile;
    private readonly Action<Guid, string, string>? _onIncomingNotificationCandidate;
    private bool _disposed;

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
        IFilePickerService filePickerService,
        IVideoPlaybackService? videoPlayback,
        Func<string, Task>? clipboardTextWriter,
        Func<byte[], Task>? clipboardImageWriter,
        Func<Guid, Task>? onOpenMemberProfile,
        Action<Guid, string, string>? onIncomingNotificationCandidate,
        Func<Guid, Task> selectRoom,
        Action<string> openExternalUri)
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
        _labels = labels;
        _filePickerService = filePickerService;
        _videoPlayback = videoPlayback;
        _clipboardTextWriter = clipboardTextWriter;
        _onOpenMemberProfile = onOpenMemberProfile;
        _onIncomingNotificationCandidate = onIncomingNotificationCandidate;

        this.ShareModal = new ShareMessageModalViewModel(
            _loc,
            this.ForwardMessageToRoomsCoreAsync);
        this.History = new ConversationHistoryViewModel(
            _session.ConversationHistoryClient,
            _loc,
            _time,
            roomId => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? cached) ? OldestSequencedSeq(cached) : null,
            this.ApplyOlderHistory);
        this.SharedMedia = new RoomSharedMediaViewModel(_loc, _time, roomId => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) ? messages : null, this.JumpToMessage, this.DownloadAttachmentAsync, this.OpenPhotoViewer, openExternalUri, () => _room.IsActiveRoomSharingBlocked,
            new SharedMediaItemActions(
                _loc,
                copyText: clipboardTextWriter is null ? null : this.CopyMessageTextCoreAsync,
                copyImage: clipboardImageWriter is null ? null : id => _photoViewer!.CopyPhotoAsync(id),
                forward: id => _photoViewer!.ShareMessage(id),
                saveToDevice: (messageId, objectId, fileName, bytes) => this.OpenAttachmentFolderAsync(messageId, objectId, fileName, bytes, _cache.TryGetSavedAttachmentPath(messageId, out string? saved) ? saved : null),
                deleteForMe: this.DeleteMessageForMeCore));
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
            _filePickerService,
            clipboardImageWriter,
            roomId => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) ? messages : null,
            this.ApplyPhotoReactions,
            this.OpenShareMessageModalCore);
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
    }

    private void StartQuoteReply(Guid messageId, Guid senderId, string authorName, string body)
        => this.QuoteReplyRequested?.Invoke(messageId, senderId, authorName, body);

    /// <summary>Edit and recall dialogs of the message menu.</summary>
    public MessageActionsViewModel MessageActions => field ??= new MessageActionsViewModel(_session, _session, _loc, () => _room.ActiveRoomId, id => _cache.FindRoom(id) is { ExternalChannel: not null });

    private async Task TogglePinMessageCoreAsync(Guid messageId, bool isPinned)
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        OpStatus status = await _session.SetMessagePinnedAsync(room.RoomId, messageId, isPinned).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            return;
        }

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
                _room.HasPinnedBanner = true;
                _room.PinnedBannerMessageId = messageId;
                _room.PinnedBannerText = pinnedBody;
                _cache.UpdateRoom(room with { PinnedMessageId = messageId, PinnedMessagePreview = pinnedBody });
            }
            else if (!isPinned && _room.PinnedBannerMessageId == messageId)
            {
                _room.HasPinnedBanner = false;
                _room.PinnedBannerMessageId = Guid.Empty;
                _room.PinnedBannerText = string.Empty;
                _cache.UpdateRoom(room with { PinnedMessageId = null, PinnedMessagePreview = null });
            }

            this.RebuildTimeline(room);
        }
    }

    private async Task DownloadAttachmentAsync(Guid objectId, string fileName)
    {
        if (objectId == Guid.Empty || _room.IsRoomSharingBlocked(_room.ActiveRoomId))
        {
            return;
        }

        byte[]? bytes = await _session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
        if (bytes is null)
        {
            return;
        }

        _ = await _filePickerService.SaveFileAsync(fileName, bytes).ConfigureAwait(true);
    }

    private async Task<byte[]?> ResolveAttachmentPayloadBytesAsync(
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes)
    {
        if (objectId != Guid.Empty)
        {
            byte[]? downloaded = await _session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
            if (downloaded is { Length: > 0 })
            {
                return downloaded;
            }
        }

        if (fallbackInlineBytes is { Length: > 0 })
        {
            return fallbackInlineBytes;
        }

        return System.Text.Encoding.UTF8.GetBytes(fileName);
    }

    private async Task<string?> DownloadMessageAttachmentAsync(
        Guid messageId,
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes)
    {
        if (_room.IsRoomSharingBlocked(_room.ActiveRoomId))
        {
            return null;
        }

        byte[]? bytes = await this.ResolveAttachmentPayloadBytesAsync(objectId, fileName, fallbackInlineBytes).ConfigureAwait(true);
        if (bytes is null)
        {
            return null;
        }

        string? savedPath = await _filePickerService.SaveFileWithPathAsync(fileName, bytes).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            _cache.SetSavedAttachmentPath(messageId, savedPath);
            _ = _session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
        }

        return savedPath;
    }

    private async Task<string?> OpenAttachmentFolderAsync(
        Guid messageId,
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes,
        string? existingLocalPath)
    {
        if (_room.IsRoomSharingBlocked(_room.ActiveRoomId))
        {
            return null;
        }

        byte[]? bytes = string.IsNullOrWhiteSpace(existingLocalPath)
            ? await this.ResolveAttachmentPayloadBytesAsync(objectId, fileName, fallbackInlineBytes).ConfigureAwait(true)
            : [];
        if (bytes is null)
        {
            return null;
        }

        string? savedPath = await _filePickerService
            .SaveToDownloadsAndRevealAsync(fileName, bytes, existingLocalPath)
            .ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            _cache.SetSavedAttachmentPath(messageId, savedPath);
            _ = _session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
        }

        return savedPath;
    }

    private async Task<string?> OpenAttachmentAsync(
        Guid messageId,
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes,
        string? existingLocalPath)
    {
        if (_room.IsRoomSharingBlocked(_room.ActiveRoomId))
        {
            return null;
        }

        byte[]? bytes = string.IsNullOrWhiteSpace(existingLocalPath)
            ? await this.ResolveAttachmentPayloadBytesAsync(objectId, fileName, fallbackInlineBytes).ConfigureAwait(true)
            : [];
        if (bytes is null)
        {
            return null;
        }

        string? savedPath = await _filePickerService
            .SaveToDownloadsAsync(fileName, bytes, existingLocalPath)
            .ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(savedPath))
        {
            return null;
        }

        _ = await _filePickerService.OpenInDefaultAppAsync(savedPath).ConfigureAwait(true);
        _cache.SetSavedAttachmentPath(messageId, savedPath);
        _ = _session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
        return savedPath;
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
        this.IsAtBottom = true;
        this.FloatingNewMessageCount = 0;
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
    public void UpdateScrollAtBottom(bool isAtBottom)
    {
        this.IsAtBottom = isAtBottom;
        if (isAtBottom && this.FloatingNewMessageCount > 0)
        {
            this.FloatingNewMessageCount = 0;
        }
    }

    internal void RebuildTimeline(ConversationRoomItem room)
    {
        if (!_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            this.TimelineEntries.Clear();
            return;
        }

        IReadOnlyDictionary<Guid, string> mentionDirectory = MentionSpanResolver.BuildDirectory(_cache.ActiveMembers, _session.Account.MemberId, _session.Account.DisplayName);

        List<TimelineEntryViewModel> entries = TimelineEntryProjector.Project(
            room,
            _room.Presence.ApplySeen(room, messages),
            _time.GetUtcNow(),
            _loc,
            _preferences.Current.AutoPreloadMediaOnSync,
            _cache.ManuallyLoadedAttachments,
            this.ToggleReactionCoreAsync,
            this.StartQuoteReply, this.JumpToMessage, _cache.MarkAttachmentLoaded, this.GetAdminSenderIdSet(), this.TogglePinMessageCoreAsync, this.DownloadAttachmentAsync,
            _onOpenMemberProfile, mentionDirectory, _cache.StarredMessages, this.OpenShareMessageModalCore, this.CopyMessageTextCoreAsync, this.ToggleStarMessageCore,
            this.MessageDetails.Show, this.DeleteMessageForMeCore, this.OpenPhotoViewer, room.AvatarBytes ?? _room.ActiveRoomAvatarBytes,
            () => _room.AddMembersModal.OpenCommand.Execute(null), this.DownloadMessageAttachmentAsync, this.OpenAttachmentFolderAsync,
            msgId => _cache.TryGetSavedAttachmentPath(msgId, out string? saved) ? saved : null,
            _session.IsObjectCachedLocally, id => _session.DownloadObjectBytesAsync(id), _videoPlayback, this.MessageActions.BeginEdit, this.MessageActions.BeginRecall, _room.Presence.SeenByLabel, this.OpenAttachmentAsync, new RecallAuthority(_omnichannel.Permissions.CanHandle, _omnichannel.Permissions.CanAssign));

        this.TimelineEntries.ReplaceAll(entries);

        _mediaHydrator ??= new MessageMediaHydrator(_session, _dispatcher);
        _mediaHydrator.Hydrate(room.RoomId, messages, _preferences.Current.AutoPreloadMediaOnSync, this.OnMessageMediaBytesReady);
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

    private Task CopyMessageTextCoreAsync(string text)
    {
        if (_clipboardTextWriter is null || string.IsNullOrWhiteSpace(text) || _room.IsRoomSharingBlocked(_room.ActiveRoomId))
        {
            return Task.CompletedTask;
        }

        return _clipboardTextWriter(text);
    }

    private void ToggleStarMessageCore(Guid messageId)
    {
        _ = _cache.ToggleMessageStarred(messageId);
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is not null)
        {
            this.RebuildTimeline(room);
        }
    }

    private void DeleteMessageForMeCore(Guid messageId)
        => _ = this.DeleteMessageForMeAsync(messageId);

    private async Task DeleteMessageForMeAsync(Guid messageId)
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        OpStatus status = await _session.HideMessageForMeAsync(room.RoomId, messageId).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            return;
        }

        if (_cache.RemoveMessageLocal(room.RoomId, messageId, _loc))
        {
            this.RebuildTimeline(room);
            this.SharedMedia.Rebuild(room.RoomId);
            this.ListInvalidated?.Invoke();
        }
    }

    private void OpenShareMessageModalCore(ChatMessageItem message)
    {
        if (_room.IsRoomSharingBlocked(message.RoomId))
        {
            return;
        }

        List<ConversationLabelItem> labels = new(_labels.Items.Count);
        for (int i = 0; i < _labels.Items.Count; i++)
        {
            ConversationLabelOptionViewModel item = _labels.Items[i];
            labels.Add(new ConversationLabelItem
            {
                LabelId = item.LabelId,
                Name = item.Name,
                ColorIndex = (byte)item.ColorIndex,
                SortOrder = item.SortOrder,
                RoomIds = item.RoomIds,
            });
        }

        this.ShareModal.Open(message, _cache.Rooms, labels);
    }

    private async Task ForwardMessageToRoomsCoreAsync(
        ChatMessageItem sourceMessage,
        IReadOnlyList<Guid> targetRoomIds,
        string descriptionText)
    {
        if (_room.IsRoomSharingBlocked(sourceMessage.RoomId))
        {
            return;
        }

        ChatAttachmentPreview? attachment = sourceMessage.Attachment is { ObjectId: var objectId } && objectId != Guid.Empty
            ? sourceMessage.Attachment
            : null;
        bool sourceIsInternal = _cache.FindRoom(sourceMessage.RoomId) is { ExternalChannel: null };
        string caption = sourceMessage.Body ?? string.Empty;

        for (int i = 0; i < targetRoomIds.Count; i++)
        {
            Guid targetRoomId = targetRoomIds[i];
            bool targetIsInternal = _cache.FindRoom(targetRoomId) is { ExternalChannel: null };
            if (attachment is not null && sourceIsInternal && targetIsInternal)
            {
                ChatMessageItem forwarded = await _session.ForwardAttachmentMessageAsync(
                    targetRoomId,
                    Guid.CreateVersion7(),
                    attachment,
                    caption).ConfigureAwait(true);
                this.AppendOrReplaceMessage(targetRoomId, forwarded);
            }
            else
            {
                // Omnichannel objects are not forwardable files (the server rejects them): keep the text-only fallback.
                string forwardedBody = !string.IsNullOrWhiteSpace(caption) ? caption : (attachment?.FileName ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(forwardedBody))
                {
                    ChatMessageItem sent = await _session.SendMessageAsync(
                        targetRoomId,
                        Guid.CreateVersion7(),
                        forwardedBody,
                        quoteReply: null,
                        isInternalNote: false,
                        mentionIds: [],
                        mentionAll: false,
                        channelMentions: []).ConfigureAwait(true);
                    this.AppendOrReplaceMessage(targetRoomId, sent);
                }
            }

            if (!string.IsNullOrWhiteSpace(descriptionText))
            {
                ChatMessageItem note = await _session.SendMessageAsync(
                    targetRoomId,
                    Guid.CreateVersion7(),
                    descriptionText,
                    quoteReply: null,
                    isInternalNote: false,
                    mentionIds: [],
                    mentionAll: false,
                    channelMentions: []).ConfigureAwait(true);
                this.AppendOrReplaceMessage(targetRoomId, note);
            }
        }
    }

    private void JumpToMessage(Guid targetMessageId) => _ = this.TryJumpToMessage(targetMessageId);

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

    private async Task ToggleReactionCoreAsync(Guid roomId, Guid messageId, string emoji)
    {
        IReadOnlyList<ReactionSummaryItem> updated = await _session
            .ToggleReactionAsync(roomId, messageId, emoji)
            .ConfigureAwait(true);

        _cache.UpdateMessageReactions(roomId, messageId, updated);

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
            _room.ActiveRoomId,
            this.IsAtBottom,
            _loc);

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
                if (this.IsAtBottom)
                {
                    this.ScrollToBottomRequested?.Invoke();
                }
                else if (!message.IsMine)
                {
                    this.FloatingNewMessageCount++;
                }
            }
        }
    }

    internal void UpdateRoomReadStateLocal(Guid roomId, long lastReadSeq, int mentionCount)
    {
        if (_cache.UpdateRoomReadState(roomId, lastReadSeq, mentionCount))
        {
            this.ListInvalidated?.Invoke();
        }
    }

    private void ApplyPhotoReactions(Guid messageId, IReadOnlyList<ReactionSummaryItem> updated)
    {
        _cache.UpdateMessageReactions(_room.ActiveRoomId, messageId, updated);
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is not null)
        {
            this.RebuildTimeline(room);
        }
    }

    private readonly RoomPhotoViewerAdapter _photoViewer;

    /// <summary>Opens the Photo Viewer focused on the image attached to <paramref name="targetMessageId"/>.</summary>
    public void OpenPhotoViewer(Guid targetMessageId) => _photoViewer.Open(targetMessageId);

    /// <summary>Raised when the View should scroll the timeline to the bottom.</summary>
    public event Action? ScrollToBottomRequested;

    /// <summary>Raised when the View should scroll a specific timeline entry into view.</summary>
    public event Action<TimelineEntryViewModel>? ScrollToEntryRequested;

    /// <summary>Multi-destination message forwarding / share modal controller.</summary>
    public ShareMessageModalViewModel ShareModal { get; }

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
    [ObservableProperty]
    public partial bool IsAtBottom { get; set; } = true;

    /// <summary>Number of new incoming messages received while the user is scrolled up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFloatingNewMessages))]
    [NotifyPropertyChangedFor(nameof(FloatingNewMessagesText))]
    public partial int FloatingNewMessageCount { get; set; }

    /// <summary>True when there are unread messages queued below the viewport.</summary>
    public bool HasFloatingNewMessages => this.FloatingNewMessageCount > 0;

    /// <summary>Localized floating pill text for new messages below the viewport.</summary>
    public string FloatingNewMessagesText => _loc.FormatNewMessagesPill(this.FloatingNewMessageCount);

    internal async Task MarkRoomReadIfNeededAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        if (room.UnreadCount <= 0 && room.MentionCount <= 0)
        {
            return;
        }

        await _session.MarkReadAsync(room.RoomId, room.LastSeq, ct).ConfigureAwait(true);

        this.UpdateRoomReadStateLocal(room.RoomId, room.LastSeq, 0);
    }

    internal void ShowWelcomeAvatar(byte[] bytes)
    {
        if (this.TimelineEntries.Count > 0 && this.TimelineEntries[0] is GroupWelcomeEntryViewModel welcome)
        {
            welcome.AvatarBytes = bytes;
        }
    }
}
