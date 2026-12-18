// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Timeline;

/// <summary>
/// Pre-computed presentation ViewModel for an incoming, outgoing, or internal-note message bubble.
/// </summary>
public sealed partial class MessageEntryViewModel : TimelineEntryViewModel
{
    private readonly Action? _onAttachmentLoaded;

    /// <summary>Initializes a new <see cref="MessageEntryViewModel"/>.</summary>
    public MessageEntryViewModel(
        string entryKey,
        Guid messageId,
        long roomSeq,
        bool isMine,
        bool isInternalNote,
        bool showSenderHeader,
        bool showAvatar,
        bool showAvatarSpacer,
        bool isContinuation,
        string senderName,
        string avatarInitials,
        int avatarColorIndex,
        string body,
        bool isRecalled,
        string recalledText,
        bool hasQuoteReply,
        string quoteAuthor,
        string quoteSnippet,
        Guid quoteTargetMessageId,
        IReadOnlyList<ReactionChipViewModel> reactions,
        string timestampText,
        bool isEdited,
        string editedText,
        string deliveryGlyph,
        bool mentionsMe,
        string accessibleSummary,
        string replyLabel,
        string quoteReplyTooltip,
        string quickReactAccessibleName,
        string internalNotePrefix,
        IRelayCommand replyCommand,
        IRelayCommand jumpToQuoteCommand,
        IRelayCommand<string> quickReactCommand,
        ChatAttachmentPreview? attachment = null,
        bool isAttachmentPreviewLoaded = false,
        string loadPreviewButtonLabel = "",
        string attachmentBadgeLabel = "",
        Action? onAttachmentLoaded = null)
        : base(entryKey)
    {
        ArgumentNullException.ThrowIfNull(reactions);
        _onAttachmentLoaded = onAttachmentLoaded;
        this.MessageId = messageId;
        this.RoomSeq = roomSeq;
        this.IsMine = isMine;
        this.IsIncoming = !isMine && !isInternalNote;
        this.IsOutgoing = isMine && !isInternalNote;
        this.IsInternalNote = isInternalNote;
        this.ShowSenderHeader = showSenderHeader;
        this.ShowAvatar = showAvatar;
        this.ShowAvatarSpacer = showAvatarSpacer;
        this.IsContinuation = isContinuation;
        this.SenderName = senderName;
        this.AvatarInitials = avatarInitials;
        this.AvatarColorIndex = avatarColorIndex;
        this.Body = body;
        this.IsRecalled = isRecalled;
        this.RecalledText = recalledText;
        this.HasQuoteReply = hasQuoteReply;
        this.QuoteAuthor = quoteAuthor;
        this.QuoteSnippet = quoteSnippet;
        this.QuoteTargetMessageId = quoteTargetMessageId;
        this.Reactions = reactions;
        this.HasReactions = reactions.Count > 0;
        this.TimestampText = timestampText;
        this.IsEdited = isEdited;
        this.EditedText = editedText;
        this.DeliveryGlyph = deliveryGlyph;
        this.MentionsMe = mentionsMe;
        this.AccessibleSummary = accessibleSummary;
        this.ReplyLabel = replyLabel;
        this.QuoteReplyTooltip = quoteReplyTooltip;
        this.QuickReactAccessibleName = quickReactAccessibleName;
        this.InternalNotePrefix = internalNotePrefix;
        this.ReplyCommand = replyCommand;
        this.JumpToQuoteCommand = jumpToQuoteCommand;
        this.QuickReactCommand = quickReactCommand;
        this.HasAttachment = attachment is not null;
        this.AttachmentFileName = attachment?.FileName ?? string.Empty;
        this.AttachmentSizeLabel = attachment?.FileSizeLabel ?? string.Empty;
        this.AttachmentPreviewTitle = attachment?.PreviewTitle ?? string.Empty;
        this.AttachmentPreviewSummary = attachment?.PreviewSummary ?? string.Empty;
        this.LoadPreviewButtonLabel = loadPreviewButtonLabel;
        this.AttachmentBadgeLabel = attachmentBadgeLabel;
        this.IsAttachmentPreviewLoaded = attachment is not null && isAttachmentPreviewLoaded;
    }

    /// <summary>Message identifier.</summary>
    public Guid MessageId { get; }

    /// <summary>Room timeline sequence.</summary>
    public long RoomSeq { get; }

    /// <summary>Whether the message was sent by the current member.</summary>
    public bool IsMine { get; }

    /// <summary>True for left-aligned incoming bubbles.</summary>
    public bool IsIncoming { get; }

    /// <summary>True for right-aligned outgoing bubbles.</summary>
    public bool IsOutgoing { get; }

    /// <summary>True for amber omnichannel internal agent notes.</summary>
    public bool IsInternalNote { get; }

    /// <summary>True when sender display name header should appear above the bubble.</summary>
    public bool ShowSenderHeader { get; }

    /// <summary>True when the sender avatar renders beside this bubble (last message in a group).</summary>
    public bool ShowAvatar { get; }

    /// <summary>True when an empty avatar column spacer keeps grouped bubbles aligned.</summary>
    public bool ShowAvatarSpacer { get; }

    /// <summary>True when this message immediately follows another from the same sender.</summary>
    public bool IsContinuation { get; }

    /// <summary>Sender display name.</summary>
    public string SenderName { get; }

    /// <summary>Sender initials.</summary>
    public string AvatarInitials { get; }

    /// <summary>Avatar palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; }

    /// <summary>Message text body.</summary>
    public string Body { get; }

    /// <summary>Whether the message has been recalled.</summary>
    public bool IsRecalled { get; }

    /// <summary>Localized tombstone text when <see cref="IsRecalled"/> is true.</summary>
    public string RecalledText { get; }

    /// <summary>Whether this message quotes an earlier message in the same room.</summary>
    public bool HasQuoteReply { get; }

    /// <summary>Author name of the quoted message.</summary>
    public string QuoteAuthor { get; }

    /// <summary>Snippet text of the quoted message.</summary>
    public string QuoteSnippet { get; }

    /// <summary>Target message ID of the inline quote-reply.</summary>
    public Guid QuoteTargetMessageId { get; }

    /// <summary>Aggregated reaction chips.</summary>
    public IReadOnlyList<ReactionChipViewModel> Reactions { get; }

    /// <summary>True when at least one reaction is present.</summary>
    public bool HasReactions { get; }

    /// <summary>Formatted clock time.</summary>
    public string TimestampText { get; }

    /// <summary>Whether the message has been edited.</summary>
    public bool IsEdited { get; }

    /// <summary>Localized edited marker.</summary>
    public string EditedText { get; }

    /// <summary>Delivery status indicator glyph (<c>✓</c>, <c>✓✓</c>, <c>…</c>, <c>!</c>).</summary>
    public string DeliveryGlyph { get; }

    /// <summary>Whether this message mentions the current user.</summary>
    public bool MentionsMe { get; }

    /// <summary>Pre-composed accessible summary for screen readers.</summary>
    public string AccessibleSummary { get; }

    /// <summary>Localized label for the inline reply button.</summary>
    public string ReplyLabel { get; }

    /// <summary>Localized tooltip/accessible label for the quote-reply button.</summary>
    public string QuoteReplyTooltip { get; }

    /// <summary>Localized accessible label for the quick heart reaction button.</summary>
    public string QuickReactAccessibleName { get; }

    /// <summary>Localized prefix for omnichannel internal-note cards.</summary>
    public string InternalNotePrefix { get; }

    /// <summary>Whether this bubble is temporarily highlighted after a jump-to-quote action.</summary>
    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    /// <summary>True when this message carries an image or file attachment.</summary>
    public bool HasAttachment { get; }

    /// <summary>Attachment display file name.</summary>
    public string AttachmentFileName { get; }

    /// <summary>Attachment formatted size label.</summary>
    public string AttachmentSizeLabel { get; }

    /// <summary>Attachment preview card title.</summary>
    public string AttachmentPreviewTitle { get; }

    /// <summary>Attachment preview card summary.</summary>
    public string AttachmentPreviewSummary { get; }

    /// <summary>Localized button label for manually loading an attachment preview.</summary>
    public string LoadPreviewButtonLabel { get; }

    /// <summary>Localized badge label on expanded image previews.</summary>
    public string AttachmentBadgeLabel { get; }

    /// <summary>True when the attachment preview card is loaded and expanded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAttachmentLoadButton))]
    public partial bool IsAttachmentPreviewLoaded { get; set; }

    /// <summary>True when the attachment exists but preview auto-loading is disabled until clicked.</summary>
    public bool ShowAttachmentLoadButton => this.HasAttachment && !this.IsAttachmentPreviewLoaded;

    /// <summary>Starts an inline quote-reply targeting this message.</summary>
    public IRelayCommand ReplyCommand { get; }

    /// <summary>Jumps to the quoted target message in the timeline.</summary>
    public IRelayCommand JumpToQuoteCommand { get; }

    /// <summary>Quickly toggles a reaction emoji on this message.</summary>
    public IRelayCommand<string> QuickReactCommand { get; }

    /// <summary>Loads the attachment preview card for this message.</summary>
    [RelayCommand]
    private void LoadAttachmentPreview()
    {
        this.IsAttachmentPreviewLoaded = true;
        _onAttachmentLoaded?.Invoke();
    }
}
