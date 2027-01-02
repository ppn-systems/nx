// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging.Delivery;

/// <summary>Every reason code a connector or the store writes has a row that says what the agent can do.</summary>
public sealed class OutboundFailureReasonsTests
{
    [Theory]
    [InlineData("window_closed", DeliveryFailureReason.ReplyWindowClosed)]
    [InlineData("rate_limited", DeliveryFailureReason.Throttled)]
    [InlineData("account_not_active", DeliveryFailureReason.AccountReconnectRequired)]
    [InlineData("auth_expired", DeliveryFailureReason.AccountReconnectRequired)]
    [InlineData("page_token_missing", DeliveryFailureReason.AccountReconnectRequired)]
    [InlineData("page_token_unreadable", DeliveryFailureReason.AccountReconnectRequired)]
    [InlineData("invalid_recipient", DeliveryFailureReason.RecipientUnreachable)]
    [InlineData("recipient_not_found", DeliveryFailureReason.RecipientUnreachable)]
    [InlineData("recipient_unavailable", DeliveryFailureReason.RecipientUnreachable)]
    [InlineData("attachment_caption_not_supported", DeliveryFailureReason.Other)]
    [InlineData("attachment_content_mismatch", DeliveryFailureReason.AttachmentRefused)]
    [InlineData("attachment_kind_not_supported", DeliveryFailureReason.AttachmentRefused)]
    [InlineData("attachment_not_found", DeliveryFailureReason.AttachmentRefused)]
    [InlineData("attachment_too_large", DeliveryFailureReason.AttachmentRefused)]
    [InlineData("quote_attachment_not_supported", DeliveryFailureReason.Other)]
    [InlineData("graph_error_unknown", DeliveryFailureReason.OutcomeUnknown)]
    [InlineData("send_outcome_unknown", DeliveryFailureReason.OutcomeUnknown)]
    [InlineData("claim_expired", DeliveryFailureReason.Other)]
    [InlineData("connector_stopping", DeliveryFailureReason.Other)]
    [InlineData("dispatch_not_found", DeliveryFailureReason.Other)]
    [InlineData("empty_body", DeliveryFailureReason.Other)]
    [InlineData("group_not_supported", DeliveryFailureReason.Other)]
    [InlineData("internal_error", DeliveryFailureReason.Other)]
    [InlineData("kind_not_supported", DeliveryFailureReason.Other)]
    [InlineData("lease_expired", DeliveryFailureReason.Other)]
    [InlineData("media_not_configured", DeliveryFailureReason.Other)]
    [InlineData("media_unavailable", DeliveryFailureReason.Other)]
    [InlineData("mention_span_invalid", DeliveryFailureReason.Other)]
    [InlineData("permission_denied", DeliveryFailureReason.Other)]
    [InlineData("previous_part_failed", DeliveryFailureReason.Other)]
    [InlineData("quote_target_not_found", DeliveryFailureReason.Other)]
    [InlineData("reaction_not_supported", DeliveryFailureReason.Other)]
    [InlineData("text_too_long", DeliveryFailureReason.Other)]
    [InlineData("transport_error", DeliveryFailureReason.Other)]
    [InlineData(OutboundFailureCodes.ProviderApiError, DeliveryFailureReason.Other)]
    [InlineData("a_code_from_an_older_row", DeliveryFailureReason.Other)]
    [InlineData("", DeliveryFailureReason.Other)]
    public void Of_GivesTheReason(string code, DeliveryFailureReason expected)
        => Assert.Equal(expected, OutboundFailureReasons.Of(code));

    [Fact]
    public void EveryNamedCode_HasARowInTheTable()
    {
        string[] named = [.. typeof(OutboundFailureCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static f => f.IsLiteral)
            .Select(static f => (string)f.GetRawConstantValue()!)];

        Assert.Equal(named.Order(StringComparer.Ordinal), OutboundFailureReasons.Codes.Order(StringComparer.Ordinal));
    }
}
