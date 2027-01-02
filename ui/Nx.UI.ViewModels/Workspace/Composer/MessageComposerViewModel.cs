// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Composer.Dialogs;
using Nx.UI.ViewModels.Workspace.Composer.Panels;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// The composer of the open room: the text and its IME preedit, the mode, the quote reply and when sending is allowed.
/// <see cref="ComposerSender"/> sends and <see cref="ComposerDrafts"/> keeps drafts. Its parts are bound to on their own.
/// </summary>
public sealed partial class MessageComposerViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly WorkspacePreferenceState _preferences;
    private readonly RoomDraftStore _draftStore;
    private readonly IOmnichannelActions _omnichannel;
    private readonly ComposerSender _sender;
    private bool _placeholderStoppedSend;

    internal MessageComposerViewModel(
        IWorkspaceSession session,
        RoomStateCache cache,
        LocalizationService loc,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        WorkspacePreferenceState preferences,
        RoomDraftStore draftStore,
        IOmnichannelActions omnichannel,
        IFilePickerService filePickerService,
        Func<Task<string?>>? clipboardTextProvider,
        Func<Task<IReadOnlyList<PickedMediaFile>>>? clipboardMediaProvider,
        Func<bool, Task>? captureScreenRequested)
    {
        _session = session;
        _cache = cache;
        _loc = loc;
        _navigation = navigation;
        _room = room;
        _preferences = preferences;
        _draftStore = draftStore;
        _omnichannel = omnichannel;
        this.Drafts = new ComposerDrafts(this, session, room, preferences, draftStore, () => this.ListInvalidated?.Invoke(), time);
        _sender = new ComposerSender(
            this,
            session,
            cache,
            time,
            room,
            preferences,
            this.Drafts,
            loc,
            (roomId, row) => this.MessageSent?.Invoke(roomId, row),
            () => this.SendCompleted?.Invoke());

        this.Panels = new ComposerPanelsViewModel(() => _navigation.IsCompactLayout);
        this.Formatting = new ComposerFormattingViewModel(
            () => this.ComposerText,
            text => this.ComposerText = text,
            () => this.Panels.IsMobileToolsOpen = false);
        this.ClipboardLink = new ClipboardLinkSuggestionViewModel(
            clipboardTextProvider,
            () => _preferences.Current.SuggestClipboardLinks,
            () => this.IsComposerVisible,
            () => this.ComposerText,
            text => this.ComposerText = text);
        this.Typing = new ComposerTypingSignal(_room.Presence.SendTyping);
        this.Attachments = new ComposerAttachmentTrayViewModel(
            _cache,
            _loc,
            _preferences,
            _draftStore,
            _omnichannel,
            filePickerService,
            clipboardMediaProvider,
            captureScreenRequested,
            () => this.IsComposerVisible,
            () => this.ActiveComposerMode,
            time);
        this.Autocomplete = new ComposerAutocompleteViewModel(
            _session,
            _cache,
            _loc,
            _room,
            _preferences,
            () => this.ComposerText,
            text => this.ComposerText = text,
            this.ApplyChannelMention,
            () => this.IsChannelMentionComposerState,
            template => this.InsertQuickReplyText(template, shortcut: null),
            this.PreviewQuickReply);
        this.StickerEmojiPicker = new ComposerEmojiPickerViewModel(
            _loc,
            _sender.SendBodyAsync,
            this.InsertEmojiIntoComposer);
        this.PollDialog = new CreatePollDialogViewModel(
            _loc,
            time,
            this.BindPollSend);
        this.QuickReplyLibrary = new QuickReplyLibraryViewModel(
            _session.QuickReplies,
            () => _cache.QuickReplies,
            this.ApplyUpdatedQuickReplies,
            this.InsertQuickReply,
            () => _omnichannel.Permissions.CanHandle,
            () => _omnichannel.Permissions.CanManageSharedQuickReplies,
            () => _omnichannel.ClearError(OmnichannelAction.QuickReplySave, Guid.Empty),
            status => _omnichannel.Fail(OmnichannelAction.QuickReplySave, Guid.Empty, status),
            () => _omnichannel.ClearError(OmnichannelAction.QuickReplyDelete, Guid.Empty),
            status => _omnichannel.Fail(OmnichannelAction.QuickReplyDelete, Guid.Empty, status),
            this.PreviewQuickReply);
        this.QuickBoardDialog = new QuickBoardDialogViewModel(
            _session.RoomBoard,
            _loc,
            time,
            _room,
            _cache.FindRoom,
            () => this.IsComposerVisible,
            () => this.Panels.IsMobileToolsOpen = false,
            roomId => _room.Board.ReloadAsync(roomId),
            () => this.BindDialogSend(tellRefusal: false));
        this.SendContactDialog = new SendContactDialogViewModel(
            _session.MemberDirectory,
            _loc,
            () => this.IsComposerVisible && this.OffersContactCard,
            () => this.Panels.IsMobileToolsOpen = false,
            () => this.BindDialogSend(tellRefusal: true),
            time);
        this.Attachments.Changed += this.OnAttachmentsChanged;
        this.Formatting.PropertyChanged += this.OnFormattingPropertyChanged;
        room.PropertyChanged += this.OnRoomPropertyChanged;
        this.Panels.PropertyChanged += this.OnPanelsPropertyChanged;
        room.PostingRightLost += this.OnPostingRightLost;
        room.ReplyWindow.PropertyChanged += this.OnReplyWindowPropertyChanged;
        navigation.PropertyChanged += this.OnNavigationPropertyChanged;
    }

    /// <summary>Raised with what to say when a dialog's message did not go to its conversation, which is not on screen.</summary>
    internal event Action<string>? DialogSendRefused;

    /// <summary>Raised for each message the composer handed to the server.</summary>
    public event Action<Guid, ChatMessageItem>? MessageSent;

    /// <summary>Raised when a send finished, so the reader follows it.</summary>
    public event Action? SendCompleted;

    /// <summary>Raised when a saved draft changes a sidebar row.</summary>
    public event Action? ListInvalidated;

    /// <summary>Raised while the input is still shown and about to be removed, so the View ends a composition into it.</summary>
    public event Action? ComposerClosing;

    /// <summary>Raised after the composer took the text of another conversation: the input's caret goes to its end.</summary>
    public event Action? ConversationRestored;

    internal void NotifyConversationRestored()
    {
        this.ComposerCaretIndex = int.MaxValue;
        this.ConversationRestored?.Invoke();
    }

    /// <summary>Raised when the View should focus the composer input and move the caret to the end.</summary>
    public event Action? FocusComposerRequested;

    /// <summary>Raised before a text is inserted, so the View ends a composition into the input.</summary>
    public event Action? TextInsertionStarting;

    /// <summary>Raised to insert a text where the agent is in the input; a View that does it marks the insertion handled.</summary>
    public event Action<ComposerInsertion>? TextInsertionRequested;

    /// <summary>The unsent input kept per room.</summary>
    internal ComposerDrafts Drafts { get; }

    /// <summary>The attachments waiting to be sent.</summary>
    public ComposerAttachmentTrayViewModel Attachments { get; }

    /// <summary>Suggestions and mentions.</summary>
    public ComposerAutocompleteViewModel Autocomplete { get; }

    /// <summary>The rich text formatting bar.</summary>
    public ComposerFormattingViewModel Formatting { get; }

    /// <summary>The panels below the composer in the compact layout.</summary>
    public ComposerPanelsViewModel Panels { get; }

    /// <summary>The link offered from the clipboard.</summary>
    public ClipboardLinkSuggestionViewModel ClipboardLink { get; }

    /// <summary>The typing state told to the open room.</summary>
    public ComposerTypingSignal Typing { get; }

    /// <summary>Tabbed Sticker &amp; Emoji picker controller for the composer.</summary>
    public ComposerEmojiPickerViewModel StickerEmojiPicker { get; }

    /// <summary>Create Poll dialog controller.</summary>
    public CreatePollDialogViewModel PollDialog { get; }

    /// <summary>Quick-reply library: toolbar flyout list, search and create/edit/delete editor.</summary>
    public QuickReplyLibraryViewModel QuickReplyLibrary { get; }

    /// <summary>Caret index in <see cref="ComposerText"/> as pushed by the view; <see cref="int.MaxValue"/> means end of text.</summary>
    public int ComposerCaretIndex { get; set; } = int.MaxValue;

    internal bool IsChannelMentionComposerState
        => _room.IsOmnichannelRoom
            && !this.IsInternalNoteMode
            && this.ActiveQuoteReply is null
            && !this.Attachments.HasPendingAttachment
            && !this.IsSendBlocked;

    /// <summary>Quick Reminder/Note composer-tool dialog.</summary>
    public QuickBoardDialogViewModel QuickBoardDialog { get; }

    /// <summary>Send Contact Card composer-tool dialog.</summary>
    public SendContactDialogViewModel SendContactDialog { get; }

    /// <summary>Composer input text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
    [NotifyPropertyChangedFor(nameof(CanSubmitComposer)), NotifyPropertyChangedFor(nameof(HasComposerContent))]
    [NotifyPropertyChangedFor(nameof(TextLimitText))]
    public partial string ComposerText { get; set; } = string.Empty;

    /// <summary>IME composition text not yet committed into <see cref="ComposerText"/>; pushed by the view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmitComposer)), NotifyPropertyChangedFor(nameof(HasComposerContent))]
    [NotifyPropertyChangedFor(nameof(TextLimitText))]
    public partial string ComposerPreeditText { get; set; } = string.Empty;

    /// <summary>The selection the active composition replaces, pushed by the view; <see langword="null"/> means at the caret.</summary>
    public (int Start, int End)? ComposerSelection { get; set; }

    /// <summary>Current omnichannel composer mode (<c>PublicReply</c> vs <c>InternalNote</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInternalNoteMode))]
    [NotifyPropertyChangedFor(nameof(HasActiveQuoteReply))]
    [NotifyPropertyChangedFor(nameof(OffersContactCard))]
    [NotifyPropertyChangedFor(nameof(ComposerWatermark))]
    [NotifyPropertyChangedFor(nameof(ComposerAccessibleName))]
    [NotifyPropertyChangedFor(nameof(SendButtonLabel))]
    [NotifyPropertyChangedFor(nameof(IsSendBlocked))]
    [NotifyPropertyChangedFor(nameof(SendUnavailableText))]
    [NotifyPropertyChangedFor(nameof(IsComposerInputEnabled))]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
    [NotifyPropertyChangedFor(nameof(CanSubmitComposer))]
    [NotifyPropertyChangedFor(nameof(TextLimitText))]
    public partial ComposerMode ActiveComposerMode { get; set; } = ComposerMode.PublicReply;

    /// <summary>Active inline quote-reply target shown above the composer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveQuoteReply))]
    [NotifyPropertyChangedFor(nameof(QuoteReplyAuthor))]
    [NotifyPropertyChangedFor(nameof(QuoteReplySnippet))]
    [NotifyPropertyChangedFor(nameof(IsSendBlocked))]
    [NotifyPropertyChangedFor(nameof(SendUnavailableText))]
    [NotifyPropertyChangedFor(nameof(CanSendMessage))]
    [NotifyPropertyChangedFor(nameof(CanSubmitComposer))]
    public partial QuoteReplyPreview? ActiveQuoteReply { get; set; }

    /// <summary>When <see langword="true"/>, Enter sends messages; when <see langword="false"/>, Ctrl+Enter sends.</summary>
    [ObservableProperty]
    public partial bool SendOnEnter { get; set; } = true;

    /// <summary>True when the composer should be visible: not in audited Oversee mode and the member may post.</summary>
    public bool IsComposerVisible => _room.HasSelectedRoom && !_room.IsOverseeReadOnly && !_room.IsPostingRestricted;

    /// <summary>True when the composer's place says instead that the member may not post in this room.</summary>
    public bool IsPostingRestricted => _room.HasSelectedRoom && _room.IsPostingRestricted;

    /// <summary>The line shown in the composer's place while <see cref="IsPostingRestricted"/>.</summary>
    /// <remarks>Empty otherwise: a screen reader announces the line when its text appears.</remarks>
    public string PostingRestrictedText
        => this.IsPostingRestricted ? _loc.Get(_room.IsRoomClosed ? nameof(LocalizationService.ComposerRoomClosed) : nameof(LocalizationService.ComposerPostingRestricted)) : string.Empty;

    /// <summary>True when sending an omnichannel internal note.</summary>
    public bool IsInternalNoteMode => _room.IsOmnichannelRoom && this.ActiveComposerMode == ComposerMode.InternalNote;

    /// <summary>True where a colleague's contact card may be sent: a customer conversation takes it only as an internal note.</summary>
    public bool OffersContactCard => !_room.IsOmnichannelRoom || this.IsInternalNoteMode;

    /// <summary>True when an inline quote-reply target is attached to the composer.</summary>
    public bool HasActiveQuoteReply => this.ActiveQuoteReply is not null && !this.IsInternalNoteMode;

    /// <summary>Author name of the active quote-reply target.</summary>
    public string QuoteReplyAuthor => this.ActiveQuoteReply?.AuthorName ?? string.Empty;

    /// <summary>Snippet text of the active quote-reply target.</summary>
    public string QuoteReplySnippet => this.ActiveQuoteReply?.Snippet ?? string.Empty;

    /// <summary>True when a public reply cannot be sent; internal notes stay possible.</summary>
    public bool IsSendBlocked => this.IsChannelSendRefused || this.IsReplyWindowBlocked || this.IsQuoteWithFileBlocked;

    /// <summary>
    /// True when the composer text input accepts typing. A closed reply window leaves it enabled: the draft stays editable and
    /// a composition in progress is not cut off.
    /// </summary>
    public bool IsComposerInputEnabled => !this.IsChannelSendRefused;

    /// <summary>
    /// One line shown above the composer while sending is blocked. It names the reason only where the agent can act on it (a
    /// closed reply window, a quote together with a file); anything else about the channel account stays neutral.
    /// </summary>
    public string SendUnavailableText
        => _loc.Get(this.IsChannelSendRefused
            ? nameof(LocalizationService.OmnichannelSendUnavailableText)
            : this.IsReplyWindowBlocked
                ? nameof(LocalizationService.OmnichannelReplyWindowClosedText)
                : this.IsQuoteWithFileBlocked ? nameof(LocalizationService.OmnichannelQuoteWithFileText) : nameof(LocalizationService.OmnichannelSendUnavailableText));

    private bool IsChannelSendRefused
        => (_room.IsOmnichannelRoom && _room.IsExternalSendUnavailable && !this.IsInternalNoteMode) || _room.ActiveRoomRefusesSend;

    private bool IsReplyWindowBlocked => _room.IsOmnichannelRoom && !this.IsInternalNoteMode && _room.ReplyWindow.IsClosed;

    // No platform takes both in one message.
    private bool IsQuoteWithFileBlocked
        => _room.IsOmnichannelRoom && !this.IsInternalNoteMode && this.HasActiveQuoteReply && this.Attachments.HasPendingAttachment;

    /// <summary>
    /// One line naming the limit while the text of a customer conversation is longer than it; empty otherwise.
    /// </summary>
    public string TextLimitText
    {
        get
        {
            ChannelKind? channel = this.ActiveChannel;
            return _room.IsOmnichannelRoom && !ComposerLimits.BodyFits(this.ComposerTextWithPreedit, isOmnichannelRoom: true, this.IsInternalNoteMode, channel)
                ? _loc.Format(nameof(LocalizationService.TextLimitExceededFormat), ComposerLimits.CustomerTextLimit(channel, this.IsInternalNoteMode))
                : string.Empty;
        }
    }

    private ChannelKind? ActiveChannel => _cache.FindRoom(_room.ActiveRoomId)?.ExternalChannel;

    /// <summary>True when the Send button can submit a message.</summary>
    public bool CanSendMessage => this.CanSend(this.ComposerText);

    /// <summary>True when Send can submit what the composer will hold once the IME composition is committed.</summary>
    public bool CanSubmitComposer => this.CanSend(this.ComposerTextWithPreedit);

    /// <summary>True when the composer holds text, an active composition or a queued attachment.</summary>
    public bool HasComposerContent
        => !string.IsNullOrWhiteSpace(this.ComposerText) || !string.IsNullOrWhiteSpace(this.ComposerPreeditText) || this.Attachments.HasPendingAttachment;

    /// <summary>What the composer will hold once the IME composition is committed. Reading it writes nothing.</summary>
    internal string ComposerTextWithPreedit
    {
        get
        {
            if (this.ComposerPreeditText.Length == 0)
            {
                return this.ComposerText;
            }

            (int start, int end) = this.ComposerSelection ?? (this.ComposerCaretIndex, this.ComposerCaretIndex);
            return ComposerCommit.Apply(this.ComposerText, start, end, this.ComposerPreeditText).Text;
        }
    }

    /// <summary>
    /// One line naming the quick-reply placeholders still to be filled in, or why a send was stopped by them; empty when
    /// the customer cannot receive any.
    /// </summary>
    public string PlaceholderNoticeText
    {
        get
        {
            string[] left = _room.IsOmnichannelRoom && !this.IsInternalNoteMode ? QuickReplyPlaceholders.Find(this.ComposerText) : [];
            if (left.Length == 0)
            {
                return string.Empty;
            }

            string[] named = new string[left.Length];
            for (int i = 0; i < left.Length; i++)
            {
                named[i] = $"{_loc.Get(PlaceholderMeaningKey(left[i]))} {left[i]}";
            }

            return _loc.Format(_placeholderStoppedSend ? nameof(LocalizationService.QuickReplyPlaceholderStopped) : nameof(LocalizationService.QuickReplyPlaceholderFill), string.Join(", ", named));
        }
    }

    /// <summary>True when <see cref="PlaceholderNoticeText"/> is non-empty.</summary>
    public bool HasPlaceholderNotice => this.PlaceholderNoticeText.Length > 0;

    /// <summary>Localized composer placeholder text. The formatting hint names keys, which a phone does not have.</summary>
    public string ComposerWatermark
        => this.IsInternalNoteMode
            ? _loc.ComposerNotePlaceholder
            : (this.Formatting.IsFormattingToolbarOpen && !_navigation.IsCompactLayout
                ? _loc.ComposerFormatWatermark
                : (_room.IsOmnichannelRoom
                    ? _loc.ComposerOmnichannelReplyPlaceholder
                    : (_navigation.IsCompactLayout
                        ? _loc.ComposerPhonePlaceholder
                        : this.PublicPlaceholder())));

    /// <summary>What a screen reader calls the composer: the placeholder of a phone does not name the room.</summary>
    public string ComposerAccessibleName
        => !this.IsInternalNoteMode && !_room.IsOmnichannelRoom ? this.PublicPlaceholder() : this.ComposerWatermark;

    private string PublicPlaceholder() => _loc.Format(nameof(LocalizationService.ComposerPublicPlaceholder), _room.ActiveRoomTitle).Trim();

    /// <summary>Localized send button label.</summary>
    public string SendButtonLabel
        => this.IsInternalNoteMode
            ? _loc.SaveNoteActionLabel
            : _loc.SendActionLabel;

    // What a dialog sends goes to the conversation and in the mode it was opened in, whatever is on screen at Confirm.
    private Func<string, Task> BindDialogSend(bool tellRefusal)
    {
        Guid roomId = _room.ActiveRoomId;
        bool isNote = this.IsInternalNoteMode;
        return async body =>
        {
            if (!await _sender.SendBodyAsync(roomId, isNote, body).ConfigureAwait(true)
                && tellRefusal
                && _room.ActiveRoomId != roomId)
            {
                this.DialogSendRefused?.Invoke(_loc.ActionFailedNotice);
            }
        };
    }

    // As above for the room. The dialog stays open and says itself that nothing was made.
    private Func<Guid, NewPoll, Task<OpStatus>> BindPollSend()
    {
        Guid roomId = _room.ActiveRoomId;
        return (clientMessageId, poll) => _sender.CreatePollAsync(roomId, clientMessageId, poll);
    }

    /// <summary>Stops the typing indicator and keeps the draft of the room that is about to be left.</summary>
    internal void LeaveActiveRoom()
    {
        this.QuickBoardDialog.Notice.Clear();
        this.Typing.Stop();
        this.Drafts.SaveActive();
    }

    /// <summary>Applies changed preferences; <paramref name="previous"/> is what was in force before.</summary>
    internal void ApplyPreferences(WorkspacePreferences previous, bool sendOnEnter)
    {
        bool suggestLinksEnabledNow = !previous.SuggestClipboardLinks && _preferences.Current.SuggestClipboardLinks;
        this.SendOnEnter = sendOnEnter;

        if (!_preferences.Current.AutoRestoreDrafts)
        {
            this.Drafts.DiscardAll();
        }

        if (!_preferences.Current.SuggestClipboardLinks)
        {
            this.ClipboardLink.SuggestedClipboardLink = string.Empty;
        }
        else if (suggestLinksEnabledNow)
        {
            _ = this.ClipboardLink.RefreshClipboardSuggestionAsync();
        }

        this.UpdateTypingState();
        this.Autocomplete.Update(this.ComposerText);
    }

    /// <summary>Shows the organization's quick replies in the library.</summary>
    internal void ShowQuickReplies(IReadOnlyList<QuickReplyTemplate> replies) => this.QuickReplyLibrary.Rebuild(replies);

    /// <summary>Re-reads the member's rights in the quick-reply library.</summary>
    internal void NotifyPermissionsChanged()
    {
        this.QuickReplyLibrary.NotifyPermissionsChanged();
        this.QuickReplyLibrary.Rebuild(_cache.QuickReplies);
    }

    /// <summary>Re-reads the localized texts.</summary>
    internal void NotifyLocaleChanged()
    {
        this.OnPropertyChanged(nameof(this.ComposerWatermark));
        this.OnPropertyChanged(nameof(this.ComposerAccessibleName));
        this.OnPropertyChanged(nameof(this.SendButtonLabel));
        this.OnPropertyChanged(nameof(this.SendUnavailableText));
        this.OnPropertyChanged(nameof(this.PostingRestrictedText));
        this.OnPropertyChanged(nameof(this.TextLimitText));
        this.NotifyPlaceholderNoticeChanged();
        this.Autocomplete.RefreshMembers();
    }

    /// <summary>Fills the previews of the quick replies with the names of the open conversation.</summary>
    public void RefreshQuickReplyPreviews() => this.QuickReplyLibrary.RefreshPreviews();

    // True when a message to the customer must not leave: the text stays and the notice says why.
    internal bool StopSendWithPlaceholders(string body)
    {
        if (!_room.IsOmnichannelRoom || this.IsInternalNoteMode || QuickReplyPlaceholders.Find(body).Length == 0)
        {
            return false;
        }

        _placeholderStoppedSend = true;
        this.NotifyPlaceholderNoticeChanged();
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _sender.Close();
        this.Drafts.Dispose();
        _draftStore.ClearAll();
        this.Attachments.Close();
        this.Autocomplete.Dispose();
    }

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ActiveRoomViewModel.ActiveRoomId):
                _placeholderStoppedSend = false;
                this.RefreshQuickReplyPreviews();
                break;
            case nameof(ActiveRoomViewModel.ActiveRoomTitle):
                this.RefreshQuickReplyPreviews();
                break;
            case nameof(ActiveRoomViewModel.IsPostingRestricted):
                this.ApplyPostingRight();
                break;
            case nameof(ActiveRoomViewModel.IsOmnichannelRoom):
            case nameof(ActiveRoomViewModel.IsOverseeReadOnly):
            case nameof(ActiveRoomViewModel.IsRoomClosed):
            case nameof(ActiveRoomViewModel.IsExternalSendUnavailable):
            case nameof(ActiveRoomViewModel.ActiveRoomRefusesSend):
                break;
            default:
                return;
        }

        this.NotifyOpenRoomChanged();
    }

    // Everything here that is read from the open room. The first room opened and the last one closed change most of
    // it without any one flag of the room changing, so all of it is raised together; a binding skips an equal value.
    private void NotifyOpenRoomChanged()
    {
        this.OnPropertyChanged(nameof(this.IsComposerVisible));
        this.OnPropertyChanged(nameof(this.IsPostingRestricted));
        this.OnPropertyChanged(nameof(this.PostingRestrictedText));
        this.OnPropertyChanged(nameof(this.IsInternalNoteMode));
        this.OnPropertyChanged(nameof(this.HasActiveQuoteReply));
        this.OnPropertyChanged(nameof(this.OffersContactCard));
        this.OnPropertyChanged(nameof(this.OffersPollTool));
        this.OnPropertyChanged(nameof(this.ComposerWatermark));
        this.OnPropertyChanged(nameof(this.ComposerAccessibleName));
        this.OnPropertyChanged(nameof(this.SendButtonLabel));
        this.OnPropertyChanged(nameof(this.IsComposerInputEnabled));
        this.OnPropertyChanged(nameof(this.TextLimitText));
        this.NotifySendBlockedChanged();
        this.NotifyPlaceholderNoticeChanged();
    }

    // The draft, the mode and the waiting attachments stay as they are and come back with the composer.
    private void ApplyPostingRight()
    {
        if (_room.IsPostingRestricted)
        {
            this.Typing.Stop();
            this.Panels.CloseAll();
            this.PollDialog.CloseCommand.Execute(null);
            this.SendContactDialog.CloseCommand.Execute(null);
            this.QuickBoardDialog.CloseCommand.Execute(null);
            this.ClipboardLink.SuggestedClipboardLink = string.Empty;
        }
    }

    // A reply that is open ends; the typed text stays.
    private void OnPostingRightLost()
    {
        this.ComposerClosing?.Invoke();
        this.ActiveQuoteReply = null;
    }

    private void OnReplyWindowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReplyWindowViewModel.IsClosed))
        {
            this.NotifySendBlockedChanged();
        }
    }

    private void NotifySendBlockedChanged()
    {
        this.OnPropertyChanged(nameof(this.IsSendBlocked));
        this.OnPropertyChanged(nameof(this.SendUnavailableText));
        this.OnPropertyChanged(nameof(this.CanSendMessage));
        this.OnPropertyChanged(nameof(this.CanSubmitComposer));
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceNavigationViewModel.IsCompactLayout):
                this.Panels.NotifyLayoutChanged();
                this.OnPropertyChanged(nameof(this.ComposerWatermark));
                this.OnPropertyChanged(nameof(this.ComposerAccessibleName));
                break;
            // The app may be ended from here on without a further word.
            case nameof(WorkspaceNavigationViewModel.IsInView) when !_navigation.IsInView:
            case nameof(WorkspaceNavigationViewModel.IsMobileConversationOpen) when !_navigation.IsMobileConversationOpen:
                this.Drafts.SaveActive();
                break;
            default:
                break;
        }
    }

    private void OnAttachmentsChanged()
    {
        this.NotifySendBlockedChanged();
        this.OnPropertyChanged(nameof(this.HasComposerContent));
        this.CloseToolPanelWhenComposing();
    }

    private void OnFormattingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComposerFormattingViewModel.IsFormattingToolbarOpen))
        {
            this.OnPropertyChanged(nameof(this.ComposerWatermark));
            this.OnPropertyChanged(nameof(this.ComposerAccessibleName));
        }
    }

    /// <summary>Sends the current composer text (or internal note) and clears the draft.</summary>
    /// <remarks>
    /// It runs again while an earlier message is on its way. It takes no cancellation token: a command cancels the
    /// token of its earlier run when it starts again.
    /// </remarks>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SendMessageAsync() => _sender.SendComposerAsync();

    /// <summary>Sets omnichannel composer mode to Public Customer Reply.</summary>
    [RelayCommand]
    private void SetPublicReplyMode() => this.ActiveComposerMode = ComposerMode.PublicReply;

    /// <summary>Sets omnichannel composer mode to Internal Agent Note.</summary>
    [RelayCommand]
    private void SetInternalNoteMode() => this.ActiveComposerMode = ComposerMode.InternalNote;

    /// <summary>Cancels the active inline quote-reply target.</summary>
    [RelayCommand]
    private void CancelQuoteReply() => this.ActiveQuoteReply = null;

    [RelayCommand]
    private void OpenCreatePoll()
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        if (!_room.IsOmnichannelRoom)
        {
            this.Panels.IsMobileToolsOpen = false;
            this.PollDialog.Open();
        }
        else if (this.ChannelPollRoom is { } group)
        {
            this.Panels.IsMobileToolsOpen = false;
            Guid roomId = group.RoomId;
            this.PollDialog.OpenForChannel(
                poll => _session.ChannelPolls.CreateChannelPollAsync(roomId, poll),
                _loc.Get(ChannelPresentationTable.For(group.ExternalChannel).NameKey),
                text => this.DialogSendRefused?.Invoke(text));
        }
    }

    /// <summary>Whether the poll tool is offered: in an internal room, or in a platform's group where the account can make one.</summary>
    public bool OffersPollTool => !_room.IsOmnichannelRoom || this.ChannelPollRoom is not null;

    // The group on screen, when the member may create a poll in it now.
    private ConversationRoomItem? ChannelPollRoom
    {
        get
        {
            if (!_room.IsOmnichannelRoom
                || this.IsInternalNoteMode
                || !_session.ChannelPolls.CanActOnChannelPolls
                || _cache.FindRoom(_room.ActiveRoomId) is not { ExternalChannel: not null, IsOverseeReadOnly: false, IsExternalSendUnavailable: false } room
                || !GroupConversationPolicy.AllowsPoll(room))
            {
                return null;
            }

            OmnichannelPermissionSet permissions = _omnichannel.Permissions;
            return permissions.CanHandle && (permissions.CanAssign || room.AssigneeMemberIds.Contains(_session.Account.MemberId)) ? room : null;
        }
    }

    private void InsertEmojiIntoComposer(string emoji)
    {
        // A picker can outlive the composer: the hidden draft stays as it was left.
        if (!this.IsComposerVisible)
        {
            return;
        }

        this.ComposerText = (this.ComposerText ?? string.Empty) + emoji;

        // From the drawer of a phone the focus would bring the keyboard up in the drawer's place.
        if (!this.Panels.IsMobileStickerPanelVisible)
        {
            this.FocusComposerRequested?.Invoke();
        }
    }

    /// <summary>Inserts a quick-reply template from the omnichannel drawer into the composer for review.</summary>
    private void InsertQuickReply(QuickReplyTemplate? template)
    {
        if (template is null || !this.IsComposerVisible)
        {
            return;
        }

        this.InsertQuickReplyText(template.Content, template.Shortcut);
        this.Panels.IsMobileQuickRepliesOpen = false;
    }

    // Both ways in. Without a shortcut the whole text is what the agent typed to find the reply, and it is replaced.
    private void InsertQuickReplyText(string template, string? shortcut)
    {
        this.TextInsertionStarting?.Invoke();
        string current = this.ComposerText ?? string.Empty;
        ComposerInsertion insertion = new(this.PreviewQuickReply(template), shortcut is null || IsTypedShortcut(current, shortcut));
        this.TextInsertionRequested?.Invoke(insertion);
        if (insertion.IsHandled)
        {
            return;
        }

        int start = insertion.ReplacesAll ? 0 : Math.Clamp(this.ComposerCaretIndex, 0, current.Length);
        int end = insertion.ReplacesAll ? current.Length : start;
        this.ComposerCaretIndex = start + insertion.Text.Length;
        this.ComposerText = string.Concat(current.AsSpan(0, start), insertion.Text, current.AsSpan(end));
    }

    private static bool IsTypedShortcut(string text, string shortcut)
    {
        string typed = text.Trim();
        return typed.StartsWith('/') && shortcut.StartsWith(typed, StringComparison.OrdinalIgnoreCase);
    }

    // The names are read when asked, from the conversation that is open then.
    private string PreviewQuickReply(string template)
    {
        ConversationRoomItem? room = _cache.FindRoom(_room.ActiveRoomId);
        bool customer = room is { Section: WorkspaceSection.Omnichannel };
        QuickReplyValues values = new(
            customer ? room!.ContactName : null,
            _session.Account.DisplayName,
            customer ? _session.ChannelAccounts.FindChannelAccountName(room!.ChannelAccountId) : null);
        return QuickReplyPlaceholders.Fill(template, values);
    }

    private static string PlaceholderMeaningKey(string token) => token switch
    {
        QuickReplyPlaceholders.ContactName => nameof(LocalizationService.QuickReplyPlaceholderContactName),
        QuickReplyPlaceholders.ContactFirstName => nameof(LocalizationService.QuickReplyPlaceholderContactFirstName),
        QuickReplyPlaceholders.AgentName => nameof(LocalizationService.QuickReplyPlaceholderAgentName),
        _ => nameof(LocalizationService.QuickReplyPlaceholderAccountName),
    };

    private void NotifyPlaceholderNoticeChanged()
    {
        this.OnPropertyChanged(nameof(this.PlaceholderNoticeText));
        this.OnPropertyChanged(nameof(this.HasPlaceholderNotice));
    }

    private void OnPanelsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComposerPanelsViewModel.IsMobileQuickRepliesOpen) && this.Panels.IsMobileQuickRepliesOpen)
        {
            this.RefreshQuickReplyPreviews();
        }
    }

    partial void OnActiveComposerModeChanged(ComposerMode value)
    {
        _ = value;
        this.OnPropertyChanged(nameof(this.OffersPollTool));
        this.NotifyPlaceholderNoticeChanged();
        // A note that is lost here must not come back as a reply to the customer.
        this.Drafts.StoreSoon();
    }

    partial void OnActiveQuoteReplyChanged(QuoteReplyPreview? value)
    {
        _ = value;
        this.Drafts.StoreSoon();
    }

    partial void OnComposerPreeditTextChanged(string value)
    {
        _ = value;
        this.CloseToolPanelWhenComposing();
        this.Drafts.StoreSoon();
    }

    // The compact row drops the "more" button once there is content, so its panel closes with it. The sticker
    // drawer stays: picking an emoji is what adds the content.
    private void CloseToolPanelWhenComposing()
    {
        if (this.HasComposerContent)
        {
            this.Panels.IsMobileToolsOpen = false;
        }
    }

    partial void OnComposerTextChanged(string value)
    {
        this.CloseToolPanelWhenComposing();
        this.Autocomplete.OnTextChanged(value, this.ComposerCaretIndex);
        this.UpdateTypingState();
        this.Drafts.StoreSoon();
        this.ClipboardLink.OnTextChanged(value);
        _placeholderStoppedSend = false;
        this.NotifyPlaceholderNoticeChanged();
    }

    /// <summary>Called by the view after the composer caret moved; re-evaluates the mention trigger for the current text.</summary>
    public void NotifyComposerCaretMoved(int caretIndex)
    {
        this.ComposerCaretIndex = caretIndex;
        this.Autocomplete.OnCaretMoved(caretIndex);
    }

    private void ApplyChannelMention(string text, int caret)
    {
        this.ComposerCaretIndex = caret;
        this.ComposerText = text;
        this.FocusComposerRequested?.Invoke();
    }

    /// <summary>The rows were built again: the quote above the composer names its sender as they do.</summary>
    internal void RefreshQuoteAuthor()
    {
        if (this.ActiveQuoteReply is { } quote
            && _cache.FindRoom(_room.ActiveRoomId) is { } room
            && _cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? rows)
            && rows?.Find(m => m.MessageId == quote.TargetMessageId) is { } target
            && TimelineEntryProjector.AsShown(room, target).SenderName is var name
            && name != quote.AuthorName)
        {
            this.ActiveQuoteReply = quote with { AuthorName = name };
        }
    }

    // A quoted message that ended: the reply stays, its quoted text goes, here and in the draft of its room.
    internal void BlankQuote(Guid roomId, IReadOnlySet<Guid> ended)
        => this.BlankQuote(roomId, ended, _loc.QuoteOriginalSnippetFallback);

    // A quoted message whose file an administrator removed: a quote that showed only the file now says so.
    internal void BlankRemovedQuotes(Guid roomId, IReadOnlyList<ChatMessageItem> removed)
    {
        foreach (ChatMessageItem row in removed)
        {
            if (string.IsNullOrWhiteSpace(row.Body))
            {
                this.BlankQuote(roomId, new HashSet<Guid> { row.MessageId }, RoomPreviewText.RemovedFileNotice(row.RemovedFile, _loc));
            }
        }
    }

    private void BlankQuote(Guid roomId, IReadOnlySet<Guid> ids, string neutral)
    {
        if (_room.ActiveRoomId == roomId && this.ActiveQuoteReply is { } quote && ids.Contains(quote.TargetMessageId))
        {
            this.ActiveQuoteReply = quote with { Snippet = neutral };
        }

        this.Drafts.BlankQuote(roomId, ids, neutral);
    }

    internal void StartQuoteReply(Guid messageId, Guid senderId, string authorName, string body)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        string snippet = body.Length > 80 ? body[..80] + "…" : body;
        this.ActiveQuoteReply = new QuoteReplyPreview(messageId, authorName, snippet);

        if (_room.IsGroupOrChannel
            && !_room.IsOmnichannelRoom
            && senderId != Guid.Empty
            && senderId != _session.Account.MemberId
            && !string.IsNullOrWhiteSpace(authorName))
        {
            string mentionToken = "@" + authorName.Trim();
            if (!this.ComposerText.Contains(mentionToken, StringComparison.OrdinalIgnoreCase))
            {
                this.ComposerText = string.IsNullOrWhiteSpace(this.ComposerText)
                    ? mentionToken + " "
                    : mentionToken + " " + this.ComposerText;
            }

            this.Autocomplete.Pick(senderId, mentionToken);
            // The name is written and picked: a list left open would cover the conversation and offer it again.
            this.Autocomplete.CloseSuggestions();
        }

        this.FocusComposerRequested?.Invoke();
    }

    private void UpdateTypingState()
        => this.Typing.Update(
            _room.ActiveRoomId,
            _preferences.Current.SendTypingIndicator
                && _room.ActiveRoomId != Guid.Empty
                && this.IsComposerVisible
                && !string.IsNullOrWhiteSpace(this.ComposerText));

    internal void ApplyUpdatedQuickReplies(IReadOnlyList<QuickReplyTemplate> updated)
    {
        _cache.ReplaceQuickReplies(updated);
        this.ShowQuickReplies(updated);
        this.Autocomplete.Update(this.ComposerText);
    }

    private bool CanSend(string text)
        => this.IsComposerVisible
            && !this.IsSendBlocked
            && !(this.IsInternalNoteMode && this.Attachments.HasPendingAttachment)
            && ComposerLimits.BodyFits(text, _room.IsOmnichannelRoom, this.IsInternalNoteMode, this.ActiveChannel)
            && (!string.IsNullOrWhiteSpace(text) || this.Attachments.HasPendingAttachment)
            && string.IsNullOrEmpty(this.Autocomplete.LimitTextFor(text));
}
