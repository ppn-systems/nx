// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Connector.Messenger.Graph;

/// <summary>How the sender treats a Graph failure.</summary>
internal enum GraphOutcome
{
    /// <summary>Meta throttled the call and delivered nothing: the account waits, and sending later cannot duplicate the message.</summary>
    Retry,

    /// <summary>Permanent failure; do not retry.</summary>
    Fail,

    /// <summary>The Page token is no longer valid; the account needs a fresh connection.</summary>
    AuthExpired,

    /// <summary>The Page may have processed the message; at-most-once, no automatic retry.</summary>
    Unknown,
}

/// <summary>The single Graph error code to outcome table.</summary>
internal static class MessengerGraphErrorMap
{
    // Checked against https://developers.facebook.com/docs/graph-api/overview/rate-limiting/ and
    // https://developers.facebook.com/docs/messenger-platform/error-codes; codes change, and the pages win.
    public static (string Reason, GraphOutcome Outcome) Classify(int httpStatus, int code, int subcode)
        => (code, subcode) switch
        {
            (190, _) or (102, _) => ("auth_expired", GraphOutcome.AuthExpired),
            (10, 2018278) or (10, 2534022) or (10, 2018065) => ("window_closed", GraphOutcome.Fail),
            (551, _) or (10, 2018108) or (200, 1545041) => ("recipient_unavailable", GraphOutcome.Fail),
            (100, 2018001) => ("recipient_not_found", GraphOutcome.Fail),
            // A warning about one person, not a throttle of the Page; before the general 613 row.
            (613, 2018338) => ("recipient_unavailable", GraphOutcome.Fail),
            (100, 2018109) => ("attachment_too_large", GraphOutcome.Fail),
            (100, 2018047) => ("attachment_content_mismatch", GraphOutcome.Fail),
            (4, _) or (17, _) or (32, _) or (613, _) or (80001, _) or (80006, _) => ("rate_limited", GraphOutcome.Retry),
            // The Page is restricted, or another app holds the conversation.
            (10, 1893063) or (10, 2018300) or (100, 2534037) => ("permission_denied", GraphOutcome.Fail),
            (200, _) => ("permission_denied", GraphOutcome.Fail),
            (1, _) or (2, _) => ("graph_error_unknown", GraphOutcome.Unknown),
            _ when httpStatus >= 500 => ("graph_error_unknown", GraphOutcome.Unknown),
            _ => ("graph_error_unknown", GraphOutcome.Unknown),
        };
}
