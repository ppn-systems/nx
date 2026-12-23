// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Domain.Omnichannel;

/// <summary>The one table that turns a stored reason code into what the agent can do about it.</summary>
public static class OutboundFailureReasons
{
    private static readonly FrozenDictionary<string, DeliveryFailureReason> s_table =
        new Dictionary<string, DeliveryFailureReason>(StringComparer.Ordinal)
        {
            [OutboundFailureCodes.AccountNotActive] = DeliveryFailureReason.AccountReconnectRequired,
            [OutboundFailureCodes.AttachmentCaptionNotSupported] = DeliveryFailureReason.AttachmentRefused,
            [OutboundFailureCodes.AttachmentContentMismatch] = DeliveryFailureReason.AttachmentRefused,
            [OutboundFailureCodes.AttachmentKindNotSupported] = DeliveryFailureReason.AttachmentRefused,
            [OutboundFailureCodes.AttachmentNotFound] = DeliveryFailureReason.AttachmentRefused,
            [OutboundFailureCodes.AttachmentTooLarge] = DeliveryFailureReason.AttachmentRefused,
            [OutboundFailureCodes.AuthExpired] = DeliveryFailureReason.AccountReconnectRequired,
            [OutboundFailureCodes.ClaimExpired] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.ConnectorStopping] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.DispatchNotFound] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.EmptyBody] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.ProviderErrorUnknown] = DeliveryFailureReason.OutcomeUnknown,
            [OutboundFailureCodes.GroupNotSupported] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.InternalError] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.InvalidRecipient] = DeliveryFailureReason.RecipientUnreachable,
            [OutboundFailureCodes.KindNotSupported] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.LeaseExpired] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.MediaNotConfigured] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.MediaUnavailable] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.MentionSpanInvalid] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.PageTokenMissing] = DeliveryFailureReason.AccountReconnectRequired,
            [OutboundFailureCodes.PageTokenUnreadable] = DeliveryFailureReason.AccountReconnectRequired,
            [OutboundFailureCodes.PermissionDenied] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.PreviousPartFailed] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.QuoteAttachmentNotSupported] = DeliveryFailureReason.AttachmentRefused,
            [OutboundFailureCodes.QuoteTargetNotFound] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.RateLimited] = DeliveryFailureReason.Throttled,
            [OutboundFailureCodes.ReactionNotSupported] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.RecipientNotFound] = DeliveryFailureReason.RecipientUnreachable,
            [OutboundFailureCodes.RecipientUnavailable] = DeliveryFailureReason.RecipientUnreachable,
            [OutboundFailureCodes.SendOutcomeUnknown] = DeliveryFailureReason.OutcomeUnknown,
            [OutboundFailureCodes.TextTooLong] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.TransportError] = DeliveryFailureReason.Other,
            [OutboundFailureCodes.WindowClosed] = DeliveryFailureReason.ReplyWindowClosed,
            [OutboundFailureCodes.ProviderApiError] = DeliveryFailureReason.Other,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Every code the table lists.</summary>
    public static IReadOnlyCollection<string> Codes => s_table.Keys;

    /// <summary>The reason of <paramref name="code"/>; a code the table does not list is <see cref="DeliveryFailureReason.Other"/>.</summary>
    public static DeliveryFailureReason Of(string code)
        => s_table.GetValueOrDefault(code, DeliveryFailureReason.Other);
}
