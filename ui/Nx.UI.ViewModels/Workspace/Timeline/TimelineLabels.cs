// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Every localized string the timeline projection loop needs, resolved once per projection pass so the per-message
/// loop never touches <see cref="LocalizationService"/>. Never cached across passes: a locale switch shows on the next rebuild.
/// </summary>
internal sealed record TimelineLabels(
    string UnreadDivider,
    string RecalledShort,
    string RecalledTombstone,
    string EditedLabel,
    string QuoteReplyTooltip,
    string QuickReactAccessibleName,
    string InternalNotePrefix,
    string ShareTooltip,
    string MoreActionsTooltip,
    string CopyText,
    string Pin,
    string Unpin,
    string Star,
    string Unstar,
    string ViewDetails,
    string DeleteForMe,
    string PhotoViewerOpenTooltip,
    string AttachmentOnCloud,
    string AttachmentOnDevice,
    string AttachmentOpenFolderTooltip,
    string AttachmentDownloadTooltip,
    string VideoOpening,
    string VideoFailed,
    string ReactionPickerAccessibleName,
    string EditAction,
    string RecallAction,
    string DeliverySeen,
    string DeliverySent,
    string DeliverySending,
    string DeliveryPartiallySent,
    IReadOnlyDictionary<ReactionPalette, string[]> ReactionChoiceNames)
{
    /// <summary>Resolves every label exactly once from <paramref name="loc"/>.</summary>
    public static TimelineLabels Create(LocalizationService loc)
        => new(
            loc.Get("UnreadMessagesDivider"),
            loc.Get("MessageRecalledShort"),
            loc.Get("MessageRecalledTombstone"),
            string.Create(CultureInfo.InvariantCulture, $"({loc.Get("MessageEditedLabel")})"),
            loc.Get("QuoteReplyTooltip"),
            loc.Get("QuickReactThumbAccessibleName"),
            loc.Get("InternalNoteCardPrefix"),
            loc.Get("ShareMessageTooltip"),
            loc.Get("MoreMessageActionsTooltip"),
            loc.Get("MessageActionCopyText"),
            loc.Get("MessageActionPin"),
            loc.Get("MessageActionUnpin"),
            loc.Get("MessageActionStar"),
            loc.Get("MessageActionUnstar"),
            loc.Get("MessageActionViewDetails"),
            loc.Get("MessageActionDeleteForMe"),
            loc.Get("PhotoViewerOpenTooltip"),
            loc.Get("AttachmentOnCloudStatus"),
            loc.Get("AttachmentOnDeviceStatus"),
            loc.Get("AttachmentOpenFolderTooltip"),
            loc.Get("AttachmentDownloadTooltip"),
            loc.Get("AttachmentVideoOpening"),
            loc.Get("AttachmentVideoFailed"),
            loc.Get("ReactionPickerAccessibleName"),
            loc.Get("MessageActionEdit"),
            loc.Get("MessageActionRecall"),
            loc.DeliveryPillSeenLabel,
            loc.DeliveryPillSentLabel,
            loc.DeliveryPillSendingLabel,
            loc.DeliveryPillPartiallySentLabel,
            ResolveReactionNames(loc));

    private static Dictionary<ReactionPalette, string[]> ResolveReactionNames(LocalizationService loc)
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
