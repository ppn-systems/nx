// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Domain.Omnichannel;

/// <summary>
/// What a connector needs to quote a message: the thread, the quoted message ids and a short excerpt.
/// Handed to the connector only; <see cref="QuoteContent"/> is at most <see cref="MaxQuoteContentLength"/> characters and never logged.
/// </summary>
public sealed record QuoteDispatch(
    Guid JobId,
    string ProviderThreadId,
    string QuotedProviderMessageId,
    string QuotedProviderCliMessageId,
    string QuotedSenderUid,
    string QuoteContent,
    long QuotedAtUnixMs)
{
    /// <summary>Maximum characters of the quoted excerpt that leave Nx.</summary>
    public const int MaxQuoteContentLength = 200;
}

/// <summary>What a connector needs to react to a message; the job is always a react job.</summary>
public sealed record ActionDispatch(
    Guid JobId,
    Guid MessageId,
    string ProviderThreadId,
    string ProviderMessageId,
    string ProviderCliMessageId,
    Reaction Reaction,
    ChannelConversationKind Kind = ChannelConversationKind.Direct);

/// <summary>Result of queueing a reaction job.</summary>
/// <param name="Created">Whether this call created a new job.</param>
/// <param name="JobId">The job identifier, or <see cref="Guid.Empty"/> when none was created.</param>
public readonly record struct EnqueueActionResult(bool Created, Guid JobId);
