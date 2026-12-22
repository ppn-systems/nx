// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Connector.Messenger.Graph;

/// <summary>How the sender treats a Graph failure.</summary>
internal enum GraphOutcome
{
    /// <summary>Meta rejected the call before delivering; a retry cannot duplicate the message.</summary>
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
    // Verify against current Meta Messenger Platform error docs; codes change.
    public static (string Reason, GraphOutcome Outcome) Classify(int httpStatus, int code, int subcode)
        => (code, subcode) switch
        {
            (190, _) or (102, _) => ("auth_expired", GraphOutcome.AuthExpired),
            (10, 2018278) => ("window_closed", GraphOutcome.Fail),
            (551, _) => ("recipient_unavailable", GraphOutcome.Fail),
            (100, 2018001) => ("recipient_not_found", GraphOutcome.Fail),
            (4, _) or (17, _) or (32, _) or (613, _) => ("rate_limited", GraphOutcome.Retry),
            (200, _) => ("permission_denied", GraphOutcome.Fail),
            (1, _) or (2, _) => ("graph_error_unknown", GraphOutcome.Unknown),
            _ when httpStatus >= 500 => ("graph_error_unknown", GraphOutcome.Unknown),
            _ => ("graph_error_unknown", GraphOutcome.Unknown),
        };
}
