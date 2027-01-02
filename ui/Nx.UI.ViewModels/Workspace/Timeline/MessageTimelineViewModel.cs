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
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.Forwarding;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// The message timeline of the open room: rows and their projection, media hydration, scroll state,
/// jumps, and the surfaces opened from a message.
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
    private readonly MessageOperations _operations;
    private readonly AttachmentActions _attachments;
    private readonly MessageForwarder _forwarder;
    private readonly MessageRowActions _rowActions;
    private readonly NewMessageCounter _arrivals = new();
    private TimelineLabels? _rowLabels;
    private CultureInfo? _rowLabelsCulture;
    private Guid _entriesRoomId;
    private bool _disposed;

    // Short, so that a computer that slept or a clock that moved is noticed; armed only while something can end.
    private static readonly TimeSpan s_expiryCheck = TimeSpan.FromSeconds(5);
    private readonly DeadlineTimer _expiry;

    // The next end time of an open poll on screen: its row is built again then, to stop offering the vote.
    private readonly DeadlineTimer _pollEnds;
    private DateTimeOffset? _nextPollEnd;
    private bool _droppingEnded;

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
        Action<ArrivedMessage>? onIncomingNotificationCandidate,
        Func<Guid, Task> selectRoom,
        Action<string> openExternalUri,
        ActionNotice actionBanner,
        Action<Guid, string>? onDueReminderCandidate,
        PictureBudget pictures)
    {
        _session = session;
        _cache = cache;
        _dispatcher = dispatcher;
        _loc = loc;
        _time = time;
        _navigation = navigation;
        _room = room;
        _pictures = pictures;
        pictures.Attach(this);
        navigation.PropertyChanged += this.OnPanelChanged;
        room.DetailsDrawer.PropertyChanged += this.OnPanelChanged;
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
        _forwarder = new MessageForwarder(_session, _cache, _room, labels, _loc, _time, (roomId, message) => this.Intake!.AppendOrReplaceMessage(roomId, message), actionBanner, dispatcher);
        _arrivals.PropertyChanged += this.OnArrivalsChanged;
        this.ReadMarker = new RoomReadMarker(_session, _cache, _dispatcher, navigation, _room, _arrivals, this.InvalidateList, _time);

        this.History = new ConversationHistoryViewModel(
            _session.ConversationHistoryClient,
            _loc,
            _time,
            _cache.OldestSeq,
            (roomId, rows, from, before, anchor) => this.Intake!.ApplyHistory(roomId, rows, from, before, anchor),
            _session.Search.LoadRoomHistoryAsync,
            roomId => this.Intake!.ReachStart(roomId),
            _cache.BeginLoad,
            _cache.FindCoverage);
        this.SharedMedia = new RoomSharedMediaViewModel(_loc, _time, this.ServerRows, this.JumpToMessage, async (objectId, fileName) => await _attachments.DownloadObjectAsync(objectId, fileName, this.SizeOf(a => a.ObjectId == objectId)).ConfigureAwait(true) != AttachmentDownloadOutcome.Failed, this.OpenPhotoViewer, openExternalUri, () => _room.IsActiveRoomSharingBlocked,
            new SharedMediaItemActions(
                _loc,
                copyText: clipboardTextWriter is null ? null : text => _operations!.CopyTextAsync(text),
                copyImage: clipboardImageWriter is null ? null : id => _photoViewer!.CopyPhotoAsync(id),
                forward: id => _photoViewer!.ShareMessage(id),
                saveToDevice: (messageId, objectId, fileName, bytes) => _attachments.RevealAsync(messageId, objectId, fileName, bytes, this.SizeOf(a => a.ObjectId == objectId), _cache.TryGetSavedAttachmentPath(messageId, out string? saved) ? saved : null),
                deleteForMe: id => _operations!.DeleteForMe(id)),
            showsLinks: this.ShowsLinks,
            onBulkDownloadFailed: count => actionBanner.Show(_loc.Format(nameof(LocalizationService.AttachmentBulkFailedFormat), count)),
            bulkDownload: (roomId, objectId, fileName) => _attachments.DownloadObjectAsync(objectId, fileName, this.SizeIn(roomId, a => a.ObjectId == objectId), roomId),
            onBulkDownloadSaved: _attachments.TellSaved,
            activeRoom: () => _cache.FindRoom(_room.ActiveRoomId),
            isFileHeld: (messageId, objectId) => _session.Objects.IsObjectCachedLocally(objectId) || _cache.TryGetSavedAttachmentPath(messageId, out _));
        this.ActionSheet = new MessageActionSheetViewModel(this.TimelineEntries);
        this.PollVoters = new PollVotersViewModel(_loc, this.MemberPicture);
        this.MessageDetails = new MessageDetailsDialogViewModel(_loc, roomId => _cache.FindRoom(roomId)?.Title ?? _room.ActiveRoomTitle, _room.Presence.SeenByDetailText, roomId => _cache.FindRoom(roomId)?.ExternalChannel);
        this.InChatSearch = new RoomMessageSearchViewModel(_session, _loc, _time, _room, new MessageJumpCoordinator(_room, selectRoom, this.TryJumpToMessage, (roomId, roomSeq, messageId) => this.Intake!.LoadMessageWindowAsync(roomId, roomSeq, messageId))
        {
            BeginJump = this.BeginJump,
            WatchJump = this.WatchJump,
        }, () => _cache.ActiveMembers, _cache.RemovedFileOf);
        this.WatchForLeaving();
        _room.DetailsDrawer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DetailsDrawerViewModel.SubPane))
            {
                this.SharedMedia.ClearSelection();
                this.SharedMedia.ShowLinksLeftOut();
            }
        };
        navigation.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(WorkspaceNavigationViewModel.IsDetailsPaneOpen)
                or nameof(WorkspaceNavigationViewModel.IsMobileDetailsOpen)
                or nameof(WorkspaceNavigationViewModel.IsCompactLayout))
            {
                this.SharedMedia.ShowLinksLeftOut();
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
            _cache.FindRoom,
            _dispatcher,
            _cache.IsOver,
            _cache.RemovedFileOf);
        this.PhotoViewer = _photoViewer.Viewer;
        this.Intake = new TimelineRowIntake(_session.Search, _cache, _room, _loc, _arrivals, this.ReadMarker, _photoViewer, _forwarder, this.TimelineEntries, this.ShowRows, this.ShowStaleRows, this.KeepPlace,
            entry => this.ScrollToEntryRequested?.Invoke(entry), this.RequestScrollToBottom, this.InvalidateList, onIncomingNotificationCandidate, this.DropEnded, this.WatchJump, this.LeaveEndForJump, onDueReminderCandidate, this.RemoveRecalledFromSearches);
        _operations = new MessageOperations(_session, _cache, _room, _loc, _time, actionBanner, clipboardTextWriter, _photoViewer, this.SharedMedia, this.Intake, this.RebuildTimeline,
            () => this.ListInvalidated?.Invoke(), this.RemoveFromSearches);
        _rowActions = new MessageRowActions(this, _operations, _attachments, _forwarder, onOpenMemberProfile);
        room.TimelineInvalidated += changed => this.ScheduleRebuild(changed.RoomId);
        room.RestrictedRoomShown += this.EndEditOfRoom;
        room.AvatarLoaded += this.ShowWelcomeAvatar;
        _expiry = new DeadlineTimer(_time, _dispatcher.Post, this.NextEnd, this.DropEnded, s_expiryCheck);
        _pollEnds = new DeadlineTimer(_time, _dispatcher.Post, () => _nextPollEnd, this.ShowEndedPolls, s_expiryCheck);
        _session.Polls.PollChanged += this.OnPollChanged;
        _session.ChannelPolls.ChannelPollChanged += this.OnChannelPollChanged;
        this.WatchFriendInvites();
        _cache.NextEndChanged += _expiry.Rearm;
        this.InChatSearch.ResultsChanged += _expiry.Rearm;
    }

    /// <summary>Raised after messages of a room ended, for what is open outside the timeline.</summary>
    internal event Action<Guid, IReadOnlySet<Guid>>? MessagesEnded;

    /// <summary>Raised when messages left the member's view other than by ending, for what is open outside the timeline.</summary>
    internal event Action<MessageRemoval>? MessagesRemoved;

    /// <summary>Raised when rows were learned of whose file an administrator removed, for what is open outside the timeline.</summary>
    internal event Action<Guid, IReadOnlyList<ChatMessageItem>>? FilesRemoved;

    // A removed file, learned from a push or by loading rows: the search hits and the open viewer stop showing it.
    internal void ApplyRemovedFiles(Guid roomId, IReadOnlyList<ChatMessageItem> rows)
    {
        ChatMessageItem[] removed = [.. rows.Where(static m => m.RemovedFile != RemovedFileKind.None)];
        if (removed.Length == 0)
        {
            return;
        }

        this.InChatSearch.ApplyRemovedFiles(removed);
        this.RefreshPhotoViewer();
        this.FilesRemoved?.Invoke(roomId, removed);
    }

    // The one way a recall, a hide, a cleared history or a lost room reaches the search results.
    internal void RemoveFromSearches(MessageRemoval removal)
    {
        this.InChatSearch.Remove(removal);
        this.MessagesRemoved?.Invoke(removal);
    }

    // A recall the client learns by loading rows: the catch-up after a reconnect, a room opened, a page of history.
    private void RemoveRecalledFromSearches(Guid roomId, IReadOnlyList<ChatMessageItem> rows)
    {
        _cache.NoteRecalled(rows);
        this.ApplyRemovedFiles(roomId, rows);
        HashSet<Guid> recalled = [.. rows.Where(static m => m.IsRecalled).Select(static m => m.MessageId)];
        if (recalled.Count > 0)
        {
            this.RemoveFromSearches(new MessageRemoval(roomId, recalled));
        }
    }

    private DateTimeOffset? NextEnd()
    {
        DateTimeOffset? rows = _cache.NextEnd;
        DateTimeOffset? hits = this.InChatSearch.NextEnd;
        return rows is null || hits < rows ? hits ?? rows : rows;
    }

    /// <summary>Raised when a quote reply to a message was asked for: message, sender, author name and body.</summary>
    public event Action<Guid, Guid, string, string>? QuoteReplyRequested;

    /// <summary>Raised after the rows of the open room were built again.</summary>
    public event Action? RowsBuilt;

    /// <summary>Raised when a change here moves a sidebar row.</summary>
    public event Action? ListInvalidated;

    /// <summary>How messages get into the rows.</summary>
    internal TimelineRowIntake Intake { get; }

    /// <summary>When the open room is marked read.</summary>
    internal RoomReadMarker ReadMarker { get; }

    /// <summary>Asks the view to scroll to the bottom.</summary>
    internal void RequestScrollToBottom() => this.ScrollToBottomRequested?.Invoke();

    /// <summary>Re-reads the localized texts.</summary>
    internal void NotifyLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.FloatingNewMessagesText));
        this.InChatSearch.NotifyLocaleChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _pictures.Detach(this);
        _session.Polls.PollChanged -= this.OnPollChanged;
        _session.ChannelPolls.ChannelPollChanged -= this.OnChannelPollChanged;
        this.UnwatchFriendInvites();
        _expiry.Dispose();
        _pollEnds.Dispose();
        this.StopPictureWait();
        _operations.Dispose();
        this.ReadMarker.Dispose();
        this.History.Dispose();
        _photoViewer.Dispose();
        _forwarder.Dispose();
    }

    private void EndEditOfRoom(Guid roomId) => this.MessageActions.EndEdit(roomId);

    // -1 when the message is no longer held: no local file then counts as whole.
    private long SizeOf(Func<ChatAttachmentPreview, bool> match) => this.SizeIn(_room.ActiveRoomId, match);

    private long SizeIn(Guid roomId, Func<ChatAttachmentPreview, bool> match)
        => this.ServerRows(roomId)?.Find(m => m.Attachment is { } attachment && match(attachment))?.Attachment!.SizeBytes ?? -1;

    internal void StartQuoteReply(Guid messageId, Guid senderId, string authorName, string body)
        => this.QuoteReplyRequested?.Invoke(messageId, senderId, authorName, body);

    /// <summary>Edit and recall dialogs of the message menu.</summary>
    public MessageActionsViewModel MessageActions => field ??= new MessageActionsViewModel(_session.MessageActions, _session.ChannelRecall, _loc, () => _room.ActiveRoomId, id => _cache.FindRoom(id) is { ExternalChannel: not null });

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

    /// <summary>Scrolls to the bottom of the timeline and clears the floating pill.</summary>
    [RelayCommand]
    private async Task ScrollToBottomAsync()
    {
        this.UpdateScrollAtBottom(true);
        this.ScrollToBottomRequested?.Invoke();

        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        if (room is not null)
        {
            await this.ReadMarker.MarkRoomReadIfNeededAsync(room).ConfigureAwait(true);
        }
    }

    /// <summary>Jumps to the pinned message in the active timeline.</summary>
    [RelayCommand]
    private void JumpToPinnedMessage()
    {
        if (_room.PinnedBannerMessageId != Guid.Empty)
        {
            this.JumpToReferencedMessage(_room.PinnedBannerMessageId);
        }
    }

    // The one place that writes the rows: a rebuild asked for a room that is not open changes nothing.
    // A poll of a message that is not held is dropped: the read that brings the message brings its poll.
    private void OnPollChanged(Guid roomId, Guid messageId, PollItem poll)
        => _dispatcher.Post(() =>
        {
            if (!_disposed && _cache.UpdateMessagePoll(roomId, messageId, poll))
            {
                this.ScheduleRebuild(roomId, keepPlace: true);
            }
        });

    private void OnChannelPollChanged(Guid roomId, Guid messageId, ChannelPollItem poll)
        => _dispatcher.Post(() =>
        {
            if (!_disposed && _cache.UpdateMessageChannelPoll(roomId, messageId, poll))
            {
                this.ScheduleRebuild(roomId, keepPlace: true);
            }
        });

    // Asks for the state of the newest polls held, and builds the rows again for what can be done with them now.
    internal Task RefreshShownPollsAsync()
    {
        Guid roomId = _room.ActiveRoomId;
        if (!_cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return Task.CompletedTask;
        }

        List<Guid> ids = [.. messages.Where(static m => m.Poll is not null && !m.IsKept).TakeLast(ComposerLimits.MaxPollsPerRead).Select(static m => m.MessageId)];
        return ids.Count == 0 ? Task.CompletedTask : _operations.RefreshPollsAsync(roomId, ids);
    }

    /// <summary>The connection was lost: the shown polls can only be looked at now.</summary>
    internal void ShowPollsOffline()
    {
        if (_cache.TryGetRoomMessages(_room.ActiveRoomId, out List<ChatMessageItem>? messages)
            && messages is not null
            && OffersByConnection(messages)
            && _cache.FindRoom(_room.ActiveRoomId) is { } open)
        {
            this.KeepPlace(Guid.Empty, () => this.RebuildTimeline(open));
        }
    }

    // The connection decides what a poll or a friend request card offers, and nothing else in the rows.
    private static bool OffersByConnection(List<ChatMessageItem> messages)
        => messages.Exists(static m => m.Poll is not null || m.ChannelPoll is not null || m.FriendInvite is not null);

    private void ShowEndedPolls()
    {
        if (_nextPollEnd is { } end && end <= _time.GetUtcNow() && _cache.FindRoom(_room.ActiveRoomId) is { } open)
        {
            this.KeepPlace(Guid.Empty, () => this.RebuildTimeline(open));
        }
    }

    // While a pushed message is taken in; the rows and the list are then brought up to date once for all that arrived
    // together.
    private bool _takingPushed;
    private bool _listRefreshPending;

    /// <summary>Takes in a message the server pushed.</summary>
    internal void TakePushed(ChatMessageItem message)
    {
        _takingPushed = true;
        try
        {
            this.Intake.AppendOrReplaceMessage(message.RoomId, message);
        }
        finally
        {
            _takingPushed = false;
        }
    }

    // A refresh reads and orders every conversation, and builds the rows that moved.
    private void InvalidateList()
    {
        if (_takingPushed)
        {
            this.InvalidateListOncePerPass();
        }
        else
        {
            this.ListInvalidated?.Invoke();
        }
    }

    /// <summary>Asks for one refresh of the list for everything pushed before the next pass of the dispatcher.</summary>
    internal void InvalidateListOncePerPass()
    {
        if (_listRefreshPending)
        {
            return;
        }

        _listRefreshPending = true;
        _dispatcher.Post(() =>
        {
            _listRefreshPending = false;
            if (!_disposed)
            {
                this.ListInvalidated?.Invoke();
            }
        });
    }

    private bool _isComposingNote;

    /// <summary>Takes over whether the composer writes a note: Reply is not offered while it does.</summary>
    internal void FollowNoteMode(bool isComposingNote)
    {
        if (_isComposingNote == isComposingNote)
        {
            return;
        }

        _isComposingNote = isComposingNote;
        if (_cache.FindRoom(_room.ActiveRoomId) is { } room)
        {
            this.RebuildTimeline(room);
        }
    }

    internal void RebuildTimeline(ConversationRoomItem room)
    {
        // Also the check at the next activity, when the timer has not fired yet.
        this.DropEnded();
        room = _cache.FindRoom(room.RoomId) ?? room;
        _photoViewer.Refresh();
        _forwarder.Refresh();

        if (room.RoomId != _room.ActiveRoomId)
        {
            return;
        }

        if (room.RoomId == _staleRoomId)
        {
            _staleRoomId = Guid.Empty;
            _staleKeepsPlace = false;
        }

        // This build shows the pictures that waited.
        _waitingPictureRoomId = Guid.Empty;

        if (!_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            this.ClearRows();
            return;
        }

        this.RemoveRecalledFromSearches(room.RoomId, messages);
        _builtMessages = [.. messages];
        _builtMembers = this.MemberFacts(room);
        bool isSameRoom = _entriesRoomId == room.RoomId;
        IReadOnlyList<ChatMessageItem> seen = _room.Presence.ApplySeen(room, messages);
        this.MessageDetails.Follow(seen);
        if (!isSameRoom)
        {
            // The first picture of this room shows at once.
            this.StopPictureWait();
            _rowActions.DropPollVoters();
            // A picture that did not load is asked for again when a room is opened.
            _picturesAsked.Clear();
            // So is one that was let go.
            _letGo.ExceptWith(messages.Select(static m => m.MessageId));
            _pictures.Shown(this, room.RoomId);
        }

        TimelineProjectionContext context = this.CreateProjectionContext(room);
        List<TimelineEntryViewModel> entries = TimelineEntryProjector.Project(
            room,
            seen,
            context,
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

        this.FollowPollOverlays(room.RoomId, entries);

        _nextPollEnd = messages.Min(m => m.Poll is { ClosedAtUtc: null, ClosesAtUtc: { } end } && end > context.NowUtc
            ? end
            : m.ChannelPoll is { IsClosed: false, ClosesAtUtc: { } due } && due > context.NowUtc ? due : (DateTimeOffset?)null);
        _pollEnds.Rearm();

        // Every change of the rows passes here, so the shared media panel follows them all.
        this.SharedMedia.Follow(room.RoomId);

        _mediaHydrator ??= new MessageMediaHydrator(_session.Objects, _dispatcher) { DownloadFailed = this.OnPictureDownloadFailed };
        _mediaHydrator.Hydrate(room.RoomId, messages, _preferences.Current.AutoPreloadMediaOnSync, this.OnPictureArrived, _letGo);
        this.RowsBuilt?.Invoke();
        this.ScheduleTrim();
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
            IsOnline = _session.ConnectionState == WorkspaceConnectionState.Connected,
            IsComposingNote = _isComposingNote,
            IsOrganizationAdmin = _session.Account.IsOrganizationAdmin,
            CanReadChannelPolls = _session.ChannelPolls.CanReadChannelPolls,
            CanActOnChannelPolls = _session.ChannelPolls.CanActOnChannelPolls,
            CanAnswerFriendInvites = _session.FriendInvites.CanAnswerChannelFriendInvites,
            FriendInviteAct = this.FindFriendInviteAct,
            AnswerFriendInvite = this.AnswerFriendInvite,
            ChannelPollMemberName = _session.ChannelPolls.ChannelPollMemberName,
            MemberId = _session.Account.MemberId,
            Loc = _loc,
            Labels = _rowLabels,
            Actions = _rowActions,
            AutoPreloadMedia = _preferences.Current.AutoPreloadMediaOnSync,
            HighlightedMessageId = _highlightedMessageId,
            ManuallyLoadedAttachments = _cache.ManuallyLoadedAttachments,
            AdminSenderIds = this.GetAdminSenderIdSet(),
            MentionDirectory = MentionSpanResolver.BuildDirectory(_cache.ActiveMembers, _session.Account.MemberId, _session.Account.DisplayName),
            StarredMessageIds = _cache.StarredMessages,
            RecallAuthority = new RecallAuthority(_omnichannel.Permissions.CanHandle, _omnichannel.Permissions.CanAssign),
            RoomAvatarBytes = room.AvatarBytes ?? _room.ActiveRoomAvatarBytes,
            MemberPictureIds = this.MemberPictureIds(),
            PictureOf = this.SenderPicture,
            OpenInviteMembers = _room.MayAddMembers(room) ? () => _room.AddMembersDialog.OpenCommand.Execute(null) : null,
            SavedPathOf = messageId => _cache.TryGetSavedAttachmentPath(messageId, out string? saved) ? saved : null,
            SeenByLabelOf = _room.Presence.SeenByLabel,
            IsCachedLocally = _session.Objects.IsObjectCachedLocally,
            DownloadObjectBytes = id => _session.Objects.DownloadObjectBytesAsync(id),
            VideoPlayback = _attachments.VideoPlayback,
            Coverage = _cache.FindCoverage(room.RoomId),
            LoadGap = gap => _ = this.History.LoadGapAsync(gap, forward: true),
        };
    }

    private void OnPictureDownloadFailed(Guid roomId, Guid messageId)
    {
        if (_disposed || _entriesRoomId != roomId)
        {
            return;
        }

        foreach (MessageEntryViewModel row in this.TimelineEntries.OfType<MessageEntryViewModel>())
        {
            if (row.MessageId == messageId && row is { Card: { } card, AttachmentImageBytes: null })
            {
                card.IsPictureFailed = true;
            }
        }
    }

    private void OnPictureArrived(Guid roomId, Guid messageId, byte[] bytes, bool loadedFromDisk)
    {
        if (this.TakePictureBytes(roomId, messageId, bytes, loadedFromDisk))
        {
            this.ShowArrivedPicture(roomId);
        }
    }

    // Gives the held row the bytes; false when nothing held takes them.
    private bool TakePictureBytes(Guid roomId, Guid messageId, byte[] bytes, bool loadedFromDisk)
    {
        if (_disposed || !_cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return false;
        }

        bool found = false;
        for (int i = 0; i < messages.Count; i++)
        {
            ChatMessageItem msg = messages[i];
            if (msg.MessageId == messageId && msg.Attachment is { } att)
            {
                // The reply of a send can have given the row the picture while this one was read. Another copy of it
                // would only make the screen draw it again.
                if (att.ImageBytes is null)
                {
                    messages[i] = msg with { Attachment = att with { ImageBytes = bytes } };
                }

                found = true;
                break;
            }
        }

        if (!found)
        {
            return false;
        }

        _ = _letGo.Remove(messageId);
        this.ScheduleTrim();

        if (loadedFromDisk)
        {
            // Cached images always show, even when auto-preload is off; network downloads never override the preference.
            _cache.MarkAttachmentLoaded(messageId);
        }

        return true;
    }

    // Downloads end at different moments: the first picture shows at once, those that follow within this time
    // together at its end, and so on while more arrive.
    private static readonly TimeSpan s_pictureWait = TimeSpan.FromMilliseconds(100);
    private ITimer? _pictureWait;
    private int _pictureWaits;
    private Guid _waitingPictureRoomId;

    // Never marks the rows as stale while it waits: what is pushed meanwhile shows in its own pass.
    private void ShowArrivedPicture(Guid roomId)
    {
        if (_disposed || roomId == Guid.Empty || roomId != _room.ActiveRoomId)
        {
            return;
        }

        if (_pictureWait is null)
        {
            this.StartPictureWait();
            this.ScheduleRebuild(roomId);
        }
        else if (roomId != _staleRoomId)
        {
            _waitingPictureRoomId = roomId;
        }
    }

    private void StartPictureWait()
    {
        int wait = ++_pictureWaits;
        _pictureWait = _time.CreateTimer(_ => _dispatcher.Post(() => this.EndPictureWait(wait)), null, s_pictureWait, Timeout.InfiniteTimeSpan);
    }

    private void StopPictureWait()
    {
        _pictureWait?.Dispose();
        _pictureWait = null;
        _waitingPictureRoomId = Guid.Empty;
    }

    private void EndPictureWait(int wait)
    {
        if (_pictureWait is null || wait != _pictureWaits)
        {
            return;
        }

        Guid waiting = _waitingPictureRoomId;
        this.StopPictureWait();
        if (waiting != Guid.Empty && waiting == _room.ActiveRoomId)
        {
            this.StartPictureWait();
            this.ScheduleRebuild(waiting);
        }
    }

    // The room whose rows on screen are behind what is held.
    private Guid _staleRoomId;
    private bool _staleKeepsPlace;

    // Pushed messages and the pictures, polls and read positions that arrive: one pass of the dispatcher shows all.
    private void ScheduleRebuild(Guid roomId, bool keepPlace = false)
    {
        if (_disposed || roomId == Guid.Empty || roomId != _room.ActiveRoomId)
        {
            return;
        }

        bool posted = _staleRoomId != Guid.Empty;
        _staleKeepsPlace = keepPlace || (posted && _staleKeepsPlace);
        _staleRoomId = roomId;
        if (!posted)
        {
            _dispatcher.Post(this.ShowPostedRows);
        }
    }

    // For whatever reads the rows before that pass: they also get the pictures that wait.
    private void ShowStaleRows()
    {
        if (_staleRoomId == Guid.Empty && _waitingPictureRoomId == _room.ActiveRoomId)
        {
            _staleRoomId = _waitingPictureRoomId;
        }

        this.ShowPostedRows();
    }

    // A room left since the rows were marked is built when it is opened.
    private void ShowPostedRows()
    {
        Guid roomId = _staleRoomId;
        bool keepPlace = _staleKeepsPlace;
        _staleRoomId = Guid.Empty;
        _staleKeepsPlace = false;
        if (_disposed || roomId == Guid.Empty || _cache.FindRoom(roomId) is not { } room)
        {
            return;
        }

        if (keepPlace)
        {
            this.KeepPlace(Guid.Empty, () => this.RebuildTimeline(room));
        }
        else
        {
            this.RebuildTimeline(room);
        }
    }

    // A push only marks the rows; what the member does shows at once.
    private void ShowRows(ConversationRoomItem room)
    {
        if (_takingPushed)
        {
            this.ScheduleRebuild(room.RoomId);
        }
        else
        {
            this.RebuildTimeline(room);
        }
    }

    // What the rows on screen were built from.
    private ChatMessageItem[] _builtMessages = [];
    private HashSet<(Guid MemberId, string Name, bool Leads, Guid PictureId)> _builtMembers = [];

    // The rows go together with what they were built from, so that no message of a closed room is held.
    internal void ClearRows()
    {
        this.StopPictureWait();
        this.FollowPollOverlays(Guid.Empty, []);
        this.TimelineEntries.Clear();
        _builtMessages = [];
        _builtMembers = [];
    }

    // What the rows take from the members.
    private HashSet<(Guid MemberId, string Name, bool Leads, Guid PictureId)> MemberFacts(ConversationRoomItem room)
        => [.. _cache.ActiveMembers.Select(m => (
            m.MemberId,
            m.DisplayName,
            room.HighlightAdminMessages && m.Role is RoomMemberRole.Owner or RoomMemberRole.Moderator,
            m.AvatarObjectId))];

    /// <summary>
    /// Builds the rows of the open room when its messages, or a name, picture or membership they show, are not those
    /// they were built from.
    /// </summary>
    internal void RebuildIfBehind(ConversationRoomItem room)
    {
        if (room.RoomId != _entriesRoomId
            || this.TimelineEntries.Count == 0
            || !_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages)
            || messages is null
            || _builtMessages.Length != messages.Count
            || !_builtMessages.Zip(messages).All(static pair => MessageCopies.IsSame(pair.First, pair.Second))
            || !_builtMembers.SetEquals(this.MemberFacts(room)))
        {
            this.RebuildTimeline(room);
        }
    }

    // The sender pictures asked for, so that a rebuild does not ask again while one is on its way.
    private readonly HashSet<Guid> _picturesAsked = [];

    private byte[]? SenderPicture(Guid objectId)
    {
        if (_room.Avatars.TryGet(objectId, out byte[]? bytes))
        {
            return bytes;
        }

        if (_picturesAsked.Add(objectId))
        {
            _room.Avatars.Request(objectId, _ => this.ShowArrivedPicture(_room.ActiveRoomId));
        }

        return null;
    }

    private Dictionary<Guid, Guid> MemberPictureIds()
    {
        Dictionary<Guid, Guid> pictures = [];
        for (int i = 0; i < _cache.ActiveMembers.Count; i++)
        {
            ConversationMemberItem member = _cache.ActiveMembers[i];
            if (member.AvatarObjectId != Guid.Empty)
            {
                pictures[member.MemberId] = member.AvatarObjectId;
            }
        }

        return pictures;
    }

    /// <summary>The list of who voted in one poll.</summary>
    public PollVotersViewModel PollVoters { get; }

    private byte[]? MemberPicture(Guid memberId)
        => this.MemberPictureIds().TryGetValue(memberId, out Guid picture) ? this.SenderPicture(picture) : null;

    internal void ShowPollVoters(MessageEntryViewModel row)
    {
        if (row.Poll is { } card)
        {
            this.PollVoters.Show(row.Message, card);
        }
    }

    internal void AskClosePoll(Guid roomId, Guid messageId)
    {
        if (_cache.FindRoom(roomId) is { } room)
        {
            _room.RoomActions.Confirmation.AskClosePoll(room, messageId, () => _operations.ClosePollAsync(roomId, messageId));
        }
    }

    internal void AskEndChannelPoll(Guid roomId, Guid messageId, ChannelPollActState state, int version)
    {
        if (_cache.FindRoom(roomId) is { } room)
        {
            _room.RoomActions.Confirmation.AskEndChannelPoll(room, () => _operations.EndChannelPollAsync(roomId, messageId, state, version));
        }
    }

    // The list of voters and the question before ending go when their poll does, or can no longer be changed.
    private void FollowPollOverlays(Guid roomId, IReadOnlyList<TimelineEntryViewModel> entries)
    {
        this.PollVoters.Follow(roomId, entries);
        _room.RoomActions.Confirmation.CloseIfPollGone(
            [.. entries.OfType<MessageEntryViewModel>().Where(static e => e.Poll?.CanClose == true).Select(static e => e.MessageId)]);
    }

    /// <summary>Raised when a click on a customer's avatar asks for the customer's details.</summary>
    internal event Action? CustomerDetailsRequested;

    internal void RequestCustomerDetails() => this.CustomerDetailsRequested?.Invoke();

    // The pictures the member asked for and that are on their way: a second click starts no second download.
    private readonly HashSet<Guid> _previewsLoading = [];

    /// <summary>
    /// Loads the one picture the member clicked, whatever the preference for automatic previews says. A failure is
    /// told and leaves the row asking to be loaded.
    /// </summary>
    internal async Task LoadPreviewAsync(Guid roomId, Guid messageId)
    {
        if (this.HeldPicture(roomId, messageId) is not { } picture || !_previewsLoading.Add(messageId))
        {
            return;
        }

        try
        {
            byte[]? bytes = picture.ImageBytes;
            if (bytes is not { Length: > 0 })
            {
                if (picture.ObjectId == Guid.Empty)
                {
                    return;
                }

                _actionBanner.Show(string.Empty);
                (bytes, string failure) = await AttachmentFetch
                    .RunAsync(
                        async () => await _session.Objects.TryReadCachedObjectBytesAsync(picture.ObjectId).ConfigureAwait(true)
                            ?? await _session.Objects.DownloadObjectBytesAsync(picture.ObjectId).ConfigureAwait(true),
                        picture.SizeBytes,
                        _session,
                        _loc)
                    .ConfigureAwait(true);
                if (_disposed || this.HeldPicture(roomId, messageId) is null)
                {
                    return;
                }

                if (bytes is null)
                {
                    _actionBanner.Show(failure);
                    return;
                }
            }

            _cache.MarkAttachmentLoaded(messageId);
            if (this.TakePictureBytes(roomId, messageId, bytes, loadedFromDisk: false))
            {
                // The member asked: it shows in its own pass.
                this.ScheduleRebuild(roomId);
            }
        }
        finally
        {
            _ = _previewsLoading.Remove(messageId);
        }
    }

    private ChatAttachmentPreview? HeldPicture(Guid roomId, Guid messageId)
        => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages)
            && messages?.Find(m => m.MessageId == messageId) is { IsRecalled: false, Attachment: { IsImage: true } picture }
                ? picture
                : null;

    /// <summary>The connection came back: the pictures that failed are tried once more, without a click.</summary>
    internal void RetryFailedMedia()
    {
        _mediaHydrator?.ForgetFailures();
        if (_cache.FindRoom(_room.ActiveRoomId) is not { } open
            || !_cache.TryGetRoomMessages(open.RoomId, out List<ChatMessageItem>? messages)
            || messages is null)
        {
            return;
        }

        if (OffersByConnection(messages))
        {
            this.KeepPlace(Guid.Empty, () => this.RebuildTimeline(open));
        }
        else
        {
            // A failed picture keeps its mark until the bytes come: asking again needs no build.
            _mediaHydrator?.Hydrate(open.RoomId, messages, _preferences.Current.AutoPreloadMediaOnSync, this.OnPictureArrived, _letGo);
        }
    }

    // Shared media and the photo viewer act on messages the server has; a message held on this device is not one.
    private List<ChatMessageItem>? ServerRows(Guid roomId)
        => _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) && messages is not null
            ? messages.FindAll(static m => !m.IsKept)
            : null;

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

    // The details panel shows links on its first page and on the list of links.
    private bool ShowsLinks()
        => (_navigation.IsCompactLayout ? _navigation.IsMobileDetailsOpen : _navigation.IsDetailsPaneOpen)
            && _room.DetailsDrawer.SubPane is DetailsSubPane.Overview or DetailsSubPane.Links;

    internal void RefreshPhotoViewerSharing() => _photoViewer.RefreshSharingBlocked();

    internal Guid PhotoViewerRoomId => _photoViewer.ViewerRoomId;

    // Also for the share dialog: every way a room or its rows go ends at one of these callers.
    internal void RefreshPhotoViewer()
    {
        _photoViewer.Refresh();
        _forwarder.Refresh();
    }

    // The first load of a room after it was opened. A recall the catch-up brought need not be among its newest rows.
    internal void RoomPageLoaded(Guid roomId, IReadOnlyList<ChatMessageItem> page)
    {
        this.RemoveRecalledFromSearches(roomId, _session.SyncedChanges(roomId) ?? []);
        _photoViewer.PageLoaded(roomId, page);
    }

    internal void WithdrawPhotos(Guid roomId) => _photoViewer.WithdrawAll(roomId);

    // No push says that a disappearing message ended: its rows leave here, from every room that holds them.
    internal void DropEnded()
    {
        if (_droppingEnded || _disposed)
        {
            return;
        }

        _droppingEnded = true;
        try
        {
            IReadOnlyList<ChatMessageItem> ended = _cache.TakeEnded();
            this.InChatSearch.Remove(new MessageRemoval(Guid.Empty, ended.Select(static m => m.MessageId).ToHashSet()));
            foreach (IGrouping<Guid, ChatMessageItem> room in ended.GroupBy(static m => m.RoomId))
            {
                this.ShowEnded(room.Key, [.. room]);
            }
        }
        finally
        {
            _droppingEnded = false;
        }
    }

    private void ShowEnded(Guid roomId, IReadOnlyList<ChatMessageItem> ended)
    {
        HashSet<Guid> gone = [.. ended.Select(static m => m.MessageId)];
        foreach (ChatMessageItem row in ended)
        {
            _photoViewer.Withdraw(roomId, row.MessageId);
        }

        ConversationRoomItem? unpinned = _cache.ForgetEnded(roomId, ended, _loc);
        this.MessageDetails.CloseIfShowing(gone);
        this.PollVoters.CloseIfShowing(gone);
        this.MessageActions.EndOf(gone);
        if (_room.ActiveRoomId == roomId && _cache.FindRoom(roomId) is { } open)
        {
            if (unpinned is not null)
            {
                _room.ShowPinnedAndSubtitle(open);
            }

            // While another room's rows are still on screen, the rebuild in progress shows this one.
            if (_entriesRoomId == roomId)
            {
                this.KeepPlace(Guid.Empty, () => this.RebuildTimeline(open));
            }

            this.SharedMedia.Rebuild(roomId);
        }

        this.RefreshPhotoViewer();
        this.MessagesEnded?.Invoke(roomId, gone);
        this.ListInvalidated?.Invoke();
    }

    // Rows that left the member's view on this or another device. Rows already gone change nothing.
    internal void DropHidden(Guid roomId, long upToSeq, IReadOnlyList<Guid> messageIds)
    {
        HashSet<Guid> gone = [.. messageIds];
        if (upToSeq > 0 && _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? held) && held is not null)
        {
            gone.UnionWith(held.Where(m => m.RoomSeq > 0 && m.RoomSeq <= upToSeq).Select(static m => m.MessageId));
        }

        this.MessageDetails.CloseIfHidden(roomId, upToSeq, gone);
        this.PollVoters.CloseIfHidden(roomId, upToSeq, gone);
        this.RemoveFromSearches(new MessageRemoval(roomId, gone, upToSeq));
        bool removed = false;
        foreach (Guid messageId in gone)
        {
            _photoViewer.Withdraw(roomId, messageId);
            removed |= _cache.RemoveMessageLocal(roomId, messageId, _loc);
        }

        // Also without a removed row: a held reply can quote a message this timeline does not hold.
        bool blanked = _cache.BlankQuotes(roomId, gone, upToSeq);
        if (!removed && !blanked)
        {
            return;
        }

        if (_room.ActiveRoomId == roomId && _cache.FindRoom(roomId) is { } open)
        {
            this.KeepPlace(Guid.Empty, () => this.RebuildTimeline(open));
            this.SharedMedia.Rebuild(roomId);
        }

        this.ListInvalidated?.Invoke();
    }

    private void KeepPlace(Guid anchorMessageId, Action change)
    {
        if (this.PlaceKeepingRequested is { } keep)
        {
            keep(anchorMessageId, change);
        }
        else
        {
            change();
        }
    }

    /// <summary>
    /// Asks the view to run a change of the rows without moving what the reader sees. The first argument is the
    /// message to hold in place, <see cref="Guid.Empty"/> for the first one in view.
    /// </summary>
    public event Action<Guid, Action>? PlaceKeepingRequested;

    /// <summary>Raised when the View should scroll the timeline to the bottom.</summary>
    public event Action? ScrollToBottomRequested;

    /// <summary>Raised when the View should scroll a specific timeline entry into view.</summary>
    public event Action<TimelineEntryViewModel>? ScrollToEntryRequested;

    /// <summary>Multi-destination message forwarding / share dialog controller.</summary>
    public ShareMessageDialogViewModel ShareDialog => _forwarder.Dialog;

    /// <summary>Gets the older-history strip state of the active conversation.</summary>
    public ConversationHistoryViewModel History { get; }

    /// <summary>Shared photos, videos, files and links of the active room.</summary>
    public RoomSharedMediaViewModel SharedMedia { get; }

    /// <summary>Message Details dialog.</summary>
    public MessageDetailsDialogViewModel MessageDetails { get; }

    /// <summary>The sheet of actions on one message of a narrow layout.</summary>
    public MessageActionSheetViewModel ActionSheet { get; }

    /// <summary>In-chat search of the details drawer.</summary>
    public RoomMessageSearchViewModel InChatSearch { get; }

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

    /// <summary>Localized floating pill text: the new messages below the viewport, or the way back to the newest.</summary>
    public string FloatingNewMessagesText => this.HasFloatingNewMessages ? _loc.FormatNewMessagesPill(this.FloatingNewMessageCount) : _loc.NewestMessagesPill;

    /// <summary>The count on the button back to the newest.</summary>
    public string FloatingNewMessagesBadge => this.FloatingNewMessageCount > 99 ? "99+" : this.FloatingNewMessageCount.ToString(CultureInfo.CurrentCulture);

    private void OnArrivalsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NewMessageCounter.IsAtBottom))
        {
            this.OnPropertyChanged(nameof(this.IsAtBottom));
            this.OnPropertyChanged(nameof(this.ShowsFloatingPill));
            this.ReadMarker.NoticeWhatIsSeen();
            return;
        }

        this.OnPropertyChanged(nameof(this.FloatingNewMessageCount));
        this.OnPropertyChanged(nameof(this.HasFloatingNewMessages));
        this.OnPropertyChanged(nameof(this.ShowsFloatingPill));
        this.OnPropertyChanged(nameof(this.FloatingNewMessagesText));
        this.OnPropertyChanged(nameof(this.FloatingNewMessagesBadge));
    }

    internal void ShowWelcomeAvatar(byte[] bytes)
    {
        if (this.TimelineEntries.Count > 0 && this.TimelineEntries[0] is GroupWelcomeEntryViewModel welcome)
        {
            welcome.AvatarBytes = bytes;
        }
    }
}
