// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Pre-computed presentation ViewModel for an incoming, outgoing, or internal-note message bubble.
/// </summary>
public sealed partial class MessageEntryViewModel : TimelineEntryViewModel
{
    private readonly Action? _onAttachmentLoaded;
    private readonly string _onCloudStatusLabel;
    private readonly string _onDeviceStatusLabel;
    private readonly string _videoOpeningLabel;
    private readonly string _videoFailedLabel;
    private readonly Func<Guid, Task<byte[]?>>? _downloadObjectBytes;
    private readonly IVideoPlaybackService? _videoPlayback;

    /// <summary>Initializes a new <see cref="MessageEntryViewModel"/>.</summary>
    public MessageEntryViewModel(
        Guid messageId,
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
        IReadOnlyList<ReactionChipViewModel> reactions,
        string timestampText,
        bool isEdited,
        string editedText,
        string deliveryGlyph,
        bool mentionsMe,
        string accessibleSummary,
        string quoteReplyTooltip,
        string quickReactAccessibleName,
        string internalNotePrefix,
        IRelayCommand replyCommand,
        IRelayCommand jumpToQuoteCommand,
        IRelayCommand<string> quickReactCommand,
        ChatAttachmentPreview? attachment = null,
        bool isAttachmentPreviewLoaded = false,
        Action? onAttachmentLoaded = null,
        bool isPinned = false,
        bool showAdminKeyBadge = false,
        IRelayCommand? togglePinCommand = null,
        IRelayCommand? downloadAttachmentCommand = null,
        IRelayCommand? openSenderProfileCommand = null,
        IReadOnlyList<MessageTextSpan>? bodySpans = null,
        bool showTimestamp = true,
        bool isStarred = false,
        string shareTooltip = "",
        string moreOptionsTooltip = "",
        string copyActionLabel = "",
        string pinActionLabel = "",
        string starActionLabel = "",
        string viewDetailsActionLabel = "",
        string deleteForMeActionLabel = "",
        IRelayCommand? shareCommand = null,
        IRelayCommand? copyTextCommand = null,
        IRelayCommand? toggleStarCommand = null,
        IRelayCommand? viewDetailsCommand = null,
        IRelayCommand? deleteForMeCommand = null,
        IRelayCommand? openImagePreviewCommand = null,
        string openImagePreviewTooltip = "",
        IRelayCommand? openAttachmentFolderCommand = null,
        string onCloudStatusLabel = "On Cloud",
        string onDeviceStatusLabel = "Available on device",
        string openFolderTooltip = "",
        string downloadTooltip = "",
        string? initialLocalSavedPath = null,
        bool hasBottomDeliveryPill = false,
        string bottomDeliveryPillText = "",
        Func<Guid, Task<byte[]?>>? downloadObjectBytes = null,
        IVideoPlaybackService? videoPlayback = null,
        string videoOpeningLabel = "Opening video…",
        string videoFailedLabel = "Could not open video",
        DeliveryTickKind deliveryTick = DeliveryTickKind.None,
        DeliveryTickKind bottomDeliveryTick = DeliveryTickKind.None,
        bool isSharingBlocked = false,
        bool isPlaceholderBody = false)
    {
        this.IsSharingBlocked = isSharingBlocked;
        this.IsPlaceholderBody = isPlaceholderBody;
        this.PlaceholderText = isPlaceholderBody ? body : string.Empty;
        _videoOpeningLabel = videoOpeningLabel;
        _videoFailedLabel = videoFailedLabel;
        _downloadObjectBytes = downloadObjectBytes;
        _videoPlayback = videoPlayback;
        ArgumentNullException.ThrowIfNull(reactions);
        _onAttachmentLoaded = onAttachmentLoaded;
        _onCloudStatusLabel = onCloudStatusLabel;
        _onDeviceStatusLabel = onDeviceStatusLabel;
        this.MessageId = messageId;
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
        this.Reactions = reactions;
        this.HasReactions = reactions.Count > 0;
        this.TimestampText = timestampText;
        this.IsEdited = isEdited;
        this.EditedText = editedText;
        this.DeliveryGlyph = deliveryGlyph;
        this.DeliveryTick = deliveryTick;
        this.BottomDeliveryTick = bottomDeliveryTick;
        this.MentionsMe = mentionsMe;
        this.AccessibleSummary = accessibleSummary;
        this.QuoteReplyTooltip = quoteReplyTooltip;
        this.QuickReactAccessibleName = quickReactAccessibleName;
        this.InternalNotePrefix = internalNotePrefix;
        this.ReplyCommand = replyCommand;
        this.JumpToQuoteCommand = jumpToQuoteCommand;
        this.QuickReactCommand = quickReactCommand;
        this.HasAttachment = attachment is not null;
        this.AttachmentFileName = attachment?.FileName ?? string.Empty;
        this.AttachmentDisplayFileName = FileBadgeClassifier.FormatMiddleEllipsis(this.AttachmentFileName, 34);
        this.AttachmentSizeLabel = attachment?.FileSizeLabel ?? string.Empty;
        this.IsAttachmentPreviewLoaded = attachment is not null && isAttachmentPreviewLoaded;
        this.IsPinned = isPinned;
        this.ShowAdminKeyBadge = showAdminKeyBadge;
        this.IsImageAttachment = attachment is { IsImage: true };
        this.IsVideoAttachment = attachment is { IsVideo: true };
        (int attBadgeKind, string attBadgeText) = FileBadgeClassifier.Classify(this.AttachmentFileName, this.IsImageAttachment);
        this.AttachmentBadgeKind = attBadgeKind;
        this.AttachmentExtensionBadgeText = attBadgeText;
        this.AttachmentImageBytes = attachment?.ImageBytes;
        this.HasAttachmentImageBytes = attachment?.ImageBytes is { Length: > 0 };
        this.AttachmentObjectId = attachment?.ObjectId ?? Guid.Empty;
        this.LocalSavedPath = initialLocalSavedPath;
        this.TogglePinCommand = togglePinCommand;
        this.DownloadAttachmentCommand = downloadAttachmentCommand;
        this.OpenAttachmentFolderCommand = openAttachmentFolderCommand;
        this.OpenFolderTooltip = openFolderTooltip;
        this.DownloadTooltip = downloadTooltip;
        this.OpenSenderProfileCommand = openSenderProfileCommand;
        this.BodySpans = isPlaceholderBody ? [] : bodySpans ?? (isRecalled || string.IsNullOrEmpty(body)
            ? []
            : [new MessageTextSpan(MessageTextSpanKind.Plain, body)]);
        this.HasVisibleBodyText = !isRecalled
            && !isPlaceholderBody
            && !string.IsNullOrWhiteSpace(body)
            && (attachment is null || !IsAutoGeneratedAttachmentBody(body, attachment.FileName));
        this.ShowTimestamp = showTimestamp;
        this.IsStarred = isStarred;
        this.HasCopyableText = !isSharingBlocked && !isPlaceholderBody && !isRecalled && !string.IsNullOrWhiteSpace(body);
        this.CanPinMessage = togglePinCommand is not null && !isRecalled;
        this.ShareTooltip = shareTooltip;
        this.MoreOptionsTooltip = moreOptionsTooltip;
        this.CopyActionLabel = copyActionLabel;
        this.PinActionLabel = pinActionLabel;
        this.StarActionLabel = starActionLabel;
        this.ViewDetailsActionLabel = viewDetailsActionLabel;
        this.DeleteForMeActionLabel = deleteForMeActionLabel;
        this.ShareCommand = shareCommand;
        this.CopyTextCommand = copyTextCommand;
        this.ToggleStarCommand = toggleStarCommand;
        this.ViewDetailsCommand = viewDetailsCommand;
        this.DeleteForMeCommand = deleteForMeCommand;
        this.OpenImagePreviewCommand = openImagePreviewCommand;
        this.OpenImagePreviewTooltip = openImagePreviewTooltip;
        this.HasBottomDeliveryPill = hasBottomDeliveryPill && !string.IsNullOrEmpty(bottomDeliveryPillText);
        this.BottomDeliveryPillText = bottomDeliveryPillText;
    }

    /// <summary>The six Zalo reaction choices of the picker; empty when the message offers no picker.</summary>
    public IReadOnlyList<ReactionChoiceViewModel> ReactionChoices { get; init; } = [];

    /// <summary>True when the bubble shows the reaction picker instead of the single quick-like button.</summary>
    public bool HasReactionPicker { get; init; }

    /// <summary>True when the single quick-like button shows (no picker, message not recalled).</summary>
    public bool ShowQuickReact => !this.HasReactionPicker && !this.IsRecalled;

    /// <summary>True when the picker can be used (the channel account can send).</summary>
    public bool IsReactionPickerEnabled { get; init; }

    /// <summary>Localized accessible name of the picker button.</summary>
    public string ReactionPickerAccessibleName { get; init; } = string.Empty;

    /// <summary>Message identifier.</summary>
    public Guid MessageId { get; }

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

    /// <summary>Tokenized body spans for <c>@mention</c> and URL highlighting.</summary>
    public IReadOnlyList<MessageTextSpan> BodySpans { get; }

    /// <summary>True when <see cref="BodySpans"/> should be rendered (suppresses auto-generated attachment placeholders).</summary>
    public bool HasVisibleBodyText { get; }

    /// <summary>True when this bubble carries only an attachment without visible text or quote-reply.</summary>
    public bool IsAttachmentOnlyBubble => this.HasAttachment && !this.HasVisibleBodyText && !this.HasQuoteReply && !this.IsRecalled;

    /// <summary>True when the bottom-right Zalo delivery pill should render beneath this outgoing message.</summary>
    public bool HasBottomDeliveryPill { get; }

    /// <summary>Localized bottom-right delivery pill text (<c>Sent</c>, <c>Seen</c>, or <c>Sending</c>).</summary>
    public string BottomDeliveryPillText { get; }

    /// <summary>True when the bubble timestamp should be shown (last message in group or edited/pinned/starred).</summary>
    public bool ShowTimestamp { get; }

    /// <summary>True when the message has been starred locally.</summary>
    public bool IsStarred { get; }

    /// <summary>True when the message has non-empty copyable body text.</summary>
    public bool HasCopyableText { get; }

    /// <summary>True when the pin/unpin menu item should be visible.</summary>
    public bool CanPinMessage { get; }

    /// <summary>Localized share button tooltip.</summary>
    public string ShareTooltip { get; }

    /// <summary>Localized more options button tooltip.</summary>
    public string MoreOptionsTooltip { get; }

    /// <summary>Localized copy text menu label.</summary>
    public string CopyActionLabel { get; }

    /// <summary>Localized pin/unpin menu label.</summary>
    public string PinActionLabel { get; }

    /// <summary>Localized star/unstar menu label.</summary>
    public string StarActionLabel { get; }

    /// <summary>Localized view details menu label.</summary>
    public string ViewDetailsActionLabel { get; }

    /// <summary>Localized delete for me menu label.</summary>
    public string DeleteForMeActionLabel { get; }

    /// <summary>Opens the Share/Forward modal for this message.</summary>
    public IRelayCommand? ShareCommand { get; }

    /// <summary>Copies the message body text to the clipboard.</summary>
    public IRelayCommand? CopyTextCommand { get; }

    /// <summary>Toggles the local starred marker on this message.</summary>
    public IRelayCommand? ToggleStarCommand { get; }

    /// <summary>Opens the Message Details modal for this message.</summary>
    public IRelayCommand? ViewDetailsCommand { get; }

    /// <summary>Removes this message locally for the current user.</summary>
    public IRelayCommand? DeleteForMeCommand { get; }

    /// <summary>Message text body.</summary>
    public string Body { get; }

    /// <summary>True when the signed-in member may edit this message.</summary>
    public bool CanEditMessage { get; init; }

    /// <summary>True when the signed-in member may recall this message.</summary>
    public bool CanRecallMessage { get; init; }

    /// <summary>Localized edit menu label.</summary>
    public string EditActionLabel { get; init; } = string.Empty;

    /// <summary>Localized recall menu label.</summary>
    public string RecallActionLabel { get; init; } = string.Empty;

    /// <summary>Opens the edit dialog for this message; null when not editable.</summary>
    public IRelayCommand? EditMessageCommand { get; init; }

    /// <summary>Opens the recall confirmation for this message; null when not recallable.</summary>
    public IRelayCommand? RecallMessageCommand { get; init; }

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

    /// <summary>Localized accessible name of the footer delivery tick; empty for incoming messages.</summary>
    public string DeliveryTickAccessibleName { get; init; } = string.Empty;

    /// <summary>Vector tick kind rendered in the bubble footer for outgoing messages.</summary>
    public DeliveryTickKind DeliveryTick { get; }

    /// <summary>Vector tick kind rendered in the bottom delivery pill.</summary>
    public DeliveryTickKind BottomDeliveryTick { get; }

    /// <summary>Whether this message mentions the current user.</summary>
    public bool MentionsMe { get; }

    /// <summary>Pre-composed accessible summary for screen readers.</summary>
    public string AccessibleSummary { get; }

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

    /// <summary>Middle-truncated display file name preserving the file extension.</summary>
    public string AttachmentDisplayFileName { get; }

    /// <summary>File-type palette index (<c>0..7</c>) for the attachment card badge.</summary>
    public int AttachmentBadgeKind { get; }

    /// <summary>Short uppercase extension badge text (<c>PDF</c>, <c>DOC</c>, <c>IMG</c>, etc.).</summary>
    public string AttachmentExtensionBadgeText { get; }

    /// <summary>Attachment formatted size label.</summary>
    public string AttachmentSizeLabel { get; }

    /// <summary>True when the attachment preview card is loaded and expanded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAttachmentLoadButton))]
    [NotifyPropertyChangedFor(nameof(ShowRenderedImagePreview))]
    [NotifyPropertyChangedFor(nameof(ShowAttachmentPreviewArea))]
    public partial bool IsAttachmentPreviewLoaded { get; set; }

    /// <summary>True when the attachment exists but preview auto-loading is disabled until clicked.</summary>
    public bool ShowAttachmentLoadButton => this.HasAttachment && !this.IsAttachmentPreviewLoaded;

    /// <summary>True when an image attachment has loaded bytes ready for visual preview.</summary>
    public bool ShowRenderedImagePreview => this.IsImageAttachment && this.IsAttachmentPreviewLoaded && this.HasAttachmentImageBytes;

    /// <summary>True when the rounded preview area (loaded thumbnail or video card) renders; documents have no preview area.</summary>
    public bool ShowAttachmentPreviewArea => this.ShowRenderedImagePreview || this.ShowVideoCard;

    /// <summary>Local filesystem path when the attachment has been saved to disk.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAttachmentSavedLocally))]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    public partial string? LocalSavedPath { get; set; }

    /// <summary>True when the attachment has been saved locally on this device.</summary>
    public bool IsAttachmentSavedLocally => !string.IsNullOrWhiteSpace(this.LocalSavedPath);

    /// <summary>Localized cloud vs local availability status text for the attachment card.</summary>
    public string AttachmentStorageStatusText => this.IsVideoOpening
        ? _videoOpeningLabel
        : this.VideoOpenFailed
            ? _videoFailedLabel
            : this.IsAttachmentSavedLocally || this.IsAttachmentCachedOnDevice ? _onDeviceStatusLabel : _onCloudStatusLabel;

    /// <summary>True when the attachment bytes already exist in the local media disk cache.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    public partial bool IsAttachmentCachedOnDevice { get; set; }

    /// <summary>Starts an inline quote-reply targeting this message.</summary>
    public IRelayCommand ReplyCommand { get; }

    /// <summary>Jumps to the quoted target message in the timeline.</summary>
    public IRelayCommand JumpToQuoteCommand { get; }

    /// <summary>Quickly toggles a reaction emoji on this message.</summary>
    public IRelayCommand<string> QuickReactCommand { get; }

    /// <summary>True when this message is pinned in the conversation.</summary>
    public bool IsPinned { get; }

    /// <summary>True when the sender holds an Owner/Admin role and admin highlight is enabled.</summary>
    public bool ShowAdminKeyBadge { get; }

    /// <summary>True when the attachment is an image.</summary>
    public bool IsImageAttachment { get; }

    /// <summary>True when the attachment is a video; it renders as a play card and opens in the OS player.</summary>
    public bool IsVideoAttachment { get; }

    /// <summary>True while the video is downloading before it is handed to the OS player.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    public partial bool IsVideoOpening { get; set; }

    /// <summary>True when the last attempt to open the video failed (download or launch).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentStorageStatusText))]
    public partial bool VideoOpenFailed { get; set; }

    /// <summary>True when the play-glyph video card replaces the document placeholder.</summary>
    public bool ShowVideoCard => this.HasAttachment && this.IsVideoAttachment;

    /// <summary>Inline decoded image bytes when loaded.</summary>
    public byte[]? AttachmentImageBytes { get; }

    /// <summary>Storage object id of the attachment, or <see cref="Guid.Empty"/> when there is none. Keys the thumbnail cache.</summary>
    public Guid AttachmentObjectId { get; }

    /// <summary>True when <see cref="AttachmentImageBytes"/> is available for rendering.</summary>
    public bool HasAttachmentImageBytes { get; }

    /// <summary>Pins or unpins this message.</summary>
    public IRelayCommand? TogglePinCommand { get; }

    /// <summary>Downloads the attached file or image.</summary>
    public IRelayCommand? DownloadAttachmentCommand { get; }

    /// <summary>True when the Download action button should be shown.</summary>
    public bool HasDownloadAttachmentAction => !this.IsSharingBlocked && this.DownloadAttachmentCommand is not null;

    /// <summary>True when the body is a connector placeholder (call or unsupported) shown as muted system text.</summary>
    public bool IsPlaceholderBody { get; }

    /// <summary>Localized placeholder text; empty unless <see cref="IsPlaceholderBody"/>.</summary>
    public string PlaceholderText { get; }

    /// <summary>True when the room blocks sharing: Forward, Copy and Download are hidden and selection copy is cancelled.</summary>
    public bool IsSharingBlocked { get; }

    /// <summary>True when the Forward/Share button should be shown.</summary>
    public bool CanShare => !this.IsSharingBlocked && this.ShareCommand is not null;

    /// <summary>Reveals or downloads the attached file in the OS file manager.</summary>
    public IRelayCommand? OpenAttachmentFolderCommand { get; }

    /// <summary>Opens the attachment in its default application (the file row's primary action).</summary>
    public IRelayCommand? OpenAttachmentCommand { get; init; }

    /// <summary>True when the Open Folder action button should be shown.</summary>
    public bool HasOpenAttachmentFolderAction => this.OpenAttachmentFolderCommand is not null;

    /// <summary>Localized tooltip for the Open Folder action button.</summary>
    public string OpenFolderTooltip { get; }

    /// <summary>Localized tooltip for the Download action button.</summary>
    public string DownloadTooltip { get; }

    /// <summary>Opens the sender's profile modal.</summary>
    public IRelayCommand? OpenSenderProfileCommand { get; }

    /// <summary>Opens the full-screen Zalo-style Photo Viewer for this image attachment.</summary>
    public IRelayCommand? OpenImagePreviewCommand { get; }

    /// <summary>Localized tooltip for clicking the image preview.</summary>
    public string OpenImagePreviewTooltip { get; }

    /// <summary>Performs the primary action when clicking the attachment preview card.</summary>
    [RelayCommand]
    private async Task PrimaryAttachmentCardActionAsync()
    {
        if (this.ShowAttachmentLoadButton && this.IsImageAttachment)
        {
            this.LoadAttachmentPreview();
            return;
        }

        if (this.IsVideoAttachment && _downloadObjectBytes is not null && _videoPlayback is not null && this.AttachmentObjectId != Guid.Empty)
        {
            if (await this.TryOpenVideoAsync().ConfigureAwait(true))
            {
                return;
            }
        }

        if (this.IsImageAttachment && this.OpenImagePreviewCommand is not null)
        {
            this.OpenImagePreviewCommand.Execute(null);
            return;
        }

        if (this.OpenAttachmentCommand is not null)
        {
            this.OpenAttachmentCommand.Execute(null);
            return;
        }

        this.DownloadAttachmentCommand?.Execute(null);
    }

    private async Task<bool> TryOpenVideoAsync()
    {
        if (this.IsVideoOpening)
        {
            return true;
        }

        this.VideoOpenFailed = false;
        this.IsVideoOpening = true;
        try
        {
            byte[]? bytes = await _downloadObjectBytes!(this.AttachmentObjectId).ConfigureAwait(true);
            if (bytes is not { Length: > 0 })
            {
                this.VideoOpenFailed = true;
                return true;
            }

            // false = the platform cannot launch files: fall through to the Save-dialog fallback below.
            return await _videoPlayback!.OpenAsync(this.AttachmentObjectId, this.AttachmentFileName, bytes).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.VideoOpenFailed = true;
            return true;
        }
        finally
        {
            this.IsVideoOpening = false;
        }
    }

    /// <summary>Loads the attachment preview card for this message.</summary>
    [RelayCommand]
    private void LoadAttachmentPreview()
    {
        this.IsAttachmentPreviewLoaded = true;
        _onAttachmentLoaded?.Invoke();
    }

    private static bool IsAutoGeneratedAttachmentBody(string body, string fileName)
    {
        string trimmed = body.Trim();
        if (string.Equals(trimmed, fileName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string parenSuffix = "(" + fileName + ")";
        return trimmed.EndsWith(parenSuffix, StringComparison.OrdinalIgnoreCase);
    }
}
