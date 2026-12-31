// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Omnichannel.Messaging;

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
    /// <summary>
    /// Whether Meta may have refused only the message a reply names, so the same text is sent once more without it: its
    /// "invalid parameter" (code 100) of a 4xx answer with no subcode this table knows. Such an answer delivered nothing.
    /// </summary>
    public static bool MayBeTheQuote(int httpStatus, int code, int subcode)
        => code == 100 && Classify(httpStatus, code, subcode) == (OutboundFailureCodes.ProviderApiError, GraphOutcome.Fail);

    // Checked against https://developers.facebook.com/docs/graph-api/overview/rate-limiting/ and
    // https://developers.facebook.com/docs/messenger-platform/error-codes; codes change, and the pages win.
    public static (string Reason, GraphOutcome Outcome) Classify(int httpStatus, int code, int subcode)
        => (code, subcode) switch
        {
            (190, _) or (102, _) => (OutboundFailureCodes.AuthExpired, GraphOutcome.AuthExpired),
            (10, 2018278) or (10, 2534022) or (10, 2018065) => (OutboundFailureCodes.WindowClosed, GraphOutcome.Fail),
            (551, _) or (10, 2018108) or (200, 1545041) => (OutboundFailureCodes.RecipientUnavailable, GraphOutcome.Fail),
            (100, 2018001) => (OutboundFailureCodes.RecipientNotFound, GraphOutcome.Fail),
            // A warning about one person, not a throttle of the Page; before the general 613 row.
            (613, 2018338) => (OutboundFailureCodes.RecipientUnavailable, GraphOutcome.Fail),
            (100, 2018109) => (OutboundFailureCodes.AttachmentTooLarge, GraphOutcome.Fail),
            (100, 2018047) => (OutboundFailureCodes.AttachmentContentMismatch, GraphOutcome.Fail),
            (4, _) or (17, _) or (32, _) or (613, _) or (80001, _) or (80006, _) => (OutboundFailureCodes.RateLimited, GraphOutcome.Retry),
            // The Page is restricted, or another app holds the conversation.
            (10, 1893063) or (10, 2018300) or (100, 2534037) => (OutboundFailureCodes.PermissionDenied, GraphOutcome.Fail),
            (200, _) => (OutboundFailureCodes.PermissionDenied, GraphOutcome.Fail),
            // Unknown or temporary faults. Subcode 1357046 of code 1 says that the message was sent all the same.
            (1, _) or (2, _) => (OutboundFailureCodes.ProviderErrorUnknown, GraphOutcome.Unknown),
            // Any other readable error of a 4xx answer is a refusal; a code of 0 means that no error could be read.
            _ when code != 0 && httpStatus is >= 400 and < 500 => (OutboundFailureCodes.ProviderApiError, GraphOutcome.Fail),
            _ => (OutboundFailureCodes.ProviderErrorUnknown, GraphOutcome.Unknown),
        };
}
