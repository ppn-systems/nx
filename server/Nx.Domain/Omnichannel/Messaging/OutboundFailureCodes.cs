// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>
/// The reason codes stored in <c>omni_outbound_job.last_error</c>: stable machine values, never provider text, ids or names.
/// A code added here needs a row in <see cref="OutboundFailureReasons"/>.
/// </summary>
public static class OutboundFailureCodes
{
    /// <summary><c>account_not_active</c>.</summary>
    public const string AccountNotActive = "account_not_active";

    /// <summary><c>attachment_caption_not_supported</c>.</summary>
    public const string AttachmentCaptionNotSupported = "attachment_caption_not_supported";

    /// <summary><c>attachment_content_mismatch</c>.</summary>
    public const string AttachmentContentMismatch = "attachment_content_mismatch";

    /// <summary><c>attachment_kind_not_supported</c>.</summary>
    public const string AttachmentKindNotSupported = "attachment_kind_not_supported";

    /// <summary><c>attachment_not_found</c>.</summary>
    public const string AttachmentNotFound = "attachment_not_found";

    /// <summary><c>attachment_too_large</c>.</summary>
    public const string AttachmentTooLarge = "attachment_too_large";

    /// <summary><c>auth_expired</c>.</summary>
    public const string AuthExpired = "auth_expired";

    /// <summary><c>claim_expired</c>.</summary>
    public const string ClaimExpired = "claim_expired";

    /// <summary><c>connector_stopping</c>.</summary>
    public const string ConnectorStopping = "connector_stopping";

    /// <summary><c>dispatch_not_found</c>.</summary>
    public const string DispatchNotFound = "dispatch_not_found";

    /// <summary><c>empty_body</c>.</summary>
    public const string EmptyBody = "empty_body";

    /// <summary><c>graph_error_unknown</c>.</summary>
    public const string ProviderErrorUnknown = "graph_error_unknown";

    /// <summary><c>group_not_supported</c>.</summary>
    public const string GroupNotSupported = "group_not_supported";

    /// <summary><c>internal_error</c>.</summary>
    public const string InternalError = "internal_error";

    /// <summary><c>invalid_recipient</c>.</summary>
    public const string InvalidRecipient = "invalid_recipient";

    /// <summary><c>kind_not_supported</c>.</summary>
    public const string KindNotSupported = "kind_not_supported";

    /// <summary><c>lease_expired</c>.</summary>
    public const string LeaseExpired = "lease_expired";

    /// <summary><c>media_not_configured</c>.</summary>
    public const string MediaNotConfigured = "media_not_configured";

    /// <summary><c>media_unavailable</c>.</summary>
    public const string MediaUnavailable = "media_unavailable";

    /// <summary><c>mention_span_invalid</c>.</summary>
    public const string MentionSpanInvalid = "mention_span_invalid";

    /// <summary><c>page_token_missing</c>.</summary>
    public const string PageTokenMissing = "page_token_missing";

    /// <summary><c>page_token_unreadable</c>.</summary>
    public const string PageTokenUnreadable = "page_token_unreadable";

    /// <summary><c>permission_denied</c>.</summary>
    public const string PermissionDenied = "permission_denied";

    /// <summary><c>previous_part_failed</c>.</summary>
    public const string PreviousPartFailed = "previous_part_failed";

    /// <summary><c>quote_attachment_not_supported</c>.</summary>
    public const string QuoteAttachmentNotSupported = "quote_attachment_not_supported";

    /// <summary><c>quote_target_not_found</c>.</summary>
    public const string QuoteTargetNotFound = "quote_target_not_found";

    /// <summary><c>rate_limited</c>.</summary>
    public const string RateLimited = "rate_limited";

    /// <summary><c>reaction_not_supported</c>.</summary>
    public const string ReactionNotSupported = "reaction_not_supported";

    /// <summary><c>recipient_not_found</c>.</summary>
    public const string RecipientNotFound = "recipient_not_found";

    /// <summary><c>recipient_unavailable</c>.</summary>
    public const string RecipientUnavailable = "recipient_unavailable";

    /// <summary><c>send_outcome_unknown</c>.</summary>
    public const string SendOutcomeUnknown = "send_outcome_unknown";

    /// <summary><c>text_too_long</c>.</summary>
    public const string TextTooLong = "text_too_long";

    /// <summary><c>transport_error</c>.</summary>
    public const string TransportError = "transport_error";

    /// <summary><c>window_closed</c>.</summary>
    public const string WindowClosed = "window_closed";

    /// <summary><c>provider_api_error</c>.</summary>
    public const string ProviderApiError = "provider_api_error";
}
