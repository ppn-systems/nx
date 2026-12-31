// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Every localized string a message row shows, resolved once and shared, so the per-message
/// loop never touches <see cref="LocalizationService"/>. One instance is shared by all rows of a language.
/// </summary>
public sealed class TimelineLabels
{
    private TimelineLabels()
    {
    }

    /// <summary>Localized <c>UnreadDivider</c> text.</summary>
    public required string UnreadDivider { get; init; }

    /// <summary>Localized <c>RecalledShort</c> text.</summary>
    public required string RecalledShort { get; init; }

    /// <summary>Localized <c>RecalledTombstone</c> text.</summary>
    public required string RecalledTombstone { get; init; }

    /// <summary>Localized <c>PictureRemovedByAdministrator</c> text.</summary>
    public required string PictureRemoved { get; init; }

    /// <summary>Localized <c>FileRemovedByAdministrator</c> text.</summary>
    public required string FileRemoved { get; init; }

    /// <summary>Localized <c>EditedLabel</c> text.</summary>
    public required string EditedLabel { get; init; }

    /// <summary>Localized <c>QuoteReplyTooltip</c> text.</summary>
    public required string QuoteReplyTooltip { get; init; }

    /// <summary>Localized <c>QuickReactAccessibleName</c> text.</summary>
    public required string QuickReactAccessibleName { get; init; }

    /// <summary>Localized <c>InternalNotePrefix</c> text.</summary>
    public required string InternalNotePrefix { get; init; }

    /// <summary>The strings of a poll card.</summary>
    public required PollLabels Poll { get; init; }

    /// <summary>The strings of the card of a platform poll.</summary>
    public required ChannelPollLabels ChannelPoll { get; init; }

    /// <summary>The strings of the card of a received friend request.</summary>
    public required FriendInviteLabels FriendInvite { get; init; }

    /// <summary>Localized <c>ShareTooltip</c> text.</summary>
    public required string ShareTooltip { get; init; }

    /// <summary>Localized <c>MoreActionsTooltip</c> text.</summary>
    public required string MoreActionsTooltip { get; init; }

    /// <summary>Localized <c>CopyText</c> text.</summary>
    public required string CopyText { get; init; }

    /// <summary>Localized <c>Pin</c> text.</summary>
    public required string Pin { get; init; }

    /// <summary>Localized <c>Unpin</c> text.</summary>
    public required string Unpin { get; init; }

    /// <summary>Localized <c>Star</c> text.</summary>
    public required string Star { get; init; }

    /// <summary>Localized <c>Unstar</c> text.</summary>
    public required string Unstar { get; init; }

    /// <summary>Localized <c>ViewDetails</c> text.</summary>
    public required string ViewDetails { get; init; }

    /// <summary>Localized <c>DeleteForMe</c> text.</summary>
    public required string DeleteForMe { get; init; }

    /// <summary>Localized <c>PhotoViewerOpenTooltip</c> text.</summary>
    public required string PhotoViewerOpenTooltip { get; init; }

    /// <summary>Localized <c>AttachmentOnCloud</c> text.</summary>
    public required string AttachmentOnCloud { get; init; }

    /// <summary>Localized <c>AttachmentOnDevice</c> text.</summary>
    public required string AttachmentOnDevice { get; init; }

    /// <summary>Localized <c>AttachmentOpenFolderTooltip</c> text.</summary>
    public required string AttachmentOpenFolderTooltip { get; init; }

    /// <summary>Localized <c>AttachmentDownloadTooltip</c> text.</summary>
    public required string AttachmentDownloadTooltip { get; init; }

    /// <summary>Localized <c>VideoOpening</c> text.</summary>
    public required string VideoOpening { get; init; }

    /// <summary>Localized <c>VideoFailed</c> text.</summary>
    public required string VideoFailed { get; init; }

    /// <summary>Localized <c>SelectedState</c> text, said with the reaction the member already gave.</summary>
    public required string ReactionSelectedState { get; init; }

    /// <summary>Localized <c>ReactionPickerAccessibleName</c> text.</summary>
    public required string ReactionPickerAccessibleName { get; init; }

    /// <summary>Localized <c>EditAction</c> text.</summary>
    public required string EditAction { get; init; }

    /// <summary>Localized <c>RecallAction</c> text.</summary>
    public required string RecallAction { get; init; }

    /// <summary>Localized <c>DeliverySeen</c> text.</summary>
    public required string DeliverySeen { get; init; }

    /// <summary>Localized <c>DeliverySent</c> text.</summary>
    public required string DeliverySent { get; init; }

    /// <summary>Localized <c>DeliveryWaiting</c> text.</summary>
    public required string DeliveryWaiting { get; init; }

    /// <summary>Localized <c>DeliverySending</c> text.</summary>
    public required string DeliverySending { get; init; }

    /// <summary>Localized <c>DeliveryPartiallySent</c> text.</summary>
    public required string DeliveryPartiallySent { get; init; }

    /// <summary>Localized <c>DeliveryNotConfirmed</c> text.</summary>
    public required string DeliveryNotConfirmed { get; init; }

    /// <summary>Localized <c>DeliveryFailed</c> text.</summary>
    public required string DeliveryFailed { get; init; }

    /// <summary>Localized line of each reason a customer message was not sent.</summary>
    public required FrozenDictionary<MessageFailureReason, string> FailureReasons { get; init; }

    /// <summary>Localized line of a partly sent message whose reason is not a specific one.</summary>
    public required string FailureOtherPartial { get; init; }

    /// <summary>Localized <c>SendAgain</c> text.</summary>
    public required string SendAgain { get; init; }

    /// <summary>Localized <c>RemoveUnsent</c> text.</summary>
    public required string RemoveUnsent { get; init; }

    /// <summary>Localized names of the reaction choices per palette.</summary>
    public required IReadOnlyDictionary<ReactionPalette, string[]> ReactionChoiceNames { get; init; }

    /// <summary>Resolves every label exactly once from <paramref name="loc"/>.</summary>
    public static TimelineLabels Create(LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);
        return new()
        {
            UnreadDivider = loc.Get("UnreadMessagesDivider"),
            RecalledShort = loc.Get("MessageRecalledShort"),
            RecalledTombstone = loc.Get("MessageRecalledTombstone"),
            PictureRemoved = RoomPreviewText.RemovedFileNotice(RemovedFileKind.Picture, loc),
            FileRemoved = RoomPreviewText.RemovedFileNotice(RemovedFileKind.File, loc),
            EditedLabel = loc.Get("MessageEditedLabel"),
            QuoteReplyTooltip = loc.Get("QuoteReplyTooltip"),
            QuickReactAccessibleName = loc.Get("QuickReactThumbAccessibleName"),
            InternalNotePrefix = loc.Get("InternalNoteCardPrefix"),
            Poll = PollLabels.Create(loc),
            ChannelPoll = ChannelPollLabels.Create(loc),
            FriendInvite = FriendInviteLabels.Create(loc),
            ShareTooltip = loc.Get("ShareMessageTooltip"),
            MoreActionsTooltip = loc.Get("MoreMessageActionsTooltip"),
            CopyText = loc.Get("MessageActionCopyText"),
            Pin = loc.Get("MessageActionPin"),
            Unpin = loc.Get("MessageActionUnpin"),
            Star = loc.Get("MessageActionStar"),
            Unstar = loc.Get("MessageActionUnstar"),
            ViewDetails = loc.Get("MessageActionViewDetails"),
            DeleteForMe = loc.Get("MessageActionDeleteForMe"),
            PhotoViewerOpenTooltip = loc.Get("PhotoViewerOpenTooltip"),
            AttachmentOnCloud = loc.Get("AttachmentOnCloudStatus"),
            AttachmentOnDevice = loc.Get("AttachmentOnDeviceStatus"),
            AttachmentOpenFolderTooltip = loc.Get("AttachmentOpenFolderTooltip"),
            AttachmentDownloadTooltip = loc.Get("AttachmentDownloadTooltip"),
            VideoOpening = loc.Get("AttachmentVideoOpening"),
            VideoFailed = loc.Get("AttachmentVideoFailed"),
            ReactionSelectedState = loc.SelectedState,
            ReactionPickerAccessibleName = loc.Get("ReactionPickerAccessibleName"),
            EditAction = loc.Get("MessageActionEdit"),
            RecallAction = loc.Get("MessageActionRecall"),
            DeliverySeen = loc.DeliveryPillSeenLabel,
            DeliverySent = loc.DeliveryPillSentLabel,
            DeliveryWaiting = loc.DeliveryPillWaitingLabel,
            DeliverySending = loc.DeliveryPillSendingLabel,
            DeliveryPartiallySent = loc.DeliveryPillPartiallySentLabel,
            DeliveryNotConfirmed = loc.Get("DeliveryPillNotConfirmedLabel"),
            DeliveryFailed = loc.Get("DeliveryPillFailedLabel"),
            FailureReasons = new Dictionary<MessageFailureReason, string>
            {
                [MessageFailureReason.ReplyWindowClosed] = loc.Get("DeliveryFailureReplyWindowClosed"),
                [MessageFailureReason.Throttled] = loc.Get("DeliveryFailureThrottled"),
                [MessageFailureReason.AccountReconnectRequired] = loc.Get("DeliveryFailureAccountReconnectRequired"),
                [MessageFailureReason.RecipientUnreachable] = loc.Get("DeliveryFailureRecipientUnreachable"),
                [MessageFailureReason.AttachmentRefused] = loc.Get("DeliveryFailureAttachmentRefused"),
                [MessageFailureReason.OutcomeUnknown] = loc.Get("DeliveryFailureOutcomeUnknown"),
                [MessageFailureReason.Other] = loc.Get("DeliveryFailureOther"),
                [MessageFailureReason.StorageFull] = loc.Get("DeliveryFailureStorageFull"),
                [MessageFailureReason.QuoteRefused] = loc.Get("DeliveryFailureQuoteRefused"),
            }.ToFrozenDictionary(),
            FailureOtherPartial = loc.Get("DeliveryFailureOtherPartial"),
            SendAgain = loc.Get("MessageActionSendAgain"),
            RemoveUnsent = loc.Get("MessageActionRemoveUnsent"),
            ReactionChoiceNames = ResolveReactionNames(loc),
        };
    }

    private static IReadOnlyDictionary<ReactionPalette, string[]> ResolveReactionNames(LocalizationService loc)
    {
        Dictionary<ReactionPalette, string[]> names = new(ChannelPresentationTable.All.Count + 1);
        names[ChannelPresentationTable.InternalReactions] = ReactionBarBuilder.ResolveChoiceNames(ChannelPresentationTable.InternalReactions, loc.Get);
        for (int i = 0; i < ChannelPresentationTable.All.Count; i++)
        {
            ReactionPalette? palette = ChannelPresentationTable.All[i].Reactions;
            if (palette is not null && !names.ContainsKey(palette))
            {
                names[palette] = ReactionBarBuilder.ResolveChoiceNames(palette, loc.Get);
            }
        }

        return names;
    }
}
