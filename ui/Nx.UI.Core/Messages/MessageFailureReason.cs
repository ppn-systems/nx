// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Messages;

/// <summary>What the agent can do about a customer message that was not sent.</summary>
public enum MessageFailureReason
{
    /// <summary>Not a failed customer message.</summary>
    None = 0,

    /// <summary>The time the channel allows for a reply has passed.</summary>
    ReplyWindowClosed = 1,

    /// <summary>The channel held back sending for too long.</summary>
    Throttled = 2,

    /// <summary>The channel account must be connected again.</summary>
    AccountReconnectRequired = 3,

    /// <summary>The person cannot be reached.</summary>
    RecipientUnreachable = 4,

    /// <summary>The attachment was refused.</summary>
    AttachmentRefused = 5,

    /// <summary>The message may have arrived.</summary>
    OutcomeUnknown = 6,

    /// <summary>Any other failure, or one this app does not know.</summary>
    Other = 7,

    /// <summary>The upload was refused because the organization's storage limit is reached.</summary>
    StorageFull = 8,

    /// <summary>The server would not send a reply that quoted a message.</summary>
    QuoteRefused = 9,
}
