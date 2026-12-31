// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Messages;

namespace Nx.UI.ViewModels.Workspace.Timeline.Rows;

/// <summary>What a message says about its own send, under the message and in its details.</summary>
internal static class DeliveryStateText
{
    /// <summary>The name of the delivery state.</summary>
    public static string Label(ChatMessageItem msg, TimelineLabels labels)
        => msg.DeliveryState switch
        {
            MessageDeliveryState.Failed or MessageDeliveryState.PartiallySent
                when msg.FailureReason == MessageFailureReason.OutcomeUnknown => labels.DeliveryNotConfirmed,
            MessageDeliveryState.Seen => labels.DeliverySeen,
            MessageDeliveryState.Sent when msg.IsAwaitingPlatform => labels.DeliveryWaiting,
            MessageDeliveryState.Sent => labels.DeliverySent,
            MessageDeliveryState.Failed => labels.DeliveryFailed,
            MessageDeliveryState.NotConfirmed => labels.DeliveryNotConfirmed,
            MessageDeliveryState.Sending => labels.DeliverySending,
            MessageDeliveryState.PartiallySent => labels.DeliveryPartiallySent,
            _ => labels.DeliverySent,
        };

    /// <summary>Why a customer message was not sent; empty when there is no reason.</summary>
    // A partly delivered message must not read as not sent at all, so its general text is the partial one. A number this build
    // does not know (a row read back from the local store is not mapped again) reads as the general text.
    public static string Reason(ChatMessageItem msg, TimelineLabels labels)
        => msg.FailureReason switch
        {
            MessageFailureReason.None => string.Empty,
            MessageFailureReason.ReplyWindowClosed
                or MessageFailureReason.Throttled
                or MessageFailureReason.AccountReconnectRequired
                or MessageFailureReason.RecipientUnreachable
                or MessageFailureReason.AttachmentRefused
                or MessageFailureReason.StorageFull
                or MessageFailureReason.QuoteRefused
                or MessageFailureReason.OutcomeUnknown => labels.FailureReasons[msg.FailureReason],
            MessageFailureReason.Other or _ => msg.DeliveryState == MessageDeliveryState.PartiallySent
                ? labels.FailureOtherPartial
                : labels.FailureReasons[MessageFailureReason.Other],
        };
}
