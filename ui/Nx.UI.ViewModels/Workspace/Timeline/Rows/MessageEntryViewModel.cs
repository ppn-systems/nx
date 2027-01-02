// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Text;

using Nx.UI.Core.Text.MessageText;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.Forwarding;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;

namespace Nx.UI.ViewModels.Workspace.Timeline.Rows;

/// <summary>
/// Presentation ViewModel of an incoming, outgoing, or internal-note message bubble. It is immutable apart from the
/// highlight and the attachment card state; a changed message gets a new row.
/// </summary>
public sealed partial class MessageEntryViewModel : TimelineEntryViewModel, ITimelineMessageRow
{
    // The cards of pictures whose size was not known when first shown. A card outlives its rows, and a picture that
    // was let go comes back with a size, so this is remembered beside it.
    private static readonly ConditionalWeakTable<AttachmentCardViewModel, object> s_unsizedPictures = [];

    // What the body tokens of this row were made from.
    internal BodyTokensKey? TokensKey { get; set; }

    /// <summary>Initializes a new <see cref="MessageEntryViewModel"/>.</summary>
    /// <param name="model">What the row shows.</param>
    /// <param name="card">Attachment card state; required when the message has an attachment, otherwise <see langword="null"/>.</param>
    /// <param name="actions">What the buttons and menu do.</param>
    public MessageEntryViewModel(MessageRowModel model, AttachmentCardViewModel? card, IMessageRowActions actions)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(actions);
        ChatMessageItem message = model.Message;
        this.Model = model;
        this.RowKey = message.MessageId;
        this.Attachment = message.Attachment is { } attachment ? MessageAttachmentPart.From(attachment) : null;
        this.Card = this.Attachment is null ? null : card ?? throw new ArgumentNullException(nameof(card));
        this.Card?.RelayTo(this.OnCardChanged);
        if (this.Attachment is { IsImage: true } picture && (picture.ImageWidth <= 0 || picture.ImageHeight <= 0))
        {
            s_unsizedPictures.AddOrUpdate(this.Card!, s_unsizedPictures);
        }

        this.ReplyCommand = new RelayCommand(() => actions.Reply(this));
        this.JumpToQuoteCommand = new RelayCommand(() => actions.JumpToQuote(this));
        this.QuickReactCommand = new AsyncRelayCommand<string>(emoji => string.IsNullOrEmpty(emoji) ? Task.CompletedTask : actions.ToggleReactionAsync(this, emoji));
        this.TogglePinCommand = new AsyncRelayCommand(() => actions.TogglePinAsync(this));
        this.ShareCommand = new RelayCommand(() => actions.Share(this));
        this.ToggleStarCommand = new RelayCommand(() => actions.ToggleStar(this));
        this.ViewDetailsCommand = new RelayCommand(() => actions.ViewDetails(this));
        this.DeleteForMeCommand = new RelayCommand(() => actions.DeleteForMe(this));
        if (actions.CanCopyText && !message.IsRecalled && !model.Content.IsPlaceholder && !string.IsNullOrWhiteSpace(message.Body))
        {
            this.CopyTextCommand = new AsyncRelayCommand(() => actions.CopyTextAsync(this));
        }

        if (model.Header.Target == SenderTarget.CustomerDetails)
        {
            this.OpenSenderProfileCommand = new RelayCommand(actions.OpenCustomerDetails);
        }
        else if (model.Header.Target == SenderTarget.Member && actions.CanOpenSenderProfile && !message.IsMine && message.SenderId != Guid.Empty)
        {
            this.OpenSenderProfileCommand = new AsyncRelayCommand(() => actions.OpenSenderProfileAsync(this));
        }

        if (message.IsKept && message.DeliveryState != MessageDeliveryState.Sending)
        {
            // A refusal that cannot pass, and a room that is only read, leave only removing: the text stays until the member does that.
            if (!model.Rights.IsReadOnly && (message.DeliveryState == MessageDeliveryState.NotConfirmed || message.IsRefusalTransient))
            {
                this.SendAgainCommand = new AsyncRelayCommand(() => actions.SendAgainAsync(this));
            }

            this.RemoveUnsentCommand = new RelayCommand(() => actions.RemoveUnsent(this));
        }

        if (this.Attachment is not null && !message.IsKept)
        {
            this.DownloadAttachmentCommand = new AsyncRelayCommand(() => actions.DownloadAsync(this));
            if (actions.CanShowInFolder)
            {
                this.OpenAttachmentFolderCommand = new AsyncRelayCommand(() => actions.OpenFolderAsync(this));
            }

            this.OpenAttachmentCommand = new AsyncRelayCommand(() => actions.OpenAsync(this));
            if (this.Attachment.IsImage && !message.IsRecalled)
            {
                this.OpenImagePreviewCommand = new RelayCommand(() => actions.OpenImagePreview(this));
            }
        }

        if (model.Rights.CanEdit)
        {
            this.EditMessageCommand = new RelayCommand(() => actions.BeginEdit(this));
        }

        if (model.Rights.CanRecall)
        {
            this.RecallMessageCommand = new RelayCommand(() => actions.BeginRecall(this));
        }

        if (message.Poll is { } poll && !message.IsRecalled)
        {
            this.Poll = new PollCardViewModel(
                poll,
                model.Rights,
                model.Labels.Poll,
                actions.PollVote(this),
                mask => actions.VotePollAsync(this, mask),
                () => actions.AskClosePoll(this),
                () => actions.ShowPollVoters(this),
                (option, after) => actions.ListPollVotersAsync(this, option, after),
                option => actions.PollVoters(this, option));
        }

        if (message.ChannelPoll is { } mirrored && !message.IsRecalled)
        {
            this.ChannelPoll = new ChannelPollCardViewModel(
                mirrored,
                model.Labels.ChannelPoll,
                model.Rights.PlatformName,
                model.Rights.IsPollClosed,
                model.Rights.CanReadChannelPoll,
                actions.ChannelPollRead(this),
                () => actions.RefreshChannelPollAsync(this),
                new ChannelPollCardActions(
                    actions.ChannelPollAct(this),
                    model.Rights.CanVoteChannelPoll,
                    model.Rights.CanEndChannelPoll,
                    Named(model.Labels.ChannelPoll.VotedByFormat, model.Rights.ChannelPollVoterName, mirrored.LastVoteAtUtc, model.Labels.ChannelPoll),
                    Named(model.Labels.ChannelPoll.CreatedByFormat, model.Rights.ChannelPollCreatorName, null, model.Labels.ChannelPoll),
                    positions => actions.VoteChannelPollAsync(this, positions),
                    () => actions.AskEndChannelPoll(this),
                    model.Rights.CanExtendChannelPoll ? text => actions.AddChannelPollOptionAsync(this, text) : null,
                    model.Rights.CanExtendChannelPoll ? () => actions.ShareChannelPollAsync(this) : null));
        }

        ReactionChipViewModel[] chips = new ReactionChipViewModel[message.Reactions.Count];
        for (int i = 0; i < message.Reactions.Count; i++)
        {
            ReactionSummaryItem reaction = message.Reactions[i];
            chips[i] = new ReactionChipViewModel(
                reaction.Emoji,
                reaction.Count,
                reaction.ReactedByMe,
                new AsyncRelayCommand(() => actions.ToggleReactionAsync(this, reaction.Emoji), () => !model.Rights.IsReadOnly));
        }

        this.Reactions = [.. chips];
        this.ReactionChoices = model.Rights is { HasReactionPicker: true, Palette: { } palette }
            ? ReactionBarBuilder.BuildChoices(message, palette, model.Labels.ReactionChoiceNames[palette], model.Labels.ReactionSelectedState, emoji => actions.ToggleReactionAsync(this, emoji))
            : [];
        _loadPreview = () => actions.LoadPreviewAsync(this);
        _pictureOnScreen = onScreen => actions.PictureOnScreen(this, onScreen);
        _isHandoffBlocked = () => actions.IsHandoffBlocked(this);
    }

    private static string Named(string format, string name, DateTimeOffset? at, ChannelPollLabels labels)
        => name.Length == 0
            ? string.Empty
            : string.Format(labels.Culture, format, name, at?.ToLocalTime().ToString("g", labels.Culture) ?? string.Empty);

    private readonly Func<Task> _loadPreview;
    private readonly Action<bool> _pictureOnScreen;
    private readonly Func<bool> _isHandoffBlocked;

    /// <summary>The poll card; <see langword="null"/> when the message asks none.</summary>
    public PollCardViewModel? Poll { get; }

    /// <summary>Whether the row shows a poll card.</summary>
    public bool HasPoll => this.Poll is not null;

    /// <summary>The card of a platform poll; <see langword="null"/> when the message asks none.</summary>
    public ChannelPollCardViewModel? ChannelPoll { get; }

    /// <summary>Whether the row shows the card of a platform poll.</summary>
    public bool HasChannelPoll => this.ChannelPoll is not null;

    /// <summary>What the row was built from.</summary>
    public MessageRowModel Model { get; }

    /// <summary>Unchanging presentation of the attachment; <see langword="null"/> without one.</summary>
    public MessageAttachmentPart? Attachment { get; }

    /// <summary>Changing state of the attachment card; <see langword="null"/> without an attachment.</summary>
    public AttachmentCardViewModel? Card { get; }

    /// <summary>The message of the row.</summary>
    public ChatMessageItem Message => this.Model.Message;

    /// <summary>Message identifier.</summary>
    public Guid MessageId => this.Message.MessageId;

    /// <summary>Whether this bubble is temporarily highlighted after a jump-to-quote action.</summary>
    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    /// <summary>True for right-aligned bubbles: see <see cref="ChatMessageItem.IsOnOwnSide"/>.</summary>
    public bool IsOutgoing => this.Model.Header.IsOwnSide;

    /// <summary>True for amber omnichannel internal agent notes.</summary>
    public bool IsInternalNote => this.Message.IsInternalNote;

    /// <summary>True when sender display name header should appear above the bubble.</summary>
    public bool ShowSenderHeader => this.Model.Header.ShowSenderHeader;

    /// <summary>True when the sender avatar renders beside this bubble (last message in a group).</summary>
    public bool ShowAvatar => this.Model.Header.ShowAvatar;

    /// <summary>The sender's picture, or <see langword="null"/> while there is none: the initials show then.</summary>
    public byte[]? AvatarBytes => this.Model.Header.AvatarBytes;

    /// <summary>True when an empty avatar column spacer keeps grouped bubbles aligned.</summary>
    public bool ShowAvatarSpacer => this.Model.Header.ShowAvatarSpacer;

    /// <summary>Sender display name.</summary>
    public string SenderName => this.Message.SenderName;

    /// <summary>Sender initials.</summary>
    public string AvatarInitials => this.Model.Header.AvatarInitials;

    /// <summary>Avatar palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex => this.Message.SenderColorIndex;

    /// <summary>True when the sender holds an Owner/Admin role and admin highlight is enabled.</summary>
    public bool ShowAdminKeyBadge => this.Model.Header.ShowAdminKeyBadge;

    /// <summary>Tokenized body spans for <c>@mention</c> and URL highlighting.</summary>
    public IReadOnlyList<MessageTextSpan> BodySpans => this.Model.Content.BodySpans;

    /// <summary>True when <see cref="BodySpans"/> should be rendered (suppresses auto-generated attachment placeholders).</summary>
    public bool HasVisibleBodyText => !this.IsRecalled
        && !this.IsPlaceholderBody
        && !string.IsNullOrWhiteSpace(this.Model.Content.ShownBody)
        && (this.Attachment is null || !RoomPreviewRules.IsGeneratedAttachmentText(this.Model.Content.ShownBody, this.Attachment.FileName));

    /// <summary>True when this bubble carries only an attachment without visible text or quote-reply.</summary>
    public bool IsAttachmentOnlyBubble => this.HasAttachment && !this.HasVisibleBodyText && !this.HasQuoteReply && !this.IsRecalled;

    /// <summary>True when the body is a connector placeholder (call or unsupported) shown as muted system text.</summary>
    public bool IsPlaceholderBody => this.Model.Content.IsPlaceholder;

    /// <summary>Localized placeholder text; empty unless <see cref="IsPlaceholderBody"/>.</summary>
    public string PlaceholderText => this.IsPlaceholderBody ? this.Model.Content.ShownBody : string.Empty;

    /// <summary>Whether the message has been recalled.</summary>
    public bool IsRecalled => this.Message.IsRecalled;

    /// <summary>Localized tombstone text when <see cref="IsRecalled"/> is true.</summary>
    public string RecalledText => this.Model.Labels.RecalledTombstone;

    /// <summary>Whether an administrator removed the file of the message.</summary>
    public bool IsFileRemoved => !this.IsRecalled && this.Message.RemovedFile != RemovedFileKind.None;

    /// <summary>The words that stand where the file was; empty unless <see cref="IsFileRemoved"/>.</summary>
    public string RemovedFileText => !this.IsFileRemoved ? string.Empty
        : this.Message.RemovedFile == RemovedFileKind.Picture ? this.Model.Labels.PictureRemoved : this.Model.Labels.FileRemoved;

    /// <summary>What a reply quotes of this row: its words, or what stands for them.</summary>
    public string QuotableText => this.IsRecalled ? this.Model.Labels.RecalledShort
        : this.IsFileRemoved && this.Model.Content.ShownBody.Length == 0 ? this.RemovedFileText
        : this.Model.Content.ShownBody;

    /// <summary>Whether this message quotes an earlier message in the same room.</summary>
    public bool HasQuoteReply => this.Model.Quote is not null;

    /// <summary>Author name of the quoted message.</summary>
    public string QuoteAuthor => this.Model.Quote?.Author ?? string.Empty;

    /// <summary>Snippet text of the quoted message.</summary>
    public string QuoteSnippet => this.Model.Quote?.Snippet ?? string.Empty;

    /// <summary>Whether a click on the quote card can show the quoted message.</summary>
    public bool CanJumpToQuote => this.Model.Quote?.CanJump == true;

    /// <summary>Aggregated reaction chips.</summary>
    public IReadOnlyList<ReactionChipViewModel> Reactions { get; }

    /// <summary>True when at least one reaction is present.</summary>
    public bool HasReactions => this.Reactions.Count > 0;

    /// <summary>The six Zalo reaction choices of the picker; empty when the message offers no picker.</summary>
    public IReadOnlyList<ReactionChoiceViewModel> ReactionChoices { get; }

    /// <summary>True when the bubble shows the reaction picker instead of the single quick-like button.</summary>
    public bool HasReactionPicker => this.Model.Rights.HasReactionPicker;

    /// <summary>True when the single quick-like button shows (no picker, a room that takes reactions, message not recalled).</summary>
    public bool ShowQuickReact => !this.HasReactionPicker && this.HasMessageActions && !this.Model.Rights.IsReadOnly;

    /// <summary>True when the picker can be used (the channel account can send).</summary>
    public bool IsReactionPickerEnabled => this.Model.Rights.IsReactionPickerEnabled;

    /// <summary>Localized accessible name of the picker button.</summary>
    public string ReactionPickerAccessibleName => this.Model.Labels.ReactionPickerAccessibleName;

    /// <summary>True when the bubble timestamp should be shown (last message in group or edited/pinned/starred).</summary>
    public bool ShowTimestamp => this.Model.Content.ShowTimestamp;

    /// <summary>Formatted clock time.</summary>
    public string TimestampText => RelativeTimeFormatter.FormatClock(this.Message.CreatedAtUtc);

    /// <summary>True when the message has been starred locally.</summary>
    public bool IsStarred => this.Model.Content.IsStarred;

    /// <summary>True when this message is pinned in the conversation.</summary>
    public bool IsPinned => this.Message.IsPinned;

    /// <summary>Whether the message has been edited.</summary>
    public bool IsEdited => this.Message.IsEdited;

    /// <summary>Localized edited marker.</summary>
    public string EditedText => this.Model.Labels.EditedLabel;

    /// <summary>Whether this message mentions the current user.</summary>
    public bool MentionsMe => this.Message.MentionsMe;

    /// <summary>Localized accessible name of the footer delivery tick; empty for incoming messages.</summary>
    public string DeliveryTickAccessibleName => this.Model.Delivery.TickAccessibleName;

    /// <summary>Vector tick kind rendered in the bubble footer for outgoing messages.</summary>
    public DeliveryTickKind DeliveryTick => this.Model.Delivery.Tick;

    /// <summary>Vector tick kind rendered in the bottom delivery pill.</summary>
    public DeliveryTickKind BottomDeliveryTick => this.Model.Delivery.HasBottomPill ? this.Model.Delivery.Tick : DeliveryTickKind.None;

    /// <summary>True when the bottom-right Zalo delivery pill should render beneath this outgoing message.</summary>
    public bool HasBottomDeliveryPill => this.Model.Delivery.HasBottomPill;

    /// <summary>Localized bottom-right delivery pill text (<c>Sent</c>, <c>Seen</c>, or <c>Sending</c>).</summary>
    public string BottomDeliveryPillText => this.Model.Delivery.BottomPillText;

    /// <summary>True when only this device holds the message.</summary>
    public bool IsKept => this.Message.IsKept;

    /// <summary>True when the row says under the bubble what became of the send; an internal note has no delivery pill.</summary>
    public bool HasSendStatus => this.IsKept || this.Message is { IsInternalNote: true, DeliveryState: MessageDeliveryState.Failed };

    /// <summary>What became of the send; empty unless <see cref="HasSendStatus"/>.</summary>
    public string SendStatusText => this.HasSendStatus ? this.Model.Delivery.TickAccessibleName : string.Empty;

    /// <summary>True when the row says under the bubble why a customer message was not sent.</summary>
    public bool HasFailureReason => this.FailureReasonText.Length > 0;

    /// <summary>Why the message was not sent and what to do; empty unless <see cref="HasFailureReason"/>.</summary>
    public string FailureReasonText => this.Model.Delivery.FailureText;

    /// <summary>True when the message can be removed now.</summary>
    public bool HasUnsentActions => this.RemoveUnsentCommand is not null;

    /// <summary>True when sending it again can succeed.</summary>
    public bool CanSendAgain => this.SendAgainCommand is not null;

    /// <summary>Localized send-again button label.</summary>
    public string SendAgainActionLabel => this.Model.Labels.SendAgain;

    /// <summary>Localized remove button label.</summary>
    public string RemoveUnsentActionLabel => this.Model.Labels.RemoveUnsent;

    /// <summary>True when the reply, forward and menu buttons apply: the message exists on the server and is not recalled.</summary>
    public bool HasMessageActions => !this.IsRecalled && !this.IsKept;

    /// <summary>How many buttons stand beside the bubble: the menu, and reply and forward when offered.</summary>
    public int ActionButtonCount => 1 + (this.CanReply ? 1 : 0) + (this.CanShare ? 1 : 0);

    /// <summary>True when a reply to this message is offered: the member may post in the room.</summary>
    public bool CanReply => this.Model.Rights.CanReply;

    /// <summary>Sends a message held on this device again; null otherwise.</summary>
    public IRelayCommand? SendAgainCommand { get; }

    /// <summary>Removes a message held on this device; null otherwise.</summary>
    public IRelayCommand? RemoveUnsentCommand { get; }

    /// <summary>Pre-composed accessible summary for screen readers.</summary>
    public string AccessibleSummary => string.Create(
        CultureInfo.InvariantCulture,
        $"{this.SenderName}, {this.TimestampText}, {this.QuotableText}{(this.IsFileRemoved && this.Model.Content.ShownBody.Length > 0 ? ", " + this.RemovedFileText : string.Empty)}");

    /// <summary>Localized tooltip/accessible label for the quote-reply button.</summary>
    public string QuoteReplyTooltip => this.Model.Labels.QuoteReplyTooltip;

    /// <summary>Localized accessible label for the quick heart reaction button.</summary>
    public string QuickReactAccessibleName => this.Model.Labels.QuickReactAccessibleName;

    /// <summary>Localized prefix for omnichannel internal-note cards.</summary>
    public string InternalNotePrefix => this.Model.Labels.InternalNotePrefix;

    /// <summary>Localized share button tooltip.</summary>
    public string ShareTooltip => this.Model.Labels.ShareTooltip;

    /// <summary>Localized more options button tooltip.</summary>
    public string MoreOptionsTooltip => this.Model.Labels.MoreActionsTooltip;

    /// <summary>Localized tooltip for clicking the image preview.</summary>
    public string OpenImagePreviewTooltip => this.Model.Labels.PhotoViewerOpenTooltip;

    /// <summary>Localized tooltip for the Open Folder action button.</summary>
    public string OpenFolderTooltip => this.Model.Labels.AttachmentOpenFolderTooltip;

    /// <summary>Localized tooltip for the Download action button.</summary>
    public string DownloadTooltip => this.Model.Labels.AttachmentDownloadTooltip;

    /// <summary>True when the signed-in member may edit this message.</summary>
    public bool CanEditMessage => this.Model.Rights.CanEdit;

    /// <summary>True when the signed-in member may recall this message.</summary>
    public bool CanRecallMessage => this.Model.Rights.CanRecall;

    /// <summary>True when the room blocks sharing: Forward, Copy and Download are hidden and selection copy is cancelled.</summary>
    public bool IsSharingBlocked => this.Model.Rights.IsSharingBlocked;

    /// <summary>True when the message has non-empty copyable body text.</summary>
    public bool HasCopyableText => !this.IsSharingBlocked && !this.IsPlaceholderBody && !this.IsRecalled && !string.IsNullOrWhiteSpace(this.Model.Content.ShownBody);

    /// <summary>
    /// The lines of the menu of this message, in their one order: the hover menu and the phone's sheet show the same.
    /// Made on each call, when a menu opens: a row that only scrolls by holds no list. A new action is added here and
    /// to <see cref="MessageMenuActionKind"/>, before the details unless it takes something away.
    /// </summary>
    public MessageMenuAction[] BuildMenuActions()
    {
        this.MenuListsBuilt++;
        TimelineLabels labels = this.Model.Labels;
        List<MessageMenuAction> actions = [];
        if (this.HasCopyableText && this.CopyTextCommand is not null)
        {
            actions.Add(new(MessageMenuActionKind.Copy, labels.CopyText, this.CopyTextCommand));
        }

        if (!this.IsRecalled && !this.Model.Rights.IsReadOnly)
        {
            actions.Add(new(MessageMenuActionKind.Pin, this.IsPinned ? labels.Unpin : labels.Pin, this.TogglePinCommand));
        }

        if (this.CanEditMessage)
        {
            actions.Add(new(MessageMenuActionKind.Edit, labels.EditAction, this.EditMessageCommand));
        }

        actions.Add(new(MessageMenuActionKind.Star, this.IsStarred ? labels.Unstar : labels.Star, this.ToggleStarCommand));
        actions.Add(new(MessageMenuActionKind.Details, labels.ViewDetails, this.ViewDetailsCommand));
        if (this.CanRecallMessage)
        {
            actions.Add(new(MessageMenuActionKind.Recall, labels.RecallAction, this.RecallMessageCommand, IsDanger: true));
        }

        // Hiding is the server's, and it keeps that for members.
        if (!this.Model.Rights.IsReadOnly)
        {
            actions.Add(new(MessageMenuActionKind.Delete, labels.DeleteForMe, this.DeleteForMeCommand, IsDanger: true));
        }
        return [.. actions];
    }

    /// <summary>How often <see cref="BuildMenuActions"/> ran on this row; a test sees through it that scrolling builds no list.</summary>
    public int MenuListsBuilt { get; private set; }

    /// <summary>True when the Forward/Share button should be shown.</summary>
    public bool CanShare => this.Model.Rights.CanForward && MessageForwarder.IsOffered(this.Message, this.IsSharingBlocked, this.IsPlaceholderBody);

    /// <summary>True when the sender's avatar opens something; otherwise it only shows who wrote.</summary>
    public bool HasSenderProfileAction => this.OpenSenderProfileCommand is not null;

    /// <summary>Starts an inline quote-reply targeting this message.</summary>
    public IRelayCommand ReplyCommand { get; }

    /// <summary>Jumps to the quoted target message in the timeline.</summary>
    public IRelayCommand JumpToQuoteCommand { get; }

    /// <summary>Quickly toggles a reaction emoji on this message.</summary>
    public IRelayCommand<string> QuickReactCommand { get; }

    /// <summary>Pins or unpins this message.</summary>
    public IRelayCommand TogglePinCommand { get; }

    /// <summary>Opens the Share/Forward dialog for this message.</summary>
    public IRelayCommand ShareCommand { get; }

    /// <summary>Copies the message body text to the clipboard.</summary>
    public IRelayCommand? CopyTextCommand { get; }

    /// <summary>Toggles the local starred marker on this message.</summary>
    public IRelayCommand ToggleStarCommand { get; }

    /// <summary>Opens the Message Details dialog for this message.</summary>
    public IRelayCommand ViewDetailsCommand { get; }

    /// <summary>Removes this message locally for the current user.</summary>
    public IRelayCommand DeleteForMeCommand { get; }

    /// <summary>Opens the edit dialog for this message; null when not editable.</summary>
    public IRelayCommand? EditMessageCommand { get; }

    /// <summary>Opens the recall confirmation for this message; null when not recallable.</summary>
    public IRelayCommand? RecallMessageCommand { get; }

    /// <summary>Opens the sender's profile dialog.</summary>
    public IRelayCommand? OpenSenderProfileCommand { get; }

    /// <summary>Downloads the attached file or image.</summary>
    public IRelayCommand? DownloadAttachmentCommand { get; }

    /// <summary>Reveals or downloads the attached file in the OS file manager.</summary>
    public IRelayCommand? OpenAttachmentFolderCommand { get; }

    /// <summary>Opens the attachment in its default application (the file row's primary action).</summary>
    public IRelayCommand? OpenAttachmentCommand { get; }

    /// <summary>Opens the full-screen Zalo-style Photo Viewer for this image attachment.</summary>
    public IRelayCommand? OpenImagePreviewCommand { get; }

    /// <summary>True when the Download action button should be shown.</summary>
    public bool HasDownloadAttachmentAction => !this.IsSharingBlocked && this.OffersFile && this.DownloadAttachmentCommand is not null;

    private bool OffersFile => MessageActionPolicy.OffersFile(
        this.Model.Rights.IsReadOnly,
        this.Card is { IsAttachmentSavedLocally: true } or { IsAttachmentCachedOnDevice: true });

    /// <summary>True when the Open Folder action button should be shown.</summary>
    public bool HasOpenAttachmentFolderAction => this.OffersFile && this.OpenAttachmentFolderCommand is not null;

    /// <summary>True when this message carries an image or file attachment.</summary>
    public bool HasAttachment => this.Attachment is not null;

    /// <summary>Attachment display file name.</summary>
    public string AttachmentFileName => this.Attachment?.FileName ?? string.Empty;

    /// <summary>Middle-truncated display file name preserving the file extension.</summary>
    public string AttachmentDisplayFileName => this.Attachment?.DisplayFileName ?? string.Empty;

    /// <summary>File-type palette index (<c>0..7</c>) for the attachment card badge.</summary>
    public int AttachmentBadgeKind => this.Attachment?.BadgeKind ?? 0;

    /// <summary>Short uppercase extension badge text (<c>PDF</c>, <c>DOC</c>, <c>IMG</c>, etc.).</summary>
    public string AttachmentExtensionBadgeText => this.Attachment?.ExtensionBadgeText ?? string.Empty;

    /// <summary>Attachment formatted size label.</summary>
    public string AttachmentSizeLabel => this.Attachment?.SizeLabel ?? string.Empty;

    /// <summary>Storage object id of the attachment, or <see cref="Guid.Empty"/> when there is none. Keys the thumbnail cache.</summary>
    public Guid AttachmentObjectId => this.Attachment?.ObjectId ?? Guid.Empty;

    /// <summary>Inline decoded image bytes when loaded.</summary>
    public byte[]? AttachmentImageBytes => this.Attachment?.ImageBytes;

    /// <summary>Pixel width of the picture, or 0 while it is not known.</summary>
    public int AttachmentImageWidth => this.Attachment?.ImageWidth ?? 0;

    /// <summary>Pixel height of the picture, or 0 while it is not known.</summary>
    public int AttachmentImageHeight => this.Attachment?.ImageHeight ?? 0;

    /// <summary>Gets the size of the attached file, or -1 without an attachment.</summary>
    public long AttachmentSizeBytes => this.Attachment?.SizeBytes ?? -1;

    /// <summary>True when the attachment is an image.</summary>
    public bool IsImageAttachment => this.Attachment is { IsImage: true };

    /// <summary>Told by the view when the picture of this row comes on screen and when it leaves.</summary>
    public void ShowPictureOnScreen(bool onScreen) => _pictureOnScreen(onScreen);

    /// <summary>True when the attachment is a video; it renders as a play card and opens in the OS player.</summary>
    public bool IsVideoAttachment => this.Attachment is { IsVideo: true };

    /// <summary>True when the play-glyph video card replaces the document placeholder.</summary>
    public bool ShowVideoCard => this.IsVideoAttachment;

    /// <summary>True when the attachment preview card is loaded and expanded.</summary>
    public bool IsAttachmentPreviewLoaded => this.Card is { IsAttachmentPreviewLoaded: true };

    /// <summary>True when the attachment exists but preview auto-loading is disabled until clicked.</summary>
    public bool ShowAttachmentLoadButton => this.HasAttachment && !this.IsAttachmentPreviewLoaded;

    /// <summary>True when the image bytes cannot be decoded; the row then behaves as a file.</summary>
    public bool IsImageUndecodable => this.IsImageAttachment && UndecodableImages.Contains(this.AttachmentImageBytes);

    /// <summary>True when an image attachment has its place on screen: with its bytes, or waiting for them at its known size.</summary>
    public bool ShowRenderedImagePreview => this.IsImageAttachment && this.IsAttachmentPreviewLoaded && !this.IsImageUndecodable
        && (this.AttachmentImageBytes is { Length: > 0 } || this.AttachmentImageWidth > 0);

    /// <summary>
    /// True when the picture stands in a tile of one fixed shape, because its size was not known: the row keeps its
    /// height while the picture waits, when it arrives and when it fails.
    /// </summary>
    public bool HasFixedPictureTile => this.Card is { } card && s_unsizedPictures.TryGetValue(card, out _);

    /// <summary>
    /// True when the picture is all a narrow layout needs: it is shown, or on its way. A picture whose download failed
    /// keeps its file card, unless it has a fixed tile, which says so itself.
    /// </summary>
    public bool ShowsPhotoAlone => this.HasFixedPictureTile || (this.ShowRenderedImagePreview
        && (this.AttachmentImageBytes is { Length: > 0 } || this.Card is not { IsPictureFailed: true }));

    /// <summary>True when the storage state of the file is the ordinary one, which a narrow layout leaves out.</summary>
    public bool IsStorageStateRoutine => this.Card is not { IsStorageStateRoutine: false };

    /// <summary>True when the rounded preview area (loaded thumbnail or video card) renders; documents have no preview area.</summary>
    public bool ShowAttachmentPreviewArea => this.HasFixedPictureTile || this.ShowRenderedImagePreview || this.ShowVideoCard;

    /// <summary>Local filesystem path when the attachment has been saved to disk.</summary>
    public string? LocalSavedPath => this.Card?.LocalSavedPath;

    /// <summary>True when the attachment has been saved locally on this device.</summary>
    public bool IsAttachmentSavedLocally => this.Card is { IsAttachmentSavedLocally: true };

    /// <summary>Localized cloud vs local availability status text for the attachment card.</summary>
    public string AttachmentStorageStatusText => this.Card?.AttachmentStorageStatusText ?? string.Empty;

    /// <summary>Performs the primary action when clicking the attachment preview card.</summary>
    [RelayCommand]
    private async Task PrimaryAttachmentCardActionAsync()
    {
        if (this.Card is not { } card)
        {
            return;
        }

        // A tile whose download failed offers to load it again; it has no file card to do that from on a phone.
        if ((this.ShowAttachmentLoadButton || (this.HasFixedPictureTile && card.IsPictureFailed)) && this.IsImageAttachment && !this.IsImageUndecodable)
        {
            await _loadPreview().ConfigureAwait(true);
            return;
        }

        if (this.IsVideoAttachment && this.OffersFile && card.CanOpenVideo && await card.TryOpenVideoAsync(_isHandoffBlocked).ConfigureAwait(true))
        {
            return;
        }

        ((this.IsImageUndecodable ? null : this.OpenImagePreviewCommand) ?? (this.OffersFile ? this.OpenAttachmentCommand : null))?.Execute(null);
    }

    /// <summary>Called by the preview when the image bytes could not be decoded.</summary>
    [RelayCommand]
    private void ImageDecodeFailed()
    {
        this.OnPropertyChanged(nameof(this.IsImageUndecodable));
        this.OnPropertyChanged(nameof(this.ShowRenderedImagePreview));
        this.OnPropertyChanged(nameof(this.ShowAttachmentPreviewArea));
        this.OnPropertyChanged(nameof(this.ShowsPhotoAlone));
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        this.OnPropertyChanged(e.PropertyName);
        if (e.PropertyName == nameof(this.IsAttachmentPreviewLoaded))
        {
            this.OnPropertyChanged(nameof(this.ShowAttachmentLoadButton));
            this.OnPropertyChanged(nameof(this.ShowRenderedImagePreview));
            this.OnPropertyChanged(nameof(this.ShowAttachmentPreviewArea));
        }

        if (e.PropertyName is nameof(this.IsAttachmentPreviewLoaded) or nameof(AttachmentCardViewModel.IsPictureFailed))
        {
            this.OnPropertyChanged(nameof(this.ShowsPhotoAlone));
        }

        // A file that arrives on the device can be saved and opened also where the room is only read.
        if (e.PropertyName is nameof(AttachmentCardViewModel.IsAttachmentCachedOnDevice) or nameof(AttachmentCardViewModel.IsAttachmentSavedLocally))
        {
            this.OnPropertyChanged(nameof(this.HasDownloadAttachmentAction));
            this.OnPropertyChanged(nameof(this.HasOpenAttachmentFolderAction));
        }
    }
}
