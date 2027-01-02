// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Connector.Messenger.Graph;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Graph;

public sealed class MessengerGraphErrorMapTests
{
    [Theory]
    [InlineData(400, 190, 0, "auth_expired", "AuthExpired")]
    [InlineData(400, 102, 0, "auth_expired", "AuthExpired")]
    [InlineData(400, 10, 2018278, "window_closed", "Fail")]
    [InlineData(400, 551, 0, "recipient_unavailable", "Fail")]
    [InlineData(400, 100, 2018001, "recipient_not_found", "Fail")]
    [InlineData(400, 4, 0, "rate_limited", "Retry")]
    [InlineData(400, 17, 0, "rate_limited", "Retry")]
    [InlineData(400, 32, 0, "rate_limited", "Retry")]
    [InlineData(400, 613, 0, "rate_limited", "Retry")]
    [InlineData(400, 200, 0, "permission_denied", "Fail")]
    [InlineData(400, 80001, 0, "rate_limited", "Retry")]
    [InlineData(400, 80006, 0, "rate_limited", "Retry")]
    [InlineData(400, 4, 2018354, "rate_limited", "Retry")]
    [InlineData(400, 613, 2534040, "rate_limited", "Retry")]
    [InlineData(400, 613, 2018338, "recipient_unavailable", "Fail")]
    [InlineData(400, 10, 2534022, "window_closed", "Fail")]
    [InlineData(400, 10, 2018065, "window_closed", "Fail")]
    [InlineData(400, 10, 2018108, "recipient_unavailable", "Fail")]
    [InlineData(400, 200, 1545041, "recipient_unavailable", "Fail")]
    [InlineData(400, 551, 1545041, "recipient_unavailable", "Fail")]
    [InlineData(400, 100, 2018109, "attachment_too_large", "Fail")]
    [InlineData(400, 100, 2018047, "attachment_content_mismatch", "Fail")]
    [InlineData(400, 10, 1893063, "permission_denied", "Fail")]
    [InlineData(400, 10, 2018300, "permission_denied", "Fail")]
    [InlineData(400, 100, 2534037, "permission_denied", "Fail")]
    [InlineData(400, 10, 0, OutboundFailureCodes.ProviderApiError, "Fail")]
    [InlineData(400, 100, 0, OutboundFailureCodes.ProviderApiError, "Fail")]
    [InlineData(400, 80004, 0, OutboundFailureCodes.ProviderApiError, "Fail")]
    [InlineData(403, 368, 0, OutboundFailureCodes.ProviderApiError, "Fail")]
    [InlineData(400, 0, 0, "graph_error_unknown", "Unknown")]
    [InlineData(500, 0, 0, "graph_error_unknown", "Unknown")]
    [InlineData(500, 100, 0, "graph_error_unknown", "Unknown")]
    [InlineData(200, 100, 0, "graph_error_unknown", "Unknown")]
    [InlineData(400, 1, 1357046, "graph_error_unknown", "Unknown")]
    [InlineData(400, 2, 0, "graph_error_unknown", "Unknown")]
    [InlineData(400, 1, 0, "graph_error_unknown", "Unknown")]
    [InlineData(400, 9999, 0, OutboundFailureCodes.ProviderApiError, "Fail")]
    public void Classify_MapsCodeToOutcome(int status, int code, int subcode, string reason, string outcome)
    {
        (string actualReason, GraphOutcome actualOutcome) = MessengerGraphErrorMap.Classify(status, code, subcode);

        Assert.Equal(reason, actualReason);
        Assert.Equal(outcome, actualOutcome.ToString());
    }
}
