// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Tests.Timeline;

/// <summary>Builds one message row with an attachment, without a workspace.</summary>
internal static class TimelineRowFactory
{
    public static MessageEntryViewModel Create(
        ChatAttachmentPreview attachment,
        bool preloaded = true,
        IMessageRowActions? actions = null,
        Func<Guid, Task<byte[]?>>? download = null,
        IVideoPlaybackService? playback = null)
    {
        TimelineLabels labels = TimelineLabels.Create(new LocalizationService());
        ChatMessageItem message = new()
        {
            MessageId = Guid.NewGuid(),
            RoomId = Guid.NewGuid(),
            RoomSeq = 1,
            SenderId = Guid.NewGuid(),
            SenderName = "An",
            Attachment = attachment,
        };
        MessageRowModel model = new(
            message,
            new MessageHeader("A", ShowSenderHeader: true, ShowAvatar: true, ShowAvatarSpacer: false, ShowAdminKeyBadge: false),
            Quote: null,
            new MessageDelivery(DeliveryTickKind.None, string.Empty, HasBottomPill: false, string.Empty),
            new MessageContent(string.Empty, IsPlaceholder: false, [], IsStarred: false, ShowTimestamp: true),
            new MessageRowRights(message.RoomId, false, false, false, false, false, false, null, true),
            labels);
        AttachmentCardViewModel card = new(attachment.ObjectId, attachment.FileName, labels, download, playback)
        {
            IsAttachmentPreviewLoaded = preloaded,
        };
        return new MessageEntryViewModel(model, card, actions ?? NSubstitute.Substitute.For<IMessageRowActions>());
    }
}
